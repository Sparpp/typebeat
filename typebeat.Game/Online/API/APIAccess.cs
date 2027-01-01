// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using JetBrains.Annotations;
using Newtonsoft.Json.Linq;
using osu.Framework.Bindables;
using osu.Framework.Development;
using osu.Framework.Extensions;
using osu.Framework.Extensions.ExceptionExtensions;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics.Containers;
using osu.Framework.Logging;
using typebeat.Game.Configuration;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Chat;
using typebeat.Game.Online.Notifications.WebSocket;
using typebeat.Game.Overlays.Notifications;

namespace typebeat.Game.Online.API
{
    public partial class APIAccess : CompositeComponent, IAPIProvider
    {
        private readonly OsuGameBase game;
        private readonly OsuConfigManager config;

        private readonly string versionHash;

        private readonly OAuth authentication;

        private readonly Queue<APIRequest> queue = new Queue<APIRequest>();

        public EndpointConfiguration Endpoints { get; }

        /// <summary>
        /// Picks which host <see cref="Endpoints"/> points the API at, and pins the direct-origin
        /// fallback for the rest of the session once the Cloudflare-proxied one has failed in a
        /// transport-class way. See <see cref="ApiHostSelector"/> for why that ordering and why the
        /// pin is permanent.
        /// </summary>
        private readonly ApiHostSelector hostSelector;

        /// <summary>
        /// The API response version.
        /// See: https://osu.ppy.sh/docs/index.html#api-versions
        /// </summary>
        public int APIVersion { get; }

        /// <summary>
        /// This install's id: random, created on first start and kept in the config across sign-outs and
        /// settings resets.
        /// </summary>
        public string ClientInstance { get; }

        /// <summary>
        /// This device's id, empty if it has none (<see cref="DeviceIdentifier"/>).
        /// </summary>
        public string ClientDevice { get; } = DeviceIdentifier.Current;

        public Exception LastLoginError { get; private set; }

        public string ProvidedUsername { get; private set; }

        public string ScoreProcessingNoticeUrl { get; private set; } = string.Empty;

        public SessionVerificationMethod? SessionVerificationMethod { get; private set; }

        public string SecondFactorCode { get; private set; }

        private string password;

        public IBindable<APIUser> LocalUser => localUserState.User;

        public ILocalUserState LocalUserState => localUserState;
        private readonly LocalUserState localUserState;

        public INotificationsClient NotificationsClient { get; }

        public Language Language => game.CurrentLanguage.Value;

        protected bool HasLogin => authentication.Token.Value != null || (!string.IsNullOrEmpty(ProvidedUsername) && !string.IsNullOrEmpty(password));

        private readonly CancellationTokenSource cancellationToken = new CancellationTokenSource();
        private readonly Logger log;

        [CanBeNull]
        public Action<Notification> PostNotification { get; set; }

        public APIAccess(OsuGameBase game, OsuConfigManager config, EndpointConfiguration endpoints, string versionHash)
            : this(game, config, endpoints, versionHash, new ApiHostSelector(endpoints.APIUrl))
        {
        }

        /// <summary>
        /// An API whose host, and the host it falls over to, are picked by <paramref name="hostSelector"/>. Given
        /// only for a stand-in server, which has no production fallback of its own.
        /// </summary>
        internal APIAccess(OsuGameBase game, OsuConfigManager config, EndpointConfiguration endpoints, string versionHash, ApiHostSelector hostSelector)
        {
            this.game = game;
            this.config = config;
            this.versionHash = versionHash;

            if (game.IsDeployedBuild)
                APIVersion = game.AssemblyVersion.Major * 10000 + game.AssemblyVersion.Minor;
            else
            {
                var now = DateTimeOffset.Now;
                APIVersion = now.Year * 10000 + now.Month * 100 + now.Day;
            }

            Endpoints = endpoints;
            this.hostSelector = hostSelector;
            NotificationsClient = setUpNotificationsClient();

            // the endpoint configuration is handed over whole rather than its API root copied out:
            // the root can change mid-session (see `hostSelector`), and a session pinned to the
            // fallback host that kept refreshing its token through the dead one would die at the
            // next refresh instead of at the next request.
            authentication = new OAuth(endpoints.APIClientID, endpoints.APIClientSecret, Endpoints);

            log = Logger.GetLogger(LoggingTarget.Network);
            log.Add($@"API endpoint root: {Endpoints.APIUrl}");
            log.Add($@"API request version: {APIVersion}");

            ProvidedUsername = config.Get<string>(OsuSetting.Username);

            string instance = config.Get<string>(OsuSetting.ClientInstance);

            if (!Guid.TryParseExact(instance, @"N", out _))
            {
                instance = Guid.NewGuid().ToString(@"N");
                config.SetValue(OsuSetting.ClientInstance, instance);
            }

            ClientInstance = instance;

            authentication.TokenString = config.Get<string>(OsuSetting.Token);
            authentication.Token.ValueChanged += onTokenChanged;

            AddInternal(localUserState = new LocalUserState(this, config));

            if (HasLogin)
            {
                // Early call to ensure the local user / "logged in" state is correct immediately.
                localUserState.SetPlaceholderLocalUser(ProvidedUsername);

                // This is required so that Queue() requests during startup sequence don't fail due to "not logged in".
                state.Value = APIState.Connecting;
            }

            var thread = new Thread(run)
            {
                Name = "APIAccess",
                IsBackground = true
            };

            state.BindValueChanged(val =>
            {
                // assume that any change from a failing state means that the previously set outage message is no longer valid.
                if (val.NewValue != APIState.Failing)
                    userFacingOutageMessage.Value = null;
            });

            thread.Start();
        }

        private WebSocketNotificationsClientConnector setUpNotificationsClient()
        {
            var connector = new WebSocketNotificationsClientConnector(this);

            connector.MessageReceived += msg =>
            {
                switch (msg.Event)
                {
                    case @"verified":
                        if (state.Value == APIState.RequiresSecondFactorAuth)
                            state.Value = APIState.Online;
                        break;

                    case @"logout":
                        if (state.Value == APIState.Online)
                            Logout();

                        break;
                }
            };

            return connector;
        }

        private void onTokenChanged(ValueChangedEvent<OAuthToken> e) => config.SetValue(OsuSetting.Token, config.Get<bool>(OsuSetting.SavePassword) ? authentication.TokenString : string.Empty);

        void IAPIProvider.Schedule(Action action) => base.Schedule(action);

        public string AccessToken => authentication.RequestAccessToken();

        public Guid SessionIdentifier { get; } = Guid.NewGuid();

        /// <summary>
        /// Number of consecutive requests which failed due to network issues.
        /// </summary>
        private int failureCount;

        private readonly Stopwatch livenessStopwatch = new Stopwatch();

        /// <summary>
        /// The main API thread loop, which will continue to run until the game is shut down.
        /// </summary>
        private void run()
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (state.Value == APIState.Failing)
                {
                    log.Add($@"{nameof(APIAccess)} is in a failing state, waiting a bit before we try again...");
                    Thread.Sleep(5000);

                    // if the liveness probe actively returns a failure state, there's no need to be retrying anything
                    if (!probeLiveness(out _))
                        continue;

                    // In any other circumstance, let's attempt the full reconnection flow.
                }

                // Ensure that we have valid credentials.
                // If not, setting the offline state will allow the game to prompt the user to provide new credentials.
                if (!HasLogin)
                {
                    state.Value = APIState.Offline;

                    // a guest still reads: whatever `Queue` let in while Offline is sent with no token.
                    processQueuedRequests(anonymousOnly: true);

                    Thread.Sleep(50);
                    continue;
                }

                Debug.Assert(HasLogin);

                // Ensure that we are in an online state. If not, attempt to connect.
                if (state.Value != APIState.Online)
                {
                    attemptConnect();

                    if (state.Value != APIState.Online)
                    {
                        Thread.Sleep(50);
                        continue;
                    }
                }

                // hard bail if we can't get a valid access token.
                if (authentication.RequestAccessToken() == null)
                {
                    if (authentication.HasRefreshToken)
                        handleRefreshFailure();
                    else if (state.Value != APIState.Offline) // else signed out meanwhile, and a new sign-in may be waiting already.
                        Logout();

                    continue;
                }

                if (livenessStopwatch.Elapsed.TotalMinutes >= 1)
                {
                    bool alive = probeLiveness(out string reason);

                    if (!alive)
                    {
                        triggerOutage(reason);
                        livenessStopwatch.Stop();
                        continue;
                    }

                    livenessStopwatch.Restart();
                }

                processQueuedRequests();
                Thread.Sleep(50);
            }
        }

        /// <summary>
        /// Query the liveness probe to check whether to transition to / remain in <see cref="APIState.Failing"/> state.
        /// </summary>
        /// <returns>
        /// <see langword="true"/> if the liveness probe is disabled, returns that online functions are available, returns an unknown response, or cannot be reached.
        /// <see langword="false"/> if the liveness probe explicitly returns that online functions are not available. A user-facing message may be returned via <paramref name="reason"/>.
        /// </returns>
        private bool probeLiveness([CanBeNull] out string reason)
        {
            if (Endpoints.LivenessProbeUrl == null)
            {
                reason = null;
                return true;
            }

            var req = new OsuJsonWebRequest<LivenessProbeResponse>(Endpoints.LivenessProbeUrl);

            try
            {
                req.Perform();
            }
            catch (Exception ex)
            {
                Logger.Log($"Liveness probe failed: {ex}", LoggingTarget.Network);
                reason = null;
                return true;
            }

            if (req.Aborted || req.ResponseObject == null)
            {
                reason = null;
                return true;
            }

            reason = req.ResponseObject.Reason;
            return req.ResponseObject.Status != LivenessProbeResponse.LivenessStatus.Down;
        }

        private void triggerOutage(string reason)
        {
            state.Value = APIState.Failing;
            string userFacingMessage = reason ?? "Online functionality is not available due to an outage. Sorry for the inconvenience";

            userFacingOutageMessage.Value = userFacingMessage;

            Schedule(() =>
            {
                if (PostNotification != null)
                    PostNotification?.Invoke(new OutageNotification(userFacingMessage));
                else
                    log.Add(userFacingMessage, LogLevel.Important);
            });
        }

        /// <summary>
        /// Dequeue from the queue and run each request synchronously until the queue is empty.
        /// </summary>
        /// <param name="anonymousOnly">
        /// There is no login, so only <see cref="APIRequest.AllowsAnonymous"/> requests may be sent. Any other
        /// request still in the queue got there while a login existed or the API was <see cref="APIState.Failing"/>
        /// (where <see cref="Queue"/> admits everything), and is failed exactly as <see cref="Queue"/> would have
        /// failed it, rather than being sent without the token it was written for.
        /// </param>
        private void processQueuedRequests(bool anonymousOnly = false)
        {
            while (true)
            {
                APIRequest req;

                lock (queue)
                {
                    if (queue.Count == 0) return;

                    req = queue.Dequeue();
                }

                if (anonymousOnly && !req.AllowsAnonymous)
                {
                    req.Fail(new WebException(NOT_LOGGED_IN_MESSAGE));
                    continue;
                }

                handleRequest(req, sentAnonymously: anonymousOnly);
            }
        }

        /// <summary>
        /// From a non-connected state, perform a full connection flow, obtaining OAuth tokens and populating the local user and friends.
        /// </summary>
        /// <remarks>
        /// This method takes control of <see cref="state"/> and transitions from <see cref="APIState.Connecting"/> to either
        /// - <see cref="APIState.RequiresSecondFactorAuth"/> (pending 2fa)
        /// - <see cref="APIState.Online"/>  (successful connection)
        /// - <see cref="APIState.Failing"/> (failed connection but retrying)
        /// - <see cref="APIState.Offline"/> (failed and can't retry, clear credentials and require user interaction)
        /// </remarks>
        /// <returns>Whether the connection attempt was successful.</returns>
        private void attemptConnect()
        {
            if (LocalUser.IsDefault)
                Scheduler.Add(localUserState.SetPlaceholderLocalUser, ProvidedUsername, false);

            // save the username at this point, if the user requested for it to be.
            config.SetValue(OsuSetting.Username, config.Get<bool>(OsuSetting.SaveUsername) ? ProvidedUsername : string.Empty);

            // only check the liveness probe when actually connecting, and not when waiting for the second factor.
            // `attemptConnect()` runs on a tight 50ms loop while waiting for the second factor,
            // so probing during that time would result in a lot of traffic hitting the probe.
            if (state.Value != APIState.RequiresSecondFactorAuth && !probeLiveness(out string reason))
            {
                triggerOutage(reason);
                return;
            }

            if (!authentication.HasValidAccessToken)
            {
                if (authentication.HasRefreshToken)
                {
                    handleRefreshFailure();
                    return;
                }

                // signed out while the new token was asked for.
                if (!HasLogin && state.Value == APIState.Offline)
                    return;

                state.Value = APIState.Connecting;
                LastLoginError = null;

                try
                {
                    authentication.AuthenticateWithLogin(ProvidedUsername, password);
                }
                catch (WebRequestFlushedException)
                {
                    return;
                }
                catch (Exception) when (authentication.LoginUnanswered && moveToOtherHost())
                {
                    // Still connecting, so the next attempt sends the same sign-in to the other host.
                    return;
                }
                catch (Exception e)
                {
                    //todo: this fails even on network-related issues. we should probably handle those differently.
                    LastLoginError = e;
                    log.Add($@"Login failed for username {ProvidedUsername} ({LastLoginError.Message})!");

                    Logout();
                    return;
                }
            }

            switch (state.Value)
            {
                case APIState.RequiresSecondFactorAuth:
                {
                    if (string.IsNullOrEmpty(SecondFactorCode))
                        return;

                    state.Value = APIState.Connecting;
                    LastLoginError = null;

                    var verificationRequest = new VerifySessionRequest(SecondFactorCode);

                    verificationRequest.Success += () => state.Value = APIState.Online;
                    verificationRequest.Failure += ex =>
                    {
                        state.Value = APIState.RequiresSecondFactorAuth;

                        if (verificationRequest.RequiredVerificationMethod != null)
                        {
                            SessionVerificationMethod = verificationRequest.RequiredVerificationMethod;
                            LastLoginError = new APIException($"Must use {SessionVerificationMethod.GetDescription().ToLowerInvariant()} to complete verification.", ex);
                        }
                        else
                        {
                            LastLoginError = ex;
                        }

                        SecondFactorCode = null;
                    };

                    if (!handleRequest(verificationRequest))
                    {
                        state.Value = APIState.Failing;
                        return;
                    }

                    if (state.Value != APIState.Online)
                        return;

                    break;
                }

                default:
                {
                    var userReq = new GetMeRequest();

                    userReq.Failure += ex =>
                    {
                        if (ex is APIException apiException && apiException.StatusCode < HttpStatusCode.InternalServerError)
                        {
                            LastLoginError = ex;
                            log.Add($@"Login failed for username {ProvidedUsername} on user retrieval ({LastLoginError.Message})!");
                            Logout();
                        }
                        else if (ex is WebException webException && webException.Message == @"Unauthorized")
                        {
                            log.Add(@"Login no longer valid");
                            Logout();
                        }
                        else if (ex is not WebRequestFlushedException)
                        {
                            state.Value = APIState.Failing;
                        }
                    };

                    userReq.Success += me =>
                    {
                        Debug.Assert(ThreadSafety.IsUpdateThread);

                        localUserState.SetLocalUser(me);
                        ScoreProcessingNoticeUrl = me.ScoreProcessingNoticeUrl;
                        SessionVerificationMethod = me.SessionVerificationMethod;
                        state.Value = SessionVerificationMethod == null ? APIState.Online : APIState.RequiresSecondFactorAuth;
                        livenessStopwatch.Restart();
                        failureCount = 0;
                    };

                    if (!handleRequest(userReq))
                    {
                        state.Value = APIState.Failing;
                        return;
                    }

                    break;
                }
            }

            // The Success callback event is fired on the main thread, so we should wait for that to run before proceeding.
            // Without this, we will end up circulating this Connecting loop multiple times and queueing up many web requests
            // before actually going online.
            while (State.Value == APIState.Connecting && !cancellationToken.IsCancellationRequested)
                Thread.Sleep(500);
        }

        /// <summary>
        /// The access token has run out and a new one could not be had, while the sign-in itself is still good:
        /// keep it, and try again as after any other request that could not reach the server.
        /// </summary>
        private void handleRefreshFailure()
        {
            log.Add(@"Could not get a new access token, keeping the login");

            if (authentication.RefreshUnanswered)
                handleFailure();

            state.Value = APIState.Failing;
        }

        public void Perform(APIRequest request)
        {
            try
            {
                request.AttachAPI(this);
                request.Perform();
            }
            catch (Exception e)
            {
                // todo: fix exception handling
                request.Fail(e);
            }
        }

        public Task PerformAsync(APIRequest request) =>
            Task.Factory.StartNew(() => Perform(request), TaskCreationOptions.LongRunning);

        public void Login(string username, string password)
        {
            Debug.Assert(State.Value == APIState.Offline);

            ProvidedUsername = username;
            this.password = password;
        }

        public void AuthenticateSecondFactor(string code)
        {
            Debug.Assert(State.Value == APIState.RequiresSecondFactorAuth);

            SecondFactorCode = code;
        }

        /// <summary>
        /// A connector for the hub at <paramref name="endpoint"/>, or null when the endpoint is empty:
        /// the server hosts no such hub (see <see cref="TypebeatEndpointConfiguration"/>), so there is
        /// nothing to connect to and nothing to retry. Every hub client already treats a null connector
        /// as permanently disconnected.
        /// </summary>
        /// <remarks>
        /// The endpoint is given on the root the session started on, and is resolved again on the
        /// current root for every connection attempt, so the hubs follow the host failover like every
        /// other request does (see <see cref="handleFailure"/>).
        /// </remarks>
        public IHubClientConnector GetHubConnector(string clientName, string endpoint)
        {
            if (string.IsNullOrEmpty(endpoint))
                return null;

            var connector = new HubClientConnector(clientName, () => HubClientConnector.OnApiRoot(endpoint, hostSelector.PrimaryApiRoot, Endpoints.APIUrl), this, versionHash);

            lock (hubConnectors)
                hubConnectors.Add(connector);

            return connector;
        }

        /// <summary>
        /// Every hub connector handed out (see <see cref="GetHubConnector"/>), to tell of a host failover.
        /// </summary>
        private readonly List<HubClientConnector> hubConnectors = new List<HubClientConnector>();

        public IChatClient GetChatClient() => new WebSocketChatClient(this);

        public RegistrationRequest.RegistrationRequestErrors CreateAccount(string email, string username, string password)
        {
            Debug.Assert(State.Value == APIState.Offline);

            var req = new RegistrationRequest
            {
                Url = $@"{Endpoints.APIUrl}/users",
                Method = HttpMethod.Post,
                Username = username,
                Email = email,
                Password = password
            };

            try
            {
                req.Perform();
            }
            // Only when there was no connection at all is it sure that the account was not created.
            catch (HttpRequestException e) when (e.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError
                                                 && moveToOtherHost())
            {
                return CreateAccount(email, username, password);
            }
            catch (Exception e)
            {
                try
                {
                    return JObject.Parse(req.GetResponseString().AsNonNull()).SelectToken(@"form_error", true).AsNonNull().ToObject<RegistrationRequest.RegistrationRequestErrors>();
                }
                catch
                {
                    try
                    {
                        // attempt to parse a non-form error message
                        var response = JObject.Parse(req.GetResponseString().AsNonNull());

                        string redirect = (string)response.SelectToken(@"url", false);
                        string message = (string)response.SelectToken(@"error", false);

                        if (!string.IsNullOrEmpty(redirect) || !string.IsNullOrEmpty(message))
                        {
                            return new RegistrationRequest.RegistrationRequestErrors
                            {
                                Redirect = redirect,
                                Message = message,
                            };
                        }

                        // if we couldn't deserialize the error message let's throw the original exception outwards.
                        e.Rethrow();
                    }
                    catch
                    {
                        // if we couldn't deserialize the error message let's throw the original exception outwards.
                        e.Rethrow();
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Handle a single API request.
        /// Ensures all exceptions are caught and dealt with correctly.
        /// </summary>
        /// <param name="req">The request.</param>
        /// <param name="sentAnonymously">
        /// The request goes out with no login (a guest's read). A 401 on it then says the server will not serve
        /// that read anonymously, not that a session died, so it must not log out: there is no session, and the
        /// logout would flush every other queued guest read and throw away a login the player may be typing.
        /// </param>
        /// <returns>true if the request succeeded.</returns>
        private bool handleRequest(APIRequest req, bool sentAnonymously = false)
        {
            try
            {
                req.AttachAPI(this);
                req.Perform();

                if (req.CompletionState != APIRequestCompletionState.Completed)
                    return false;

                // Reset failure count if this request succeeded.
                failureCount = 0;
                return true;
            }
            catch (HttpRequestException re)
            {
                log.Add($"{nameof(HttpRequestException)} while performing request {req}: {re.Message}");
                handleFailure();
                return false;
            }
            catch (SocketException se)
            {
                log.Add($"{nameof(SocketException)} while performing request {req}: {se.Message}");
                handleFailure();
                return false;
            }
            catch (WebException we)
            {
                log.Add($"{nameof(WebException)} while performing request {req}: {we.Message}");
                handleWebException(we, sentAnonymously);
                return false;
            }
            catch (WebRequestFlushedException wrf)
            {
                log.Add(wrf.Message);
                return false;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Error occurred while handling an API request.");

                // the request has to be failed as well as logged. Without this it stays `Waiting`
                // forever: it has left the queue, nothing will perform it again, and neither `Success`
                // nor `Failure` ever fires, so any caller driving a multi-step flow off those callbacks
                // simply stops. `Fail` is a no-op if the request already completed or failed, so the
                // ordinary paths above are unaffected.
                req.Fail(ex);
                return false;
            }
        }

        private readonly Bindable<APIState> state = new Bindable<APIState>();

        /// <summary>
        /// The current connectivity state of the API.
        /// </summary>
        public IBindable<APIState> State => state;

        public IBindable<string> UserFacingOutageMessage => userFacingOutageMessage;

        private readonly Bindable<string> userFacingOutageMessage = new Bindable<string>(string.Empty);

        private void handleWebException(WebException we, bool sentAnonymously)
        {
            HttpStatusCode statusCode = (we.Response as HttpWebResponse)?.StatusCode
                                        ?? (we.Status == WebExceptionStatus.UnknownError ? HttpStatusCode.NotAcceptable : HttpStatusCode.RequestTimeout);

            // special cases for un-typed but useful message responses.
            switch (we.Message)
            {
                case "Unauthorized":
                case "Forbidden":
                    statusCode = HttpStatusCode.Unauthorized;
                    break;
            }

            switch (statusCode)
            {
                case HttpStatusCode.Unauthorized:
                    if (!sentAnonymously)
                        Logout();
                    break;

                case HttpStatusCode.RequestTimeout:
                    handleFailure();
                    break;
            }
        }

        private void handleFailure()
        {
            // Everything that reaches here is transport-class by construction, and this is the only
            // place that is true of: `handleRequest` routes `HttpRequestException` and
            // `SocketException` straight in, `handleRefreshFailure` lands here for a token request that
            // got no answer, and `handleWebException` only for an idle
            // timeout (a request that neither answered nor was refused). A server verdict does not
            // pass through: the framework raises a non-success status as a `WebException` whose
            // `Status` is `UnknownError`, which maps to `NotAcceptable` above and stops there, and a
            // decoded `APIException` never reaches this method at all. Nor does a queue flush, which
            // is a CONSEQUENCE of failures already counted here rather than a signal of its own.
            //
            // So this is the one seam the host failover needs: every API request is built from
            // `Endpoints.APIUrl` at perform time (`APIRequest.Uri`), so publishing the new root here
            // re-routes the whole API, the notifications websocket included (its endpoint is derived
            // by the server from the host the request that asked for it arrived on, and the connector
            // re-runs that request on every reconnect), and the SignalR hubs (each resolves its URL on
            // the current root for every connection attempt, see `GetHubConnector`; a hub that is not
            // connected is told to try again now, see `HubClientConnector.ApiRootMoved`).
            //
            // This runs on the API thread, which is the only writer (but for creating an account, which
            // nobody does while signed in). Other threads read `APIUrl` (the
            // `PerformAsync` path does), and a reference assignment is atomic, so the worst a racing
            // reader sees is the previous root, which is exactly what it would have seen a moment
            // earlier anyway.
            moveToOtherHost();

            failureCount++;
            log.Add($@"API failure count is now {failureCount}");

            if (failureCount >= 3)
            {
                state.Value = APIState.Failing;
                flushQueue();
            }
        }

        /// <summary>
        /// Publishes the other host after a request that got no answer, if there is one and the session is not on it already.
        /// </summary>
        /// <returns>Whether the session moved.</returns>
        private bool moveToOtherHost()
        {
            if (!hostSelector.NotifyTransportFailure())
                return false;

            Endpoints.APIUrl = hostSelector.CurrentApiRoot;
            log.Add($@"API host failover: requests now target {Endpoints.APIUrl} for the rest of this session", LogLevel.Important);

            HubClientConnector[] hubs;

            lock (hubConnectors)
                hubs = hubConnectors.ToArray();

            foreach (var hub in hubs)
                hub.ApiRootMoved();

            return true;
        }

        public bool IsLoggedIn => State.Value > APIState.Offline;

        /// <summary>
        /// The failure a request that needs a login is given when there is none.
        /// </summary>
        internal const string NOT_LOGGED_IN_MESSAGE = @"User not logged in";

        /// <summary>
        /// Whether <see cref="Queue"/> admits <paramref name="request"/> in <paramref name="state"/>: always once a
        /// login exists in any form, and with none (<see cref="APIState.Offline"/>) only a request a guest may
        /// make (<see cref="APIRequest.AllowsAnonymous"/>). Everything else fails on the spot, as it always did.
        /// </summary>
        internal static bool Admits(APIState state, APIRequest request) => state != APIState.Offline || request.AllowsAnonymous;

        public void Queue(APIRequest request)
        {
            lock (queue)
            {
                request.AttachAPI(this);

                if (!Admits(state.Value, request))
                {
                    request.Fail(new WebException(NOT_LOGGED_IN_MESSAGE));
                    return;
                }

                queue.Enqueue(request);
            }
        }

        private void flushQueue(bool failOldRequests = true)
        {
            lock (queue)
            {
                var oldQueueRequests = queue.ToArray();

                queue.Clear();

                if (failOldRequests)
                {
                    foreach (var req in oldQueueRequests)
                        req.Fail(new WebRequestFlushedException(state.Value));
                }
            }
        }

        public void Logout()
        {
            password = null;
            SecondFactorCode = null;
            authentication.Clear();

            localUserState.ClearLocalUser();

            state.Value = APIState.Offline;
            flushQueue();
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            flushQueue();
            cancellationToken.Cancel();
        }

        /// <summary>
        /// The failure a queued request is given when the queue is flushed out from under it, which
        /// happens when the API goes <see cref="APIState.Failing"/> or the user logs out.
        /// </summary>
        /// <remarks>
        /// Public because it is a TRANSPORT-class failure from a caller's point of view: the request
        /// never left the machine and nothing about it was rejected, so a retry policy has to be able to
        /// name it (see <c>UploadRetryPolicy.IsChunkTransportFailure</c>) instead of lumping it in with
        /// the unknown exceptions it refuses.
        /// </remarks>
        public class WebRequestFlushedException : Exception
        {
            public WebRequestFlushedException(APIState state)
                : base($@"Request failed from flush operation (state {state})")
            {
            }
        }
    }

    internal class GuestUser : APIUser
    {
        public GuestUser()
        {
            Username = @"Guest";
            Id = SYSTEM_USER_ID;
        }
    }

    public enum APIState
    {
        /// <summary>
        /// We cannot login (not enough credentials).
        /// </summary>
        Offline,

        /// <summary>
        /// We are having connectivity issues.
        /// </summary>
        Failing,

        /// <summary>
        /// Waiting on second factor authentication.
        /// </summary>
        RequiresSecondFactorAuth,

        /// <summary>
        /// We are in the process of (re-)connecting.
        /// </summary>
        Connecting,

        /// <summary>
        /// We are online.
        /// </summary>
        Online
    }
}

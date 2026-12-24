// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Threading;
using Newtonsoft.Json;
using osu.Framework.Bindables;

namespace typebeat.Game.Online.API
{
    public class OAuth
    {
        private readonly string clientId;
        private readonly string clientSecret;
        private readonly EndpointConfiguration endpoints;

        public readonly Bindable<OAuthToken> Token = new Bindable<OAuthToken>();

        public string TokenString
        {
            get => Token.Value?.ToString();
            set => Token.Value = string.IsNullOrEmpty(value) ? null : OAuthToken.Parse(value);
        }

        internal OAuth(string clientId, string clientSecret, EndpointConfiguration endpoints)
        {
            Debug.Assert(clientId != null);
            Debug.Assert(clientSecret != null);
            Debug.Assert(endpoints != null);

            this.clientId = clientId;
            this.clientSecret = clientSecret;
            this.endpoints = endpoints;
        }

        /// <summary>
        /// Where tokens are minted and refreshed, resolved LIVE on every use rather than captured
        /// when this instance was built.
        /// </summary>
        /// <remarks>
        /// <see cref="ApiHostSelector"/> can move the API root to the direct-origin host part way
        /// through a session (see <see cref="APIAccess"/>). Auth has to follow it: bearer tokens are
        /// host-agnostic, so a session pinned to the fallback keeps working on the token it already
        /// holds, but a refresh aimed at the host that just proved unreachable would kill the
        /// session at the token's expiry instead, which is the failure the pin exists to avoid.
        /// </remarks>
        internal string TokenEndpoint => $@"{endpoints.APIUrl}/oauth/token";

        /// <summary>
        /// The token requests get their Url after construction, so <see cref="OsuJsonWebRequest{T}"/>'s constructor never saw it, and
        /// the framework would upgrade a loopback dev server (http://localhost) to https, failing login with a TLS error. The opt-out
        /// has to be applied after the Url is set and before the request is performed (it has no effect from within PrePerform).
        /// </summary>
        private void allowLoopbackHttp(AccessTokenRequest request) => LocalDevInsecure.Allow(request, TokenEndpoint);

        internal void AuthenticateWithLogin(string username, string password)
        {
            if (string.IsNullOrEmpty(username)) throw new ArgumentException("Missing username.");
            if (string.IsNullOrEmpty(password)) throw new ArgumentException("Missing password.");

            var accessTokenRequest = new AccessTokenRequestPassword(username, password)
            {
                Url = TokenEndpoint,
                Method = HttpMethod.Post,
                ClientId = clientId,
                ClientSecret = clientSecret
            };

            allowLoopbackHttp(accessTokenRequest);

            using (accessTokenRequest)
            {
                try
                {
                    accessTokenRequest.Perform();
                }
                catch (Exception ex)
                {
                    Token.Value = null;
                    LoginUnanswered = accessTokenRequest.ResponseStatusCode == null;

                    var throwableException = ex;

                    try
                    {
                        // attempt to decode a displayable error string.
                        var error = JsonConvert.DeserializeObject<OAuthError>(accessTokenRequest.GetResponseString() ?? string.Empty);
                        if (error != null)
                            throwableException = new APIException(error.UserDisplayableError, ex, accessTokenRequest.ResponseStatusCode);
                    }
                    catch
                    {
                    }

                    throw throwableException;
                }

                Token.Value = accessTokenRequest.ResponseObject;
            }
        }

        internal bool AuthenticateWithRefresh(string refresh)
        {
            var refreshRequest = new AccessTokenRequestRefresh(refresh)
            {
                Url = TokenEndpoint,
                Method = HttpMethod.Post,
                ClientId = clientId,
                ClientSecret = clientSecret
            };

            allowLoopbackHttp(refreshRequest);

            using (refreshRequest)
            {
                try
                {
                    refreshRequest.Perform();

                    replaceToken(refresh, refreshRequest.ResponseObject);
                    return true;
                }
                catch
                {
                    RefreshUnanswered = refreshRequest.ResponseStatusCode == null;

                    // Only the server's own refusal of the refresh token ends the sign-in and forces a full
                    // re-authentication. No answer at all, a restarting server (502, 503) or a limit (429) says
                    // nothing about the token, which can be tried again.
                    if (refreshRequest.ResponseStatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
                        replaceToken(refresh, null);

                    return false;
                }
            }
        }

        /// <summary>
        /// Whether the last failed sign-in got no answer from the server at all, as opposed to a refusal.
        /// </summary>
        internal bool LoginUnanswered { get; private set; }

        /// <summary>
        /// Whether the last failed refresh got no answer from the server at all, as opposed to one that was not a new token.
        /// </summary>
        internal bool RefreshUnanswered { get; private set; }

        /// <summary>
        /// Whether there is a refresh token. While there is, having no valid access token only means that a new one
        /// could not be had yet, not that the sign-in is over.
        /// </summary>
        internal bool HasRefreshToken => !string.IsNullOrEmpty(Token.Value?.RefreshToken);

        private readonly Lock tokenLock = new Lock();

        /// <summary>
        /// Puts the outcome of a refresh in place, unless the token it was for is gone: signing out does not wait for a
        /// refresh that is under way.
        /// </summary>
        private void replaceToken(string refresh, OAuthToken token)
        {
            lock (tokenLock)
            {
                if (Token.Value?.RefreshToken == refresh)
                    Token.Value = token;
            }
        }

        /// <summary>
        /// How long after a failed refresh the next one may be sent, in milliseconds. Requests that all want a token
        /// during an outage would otherwise each wait for a timeout of their own, one after the other.
        /// Shorter than the wait between two connection attempts of <see cref="APIAccess"/>.
        /// </summary>
        private const long refresh_retry_delay = 3000;

        private long? lastFailedRefresh;

        private static readonly Lock access_token_retrieval_lock = new Lock();

        /// <summary>
        /// Should be run before any API request to make sure we have a valid key.
        /// </summary>
        private bool ensureAccessToken()
        {
            // if we already have a valid access token, let's use it.
            if (accessTokenValid) return true;

            // if not, let's try using our refresh token to request a new access token.
            string refresh = Token.Value?.RefreshToken;
            bool justFailed = lastFailedRefresh != null && Environment.TickCount64 - lastFailedRefresh < refresh_retry_delay;

            if (!string.IsNullOrEmpty(refresh) && !justFailed)
                lastFailedRefresh = AuthenticateWithRefresh(refresh) ? null : Environment.TickCount64;

            return accessTokenValid;
        }

        private bool accessTokenValid => Token.Value?.IsValid ?? false;

        internal bool HasValidAccessToken => RequestAccessToken() != null;

        internal string RequestAccessToken()
        {
            lock (access_token_retrieval_lock)
            {
                if (!ensureAccessToken()) return null;

                return Token.Value?.AccessToken;
            }
        }

        internal void Clear()
        {
            lock (tokenLock)
                Token.Value = null;
        }

        private class AccessTokenRequestRefresh : AccessTokenRequest
        {
            internal readonly string RefreshToken;

            internal AccessTokenRequestRefresh(string refreshToken)
            {
                RefreshToken = refreshToken;
                GrantType = @"refresh_token";
            }

            protected override void PrePerform()
            {
                AddParameter("refresh_token", RefreshToken);

                base.PrePerform();
            }
        }

        private class AccessTokenRequestPassword : AccessTokenRequest
        {
            internal readonly string Username;
            internal readonly string Password;

            internal AccessTokenRequestPassword(string username, string password)
            {
                Username = username;
                Password = password;
                GrantType = @"password";
            }

            protected override void PrePerform()
            {
                AddParameter("username", Username);
                AddParameter("password", Password);

                base.PrePerform();
            }
        }

        private class AccessTokenRequest : OsuJsonWebRequest<OAuthToken>
        {
            protected string GrantType;

            internal string ClientId;
            internal string ClientSecret;

            protected AccessTokenRequest()
            {
                // The framework's own repeat calls PrePerform again, which would send every field twice.
                AllowRetryOnTimeout = false;
            }

            protected override void PrePerform()
            {
                AddParameter("grant_type", GrantType);
                AddParameter("client_id", ClientId);
                AddParameter("client_secret", ClientSecret);
                AddParameter("scope", "*");

                base.PrePerform();
            }
        }

        private class OAuthError
        {
            public string UserDisplayableError => !string.IsNullOrEmpty(Hint) ? Hint : ErrorIdentifier;

            [JsonProperty("error")]
            public string ErrorIdentifier { get; set; }

            [JsonProperty("hint")]
            public string Hint { get; set; }

            [JsonProperty("message")]
            public string Message { get; set; }
        }
    }
}

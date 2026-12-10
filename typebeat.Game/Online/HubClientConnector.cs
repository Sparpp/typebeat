// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using osu.Framework;
using typebeat.Game.Online.API;
using typebeat.Game.Online.Multiplayer;

namespace typebeat.Game.Online
{
    public class HubClientConnector : PersistentEndpointClientConnector, IHubClientConnector
    {
        public const string SERVER_SHUTDOWN_MESSAGE = "Server is shutting down";

        public const string VERSION_HASH_HEADER = @"X-Osu-Version-Hash";
        public const string CLIENT_SESSION_ID_HEADER = @"X-Client-Session-ID";

        /// <summary>
        /// Invoked whenever a new hub connection is built, to configure it before it's started.
        /// </summary>
        public Action<HubConnection>? ConfigureConnection { get; set; }

        private readonly Func<string> endpoint;
        private readonly string versionHash;

        private bool isDisposed;

        /// <summary>
        /// The hub's URL, as the next connection attempt resolves it.
        /// </summary>
        public string Endpoint => endpoint();

        /// <summary>
        /// The current connection opened by this connector.
        /// </summary>
        public new HubConnection? CurrentConnection => ((HubClient?)base.CurrentConnection)?.Connection;

        /// <summary>
        /// Constructs a new <see cref="HubClientConnector"/>.
        /// </summary>
        /// <param name="clientName">The name of the client this connector connects for, used for logging.</param>
        /// <param name="endpoint">The endpoint to the hub.</param>
        /// <param name="api"> An API provider used to react to connection state changes.</param>
        /// <param name="versionHash">The hash representing the current game version, used for verification purposes.</param>
        public HubClientConnector(string clientName, string endpoint, IAPIProvider api, string versionHash)
            : this(clientName, () => endpoint, api, versionHash)
        {
        }

        /// <summary>
        /// Constructs a new <see cref="HubClientConnector"/> whose endpoint is resolved again for every
        /// connection attempt.
        /// </summary>
        /// <param name="clientName">The name of the client this connector connects for, used for logging.</param>
        /// <param name="endpoint">Resolves the endpoint to the hub.</param>
        /// <param name="api"> An API provider used to react to connection state changes.</param>
        /// <param name="versionHash">The hash representing the current game version, used for verification purposes.</param>
        public HubClientConnector(string clientName, Func<string> endpoint, IAPIProvider api, string versionHash)
            : base(api)
        {
            ClientName = clientName;
            this.endpoint = endpoint;
            this.versionHash = versionHash;

            // Automatically start these connections.
            Start();
        }

        protected override Task<PersistentEndpointClient> BuildConnectionAsync(CancellationToken cancellationToken)
        {
            var builder = new HubConnectionBuilder()
                .WithUrl(Endpoint, ConfigureHttpConnection);

            builder.AddMessagePackProtocol(options =>
            {
                options.SerializerOptions = SignalRUnionWorkaroundResolver.OPTIONS;
            });

            var newConnection = builder.Build();

            ConfigureConnection?.Invoke(newConnection);

            return Task.FromResult((PersistentEndpointClient)new HubClient(newConnection));
        }

        /// <summary>
        /// What every connection attempt of this connector sends its HTTP requests with.
        /// </summary>
        internal void ConfigureHttpConnection(HttpConnectionOptions options)
        {
            // Configuring proxies is not supported on iOS, see https://github.com/xamarin/xamarin-macios/issues/14632.
            if (RuntimeInfo.OS != RuntimeInfo.Platform.iOS)
                options.Proxy = HttpClient.DefaultProxy;

            options.AccessTokenProvider = () => Task.FromResult<string?>(API.AccessToken);
            options.Headers.Add(VERSION_HASH_HEADER, versionHash);
            options.Headers.Add(CLIENT_SESSION_ID_HEADER, API.SessionIdentifier.ToString());

            // The negotiation is tried over HTTP/2 first, see the handler.
            options.HttpMessageHandlerFactory = inner => new HubHttpVersionFallbackHandler(inner, ClientName);
        }

        /// <summary>
        /// <paramref name="endpoint"/>, which was configured on the API root <paramref name="configuredRoot"/>,
        /// on the API root <paramref name="currentRoot"/> the session is on now: the same path on the new
        /// host. An endpoint on a host of its own is left as it is.
        /// </summary>
        public static string OnApiRoot(string endpoint, string configuredRoot, string currentRoot)
        {
            if (currentRoot == configuredRoot || !endpoint.StartsWith($@"{configuredRoot}/", StringComparison.Ordinal))
                return endpoint;

            return currentRoot + endpoint[configuredRoot.Length..];
        }

        /// <summary>
        /// The API root this connector's endpoint is resolved on has moved (the session failed over to
        /// another host, see <see cref="APIAccess"/>).
        /// </summary>
        /// <remarks>
        /// A connector that is down, or still trying, tries again at once, on the new host: an attempt
        /// stalled on the failed one could otherwise hold it there for the HTTP timeout, and the retry
        /// back-off reaches two minutes. A connection that is up is left where it is: dropping it would end
        /// the local play's stream or take the user out of their multiplayer room, and it moves to the new
        /// host the next time it reconnects, the endpoint being resolved for every attempt.
        /// </remarks>
        public void ApiRootMoved()
        {
            if (isDisposed || IsConnected.Value)
                return;

            Reconnect().FireAndForget();
        }

        protected override void Dispose(bool isDisposing)
        {
            isDisposed = true;
            base.Dispose(isDisposing);
        }

        async Task IHubClientConnector.Disconnect()
        {
            await Disconnect().ConfigureAwait(false);
            API.Logout();
        }

        protected override string ClientName { get; }
    }
}

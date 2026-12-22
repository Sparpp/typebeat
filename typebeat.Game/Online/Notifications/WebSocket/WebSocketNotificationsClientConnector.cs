// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Net;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;

namespace typebeat.Game.Online.Notifications.WebSocket
{
    /// <summary>
    /// A connector for <see cref="WebSocketNotificationsClient"/>s that receive events via a websocket.
    /// </summary>
    public class WebSocketNotificationsClientConnector : PersistentEndpointClientConnector, INotificationsClient
    {
        public event Action<SocketMessage>? MessageReceived;

        private readonly IAPIProvider api;

        public WebSocketNotificationsClientConnector(IAPIProvider api)
            : base(api)
        {
            this.api = api;
            Start();
        }

        protected override async Task<PersistentEndpointClient> BuildConnectionAsync(CancellationToken cancellationToken)
        {
            var req = new GetNotificationsRequest();
            // must use `PerformAsync()`, since we may not be fully online yet
            // (see `APIState.RequiresSecondFactorAuth` - in this state queued requests will not execute).
            await api.PerformAsync(req).ConfigureAwait(false);
            string endpoint = req.Response!.Endpoint;

            if (!IsTrustedEndpoint(endpoint, api.Endpoints))
                throw new InvalidOperationException($@"The notifications socket address ""{endpoint}"" is not this client's server; not connecting.");

            ClientWebSocket socket = new ClientWebSocket();
            socket.Options.SetRequestHeader(@"Authorization", @$"Bearer {api.AccessToken}");
            socket.Options.Proxy = WebRequest.DefaultWebProxy;
            socket.Options.Proxy?.Credentials = CredentialCache.DefaultCredentials;

            var client = new WebSocketNotificationsClient(socket, endpoint);
            client.MessageReceived += msg => MessageReceived?.Invoke(msg);
            return client;
        }

        /// <summary>
        /// Whether the socket address the server named is the server. The access token is sent to it
        /// in a header, so it has to be: encrypted, on a host this client's links and images would be
        /// trusted on, or the local development server's plain socket when that is what the client is
        /// configured against. The address comes from a response, and a server behind a proxy that
        /// loses the scheme would name a plain <c>ws://</c> one.
        /// </summary>
        internal static bool IsTrustedEndpoint(string endpoint, EndpointConfiguration endpoints)
            => Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? uri)
               && (uri.Scheme == Uri.UriSchemeWss || (uri.Scheme == Uri.UriSchemeWs && uri.IsLoopback))
               && TrustedDomains.IsTrustedUrl($@"https://{uri.Authority}/", endpoints);

        public Task SendAsync(SocketMessage message, CancellationToken? cancellationToken = null)
        {
            if (CurrentConnection is not WebSocketNotificationsClient webSocketClient)
                return Task.CompletedTask;

            return webSocketClient.SendAsync(message, cancellationToken);
        }
    }
}

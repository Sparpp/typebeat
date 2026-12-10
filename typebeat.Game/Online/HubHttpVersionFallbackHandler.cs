// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Logging;

namespace typebeat.Game.Online
{
    /// <summary>
    /// Sends a hub's negotiation again over HTTP/1.1 when HTTP/2 fails it, and keeps the hubs on HTTP/1.1
    /// for the rest of the session once that has worked.
    /// </summary>
    /// <remarks>
    /// <para>The SignalR client raises its own HTTP requests to HTTP/2 and only drops back when the server
    /// does not offer it. The hosts the hubs are served from do offer it, so the negotiation that opens
    /// every hub connection is the one request this client makes over HTTP/2: the WebSocket that follows is
    /// HTTP/1.1, and so is every API request. A client whose HTTP/2 to those hosts fails therefore gets no
    /// hub at all (no multiplayer, no spectating, no presence) while everything else it does online works,
    /// which is what macOS players reported.</para>
    /// <para>Only a failure of the transport counts, never a response: a response of any status shows
    /// HTTP/2 reached the server. Only the negotiation is sent again, because it has no body and is the
    /// first request of a connection; anything else that fails is left to the connector's own retry, which
    /// negotiates again and comes back through here.</para>
    /// </remarks>
    public class HubHttpVersionFallbackHandler : DelegatingHandler
    {
        /// <summary>
        /// What the hubs of one session have learnt about HTTP/2 to their host.
        /// </summary>
        public class VersionState
        {
            private volatile bool http11Only;

            /// <summary>
            /// HTTP/2 failed a negotiation that HTTP/1.1 then completed, so every later request is sent
            /// over HTTP/1.1 without trying HTTP/2 first.
            /// </summary>
            public bool Http11Only
            {
                get => http11Only;
                set => http11Only = value;
            }
        }

        /// <summary>
        /// The state every hub of the running game shares: they are served from one host, so what one
        /// learns holds for the others.
        /// </summary>
        public static readonly VersionState SHARED = new VersionState();

        private readonly string clientName;
        private readonly VersionState state;

        public HubHttpVersionFallbackHandler(HttpMessageHandler innerHandler, string clientName, VersionState? state = null)
            : base(innerHandler)
        {
            this.clientName = clientName;
            this.state = state ?? SHARED;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Version < HttpVersion.Version20)
                return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (state.Http11Only)
            {
                useHttp11(request);
                return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }

            if (!isNegotiation(request))
                return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

            Exception failure;

            try
            {
                var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

                try
                {
                    // The caller reads the body after this returns, where a failure could no longer be
                    // answered. It is a few hundred bytes of JSON.
                    await response.Content.LoadIntoBufferAsync(cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    response.Dispose();
                    throw;
                }

                return response;
            }
            catch (Exception e) when (isTransportFailure(e) && !cancellationToken.IsCancellationRequested)
            {
                failure = e;
            }

            Logger.Log($"{clientName} could not negotiate over HTTP/2 ({failure.GetType().Name}: {failure.Message}), trying HTTP/1.1", LoggingTarget.Network);

            useHttp11(request);

            var retried = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

            state.Http11Only = true;
            Logger.Log($"{clientName} negotiated over HTTP/1.1, hub connections stay on it for this session", LoggingTarget.Network);

            return retried;
        }

        private static void useHttp11(HttpRequestMessage request)
        {
            request.Version = HttpVersion.Version11;
            request.VersionPolicy = HttpVersionPolicy.RequestVersionOrLower;
        }

        private static bool isNegotiation(HttpRequestMessage request)
            => request.Method == HttpMethod.Post
               && request.Content == null
               && request.RequestUri?.AbsolutePath.EndsWith(@"/negotiate", StringComparison.Ordinal) == true;

        private static bool isTransportFailure(Exception e) => e is HttpRequestException || e is IOException;
    }
}

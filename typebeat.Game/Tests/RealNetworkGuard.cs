// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using osu.Framework.Allocation;

namespace typebeat.Game.Tests
{
    /// <summary>
    /// Keeps a test run off real servers. Once <see cref="Install"/>ed, every request an <see cref="HttpClient"/> in the
    /// process sends is checked before it leaves the machine, and one to anything but a loopback address is refused
    /// with a <see cref="RealNetworkRequestException"/> and recorded for <see cref="TakeRefusals"/>, unless an
    /// <see cref="Allow"/> scope is open.
    /// </summary>
    /// <remarks>
    /// The check rides on the runtime's own HTTP diagnostics, which every <see cref="SocketsHttpHandler"/> reports a
    /// request to before it opens a connection. That covers the framework's web requests (so every API request and
    /// file download), the online texture and track stores, the SignalR hubs and the notifications websocket, none
    /// of which has to take part, and any new way of reaching a server through an HTTP client is covered without
    /// being listed here. A raw socket would not be, and the game opens none. The test assembly installs it for the
    /// whole run and fails any test during which a request was refused (its RealNetworkGuardTest pins that each of
    /// those routes is still seen). The game itself never installs it.
    /// </remarks>
    public static class RealNetworkGuard
    {
        private const string http_listener_name = @"HttpHandlerDiagnosticListener";

        /// <summary>
        /// The event the HTTP handler writes for each request it is about to send, carrying the request itself.
        /// </summary>
        private const string request_event_name = @"System.Net.Http.Request";

        private static readonly object sync = new object();

        private static readonly List<string> refusals = new List<string>();

        private static IDisposable? subscription;

        private static int allowances;

        /// <summary>
        /// Starts checking every HTTP request the process makes. Installing twice is harmless.
        /// </summary>
        public static void Install()
        {
            lock (sync)
                subscription ??= DiagnosticListener.AllListeners.Subscribe(new ListenerObserver());
        }

        /// <summary>
        /// Lets requests reach real servers until the returned scope is disposed: the explicit opt in for a test that
        /// genuinely needs the online API (see <see cref="Visual.OsuTestScene.UseOnlineAPI"/>).
        /// </summary>
        public static IDisposable Allow()
        {
            int released = 0;

            Interlocked.Increment(ref allowances);

            return new InvokeOnDisposal(() =>
            {
                if (Interlocked.Exchange(ref released, 1) == 0)
                    Interlocked.Decrement(ref allowances);
            });
        }

        /// <summary>
        /// Every request refused since the last call, each described by its method, address and the game code that
        /// made it, and forgets them.
        /// </summary>
        public static IReadOnlyList<string> TakeRefusals()
        {
            lock (sync)
            {
                string[] taken = refusals.ToArray();
                refusals.Clear();
                return taken;
            }
        }

        /// <summary>
        /// Whether a request to <paramref name="uri"/> would be refused right now.
        /// </summary>
        internal static bool Refuses(Uri uri) => uri.IsAbsoluteUri && !uri.IsLoopback && Volatile.Read(ref allowances) == 0;

        private static void check(HttpRequestMessage? request)
        {
            Uri? uri = request?.RequestUri;

            if (uri == null || !Refuses(uri))
                return;

            lock (sync)
                refusals.Add($@"{request!.Method} {uri.AbsoluteUri}{Environment.NewLine}{describeCaller()}");

            throw new RealNetworkRequestException(uri);
        }

        /// <summary>
        /// The game frames on the stack of a refused request, innermost first. A request handed to another thread before
        /// it was sent (as the framework's synchronous web requests are) has none, so the nearest frames outside the
        /// runtime stand in: they at least name the route (a web request, an online store, a hub).
        /// </summary>
        private static string describeCaller()
        {
            string guardType = typeof(RealNetworkGuard).FullName!;

            MethodBase[] methods = new StackTrace(false).GetFrames()
                                                        .Select(f => f.GetMethod())
                                                        .OfType<MethodBase>()
                                                        .Where(m => m.DeclaringType?.Namespace?.StartsWith(@"System", StringComparison.Ordinal) == false
                                                                    && m.DeclaringType.FullName?.StartsWith(guardType, StringComparison.Ordinal) == false)
                                                        .ToArray();

            MethodBase[] gameMethods = methods.Where(m => m.DeclaringType?.Namespace?.StartsWith(@"typebeat.", StringComparison.Ordinal) == true).ToArray();

            return string.Join(Environment.NewLine, (gameMethods.Length > 0 ? gameMethods : methods).Take(12).Select(m => $@"   at {m.DeclaringType?.FullName}.{m.Name}"));
        }

        private sealed class ListenerObserver : IObserver<DiagnosticListener>
        {
            public void OnNext(DiagnosticListener listener)
            {
                if (listener.Name == http_listener_name)
                    listener.Subscribe(new RequestObserver(), name => name == request_event_name);
            }

            public void OnError(Exception error)
            {
            }

            public void OnCompleted()
            {
            }
        }

        private sealed class RequestObserver : IObserver<KeyValuePair<string, object?>>
        {
            public void OnNext(KeyValuePair<string, object?> value)
            {
                if (value.Key != request_event_name)
                    return;

                // The payload is a runtime-internal type; its Request property is the documented part of the event.
                check(value.Value?.GetType().GetProperty(@"Request")?.GetValue(value.Value) as HttpRequestMessage);
            }

            public void OnError(Exception error)
            {
            }

            public void OnCompleted()
            {
            }
        }
    }

    /// <summary>
    /// A request to a real server, refused by <see cref="RealNetworkGuard"/> before it left the machine.
    /// </summary>
    public class RealNetworkRequestException : InvalidOperationException
    {
        public RealNetworkRequestException(Uri uri)
            : base($@"A test tried to reach a real server ({uri.AbsoluteUri}). Tests run offline: give the code a DummyAPIAccess, or opt in with UseOnlineAPI.")
        {
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Extensions.ObjectExtensions;
using typebeat.Game.Configuration;
using typebeat.Game.Online;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Submitting a map over real connections, to a server of the test's own.
    /// </summary>
    public partial class TestSceneSubmissionConnection : SubmissionTestScene
    {
        private SubmissionServer server = null!;
        private APIAccess api = null!;

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
        {
            var dependencies = new DependencyContainer(base.CreateChildDependencies(parent));

            server = new SubmissionServer();

            var config = new OsuConfigManager(LocalStorage.GetStorageForDirectory("submission-connection"));
            config.SetValue(OsuSetting.Token, $"access|{DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()}|refresh");
            config.SetValue(OsuSetting.Username, "player");

            var endpoints = new EndpointConfiguration { APIUrl = server.Root, WebsiteUrl = server.Root, BeatmapSubmissionServiceUrl = $"{server.Root}/bss" };

            dependencies.CacheAs<IAPIProvider>(api = new APIAccess(new OsuGameBase(), config, endpoints, "test", new ApiHostSelector(server.Root)));
            return dependencies;
        }

        [BackgroundDependencyLoader]
        private void load() => Add(api);

        [Test]
        public void TestOtherRequestsAreAnsweredDuringTheUpload()
        {
            var arrive = new ManualResetEventSlim();
            GetFriendsRequest request = null!;

            AddUntilStep("signed in", () => api.State.Value, () => Is.EqualTo(APIState.Online));
            AddStep("a slow upload", () => server.Start(package: arrive));

            SubmitNewMap();
            AddUntilStep("the package is on its way", () => server.PackageRequests, () => Is.EqualTo(1));

            AddStep("ask for something else", () => api.Queue(request = new GetFriendsRequest()));
            AddUntilStep("answered", () => request.CompletionState, () => Is.EqualTo(APIRequestCompletionState.Completed));
            AddAssert("before the upload ended", () => server.Uploads, () => Is.Zero);

            AddStep("the package arrives", () => arrive.Set());
            AddUntilStep("uploaded", () => server.Uploads, () => Is.EqualTo(1));
        }

        [Test]
        public void TestChunksAreKeptWhileTheConnectionIsAway()
        {
            AddUntilStep("signed in", () => api.State.Value, () => Is.EqualTo(APIState.Online));
            AddStep("a connection that goes away after two chunks", () => server.Start(chunksBeforeAway: 2));

            SubmitNewMap();

            AddUntilStep("the connection went away", () => server.WentAway);
            AddUntilStep("and came back", () => !server.Away);
            AddUntilStep("uploaded", () => server.Uploads, () => Is.EqualTo(1));
            AddAssert("sent as a whole only at first", () => server.PackageRequests, () => Is.EqualTo(1));
            AddAssert("every chunk stored once", () => server.Stored, () => Is.Unique.And.Length.EqualTo(SubmissionServer.TOTAL_CHUNKS));
        }

        protected override void Dispose(bool isDisposing)
        {
            if (api.IsNotNull())
            {
                // signs out first, so the notifications connector stops trying the stand-in server.
                api.Logout();
                server.Dispose();
            }

            base.Dispose(isDisposing);
        }

        /// <summary>
        /// A loopback HTTP/1.1 server with what a submission asks for. It answers everything else with an empty list, and hangs up
        /// on everybody while it is away.
        /// </summary>
        private sealed class SubmissionServer : IDisposable
        {
            public const int TOTAL_CHUNKS = 8;

            private readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly List<int> stored = new List<int>();

            private ManualResetEventSlim? package;
            private int chunksBeforeAway;
            private int chunkBytes;

            public string Root { get; }

            public int PackageRequests;
            public int Uploads;

            public volatile bool WentAway;
            public volatile bool Away;

            public int[] Stored
            {
                get
                {
                    lock (stored)
                        return stored.ToArray();
                }
            }

            public SubmissionServer()
            {
                listener.Start();
                Root = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";

                new Thread(serve) { IsBackground = true }.Start();
            }

            /// <summary>
            /// Starts over for one submission.
            /// </summary>
            /// <param name="package">Sent as a whole, the package has arrived once this is set. Without it the server hangs up on it.</param>
            /// <param name="chunksBeforeAway">The server goes away when it has stored this many chunks.</param>
            public void Start(ManualResetEventSlim? package = null, int chunksBeforeAway = -1)
            {
                this.package = package;
                this.chunksBeforeAway = chunksBeforeAway;

                PackageRequests = Uploads = 0;
                WentAway = Away = false;

                lock (stored)
                    stored.Clear();
            }

            private void serve()
            {
                while (true)
                {
                    TcpClient client;

                    try
                    {
                        client = listener.AcceptTcpClient();
                    }
                    catch
                    {
                        return;
                    }

                    new Thread(() => handle(client)) { IsBackground = true }.Start();
                }
            }

            private void handle(TcpClient client)
            {
                try
                {
                    using (client)
                    using (var stream = client.GetStream())
                    {
                        // one char per byte, so that the content length counts chars.
                        var reader = new StreamReader(stream, Encoding.Latin1);
                        string[]? request = reader.ReadLine()?.Split(' ');

                        if (request == null)
                            return;

                        int length = 0;
                        string? header;

                        while (!string.IsNullOrEmpty(header = reader.ReadLine()))
                        {
                            if (header.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                                length = int.Parse(header["Content-Length:".Length..]);
                        }

                        char[] body = new char[length];
                        reader.ReadBlock(body, 0, length);

                        if (answer(request[0], request[1], new string(body)) is not string content)
                            return;

                        byte[] bytes = Encoding.UTF8.GetBytes(content);
                        stream.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
                        stream.Write(bytes);
                        stream.Flush();
                    }
                }
                catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is InvalidOperationException)
                {
                }
            }

            /// <returns>The body of the answer, or null to hang up.</returns>
            private string? answer(string method, string path, string body)
            {
                bool isMe = path.StartsWith("/api/v2/me/", StringComparison.Ordinal) && !path.Contains("favourites");

                if (Away)
                {
                    // the game tries to sign in again once it has noticed that it is cut off, which is late enough to be back.
                    if (isMe)
                        Away = false;

                    return null;
                }

                if (isMe)
                    return @"{""id"":2,""username"":""player""}";

                string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);

                if (parts[0] != "bss")
                    return "[]";

                switch (method, parts.Length)
                {
                    case ("PUT", 2):
                        return @"{""beatmapset_id"":918500001,""beatmap_ids"":[918500011],""files"":[]}";

                    case ("PUT", 3):
                        Interlocked.Increment(ref PackageRequests);

                        if (package == null)
                            return null;

                        package.Wait(TimeSpan.FromSeconds(30));
                        Interlocked.Increment(ref Uploads);
                        return string.Empty;

                    case ("POST", 4) when parts[1] == "beatmapsets":
                        int total = JObject.Parse(body).Value<int>("total_bytes");
                        chunkBytes = (total + TOTAL_CHUNKS - 1) / TOTAL_CHUNKS;
                        return session();

                    case ("GET", 3):
                        return session();

                    case ("PUT", 5):
                        lock (stored)
                        {
                            if (Away)
                                return null;

                            stored.Add(int.Parse(parts[4]));

                            if (stored.Count == chunksBeforeAway)
                                WentAway = Away = true;
                        }

                        return string.Empty;

                    case ("POST", 4):
                        Interlocked.Increment(ref Uploads);
                        return string.Empty;

                    default:
                        return "[]";
                }
            }

            private string session()
                => $@"{{""session_id"":""session"",""chunk_bytes"":{chunkBytes},""total_chunks"":{TOTAL_CHUNKS},""received"":[{string.Join(',', Stored)}]}}";

            public void Dispose() => listener.Stop();
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using NUnit.Framework;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Screens.Edit.Submission;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// An upload in chunks that is interrupted again and again carries on with what the server holds, as long as it gets
    /// further in between.
    /// </summary>
    public partial class TestSceneSubmissionInterruptions : SubmissionTestScene
    {
        private const int total_chunks = 3;

        private DummyAPIAccess dummy => (DummyAPIAccess)API;

        [Test]
        public void TestEveryInterruptionIsResumed()
        {
            var held = new HashSet<int>();
            int packages = 0;
            int sessions = 0;
            int mayHold = 0;
            bool completed = false;

            AddStep("a connection that drops after every chunk", () =>
            {
                dummy.Endpoints.BeatmapSubmissionServiceUrl = "http://localhost/bss";
                dummy.SetState(APIState.Online);
                dummy.HandleRequest = request =>
                {
                    switch (request)
                    {
                        case PutBeatmapSetRequest put:
                            put.TriggerSuccess(new PutBeatmapSetResponse { BeatmapSetId = 918_400_001, BeatmapIds = new uint[] { 918_400_011 } });
                            return true;

                        case ReplaceBeatmapPackageRequest:
                            packages++;
                            break;

                        // Still away when the upload is resumed for the first time.
                        case CreateUploadSessionRequest create when ++sessions % 2 == 1:
                            mayHold++;
                            create.TriggerSuccess(session((int)create.TotalBytes));
                            return true;

                        case UploadSessionChunkRequest chunk when held.Contains(chunk.ChunkIndex) || held.Count < mayHold:
                            held.Add(chunk.ChunkIndex);
                            chunk.TriggerSuccess();
                            return true;

                        case CompleteUploadSessionRequest complete:
                            completed = true;
                            complete.TriggerSuccess();
                            return true;
                    }

                    request.Fail(new HttpRequestException("The connection dropped"));
                    return true;
                };
            });

            SubmitNewMap();

            AddUntilStep("uploaded", () => completed);
            AddAssert("with everything", () => held.Count, () => Is.EqualTo(total_chunks));
            AddAssert("sent as a whole only at first", () => packages, () => Is.EqualTo(1));

            AddStep("clean up", () => dummy.HandleRequest = null);

            UploadSessionResponse session(int totalBytes)
            {
                int chunkBytes = (totalBytes + total_chunks - 1) / total_chunks;

                return new UploadSessionResponse
                {
                    SessionId = "session",
                    ChunkBytes = chunkBytes,
                    TotalChunks = ChunkedPackageUpload.TotalChunks(totalBytes, chunkBytes),
                    Received = held.ToArray(),
                };
            }
        }
    }
}

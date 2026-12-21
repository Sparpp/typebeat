// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;
using static typebeat.Game.Rulesets.TypeBeat.Tests.ReviewCopyTestPackages;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// "Convert local changes to review" in the real editor with the ruleset's real converter (backlog 557, G-B): a reviewer's
    /// unsaved drag of a word end, and a saved one reviewed through the review copy, each become one unsent must-fix flag on the
    /// difficulty they were made on, aimed at the reviewer's own time, and the review starts with it showing. Converting again
    /// writes nothing the review already has, waits for a submission in flight, leaves out a difficulty the reviewer never
    /// edited that is an earlier upload, and fits the room the review has when the conversion lands.
    /// </summary>
    public partial class TestSceneReviewConvert : EditorTestScene
    {
        private static readonly string normal = Chart(NORMAL_ID, @"Normal", @"hello");
        private static readonly string hard = Chart(HARD_ID, @"Hard", @"goodbye");

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess database { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        private ReviewTestSetup server = null!;
        private bool imported;
        private int copyReads;

        /// <summary>The hard difficulty as uploaded now.</summary>
        private string uploadedHard = hard;

        /// <summary>Whether the review copy route waits for <see cref="answerHeldCopy"/>.</summary>
        private bool holdCopy;

        private GetMapReviewCopyRequest? heldCopy;

        protected override bool IsolateSavingFromDatabase => false;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        public override void SetUpSteps()
        {
            AddStep("serve the map's reviews and its review copy", () =>
            {
                dummyApi.SetState(APIState.Online);
                dummyApi.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"Local user" };

                uploadedHard = hard;
                holdCopy = false;
                heldCopy = null;

                server = new ReviewTestSetup { List = listing() };
                server.Install(dummyApi, answerCopyRoutes);
                ReviewTestSetup.ClearReviewFiles(storage);

                imported = false;
                copyReads = 0;
            });

            base.SetUpSteps();

            AddUntilStep("reviews read", () => ReviewSession.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
        }

        /// <summary>
        /// The reviewer's own copy: the upload, imported, opened on its normal difficulty.
        /// </summary>
        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            if (!imported)
            {
                importOwnCopy();
                imported = true;
            }

            return beatmaps.GetWorkingBeatmap(beatmaps.QueryBeatmap(b => b.OnlineID == NORMAL_ID)!);
        }

        [Test]
        public void TestAnUnsavedDragOfAWordEndIsOneFlagOnItsDifficulty()
        {
            AddStep("open the own hard difficulty", () => Editor.SwitchToDifficulty(Beatmap.Value.BeatmapSetInfo.Beatmaps.Single(b => b.OnlineID == HARD_ID)));
            AddUntilStep("it is up", () => Editor.ReadyForUse && Editor.IsCurrentScreen() && EditorBeatmap.BeatmapInfo.OnlineID == HARD_ID);

            AddStep("drag the first word's end earlier, without saving", () => TypeBeatEditorOperations.SetUnitEnd(EditorBeatmap, line(), 0, 100, 350));
            AddAssert("only unsaved changes", () => ReviewSession.LocalCopy, () => Is.EqualTo(ReviewLocalCopy.UnsavedChanges));

            AddAssert("convert", () => ReviewSession.ConvertLocalChanges());
            AddUntilStep("converted, and placing on the own difficulty as uploaded", () => !ReviewSession.IsConverting && Editor.ReadyForUse && Editor.IsCurrentScreen()
                                                                                          && ReviewSession.Mode.Value == ReviewSessionMode.Placing
                                                                                          && EditorBeatmap.BeatmapInfo.OnlineID == HARD_ID);

            AddAssert("one unsent flag", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));
            AddAssert("on the word's end, aimed at the reviewer's time", () => draft(), () => Is.EqualTo((MapReviewWire.SCOPE_WORD, 0, 0, MapReviewWire.PART_END,
                MapReviewWire.KIND_LATE, 350.0)));
            AddAssert("on the hard difficulty as uploaded", () => (convertedDraft().BeatmapId, convertedDraft().BeatmapMd5), () => Is.EqualTo(((long?)HARD_ID, MD5(hard))));
            AddAssert("must fix, marked converted", () => convertedDraft().Severity == MapReviewWire.SEVERITY_MUST_FIX && convertedDraft().Converted);
            AddAssert("the own copy was the upload: nothing fetched", () => copyReads, () => Is.Zero);
            AddAssert("nothing sent", () => server.RequestsOf<SubmitMapReviewRequest>(), () => Is.Empty);
            AddAssert("reviewing the map as uploaded", () => line().Line.Units[0].EndTime == 400 && !Editor.HasUnsavedChanges);

            AddStep("stop reviewing", () => ReviewSession.StopPlacing());
            AddAssert("the drag is back, unsaved", () => line().Line.Units[0].EndTime == 350 && Editor.HasUnsavedChanges);
            AddAssert("the flag is still unsent", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));
        }

        [Test]
        public void TestASavedEditIsConvertedAgainstTheReviewCopy()
        {
            string savedMd5 = string.Empty;

            AddStep("drag the first word's end earlier and save", () =>
            {
                TypeBeatEditorOperations.SetUnitEnd(EditorBeatmap, line(), 0, 100, 350);
                Assert.That(Editor.Save(), Is.True);
                savedMd5 = EditorBeatmap.BeatmapInfo.MD5Hash;
            });
            AddAssert("the own copy is changed", () => ReviewSession.LocalCopy, () => Is.EqualTo(ReviewLocalCopy.Changed));

            AddAssert("convert", () => ReviewSession.ConvertLocalChanges());
            AddUntilStep("converted, and placing on the review copy", () => !ReviewSession.IsConverting && Editor.ReadyForUse && Editor.IsCurrentScreen()
                                                                            && ReviewSession.OnReviewCopy && ReviewSession.Mode.Value == ReviewSessionMode.Placing);

            AddAssert("the upload was fetched once", () => copyReads, () => Is.EqualTo(1));
            AddAssert("one unsent flag", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));
            AddAssert("on the word's end, aimed at the saved time", () => draft(), () => Is.EqualTo((MapReviewWire.SCOPE_WORD, 0, 0, MapReviewWire.PART_END,
                MapReviewWire.KIND_LATE, 350.0)));
            AddAssert("on the normal difficulty as uploaded", () => (convertedDraft().BeatmapId, convertedDraft().BeatmapMd5), () => Is.EqualTo(((long?)NORMAL_ID, MD5(normal))));
            AddAssert("the review copy is the upload", () => line().Line.Units[0].EndTime, () => Is.EqualTo(400));
            AddAssert("the own file is as saved", () => md5OnDisk(NORMAL_ID), () => Is.EqualTo(savedMd5));
            AddAssert("nothing sent", () => server.RequestsOf<SubmitMapReviewRequest>(), () => Is.Empty);
        }

        [Test]
        public void TestMovingTheWholeMapIsOneFlagOnTheDifficulty()
        {
            AddStep("move the whole map later, drag the first word's end, and save", () =>
            {
                TypeBeatEditorOperations.ShiftAllTimes(EditorBeatmap, 50);
                TypeBeatEditorOperations.SetUnitEnd(EditorBeatmap, line(), 0, 150, 400);
                Assert.That(Editor.Save(), Is.True);
            });
            AddAssert("the move is noted in the saved copy", () => beatmaps.GetWorkingBeatmap(EditorBeatmap.BeatmapInfo, true).Beatmap.ReviewEdits, () => Is.Not.Null.And.EqualTo(EditorBeatmap.ReviewEdits));

            AddAssert("convert", () => ReviewSession.ConvertLocalChanges());
            AddUntilStep("converted, and placing on the review copy", () => !ReviewSession.IsConverting && Editor.ReadyForUse && Editor.IsCurrentScreen()
                                                                            && ReviewSession.OnReviewCopy && ReviewSession.Mode.Value == ReviewSessionMode.Placing);

            AddAssert("one flag for the move, one for the drag", () => ReviewSession.VisibleFlags.Where(f => f.IsDraft).Select(f => (f.Scope, f.Text, f.TargetMs)), () => Is.EquivalentTo(new[]
            {
                (MapReviewWire.SCOPE_DIFFICULTY, @"Move the whole map 50 ms later", (double?)null),
                (MapReviewWire.SCOPE_WORD, null, 400),
            }));
        }

        [Test]
        public void TestConvertingAgainAfterSendingWritesNothingTwice()
        {
            convertAnUnsavedDragOnHard();

            AddStep("send the review", () => ReviewSession.Submit());
            AddUntilStep("sent", () => !ReviewSession.IsBusy.Value && ReviewSession.UnsentCount == 0 && server.RequestsOf<SubmitMapReviewRequest>().Count() == 1);
            AddStep("stop reviewing", () => ReviewSession.StopPlacing());
            AddAssert("the drag is back, unsaved", () => line().Line.Units[0].EndTime == 350 && Editor.HasUnsavedChanges);

            AddAssert("convert again", () => ReviewSession.ConvertLocalChanges());
            AddUntilStep("converted", () => !ReviewSession.IsConverting);
            AddAssert("the sent flag is not written again", () => ReviewSession.UnsentCount, () => Is.Zero);
            AddAssert("still not placing", () => ReviewSession.Mode.Value, () => Is.EqualTo(ReviewSessionMode.None));
        }

        [Test]
        public void TestNoConvertingWhileASubmissionIsInFlight()
        {
            convertAnUnsavedDragOnHard();

            AddStep("send the review, its answer held", () =>
            {
                server.HoldWrites = true;
                ReviewSession.Submit();
            });
            AddAssert("sending", () => ReviewSession.IsBusy.Value);
            AddStep("stop reviewing", () => ReviewSession.StopPlacing());

            AddAssert("converting refused", () => !ReviewSession.ConvertLocalChanges() && !ReviewSession.IsConverting);

            AddStep("answer", () => server.ReleaseHeld());
            AddUntilStep("sent", () => !ReviewSession.IsBusy.Value && ReviewSession.UnsentCount == 0);
            AddAssert("sent once", () => server.RequestsOf<SubmitMapReviewRequest>().Count(), () => Is.EqualTo(1));
        }

        [Test]
        public void TestAnEarlierUploadTheReviewerNeverEditedIsLeftOut()
        {
            AddStep("the mapper uploads a new hard difficulty", () =>
            {
                uploadedHard = Chart(HARD_ID, @"Hard", @"farewell");
                server.List = listing(3);
            });
            AddStep("read the listing again", () => ReviewSession.Refresh());
            AddUntilStep("read", () => ReviewSession.FetchState.Value == ReviewFetchState.Loaded && ReviewSession.List?.VersionNo == 3);
            AddAssert("the own hard is the earlier upload", () => ReviewSession.LocalCopy, () => Is.EqualTo(ReviewLocalCopy.Outdated));

            AddStep("drag the first word's end earlier, without saving", () => TypeBeatEditorOperations.SetUnitEnd(EditorBeatmap, line(), 0, 100, 350));

            AddAssert("convert", () => ReviewSession.ConvertLocalChanges());
            AddUntilStep("converted, and placing", () => !ReviewSession.IsConverting && ReviewSession.UnsentCount > 0 && Editor.ReadyForUse && Editor.IsCurrentScreen()
                                                         && ReviewSession.Mode.Value == ReviewSessionMode.Placing);

            AddAssert("one flag, on the normal difficulty: none asks to undo the mapper's new hard", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));
            AddAssert("aimed at the reviewer's time", () => draft(), () => Is.EqualTo((MapReviewWire.SCOPE_WORD, 0, 0, MapReviewWire.PART_END,
                MapReviewWire.KIND_LATE, 350.0)));
        }

        [Test]
        public void TestAConversionFitsTheRoomTheReviewHasWhenItLands()
        {
            AddStep("their review has room for two more flags", () => server.List.Reviews.Insert(0, ownReview(EditorReviewSession.MAX_LIVE_FLAGS_PER_REVIEW - 2)));
            AddStep("read the listing again", () => ReviewSession.Refresh());
            AddUntilStep("read", () => ReviewSession.FetchState.Value == ReviewFetchState.Loaded && ReviewSession.DraftRoom == 2);

            AddStep("drag both words' ends earlier, and save", () =>
            {
                TypeBeatEditorOperations.SetUnitEnd(EditorBeatmap, line(), 0, 100, 350);
                TypeBeatEditorOperations.SetUnitEnd(EditorBeatmap, line(), 1, 450, 700);
                Assert.That(Editor.Save(), Is.True);
            });

            AddStep("hold the upload", () => holdCopy = true);
            AddAssert("convert", () => ReviewSession.ConvertLocalChanges());
            AddUntilStep("fetching the upload", () => heldCopy != null);

            AddStep("a flag is added to their review elsewhere", () => server.List.Reviews[0].Flags.Add(ReviewTestSetup.CreateFlag(40000)));
            AddStep("read the listing again", () => ReviewSession.Refresh());
            AddUntilStep("room for one more", () => ReviewSession.FetchState.Value == ReviewFetchState.Loaded && ReviewSession.DraftRoom == 1);

            AddStep("the upload arrives", answerHeldCopy);
            AddUntilStep("converted, and placing on the review copy", () => !ReviewSession.IsConverting && ReviewSession.UnsentCount > 0 && Editor.ReadyForUse
                                                                            && Editor.IsCurrentScreen() && ReviewSession.Mode.Value == ReviewSessionMode.Placing);

            AddAssert("one flag, for both changes", () => (convertedDraft().Scope, convertedDraft().Text), () => Is.EqualTo((MapReviewWire.SCOPE_LINES, @"Re-time this line")));
        }

        /// <summary>
        /// The player's sent review this round, holding <paramref name="flags"/> flags (none of them on this map's difficulties).
        /// </summary>
        private static APIMapReview ownReview(int flags)
        {
            var review = ReviewTestSetup.CreateReview(600, DummyAPIAccess.DUMMY_USER_ID, Enumerable.Range(0, flags).Select(i => ReviewTestSetup.CreateFlag(30000 + i)).ToArray());
            review.VersionNo = 2;
            return review;
        }

        /// <summary>
        /// On the own hard difficulty, an unsaved drag of the first word's end converted into one flag, and the review placing.
        /// </summary>
        private void convertAnUnsavedDragOnHard()
        {
            AddStep("open the own hard difficulty", () => Editor.SwitchToDifficulty(Beatmap.Value.BeatmapSetInfo.Beatmaps.Single(b => b.OnlineID == HARD_ID)));
            AddUntilStep("it is up", () => Editor.ReadyForUse && Editor.IsCurrentScreen() && EditorBeatmap.BeatmapInfo.OnlineID == HARD_ID);
            AddStep("drag the first word's end earlier, without saving", () => TypeBeatEditorOperations.SetUnitEnd(EditorBeatmap, line(), 0, 100, 350));

            AddAssert("convert", () => ReviewSession.ConvertLocalChanges());
            AddUntilStep("converted, and placing", () => !ReviewSession.IsConverting && Editor.ReadyForUse && Editor.IsCurrentScreen()
                                                         && ReviewSession.Mode.Value == ReviewSessionMode.Placing && EditorBeatmap.BeatmapInfo.OnlineID == HARD_ID);
            AddAssert("one unsent flag", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));
        }

        private TypeBeatHitObject line() => EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Single();

        private APIMapReviewFlag convertedDraft() => ReviewSession.VisibleFlags.Single(f => f.IsDraft);

        private (string Scope, int? Line, int? Unit, string? Part, string Kind, double? Target) draft()
        {
            var flag = convertedDraft();
            return (flag.Scope, flag.LineIndex, flag.UnitIndex, flag.Part, flag.Kind, flag.TargetMs);
        }

        /// <summary>
        /// The md5 of the reviewer's own <c>.osu</c> file as it is in the file store.
        /// </summary>
        private string md5OnDisk(long onlineId)
        {
            var beatmap = beatmaps.QueryBeatmap(b => b.OnlineID == onlineId)!;

            using (var stream = storage.GetStorageForDirectory(@"files").GetStream(beatmap.File!.File.GetStoragePath()))
                return stream.ComputeMD5Hash();
        }

        private void importOwnCopy()
        {
            string directory = Path.Combine(Path.GetTempPath(), "typebeat-review-convert-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                string package = Package(Path.Combine(directory, @"own.osz"), Media().Concat(new[] { (NORMAL_FILE, Bytes(normal)), (HARD_FILE, Bytes(hard)) }));

                // An importer of its own on the game's storage and realm: the beatmap manager's would also look the map up
                // online, which a test must not.
                var importedSet = new BeatmapImporter(storage, database).Import(new ImportTask(package)).GetResultSafely();

                Assert.That(importedSet, Is.Not.Null, "the reviewer's own copy did not import");

                // As a downloaded map has them, whatever the import's online lookup made of them.
                database.Write(r =>
                {
                    var set = r.Find<BeatmapSetInfo>(importedSet!.ID)!;
                    set.OnlineID = (int)SET_ID;

                    foreach (var beatmap in set.Beatmaps)
                    {
                        beatmap.OnlineID = (int)(beatmap.DifficultyName == @"Hard" ? HARD_ID : NORMAL_ID);
                        beatmap.OnlineMD5Hash = beatmap.MD5Hash;
                    }
                });
            }
            finally
            {
                try { Directory.Delete(directory, true); } catch { }
            }
        }

        /// <summary>
        /// The listing of version <paramref name="versionNo"/>: the normal difficulty as the reviewer has it, the hard one as
        /// <see cref="uploadedHard"/>, which an upload after version 2 may have changed.
        /// </summary>
        private APIMapReviewList listing(int versionNo = 2)
        {
            var list = new APIMapReviewList
            {
                SetId = SET_ID,
                OwnerId = ReviewTestSetup.OWNER_ID,
                Reviewable = true,
                VersionNo = versionNo,
                Beatmaps =
                {
                    new APIMapReviewBeatmap { Id = NORMAL_ID, Version = @"Normal", Checksum = MD5(normal) },
                    new APIMapReviewBeatmap { Id = HARD_ID, Version = @"Hard", Checksum = MD5(uploadedHard) },
                },
                // A server new enough to send it has the review copy routes.
                OsuHistory =
                [
                    new APIMapReviewOsuVersion { VersionNo = versionNo, Sha256 = SHA256(Bytes(normal)) },
                    new APIMapReviewOsuVersion { VersionNo = versionNo, Sha256 = SHA256(Bytes(uploadedHard)) },
                ],
            };

            if (uploadedHard != hard)
                list.OsuHistory.Add(new APIMapReviewOsuVersion { VersionNo = 2, Sha256 = SHA256(Bytes(hard)) });

            return list;
        }

        /// <summary>
        /// Answers the review copy request held by <see cref="holdCopy"/>.
        /// </summary>
        private void answerHeldCopy()
        {
            holdCopy = false;

            var request = heldCopy!;
            heldCopy = null;
            answerCopyRoutes(request);
        }

        /// <summary>
        /// The review copy routes: the upload's file list with its charts inline. Its audio and background are the reviewer's
        /// already, so no single file is ever asked for.
        /// </summary>
        private bool answerCopyRoutes(APIRequest request)
        {
            switch (request)
            {
                case GetMapReviewCopyRequest copyRequest:
                    if (holdCopy)
                    {
                        heldCopy = copyRequest;
                        return true;
                    }

                    Interlocked.Increment(ref copyReads);

                    var files = Media().Concat(new[] { (NORMAL_FILE, Bytes(normal)), (HARD_FILE, Bytes(uploadedHard)) }).ToList();

                    copyRequest.TriggerSuccess(new APIMapReviewCopy
                    {
                        VersionNo = server.List.VersionNo,
                        Files = files.Select(f => new APIMapReviewCopyFile { Filename = f.Item1, Sha256 = SHA256(f.Item2), Size = f.Item2.Length }).ToList(),
                        Charts = files.Where(f => f.Item1.EndsWith(@".osu", StringComparison.Ordinal))
                                      .Select(f => new APIMapReviewCopyChart { Sha256 = SHA256(f.Item2), Content = f.Item2 }).ToList(),
                    });
                    return true;

                case DownloadMapReviewFileRequest fileRequest:
                    fileRequest.TriggerFailure(new APIException(@"not found", null, HttpStatusCode.NotFound));
                    return true;
            }

            return false;
        }
    }
}

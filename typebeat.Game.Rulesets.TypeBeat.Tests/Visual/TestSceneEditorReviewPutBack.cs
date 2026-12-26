// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Containers;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Components.Timelines.Summary;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Put back on a sent flag: the owner gets the flagged line as it was in the version reviewed, and whatever goes wrong on
    /// the way there leaves the map alone.
    /// </summary>
    public partial class TestSceneEditorReviewPutBack : EditorTestScene
    {
        private const long older_review = 400;
        private const string first_file = "Editor - Put back (mapper) [Normal].osu";

        private ReviewTestSetup server = null!;
        private ReviewFlagPopover popover = null!;
        private readonly List<DownloadBeatmapSetVersionFileRequest> downloads = new List<DownloadBeatmapSetVersionFileRequest>();
        private bool hold;
        private bool refuse;
        private long difficultyInVersions;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        [Resolved]
        private Storage storage { get; set; } = null!;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset) => mapOf("hello world", ReviewTestSetup.BEATMAP_ID);

        private static Beatmap mapOf(string firstLine, long onlineId)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.BeatmapInfo.DifficultyName = "Normal";
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Put back";
            ReviewTestSetup.Stamp(beatmap.BeatmapInfo, beatmapId: onlineId);

            foreach (string text in new[] { firstLine, "second line", "third line" })
            {
                int index = beatmap.HitObjects.Count;
                double start = 1000 + index * 2000;

                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = start,
                    LineIndex = index,
                    Granularity = TimingGranularity.Word,
                    Line = new LyricLine
                    {
                        RawText = text,
                        StartTime = start,
                        EndTime = start + 2000,
                        SingEndTime = start + 1900,
                        Units = text.Split(' ').Select((w, i) => new TimedUnit { Text = w, StartTime = start + i * 1000, EndTime = start + i * 1000 + 900, Source = TimingSource.Explicit }).ToArray(),
                    },
                });
            }

            return beatmap;
        }

        /// <summary>The difficulty's file in a version: the first line reads otherwise in the ones before the reviewed one.</summary>
        private byte[] chartOf(int version)
        {
            using var writer = new StringWriter();
            TypeBeatBeatmapEncoder.Encode(mapOf(version == ReviewTestSetup.ROUND ? "hello world" : "hello moon", difficultyInVersions), writer);
            return ReviewCopyTestPackages.Bytes(writer.ToString());
        }

        public override void SetUpSteps()
        {
            AddStep("serve the owner's reviews and the versions", () =>
            {
                hold = refuse = false;
                difficultyInVersions = ReviewTestSetup.BEATMAP_ID;
                downloads.Clear();

                dummyApi.SetState(APIState.Online);
                dummyApi.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"Local user" };

                server = new ReviewTestSetup { List = ReviewTestSetup.OwnerList() };

                var second = ReviewTestSetup.CreateFlag(9010, scope: MapReviewWire.SCOPE_LINES);
                (second.LineIndex, second.LineCount, second.LineText, second.AnchorMs, second.TargetMs) = (1, 2, "second line", 3000, 3100);
                var elsewhere = ReviewTestSetup.CreateFlag(9011);
                elsewhere.LineText = "hello there";
                server.List.Reviews[0].Flags.AddRange(new[] { second, elsewhere });

                var older = ReviewTestSetup.CreateFlag(9020);
                older.LineText = "hello moon";
                var review = ReviewTestSetup.CreateReview(older_review, ReviewTestSetup.OTHER_REVIEWER_ID, older);
                (review.VersionNo, review.Current) = (ReviewTestSetup.ROUND - 1, false);
                server.List.Reviews.Add(review);

                server.Install(dummyApi, answer);
                ReviewTestSetup.ClearReviewFiles(storage);
            });

            base.SetUpSteps();

            AddUntilStep("reviews read", () => ReviewSession.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
            AddUntilStep("compose loaded", () => Editor.ChildrenOfType<LyricComposeScreen>().SingleOrDefault()?.IsLoaded == true && rows().Count() == 3);
        }

        [Test]
        public void TestPutBackIsOneUndo()
        {
            string before = string.Empty;

            open(501, 9001);
            AddAssert("offered", () => popover.PutBackButton.IsPresent);
            AddAssert("says what is lost", () => popover.PutBackButton.TooltipText.ToString(), () => Is.EqualTo("Puts this line back as in v3. Other edits to it are dropped."));
            AddStep("change the line and another one", () =>
            {
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, lineAt(0), "goodbye world now");
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, lineAt(2), "third one");
                before = state();
            });
            putBack("Put back as in v3");
            AddAssert("the line is as reviewed, the other as edited", texts, () => Is.EqualTo("hello world/second line/third one"));
            AddAssert("with its timing", () => lineAt(0).Line.Units.Select(u => (u.StartTime, u.EndTime)), () => Is.EqualTo(new[] { (1000d, 1900d), (2000d, 2900d) }));
            AddAssert("the flag can still be answered", () => popover.State.Value == Visibility.Visible && popover.FixedButton.IsPresent);
            AddStep("undo once", () => Editor.Undo());
            AddAssert("as before", state, () => Is.EqualTo(before));

            AddStep("redo", () => Editor.Redo());
            putBack("This line is already as in v3");
        }

        [Test]
        public void TestOlderReviewsFlag()
        {
            open(older_review, 9020);
            AddAssert("not to be answered", () => !popover.FixedButton.IsPresent);
            putBack("Put back as in v2");
            AddAssert("as in the version it reviewed", texts, () => Is.EqualTo("hello moon/second line/third line"));
        }

        [Test]
        public void TestLoadFails()
        {
            open(501, 9001);
            edit();
            AddStep("the server is down", () => refuse = true);
            putBack("Couldn't load v3, so nothing was changed");
            unchanged();
            AddStep("the server is back", () => refuse = false);
            putBack("Put back as in v3");
        }

        [Test]
        public void TestSlowLoad()
        {
            open(501, 9001);
            edit();
            AddStep("the server is slow", () => hold = true);
            AddStep("put back", () => popover.PutBackButton.TriggerClick());
            AddUntilStep("loading", () => downloads.Count == 1 && !popover.PutBackButton.Enabled.Value && !popover.FixedButton.Enabled.Value && popover.MessageText == "Loading v3...");
            AddStep("click again", () => popover.PutBackButton.TriggerClick());
            AddStep("change another line meanwhile", () => TypeBeatEditorOperations.SetLineText(EditorBeatmap, lineAt(1), "second one"));
            AddStep("the file arrives", () => serve(downloads.Single()));
            AddUntilStep("put back", () => popover.MessageText, () => Is.EqualTo("Put back as in v3"));
            AddAssert("into the map as it is now", texts, () => Is.EqualTo("hello world/second one/third line"));

            edit();
            AddStep("put back", () => popover.PutBackButton.TriggerClick());
            AddUntilStep("loading", () => downloads.Count, () => Is.EqualTo(2));
            AddStep("close the flag", () => popover.Hide());
            AddUntilStep("the download is stopped", () => downloads.Last().CompletionState, () => Is.EqualTo(APIRequestCompletionState.Failed));
            AddStep("the file arrives", () => serve(downloads.Last()));
            AddWaitStep("a moment", 10);
            AddAssert("nothing changed", () => lineAt(0).Line.RawText, () => Is.EqualTo("goodbye world"));
        }

        [Test]
        public void TestTapTimingStartsWhileLoading()
        {
            open(501, 9001);
            edit();
            AddStep("the server is slow", () => hold = true);
            AddStep("put back", () => popover.PutBackButton.TriggerClick());
            AddUntilStep("loading", () => downloads.Count, () => Is.EqualTo(1));
            AddStep("start tap timing", () => Editor.ChildrenOfType<RulesetActionButton>().Single().TriggerClick());
            AddWaitStep("a moment", 5);
            AddStep("the file arrives", () => serve(downloads.Single()));
            AddUntilStep("refused", () => popover.MessageText, () => Is.EqualTo("This can't be put back right now, so nothing was changed"));
            AddAssert("nothing changed", texts, () => Is.EqualTo("goodbye world/second line/third line"));
            AddStep("end the pass", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().TapTiming.Cancel());
        }

        [Test]
        public void TestNothingToPutBack()
        {
            open(501, 9011);
            edit();
            putBack("Couldn't find this line in v3");
            unchanged();

            AddStep("make the next line start inside it", () =>
            {
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, lineAt(0), "hello");
                TypeBeatEditorOperations.SetSingEnd(EditorBeatmap, lineAt(0), 1900);
                TypeBeatEditorOperations.SetLineStart(EditorBeatmap, lineAt(1), 2200);
            });
            open(501, 9001);
            putBack("Another line is in the way, so nothing was changed");
            AddAssert("nothing changed", () => lineAt(0).Line.RawText, () => Is.EqualTo("hello"));

            AddStep("the version has another difficulty only", () => difficultyInVersions = ReviewTestSetup.OTHER_BEATMAP_ID);
            putBack("v3 does not have this difficulty");
        }

        [Test]
        public void TestLines()
        {
            open(501, 9010);
            AddStep("delete one, change the other", () =>
            {
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, lineAt(2), "third one");
                TypeBeatEditorOperations.DeleteLine(EditorBeatmap, lineAt(1));
            });
            putBack("Put back as in v3");
            AddAssert("both are back", texts, () => Is.EqualTo("hello world/second line/third line"));
        }

        [Test]
        public void TestWhereItIsNotOffered()
        {
            open(501, 9003);
            AddAssert("not on a flag on the set", () => popover.FixedButton.IsPresent && !popover.PutBackButton.IsPresent);

            AddStep("be a reviewer", () =>
            {
                server.List.OwnerId = ReviewTestSetup.OWNER_ID;
                ReviewSession.Refresh();
            });
            AddUntilStep("read", () => !ReviewSession.IsOwner && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            open(501, 9001);
            AddAssert("not to a reviewer", () => popover.CopyButton.IsPresent && !popover.PutBackButton.IsPresent);
        }

        private void open(long review, long flag)
        {
            AddStep($"view review {review}", () => ReviewSession.Select(review));
            AddStep($"open flag {flag}", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(flag), rows().First()));
            AddUntilStep("open", () => (popover = Editor.ChildrenOfType<LyricComposeScreen>().Single().LineList.PopoverAnchor.Popover!) != null
                                       && popover.State.Value == Visibility.Visible && popover.Target.Key == flag && popover.IsLoaded);
            AddWaitStep("let it fill in", 1);
        }

        private void edit() => AddStep("change the line", () => TypeBeatEditorOperations.SetLineText(EditorBeatmap, lineAt(0), "goodbye world"));

        private void unchanged() => AddAssert("nothing changed", texts, () => Is.EqualTo("goodbye world/second line/third line"));

        private void putBack(string message)
        {
            AddStep("put back", () => popover.PutBackButton.TriggerClick());
            AddUntilStep($"says \"{message}\"", () => popover.MessageText, () => Is.EqualTo(message));
            AddUntilStep("can be tried again", () => popover.PutBackButton.Enabled.Value);
        }

        private string state() => ((IEditorReviewHost)Editor).EncodeCurrentState()!;

        private string texts() => string.Join('/', TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(h => h.Line.RawText));

        private TypeBeatHitObject lineAt(int index) => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[index];

        private IEnumerable<LineListPanel.LineRow> rows() => Editor.ChildrenOfType<LineListPanel.LineRow>();

        private bool answer(APIRequest request)
        {
            switch (request)
            {
                case GetBeatmapSetVersionsRequest list:
                    list.TriggerSuccess(new APIBeatmapSetVersions
                    {
                        Versions = Enumerable.Range(1, ReviewTestSetup.ROUND).Reverse().Select(no => new APIBeatmapSetVersion
                        {
                            VersionNo = no,
                            Files = { new APIMapReviewCopyFile { Filename = first_file, Sha256 = ReviewCopyTestPackages.SHA256(chartOf(no)) } },
                        }).ToList(),
                    });
                    return true;

                case DownloadBeatmapSetVersionFileRequest download:
                    downloads.Add(download);

                    if (refuse)
                        download.TriggerFailure(new WebException("the server is down"));
                    else if (!hold)
                        serve(download);

                    return true;
            }

            return false;
        }

        private void serve(DownloadBeatmapSetVersionFileRequest download)
        {
            string path = Path.GetTempFileName();
            File.WriteAllBytes(path, chartOf(download.VersionNo));
            typeof(APIDownloadRequest).GetMethod("TriggerSuccess", BindingFlags.Instance | BindingFlags.NonPublic, new[] { typeof(string) })!.Invoke(download, new object[] { path });
        }
    }
}

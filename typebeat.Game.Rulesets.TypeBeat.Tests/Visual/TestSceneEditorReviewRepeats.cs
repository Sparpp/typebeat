// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Containers;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;
using static typebeat.Game.Rulesets.TypeBeat.Tests.ReviewCopyTestPackages;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The question whether to flag a mistake everywhere it was made, in the real editor on a mapset of two difficulties: a flag brings up
    /// the card, the words asked about are marked in the line list and on the word strip, a click on one leaves it out, the card goes through
    /// them from one difficulty to the other, and flags the ones that were kept.
    /// </summary>
    public partial class TestSceneEditorReviewRepeats : EditorTestScene
    {
        private static readonly string normal = chart(NORMAL_ID, @"Normal", (1000, "didn't we"), (3000, "you didn't"), (5000, "didn't they"));
        private static readonly string hard = chart(HARD_ID, @"Hard", (1000, "hello there"), (3000, "so didn't we"));

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess database { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        private bool imported;

        protected override bool IsolateSavingFromDatabase => false;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            if (!imported)
            {
                ImportOwnCopy(storage, database, normal, hard, seconds: 8);
                imported = true;
            }

            return beatmaps.GetWorkingBeatmap(beatmaps.QueryBeatmap(b => b.OnlineID == NORMAL_ID)!);
        }

        public override void SetUpSteps()
        {
            AddStep("serve the map's reviews", () =>
            {
                dummyApi.SetState(APIState.Online);
                dummyApi.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"Local user" };

                new ReviewTestSetup
                {
                    List = new APIMapReviewList
                    {
                        SetId = SET_ID,
                        OwnerId = ReviewTestSetup.OWNER_ID,
                        Reviewable = true,
                        VersionNo = 1,
                        Beatmaps =
                        {
                            new APIMapReviewBeatmap { Id = NORMAL_ID, Version = @"Normal", Checksum = MD5(normal) },
                            new APIMapReviewBeatmap { Id = HARD_ID, Version = @"Hard", Checksum = MD5(hard) },
                        },
                    },
                }.Install(dummyApi);

                ReviewTestSetup.ClearReviewFiles(storage);
                imported = false;
            });

            base.SetUpSteps();

            AddUntilStep("reviews read", () => ReviewSession.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
            composeUp(NORMAL_ID);
            AddAssert("placing starts, on the own copy", () => ReviewSession.StartPlacing() && !ReviewSession.OnReviewCopy);
        }

        [Test]
        public void TestTheSameMistakeIsFlaggedAcrossTheMapset()
        {
            ReviewFlagPopover popover = null!;

            AddStep("flag the first \"didn't\"", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForNew(word(0, 0, ReviewFlagPart.Whole)), rowOf(0)));
            AddUntilStep("popover open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible);
            AddStep("it should be in two", () =>
            {
                popover.KindButton(ReviewFlagKind.Subdivisions).TriggerClick();
                popover.DetailBox.Text = "did|n't";
                popover.CommitButton.TriggerClick();
            });

            AddUntilStep("asked about the others", () => shownCard(), () => Is.EqualTo("Same mistake in 3 more places; \"didn't\" should be split as \"did|n't\"; 0/3; [Normal 2] Hard 1; Flag all 3"));
            AddUntilStep("those here are marked, not the one flagged", () => rows().Select(r => r.VisibleRepeatMarks.Count()), () => Is.EqualTo(new[] { 0, 1, 1 }));

            AddStep("click the marked word in the list", () => click(rowOf(1).VisibleRepeatMarks.Single().ScreenSpaceDrawQuad.Centre));
            AddUntilStep("it is left out", () => shownCard(), () => Does.EndWith("1/3; [Normal 2] Hard 1; Flag 2"));
            AddAssert("and the line's box did not take the click", () => !rowOf(1).TextBox.HasFocus && state().SelectedLine.Value == null);

            AddStep("next", () => card().NextButton.TriggerClick());
            AddUntilStep("the last here is on show", () => (state().ActiveLine.Value, EditorClock.CurrentTimeAccurate), () => Is.EqualTo((lineAt(2), 5000.0)));
            AddUntilStep("counted", () => card().CounterText, () => Is.EqualTo("2/3"));

            AddStep("next again", () => card().NextButton.TriggerClick());
            composeUp(HARD_ID);
            AddUntilStep("the one on the other difficulty is on show", () => (state().ActiveLine.Value, EditorClock.CurrentTimeAccurate), () => Is.EqualTo((lineAt(1), 3400.0)));
            AddUntilStep("the card came along", () => shownCard(), () => Does.EndWith("3/3; Normal 2 [Hard 1]; Flag 2"));

            AddStep("click the framed word on the strip", () => click(strip().ReviewRepeatFrames.Single().ScreenSpaceDrawQuad.Centre));
            AddUntilStep("it is left out", () => card().FlagButton.Text.ToString(), () => Is.EqualTo("Flag 1"));
            AddAssert("nothing else was opened", () => !strip().ReviewPopoverAnchor.IsOpen);
            AddStep("double click it", () =>
            {
                InputManager.Click(MouseButton.Left);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("out and back in is where it was", () => card().FlagButton.Text.ToString(), () => Is.EqualTo("Flag 1"));

            AddStep("back to the other difficulty's", () => card().Difficulties.Single(d => !d.Open).TriggerClick());
            composeUp(NORMAL_ID);
            AddUntilStep("its first one is on show", () => (state().ActiveLine.Value, card().CounterText), () => Is.EqualTo((lineAt(1), "1/3")));
            AddAssert("still left out", () => ReviewSession.Repeats!.Places.Select(p => p.LeftOut), () => Is.EqualTo(new[] { true, false, true }));

            AddStep("flag the one kept", () => card().FlagButton.TriggerClick());
            AddUntilStep("the card goes", () => !card().Card.IsPresent);
            AddUntilStep("and the marks", () => rows().All(r => !r.VisibleRepeatMarks.Any()) && !strip().ReviewRepeatFrames.Any());
            AddAssert("flagged", () => ReviewSession.VisibleFlags.Where(f => f.IsDraft).Select(f => (f.BeatmapId, f.LineIndex, f.UnitIndex, f.TargetSplit)),
                () => Is.EqualTo(new (long?, int?, int?, string?)[] { (NORMAL_ID, 0, 0, "did|n't"), (NORMAL_ID, 2, 0, "did|n't") }));
        }

        [Test]
        public void TestAMovedOrPastedFlagAsksToo()
        {
            long key = 0;

            // Early on its start: the other difficulty has the same word at the same moment.
            AddStep("an unsent flag on the \"didn't\" both have at 3400", () =>
            {
                var flag = word(1, 1, ReviewFlagPart.Start);
                flag.Kind = MapReviewWire.KIND_EARLY;
                flag.Severity = MapReviewWire.SEVERITY_MUST_FIX;
                key = ReviewSession.AddDraft(flag);
            });
            AddStep("collapse the line list and go there", () =>
            {
                compose().LineListSidebar.Expanded.Value = false;
                EditorClock.Seek(3400);
            });
            AddUntilStep("its pin is on the strip", () => strip().ReviewPinFor(key)?.IsPresent == true && compose().LineListSidebar.CoveredWidth <= LineListSidebar.TOGGLE_GUTTER + 1);
            AddStep("drag it later", () =>
            {
                var pin = strip().ReviewPinFor(key)!.ScreenSpaceDrawQuad.Centre;

                InputManager.MoveMouseTo(pin);
                InputManager.PressButton(MouseButton.Left);
                InputManager.MoveMouseTo(pin + new Vector2(60, 0));
            });
            AddStep("let go", () => InputManager.ReleaseButton(MouseButton.Left));
            AddUntilStep("asked about the other", () => card().Card.IsPresent && card().TitleText == "Same mistake in 1 more place" && card().FlagButton.Text == "Flag 1");

            AddStep("skip", () => card().SkipButton.TriggerClick());
            AddUntilStep("the card goes", () => !card().Card.IsPresent);
            AddAssert("nothing was flagged", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));

            AddStep("paste a split onto the last line's \"didn't\"", () =>
            {
                Editor.Clipboard.Content.Value = ReviewFlagClipboard.Serialize(new APIMapReviewFlag
                {
                    Kind = MapReviewWire.KIND_SUBDIVISIONS, Severity = MapReviewWire.SEVERITY_MUST_FIX, TargetSplit = "did|n't",
                });

                state().SelectLine(lineAt(2));
                compose().ApplySelection();
                state().SelectUnit(0);
                compose().PasteFlags();
            });
            AddUntilStep("asked about the other three", () => shownCard(), () => Does.StartWith("Same mistake in 3 more places"));
            AddStep("take it back", () => ReviewSession.UndoDraftChange());
            AddUntilStep("the card goes", () => !card().Card.IsPresent);
        }

        private void composeUp(long difficulty)
        {
            AddUntilStep("compose is up", () => Editor.ReadyForUse && Editor.IsCurrentScreen() && EditorBeatmap.BeatmapInfo.OnlineID == difficulty
                                                && Editor.ChildrenOfType<LyricComposeScreen>().SingleOrDefault()?.IsLoaded == true
                                                && rows().Count() == EditorBeatmap.HitObjects.Count);
        }

        /// <summary>What the card says, its open difficulty in brackets, or null while it is not there.</summary>
        private string? shownCard() => !card().Card.IsPresent
            ? null
            : string.Join("; ", card().TitleText, card().DescriptionText, card().CounterText,
                string.Join(' ', card().Difficulties.Select(d => d.Open ? $"[{d.Text}]" : d.Text)), card().FlagButton.Text.ToString());

        private void click(Vector2 position)
        {
            InputManager.MoveMouseTo(position);
            InputManager.Click(MouseButton.Left);
        }

        private APIMapReviewFlag word(int line, int unit, ReviewFlagPart part)
            => ReviewAnchors.CaptureWord(TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(h => h.Line).ToList(), line, unit, part);

        private LyricComposeScreen compose() => Editor.ChildrenOfType<LyricComposeScreen>().Single();

        private LyricEditState state() => compose().EditState;

        private LyricTimeline strip() => Editor.ChildrenOfType<LyricTimeline>().Single();

        private ReviewRepeatCard card() => Editor.ChildrenOfType<ReviewRepeatCard>().Single();

        private IEnumerable<LineListPanel.LineRow> rows() => compose().LineList.ChildrenOfType<LineListPanel.LineRow>().OrderBy(r => r.HitObject.LineIndex);

        private LineListPanel.LineRow rowOf(int index) => rows().Single(r => r.HitObject.LineIndex == index);

        private TypeBeatHitObject lineAt(int index) => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[index];

        /// <summary>A chart whose words are 300 ms long and 400 ms apart.</summary>
        private static string chart(long id, string difficulty, params (double Start, string Text)[] lines)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.BeatmapInfo.DifficultyName = difficulty;
            beatmap.BeatmapInfo.OnlineID = (int)id;
            beatmap.BeatmapInfo.BeatmapSet = new BeatmapSetInfo { OnlineID = (int)SET_ID };
            beatmap.Metadata.Artist = @"Synth Rider";
            beatmap.Metadata.Title = @"Neon Nights";
            beatmap.Metadata.Author.Username = @"mapper";
            beatmap.Metadata.AudioFile = AUDIO;
            beatmap.Metadata.BackgroundFile = BACKGROUND;

            foreach (var (start, text) in lines)
            {
                var units = text.Split(' ').Select((w, i) => new TimedUnit { Text = w, StartTime = start + i * 400, EndTime = start + i * 400 + 300, Source = TimingSource.Explicit }).ToArray();

                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = start,
                    LineIndex = beatmap.HitObjects.Count,
                    Granularity = TimingGranularity.Word,
                    Line = new LyricLine { RawText = text, StartTime = start, EndTime = start + 2000, SingEndTime = units[^1].EndTime, Units = units },
                });
            }

            using (var writer = new StringWriter())
            {
                TypeBeatBeatmapEncoder.Encode(beatmap, null, writer);
                return writer.ToString();
            }
        }
    }
}

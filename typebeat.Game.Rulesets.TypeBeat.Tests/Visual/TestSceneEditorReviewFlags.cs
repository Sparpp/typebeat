// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input;
using osu.Framework.Localisation;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Components;
using typebeat.Game.Screens.Edit.Components.Menus;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Tests.Visual;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Review flags in the compose screen: placing locks every editing surface outside the timeline while selecting
    /// and the word strip keep working; the banner flags a run of lines and the whole set and submits them; flags show
    /// as markers on their rows, never in the banner's strip once they have a place; the owner answers a flag from its
    /// marker; Escape closes a flag's popover without dropping the line selection.
    /// </summary>
    public partial class TestSceneEditorReviewFlags : EditorTestScene
    {
        private ReviewTestSetup server = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        [Resolved]
        private Storage storage { get; set; } = null!;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap
            {
                HitObjects = new List<Rulesets.Objects.HitObject>(),
            };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Review flags";

            // The first line is the one ReviewTestSetup's flags were placed on: "hello" from 1000 to 1900.
            addLine(beatmap, 0, 1000, 3000, ("hello", 1000, 1900), ("world", 2000, 2900));
            addLine(beatmap, 1, 3000, 5000, ("second", 3000, 3900), ("line", 4000, 4900));
            // "second" is in two pieces, cut where the game cuts it (nobody moved the cut, so none is stored).
            subdivide((TypeBeatHitObject)beatmap.HitObjects[^1], 0, 3400);
            addLine(beatmap, 2, 5000, 7000, ("third", 5000, 5900), ("line", 6000, 6900));

            ReviewTestSetup.Stamp(beatmap.BeatmapInfo);

            return beatmap;
        }

        private static void subdivide(TypeBeatHitObject hitObject, int unitIndex, double time)
        {
            var line = hitObject.Line;
            var units = line.Units.ToArray();
            var unit = units[unitIndex];

            units[unitIndex] = new TimedUnit
            {
                Text = unit.Text, StartTime = unit.StartTime, EndTime = unit.EndTime, Source = unit.Source, Confidence = unit.Confidence,
                SyllableBoundaries = new[] { time },
            };

            hitObject.Line = new LyricLine
            {
                RawText = line.RawText, StartTime = line.StartTime, EndTime = line.EndTime, SingEndTime = line.SingEndTime, Units = units,
            };
        }

        private static void addLine(Beatmap beatmap, int index, double start, double end, params (string Text, double Start, double End)[] words)
        {
            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = start,
                LineIndex = index,
                Granularity = TimingGranularity.Word,
                Line = new LyricLine
                {
                    RawText = string.Join(' ', words.Select(w => w.Text)),
                    StartTime = start,
                    EndTime = end,
                    SingEndTime = end,
                    Units = words.Select(w => new TimedUnit { Text = w.Text, StartTime = w.Start, EndTime = w.End }).ToArray(),
                },
            });
        }

        public override void SetUpSteps()
        {
            AddStep("serve reviews as a reviewer gets them", () =>
            {
                dummyApi.SetState(APIState.Online);
                dummyApi.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"Local user" };

                server = new ReviewTestSetup();
                server.Install(dummyApi);
                ReviewTestSetup.ClearReviewFiles(storage);
            });

            base.SetUpSteps();

            AddUntilStep("reviews read", () => ReviewSession.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
            AddUntilStep("compose loaded", () => Editor.ChildrenOfType<LyricComposeScreen>().SingleOrDefault()?.IsLoaded == true
                                                 && rows().Count() == 3);
        }

        [Test]
        public void TestLockRefusesEditsOutsideTheTimeline()
        {
            int revision = 0;
            string before = string.Empty;

            AddStep("note the map", () =>
            {
                revision = EditorLineSnapshot.For(EditorBeatmap).Revision;
                before = snapshot();
            });

            // An edit already under way when the lock starts is put back rather than committed.
            typeIntoRow(1, "edited text", commit: false);

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);
            AddStep("commit the edit", () => InputManager.Key(Key.Enter));
            AddUntilStep("the row no longer holds it", () => rowOf(1).TextBox.HasFocus ? null : rowOf(1).TextBox.Text, () => Is.Not.Null.And.Not.EqualTo("edited text"));

            AddStep("select the first line and its second word", () =>
            {
                state().SelectLine(lineAt(0));
                state().SelectUnit(1);
            });
            AddUntilStep("first line active", () => state().ActiveLine.Value, () => Is.SameAs(lineAt(0)));

            AddStep("press every editing key", () =>
            {
                foreach (var key in new[] { Key.Enter, Key.T, Key.S, Key.M, Key.D, Key.Q, Key.P, Key.Delete })
                    InputManager.Key(key);
            });

            AddStep("click the second row's text and type", () =>
            {
                InputManager.MoveMouseTo(rowOf(1).TextBox);
                InputManager.Click(MouseButton.Left);
                InputManager.Key(Key.U);
            });
            AddWaitStep("let the typing land", 3);
            AddAssert("the row took none of it", () => !rowOf(1).TextBox.HasFocus && !rowOf(1).TextBox.Text.Contains('u', StringComparison.Ordinal));

            AddStep("copy, then paste both ways", () =>
            {
                compose().Copy();
                compose().Paste();
                compose().PasteTimings();
            });
            AddAssert("nothing to paste while locked", () => !compose().CanPaste.Value && !compose().CanPasteTimings.Value);

            AddStep("try to start tap timing", () => compose().ToggleTapTiming());
            AddAssert("no tap pass", () => !compose().TapTiming.Active);

            AddStep("click the detail panel's add line", () =>
            {
                InputManager.MoveMouseTo(detailButton("add line"));
                InputManager.Click(MouseButton.Left);
            });
            AddStep("click its remove word", () =>
            {
                InputManager.MoveMouseTo(detailButton("remove word"));
                InputManager.Click(MouseButton.Left);
            });

            AddStep("call the panel's own word actions", () =>
            {
                var panel = Editor.ChildrenOfType<ActiveLineDetailPanel>().Single();
                panel.QuantizeSelectedWords();
                panel.InsertPauseOnSelectedWords();
            });

            AddWaitStep("let any edit land", 3);
            AddAssert("the lines are unchanged", snapshot, () => Is.EqualTo(before));
            AddAssert("the line snapshot never moved", () => EditorLineSnapshot.For(EditorBeatmap).Revision, () => Is.EqualTo(revision));
            AddAssert("nothing unsaved", () => !Editor.HasUnsavedChanges);

            AddStep("collapse the line list", () => compose().LineListSidebar.Expanded.Value = false);
            AddUntilStep("collapsed", () => compose().LineListSidebar.CoveredWidth <= LineListSidebar.TOGGLE_GUTTER + 1);
            AddUntilStep("the word strip is built", () => strip().IsLoaded && strip().DrawnBandEndTime(lineAt(0)) != null);
            AddStep("click the first word on the strip", () =>
            {
                InputManager.MoveMouseTo(strip().WordBlockOf(lineAt(0), 0));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the strip still takes a word click", () => state().SelectedUnitIndex.Value, () => Is.EqualTo(0));
            AddAssert("and still nothing changed", () => EditorLineSnapshot.For(EditorBeatmap).Revision, () => Is.EqualTo(revision));
        }

        [Test]
        public void TestFlagLinesAndTheWholeSetThenSubmit()
        {
            ReviewFlagPopover popover = null!;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("banner shows placing", () => banner().FlagLinesButton.IsPresent);

            AddStep("select the second and third lines", () =>
            {
                state().SelectLine(lineAt(1));
                state().SelectLineRange(TypeBeatEditorOperations.OrderedLines(EditorBeatmap), lineAt(2));
            });
            AddUntilStep("third line active", () => state().ActiveLine.Value, () => Is.SameAs(lineAt(2)));

            AddStep("flag the selected lines", () => banner().FlagLinesButton.TriggerClick());
            AddUntilStep("popover open", () => (popover = banner().PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible);
            AddAssert("it asks for a time on too early", () =>
            {
                popover.KindButton(ReviewFlagKind.Early).TriggerClick();
                return popover.DetailInput == ReviewDetailInput.Time && popover.DetailBox.IsPresent;
            });
            AddStep("too early, should start at 00:03:100", () =>
            {
                popover.DetailBox.Text = "00:03:100";
                popover.CommitButton.TriggerClick();
            });
            AddUntilStep("popover closed", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddAssert("one unsent flag", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));

            long linesKey = 0;

            AddStep("note its key", () => linesKey = ReviewSession.VisibleFlags.Single(f => f.Scope == MapReviewWire.SCOPE_LINES).Key);
            AddUntilStep("both rows of the run carry its marker", () => rowOf(1).MarkerFor(linesKey) != null && rowOf(2).MarkerFor(linesKey) != null);
            AddAssert("the first row does not", () => rowOf(0).MarkerFor(linesKey), () => Is.Null);

            AddStep("flag the whole difficulty", () => banner().FlagDifficultyButton.TriggerClick());
            AddUntilStep("popover open", () => (popover = banner().PopoverAnchor.Popover!) != null && popover.Target.IsNew
                                               && ReviewFlags.ScopeOf(popover.Target.Anchor!) == ReviewFlagScope.Difficulty
                                               && popover.State.Value == Visibility.Visible);
            AddStep("switch it to the whole set", () => popover.ChildrenOfType<SwitchButton>().Single().TriggerClick());
            AddAssert("covering every difficulty", () => popover.WholeSet.Value);

            AddStep("try to add it with no kind", () => popover.CommitButton.TriggerClick());
            AddAssert("refused with a reason", () => popover.MessageText, () => Is.Not.Empty);
            AddAssert("nothing added", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));

            AddStep("other, suggestion, with a note", () =>
            {
                popover.KindButton(ReviewFlagKind.Other).TriggerClick();
                popover.SuggestionButton.TriggerClick();
                popover.DetailBox.Text = "The intro is too long.";
                popover.CommitButton.TriggerClick();
            });
            AddUntilStep("two unsent flags", () => ReviewSession.UnsentCount, () => Is.EqualTo(2));

            AddUntilStep("the set flag is in the banner strip", () => banner().Strip.Shown, () => Is.EqualTo(1));
            AddAssert("the lines flag is not", () => banner().Strip.MarkerFor(linesKey), () => Is.Null);

            AddStep("submit", () => ReviewSession.Submit());
            AddUntilStep("sent", () => server.RequestsOf<SubmitMapReviewRequest>().Count(), () => Is.EqualTo(1));
            AddUntilStep("nothing unsent", () => ReviewSession.UnsentCount, () => Is.Zero);

            AddAssert("the body carries both flags as placed", () =>
            {
                var body = JObject.Parse(server.RequestsOf<SubmitMapReviewRequest>().Single().Body);
                var flags = (JArray)body["flags"]!;

                var lines = (JObject)flags.Single(f => (string?)f["scope"] == MapReviewWire.SCOPE_LINES);
                var set = (JObject)flags.Single(f => (string?)f["scope"] == MapReviewWire.SCOPE_SET);

                return (int?)body["version_no"] == ReviewTestSetup.ROUND
                       && (string?)lines["kind"] == MapReviewWire.KIND_EARLY && (string?)lines["severity"] == MapReviewWire.SEVERITY_MUST_FIX
                       && (int?)lines["line_index"] == 1 && (int?)lines["line_count"] == 2
                       && (string?)lines["line_text"] == "second line" && (double?)lines["anchor_ms"] == 3000
                       && (double?)lines["target_ms"] == 3100
                       && (long?)lines["beatmap_id"] == ReviewTestSetup.BEATMAP_ID && (string?)lines["beatmap_md5"] == ReviewTestSetup.MD5
                       && (string?)set["kind"] == MapReviewWire.KIND_OTHER && (string?)set["severity"] == MapReviewWire.SEVERITY_SUGGESTION
                       && (string?)set["text"] == "The intro is too long."
                       && set["beatmap_id"] == null && set["line_index"] == null;
            });

            AddUntilStep("the sent flags keep their places", () =>
            {
                var sentLines = ReviewSession.VisibleFlags.SingleOrDefault(f => f.Scope == MapReviewWire.SCOPE_LINES && !f.IsDraft);
                return sentLines != null && rowOf(1).MarkerFor(sentLines.Key) != null && rowOf(2).MarkerFor(sentLines.Key) != null
                       && banner().Strip.Shown == 1 && banner().Strip.MarkerFor(sentLines.Key) == null;
            });
        }

        [Test]
        public void TestEditAndRemoveAnUnsentFlagFromItsMarker()
        {
            ReviewFlagPopover popover = null!;
            long key = 0;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddStep("select the second line", () => state().SelectLine(lineAt(1)));
            AddUntilStep("second line active", () => state().ActiveLine.Value, () => Is.SameAs(lineAt(1)));

            AddStep("flag it too late", () => banner().FlagLinesButton.TriggerClick());
            AddUntilStep("popover open", () => (popover = banner().PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible);
            AddStep("too late, must fix", () =>
            {
                popover.KindButton(ReviewFlagKind.Late).TriggerClick();
                popover.CommitButton.TriggerClick();
            });
            AddUntilStep("kept", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));
            AddStep("note its key", () => key = ReviewSession.VisibleFlags.Single().Key);

            AddUntilStep("its marker is on the row", () => rowOf(1).MarkerFor(key) != null);
            AddStep("click it", () =>
            {
                InputManager.MoveMouseTo(rowOf(1).MarkerFor(key)!);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it opens for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                       && popover.IsEditor && popover.Kind.Value == ReviewFlagKind.Late);

            AddStep("make it a written suggestion", () =>
            {
                popover.KindButton(ReviewFlagKind.Other).TriggerClick();
                popover.SuggestionButton.TriggerClick();
                popover.DetailBox.Text = "second time";
                popover.CommitButton.TriggerClick();
            });
            AddUntilStep("saved under the same key", () =>
            {
                var draft = ReviewSession.VisibleFlags.SingleOrDefault();
                return draft != null && draft.Key == key && draft.Kind == MapReviewWire.KIND_OTHER
                       && draft.Severity == MapReviewWire.SEVERITY_SUGGESTION && draft.Text == "second time" && draft.TargetMs == null;
            });

            AddStep("open it again", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(key), rowOf(1).MarkerFor(key)!));
            AddUntilStep("open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible);
            AddAssert("what was said comes back", () => popover.DetailBox.Text, () => Is.EqualTo("second time"));
            AddStep("remove it", () => popover.RemoveButton.TriggerClick());
            AddUntilStep("gone", () => ReviewSession.UnsentCount, () => Is.Zero);
            AddUntilStep("and so is its marker", () => rowOf(1).FlagMarkers.Shown, () => Is.Zero);
        }

        [Test]
        public void TestOwnerAnswersAFlagFromItsMarker()
        {
            ReviewFlagPopover popover = null!;
            double clockBefore = 0;

            AddStep("be the owner", () =>
            {
                server.List = ReviewTestSetup.OwnerList();
                ReviewSession.Refresh();
            });
            AddUntilStep("read as the owner", () => ReviewSession.IsOwner && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            AddStep("view the first review", () => ReviewSession.Select(501));

            // An answered flag is hidden by default; this test follows one through its answers, so it keeps them shown.
            AddStep("show answered flags", () => ReviewSession.ShowAnswered.Value = true);

            AddUntilStep("the flagged word's row carries one marker", () => rowOf(0).FlagMarkers.Shown, () => Is.EqualTo(1));
            AddAssert("the other rows carry none", () => rowOf(1).FlagMarkers.Shown + rowOf(2).FlagMarkers.Shown, () => Is.Zero);
            AddUntilStep("the set flag is in the banner strip, the other difficulty's is nowhere", () => banner().Strip.Shown == 1 && banner().Strip.MarkerFor(9003) != null);
            AddAssert("the banner says whose review", () => banner().SummaryText, () => Does.Contain($"player {ReviewTestSetup.OTHER_REVIEWER_ID}"));

            AddStep("hover the marker", () => InputManager.MoveMouseTo(rowOf(0).MarkerFor(9001)!));
            AddUntilStep("the strip shows what it suggests", () => strip().ChildrenOfType<LyricTimeline.SuggestedWord>().Count(), () => Is.EqualTo(1));

            AddStep("click the marker", () =>
            {
                clockBefore = EditorClock.CurrentTime;
                InputManager.MoveMouseTo(rowOf(0).MarkerFor(9001)!);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the flag opens", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible);
            AddAssert("the row was neither selected nor sought", () => state().SelectedLine.Value == null && EditorClock.CurrentTime == clockBefore);
            AddAssert("the strip no longer does", () => strip().ChildrenOfType<LyricTimeline.SuggestedWord>(), () => Is.Empty);
            AddUntilStep("it offers Fixed and Won't fix", () => popover.FixedButton.IsPresent && popover.WontFixButton.IsPresent && !popover.ReopenButton.IsPresent);

            // The owner has no review to paste a flag into, so the copy key keeps copying lyrics.
            AddAssert("but not Copy", () => !popover.CopyButton.IsPresent);
            AddStep("press the copy key", () => pressControl(Key.C));
            AddAssert("a line was copied, not the flag", () => ReviewFlagClipboard.TryParse(Editor.Clipboard.Content.Value) == null
                                                               && LyricTimingClipboard.TryParse(Editor.Clipboard.Content.Value).lines != null);
            AddAssert("the flag is still open", () => popover.State.Value, () => Is.EqualTo(Visibility.Visible));

            AddStep("fixed", () => popover.FixedButton.TriggerClick());
            AddUntilStep("sent as fixed", () => server.RequestsOf<ResolveMapReviewFlagRequest>().LastOrDefault()?.Status, () => Is.EqualTo(MapReviewWire.STATUS_FIXED));
            AddUntilStep("marked fixed and offered back", () => flag(9001).Status == MapReviewWire.STATUS_FIXED && popover.ReopenButton.IsPresent && !popover.FixedButton.IsPresent);

            AddStep("reopen", () => popover.ReopenButton.TriggerClick());
            AddUntilStep("open again", () => flag(9001).Status == MapReviewWire.STATUS_OPEN && popover.FixedButton.IsPresent);
            AddAssert("reopened without a note", () => server.RequestsOf<ResolveMapReviewFlagRequest>().Last().Note, () => Is.Null);

            AddStep("won't fix with no reason", () => popover.WontFixButton.TriggerClick());
            AddAssert("refused with a reason", () => popover.MessageText, () => Is.Not.Empty);
            AddAssert("nothing sent", () => server.RequestsOf<ResolveMapReviewFlagRequest>().Count(), () => Is.EqualTo(2));

            AddStep("won't fix, because it is sung that way", () =>
            {
                popover.ReasonBox.Text = "It is sung that way.";
                popover.WontFixButton.TriggerClick();
            });
            AddUntilStep("sent with the reason", () => server.RequestsOf<ResolveMapReviewFlagRequest>().Last(), () =>
                Has.Property(nameof(ResolveMapReviewFlagRequest.Status)).EqualTo(MapReviewWire.STATUS_WONT_FIX)
                   .And.Property(nameof(ResolveMapReviewFlagRequest.Note)).EqualTo("It is sung that way."));
            AddUntilStep("marked won't fix", () => flag(9001).Status, () => Is.EqualTo(MapReviewWire.STATUS_WONT_FIX));

            AddStep("close the review", () => banner().CloseButton.TriggerClick());
            AddUntilStep("the flag's popover closes with it", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddUntilStep("the markers go", () => rowOf(0).FlagMarkers.Shown, () => Is.Zero);
        }

        [Test]
        public void TestEscapeClosesThePopoverAndKeepsTheSelection()
        {
            ReviewFlagPopover popover = null!;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddStep("select the second line", () => state().SelectLine(lineAt(1)));
            AddUntilStep("second line active", () => state().ActiveLine.Value, () => Is.SameAs(lineAt(1)));

            AddStep("flag it", () => banner().FlagLinesButton.TriggerClick());
            AddUntilStep("popover open", () => (popover = banner().PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible);

            AddStep("press escape", () => InputManager.Key(Key.Escape));
            AddUntilStep("popover closed", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddAssert("the line is still selected", () => state().SelectedLine.Value, () => Is.SameAs(lineAt(1)));
            AddAssert("nothing was flagged", () => ReviewSession.UnsentCount, () => Is.Zero);
        }

        [Test]
        public void TestTextTypedForANewFlagComesBackOnTheSameSpot()
        {
            ReviewFlagPopover popover = null!;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());

            flagLine(1);
            AddStep("type a note, as a suggestion", () =>
            {
                popover.KindButton(ReviewFlagKind.Other).TriggerClick();
                popover.SuggestionButton.TriggerClick();
                popover.DetailBox.Text = "this is sung twice";
            });
            AddStep("close it by clicking the strip", () =>
            {
                var strip = Editor.ChildrenOfType<LyricTimeline>().Single().ScreenSpaceDrawQuad;
                InputManager.MoveMouseTo(strip.TopLeft + new Vector2(strip.Width * 0.9f, strip.Height * 0.5f));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("closed", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));

            flagLine(2);
            AddAssert("another line starts empty", () => popover.DetailBox.Text.Length == 0 && popover.Kind.Value != ReviewFlagKind.Other);
            AddStep("close it", () => InputManager.Key(Key.Escape));
            AddUntilStep("closed", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));

            flagLine(1);
            AddAssert("the note is back", () => (popover.DetailBox.Text, popover.DetailBox.IsPresent, popover.Kind.Value, popover.Severity.Value),
                () => Is.EqualTo(("this is sung twice", true, ReviewFlagKind.Other, ReviewFlagSeverity.Suggestion)));
            AddStep("add it", () => popover.CommitButton.TriggerClick());
            AddUntilStep("added", () => ReviewSession.VisibleFlags.Count(f => f.IsDraft && f.Text == "this is sung twice"), () => Is.EqualTo(1));

            flagLine(1);
            AddAssert("a further flag starts empty", () => popover.DetailBox.Text, () => Is.Empty);
            AddStep("type another, and cancel", () =>
            {
                popover.KindButton(ReviewFlagKind.Other).TriggerClick();
                popover.DetailBox.Text = "never mind";
                popover.CancelButton.TriggerClick();
            });
            AddUntilStep("closed", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));

            flagLine(1);
            AddAssert("that one is gone", () => popover.DetailBox.Text, () => Is.Empty);

            void flagLine(int index)
            {
                AddStep($"select line {index}", () => state().SelectLine(lineAt(index)));
                AddUntilStep("it is active", () => state().ActiveLine.Value, () => Is.SameAs(lineAt(index)));
                AddStep("flag it", () => banner().FlagLinesButton.TriggerClick());
                AddUntilStep("popover open", () => banner().PopoverAnchor.Popover is ReviewFlagPopover shown && shown != popover && (popover = shown).State.Value == Visibility.Visible);
            }
        }

        [Test]
        public void TestAReviewerWithdrawsTheirOwnFlag()
        {
            ReviewFlagPopover popover = null!;

            AddStep("have an earlier submission of their own", () =>
            {
                server.List.Reviews.Add(ReviewTestSetup.CreateReview(600, DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.CreateFlag(9100)));
                ReviewSession.Refresh();
            });
            AddUntilStep("read", () => ReviewSession.List?.Reviews.Any(r => r.Id == 600) == true && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            AddAssert("placing starts", () => ReviewSession.StartPlacing());

            AddUntilStep("their flag is on its row", () => rowOf(0).MarkerFor(9100) != null);
            AddStep("open it", () =>
            {
                InputManager.MoveMouseTo(rowOf(0).MarkerFor(9100)!);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it opens for editing, offering Withdraw", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null
                                                                          && popover.State.Value == Visibility.Visible && popover.EditsSentFlag
                                                                          && popover.WithdrawButton.IsPresent);

            AddStep("withdraw", () => popover.WithdrawButton.TriggerClick());
            AddUntilStep("sent", () => server.RequestsOf<WithdrawMapReviewFlagRequest>().Count(), () => Is.EqualTo(1));
            AddUntilStep("the popover closes as the flag goes", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddAssert("the marker is gone", () => rowOf(0).MarkerFor(9100), () => Is.Null);
        }

        [Test]
        public void TestLockClosesATapPassAndUnlockGivesEditingBack()
        {
            int revision = 0;
            string before = string.Empty;

            AddStep("note the map", () =>
            {
                revision = EditorLineSnapshot.For(EditorBeatmap).Revision;
                before = snapshot();
            });

            AddStep("select the first line", () => state().SelectLine(lineAt(0)));
            AddUntilStep("first line active", () => state().ActiveLine.Value, () => Is.SameAs(lineAt(0)));

            AddStep("start tap timing", () => compose().ToggleTapTiming());
            AddUntilStep("a tap pass is running", () => compose().TapTiming.Active);
            AddStep("tap a word in", () => InputManager.Key(Key.Space));
            AddAssert("it is recorded", () => state().TapSession?.TappedCount, () => Is.GreaterThan(0));

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("the tap pass is closed", () => !compose().TapTiming.Active);
            AddAssert("and nothing it recorded was kept", snapshot, () => Is.EqualTo(before));
            AddAssert("the line snapshot never moved", () => EditorLineSnapshot.For(EditorBeatmap).Revision, () => Is.EqualTo(revision));
            AddAssert("nothing unsaved", () => !Editor.HasUnsavedChanges);

            AddStep("copy the line", () => compose().Copy());
            AddAssert("which can't be pasted while locked", () => !compose().CanPaste.Value);

            AddStep("stop placing", () => ReviewSession.StopPlacing());
            AddUntilStep("editable again", () => !state().ReadOnly.Value);
            AddAssert("the copied line can be pasted", () => compose().CanPaste.Value && compose().CanPasteTimings.Value);

            AddStep("press M on the first line", () =>
            {
                state().SelectLine(lineAt(0));
                InputManager.Key(Key.M);
            });
            AddUntilStep("it merges with the next", () => TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Count, () => Is.EqualTo(2));

            typeIntoRow(1, "edited text");
            AddUntilStep("the row's edit is kept", () => lineAt(1).Line.RawText, () => Is.EqualTo("edited text"));

            AddStep("click the detail panel's add line", () =>
            {
                InputManager.MoveMouseTo(detailButton("add line"));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("a line is added", () => TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Count, () => Is.EqualTo(3));
        }

        [Test]
        public void TestWithdrawIsOnlyOfferedWhileTheFlagIsOpen()
        {
            ReviewFlagPopover popover = null!;

            AddStep("have an earlier submission of their own, already answered", () =>
            {
                server.List.Reviews.Add(ReviewTestSetup.CreateReview(600, DummyAPIAccess.DUMMY_USER_ID,
                    ReviewTestSetup.CreateFlag(9100, status: MapReviewWire.STATUS_FIXED)));
                ReviewSession.Refresh();
            });
            AddUntilStep("read", () => ReviewSession.List?.Reviews.Any(r => r.Id == 600) == true && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddStep("show answered flags", () => ReviewSession.ShowAnswered.Value = true);

            AddUntilStep("their flag is on its row", () => rowOf(0).MarkerFor(9100) != null);
            AddStep("open it", () =>
            {
                InputManager.MoveMouseTo(rowOf(0).MarkerFor(9100)!);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it opens", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible && !popover.IsEditor);
            AddAssert("with nothing to withdraw", () => !popover.WithdrawButton.IsPresent);

            // Decision 11: answering a flag is the owner's alone, and a reviewer never reopens one.
            AddAssert("and nothing to answer or reopen", () => !popover.ReopenButton.IsPresent && !popover.FixedButton.IsPresent && !popover.WontFixButton.IsPresent);
            AddAssert("but it can be copied", () => popover.CopyButton.IsPresent);
        }

        [Test]
        public void TestTheirOwnOpenSentFlagOpensTheEditorAndSaveSendsTheChange()
        {
            ReviewFlagPopover popover = null!;

            AddStep("have an earlier submission of their own", () =>
            {
                server.List.Reviews.Add(ReviewTestSetup.CreateReview(600, DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.CreateFlag(9100)));
                ReviewSession.Refresh();
            });
            AddUntilStep("read", () => ReviewSession.List?.Reviews.Any(r => r.Id == 600) == true && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            AddAssert("placing starts", () => ReviewSession.StartPlacing());

            AddUntilStep("their flag is on its row", () => rowOf(0).MarkerFor(9100) != null);
            AddStep("open it", () =>
            {
                InputManager.MoveMouseTo(rowOf(0).MarkerFor(9100)!);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it opens for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                       && popover.IsEditor && popover.EditsSentFlag);
            AddAssert("filled in as it was sent", () => popover.Kind.Value == ReviewFlagKind.Early && popover.Severity.Value == ReviewFlagSeverity.MustFix
                                                        && popover.DetailBox.Text == ReviewFlagText.FormatTime(1100));
            AddAssert("with Save, Withdraw and Copy", () => buttonTexts(popover), () => Is.EqualTo(new[] { "Save", "Withdraw", "Copy" }));

            AddStep("make it a suggestion of how it splits, and save", () =>
            {
                popover.KindButton(ReviewFlagKind.Subdivisions).TriggerClick();
                popover.SuggestionButton.TriggerClick();
                popover.DetailBox.Text = "hel|lo";
                popover.CommitButton.TriggerClick();
            });
            AddUntilStep("the change is sent", () => server.RequestsOf<EditMapReviewFlagRequest>().SingleOrDefault()?.FlagId, () => Is.EqualTo(9100));
            AddAssert("saying only what changed", () => JObject.Parse(server.RequestsOf<EditMapReviewFlagRequest>().Single().Body).ToString(Newtonsoft.Json.Formatting.None),
                () => Is.EqualTo(@"{""kind"":""subdivisions"",""severity"":""suggestion"",""target_split"":""hel|lo""}"));
            AddUntilStep("the popover closes", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddUntilStep("the flag reads as changed, in its place", () => flag(9100) is APIMapReviewFlag f && f.Kind == MapReviewWire.KIND_SUBDIVISIONS
                                                                       && f.Severity == MapReviewWire.SEVERITY_SUGGESTION && f.TargetSplit == "hel|lo"
                                                                       && f.TargetMs == null && f.Part == MapReviewWire.PART_WHOLE && f.UnitIndex == 0);
        }

        [Test]
        public void TestAChangeToASentFlagThatFailsToSaveKeepsWhatWasTyped()
        {
            const string comment = "He holds this one until the drums come in.";

            ReviewFlagPopover popover = null!;

            AddStep("have an earlier submission of their own", () =>
            {
                server.List.Reviews.Add(ReviewTestSetup.CreateReview(600, DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.CreateFlag(9100), ReviewTestSetup.CreateFlag(9101), ReviewTestSetup.CreateFlag(9102)));
                ReviewSession.Refresh();
            });
            AddUntilStep("read", () => ReviewSession.List?.Reviews.Any(r => r.Id == 600) == true && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            AddAssert("placing starts", () => ReviewSession.StartPlacing());

            open(9100);
            AddStep("the connection is down", () => server.Refuse = r => r is EditMapReviewFlagRequest ? new WebException("timed out", WebExceptionStatus.Timeout) : null);
            AddStep("write a comment and save", () =>
            {
                popover.KindButton(ReviewFlagKind.Other).TriggerClick();
                popover.DetailBox.Text = comment;
                popover.CommitButton.TriggerClick();
            });
            staysWithTheComment();
            AddUntilStep("and can be saved again", () => popover.CommitButton.Enabled.Value);

            AddStep("the connection is back, the answer on its way", () =>
            {
                server.Refuse = null;
                server.HoldWrites = true;
                popover.CommitButton.TriggerClick();
            });
            staysWithTheComment();
            AddStep("saved", () =>
            {
                server.HoldWrites = false;
                server.ReleaseHeld();
            });
            AddUntilStep("the popover closes", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddAssert("the flag says it", () => flag(9100).Text, () => Is.EqualTo(comment));

            // Withdrawn after all: the popover goes with the flag.
            open(9102);
            AddStep("a change fails to save", () =>
            {
                server.Refuse = r => r is EditMapReviewFlagRequest ? new WebException("timed out", WebExceptionStatus.Timeout) : null;
                popover.KindButton(ReviewFlagKind.Other).TriggerClick();
                popover.DetailBox.Text = comment;
                popover.CommitButton.TriggerClick();
            });
            staysWithTheComment();
            AddUntilStep("the flag can be withdrawn", () => popover.WithdrawButton.Enabled.Value);
            AddStep("withdraw it", () => popover.WithdrawButton.TriggerClick());
            AddUntilStep("the flag is gone", () => ReviewSession.VisibleFlags.All(f => f.Id != 9102));
            AddUntilStep("the popover closes", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));

            // Answered by the owner while the comment was being written: it can't be saved, but it can be copied.
            open(9101);
            AddStep("the owner answers it", () =>
            {
                server.List.Reviews.Single(r => r.Id == 600).Flags.Single(f => f.Id == 9101).Status = MapReviewWire.STATUS_FIXED;
                server.Refuse = r => r is EditMapReviewFlagRequest ? ReviewTestSetup.Refusal(HttpStatusCode.Conflict, "This flag was answered.") : null;
            });
            AddStep("write a comment and save", () =>
            {
                popover.KindButton(ReviewFlagKind.Other).TriggerClick();
                popover.DetailBox.Text = comment;
                popover.CommitButton.TriggerClick();
            });
            AddUntilStep("the listing has the answer", () => ReviewSession.VisibleFlags.All(f => f.Id != 9101));
            staysWithTheComment();
            AddAssert("with nothing to save it to", () => !popover.CommitButton.Enabled.Value && !popover.WithdrawButton.Enabled.Value);

            AddStep("stop placing", () => ReviewSession.StopPlacing());
            AddUntilStep("the popover closes", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));

            void open(long id)
            {
                AddStep("open a sent flag", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(id), rowOf(0)));
                AddUntilStep("it opens for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                           && popover.EditsSentFlag && popover.Target.Key == id);
            }

            void staysWithTheComment()
            {
                AddWaitStep("let it settle", 3);
                AddAssert("the popover is open with the comment", () => popover.State.Value == Visibility.Visible && popover.DetailBox.Text == comment);
            }
        }

        [Test]
        public void TestASentFlagOnAWordsEdgeOffersOnlyTheKindsItsPlaceTakes()
        {
            ReviewFlagPopover popover = null!;

            AddStep("have an earlier submission of their own, on the end of \"hello\"", () =>
            {
                var sent = ReviewTestSetup.CreateFlag(9100);
                sent.Part = MapReviewWire.PART_END;
                sent.AnchorMs = 1900;
                server.List.Reviews.Add(ReviewTestSetup.CreateReview(600, DummyAPIAccess.DUMMY_USER_ID, sent));
                ReviewSession.Refresh();
            });
            AddUntilStep("read", () => ReviewSession.List?.Reviews.Any(r => r.Id == 600) == true && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            AddAssert("placing starts", () => ReviewSession.StartPlacing());

            AddStep("open it", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(9100), rowOf(0)));
            AddUntilStep("it opens for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                       && popover.EditsSentFlag);
            AddAssert("too early and too late only", () => popover.KindButton(ReviewFlagKind.Early).IsPresent && popover.KindButton(ReviewFlagKind.Late).IsPresent
                                                           && !popover.KindButton(ReviewFlagKind.Subdivisions).IsPresent
                                                           && !popover.KindButton(ReviewFlagKind.Other).IsPresent);
            AddStep("make it too late", () => popover.KindButton(ReviewFlagKind.Late).TriggerClick());
            AddAssert("still on the word's end", () => popover.BuildFlag(out _) is APIMapReviewFlag f && f.Part == MapReviewWire.PART_END && f.AnchorMs == 1900);
        }

        [Test]
        public void TestACopiedFlagPastesOntoANewSpotWhereItFits()
        {
            ReviewFlagPopover popover = null!;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            copySplitFlagFromSecondLine();

            AddStep("flag the third line's \"line\"", () => compose().LineList.PopoverAnchor.Open(
                ReviewFlagTarget.ForNew(ReviewAnchors.CaptureWord(lyricLines(), 2, 1, ReviewFlagPart.Whole)), rowOf(2)));
            AddUntilStep("popover open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                               && popover.Target.IsNew);
            AddAssert("with Add, Cancel and Paste", () => buttonTexts(popover), () => Is.EqualTo(new[] { "Add", "Cancel", "Paste" }));
            AddAssert("Paste is offered", () => popover.PasteButton.IsPresent);

            AddStep("paste", () => popover.PasteButton.TriggerClick());
            AddUntilStep("it is added at once", () => ReviewSession.UnsentCount, () => Is.EqualTo(2));
            AddAssert("carrying kind, severity and split", () => ReviewSession.VisibleFlags.Single(f => f.IsDraft && f.LineIndex == 2) is APIMapReviewFlag f
                                                                 && f.Kind == MapReviewWire.KIND_SUBDIVISIONS && f.Severity == MapReviewWire.SEVERITY_SUGGESTION
                                                                 && f.TargetSplit == "li|ne" && f.UnitIndex == 1);
            AddUntilStep("and the popover closes", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));

            removeUnsentFlags();
        }

        [Test]
        public void TestASplitThatDoesNotFitIsLeftOutAndThePopoverStaysOpen()
        {
            ReviewFlagPopover popover = null!;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            copySplitFlagFromSecondLine();

            AddStep("flag \"third\"", () => compose().LineList.PopoverAnchor.Open(
                ReviewFlagTarget.ForNew(ReviewAnchors.CaptureWord(lyricLines(), 2, 0, ReviewFlagPart.Whole)), rowOf(2)));
            AddUntilStep("popover open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                               && popover.Target.IsNew);

            AddStep("paste", () => popover.PasteButton.TriggerClick());
            AddAssert("what fits is filled in", () => popover.Kind.Value == ReviewFlagKind.Subdivisions && popover.Severity.Value == ReviewFlagSeverity.Suggestion);
            AddAssert("the split is left out", () => popover.DetailBox.Text, () => Is.EqualTo("third"));
            AddAssert("nothing is added", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));
            AddAssert("the popover stays open to be finished", () => popover.State.Value, () => Is.EqualTo(Visibility.Visible));

            removeUnsentFlags();
        }

        [Test]
        public void TestThePasteKeyPastesAFlagOnlyWhileAFlagIsTheLatestCopy()
        {
            ReviewFlagPopover popover = null!;
            string copied = string.Empty;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            copySplitFlagFromSecondLine(withKey: true);
            AddStep("note the copy", () => copied = Editor.Clipboard.Content.Value);

            AddStep("flag the third line's \"line\"", () => compose().LineList.PopoverAnchor.Open(
                ReviewFlagTarget.ForNew(ReviewAnchors.CaptureWord(lyricLines(), 2, 1, ReviewFlagPart.Whole)), rowOf(2)));
            AddUntilStep("popover open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                               && popover.Target.IsNew);

            AddStep("copy lines after the flag", () => Editor.Clipboard.Content.Value = LyricTimingClipboard.Serialize(TypeBeatEditorOperations.CopyLineTimings(new[] { lineAt(0) })));
            AddAssert("Paste is not offered", () => !popover.PasteButton.IsPresent);
            AddStep("press the paste key", () => pressControl(Key.V));
            AddAssert("no flag is pasted", () => ReviewSession.UnsentCount == 1 && popover.Kind.Value == ReviewFlagKind.Unknown);

            AddStep("copy the flag again", () => Editor.Clipboard.Content.Value = copied);
            AddAssert("Paste is offered", () => popover.PasteButton.IsPresent);
            AddStep("press the paste key", () => pressControl(Key.V));
            AddUntilStep("the flag is pasted", () => ReviewSession.UnsentCount, () => Is.EqualTo(2));

            removeUnsentFlags();
        }

        [Test]
        public void TestAFocusedDetailBoxKeepsThePasteKey()
        {
            ReviewFlagPopover popover = null!;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            copySplitFlagFromSecondLine();

            AddStep("flag the third line's \"line\"", () => compose().LineList.PopoverAnchor.Open(
                ReviewFlagTarget.ForNew(ReviewAnchors.CaptureWord(lyricLines(), 2, 1, ReviewFlagPart.Whole)), rowOf(2)));
            AddUntilStep("popover open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                               && popover.Target.IsNew);
            AddStep("pick other, which takes a note", () => popover.KindButton(ReviewFlagKind.Other).TriggerClick());
            AddStep("focus the note box", () =>
            {
                InputManager.MoveMouseTo(popover.DetailBox);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it has focus", () => popover.DetailBox.HasFocus);

            AddStep("press the paste key", () =>
            {
                osClipboard.SetText("a note");
                pressControl(Key.V);
            });
            AddAssert("the text is pasted", () => popover.DetailBox.Text, () => Is.EqualTo("a note"));
            AddAssert("the flag is not pasted", () => ReviewSession.UnsentCount == 1 && popover.Kind.Value == ReviewFlagKind.Other);
            AddAssert("the popover is still open", () => popover.State.Value, () => Is.EqualTo(Visibility.Visible));

            removeUnsentFlags();
        }

        /// <summary>
        /// Keeps an unsent "li|ne" split suggestion on the second line's "line", opens it and copies it, with Copy or with
        /// the copy key, then closes it.
        /// </summary>
        /// <summary>
        /// A time it should be at, pasted onto another word, keeps its distance from the flagged spot: copied off a word
        /// starting at 4000 with 4100, it reads 6100 on a word starting at 6000. Pasted as written it pointed back into the
        /// first word, and the pasted flag's "should be at" line was drawn there, nowhere near the flag.
        /// </summary>
        [Test]
        public void TestAPastedTimeKeepsItsDistanceFromTheFlaggedSpot()
        {
            long key = 0;
            ReviewFlagPopover popover = null!;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddStep("keep an unsent too early on the start of the second line's \"line\", should be at 4100", () =>
            {
                var draft = ReviewAnchors.CaptureWord(lyricLines(), 1, 1, ReviewFlagPart.Start);
                draft.Kind = MapReviewWire.KIND_EARLY;
                draft.Severity = MapReviewWire.SEVERITY_MUST_FIX;
                draft.TargetMs = 4100;
                key = ReviewSession.AddDraft(draft);
            });
            AddStep("open it", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(key), rowOf(1)));
            AddUntilStep("open for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                   && popover.IsEditor && !popover.Target.IsNew);
            AddStep("copy it", () => popover.CopyButton.TriggerClick());
            AddStep("close it", () => popover.Hide());

            AddStep("flag the start of the third line's \"line\"", () => compose().LineList.PopoverAnchor.Open(
                ReviewFlagTarget.ForNew(ReviewAnchors.CaptureWord(lyricLines(), 2, 1, ReviewFlagPart.Start)), rowOf(2)));
            AddUntilStep("popover open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                               && popover.Target.IsNew);
            AddStep("paste", () => popover.PasteButton.TriggerClick());

            AddUntilStep("it is added at once", () => ReviewSession.UnsentCount, () => Is.EqualTo(2));
            AddAssert("should be at 100 ms after its own start", () => ReviewSession.VisibleFlags.Single(f => f.IsDraft && f.LineIndex == 2).TargetMs, () => Is.EqualTo(6100));
            AddAssert("the flag it was copied from keeps its time", () => ReviewSession.VisibleFlags.Single(f => f.IsDraft && f.LineIndex == 1).TargetMs, () => Is.EqualTo(4100));

            removeUnsentFlags();
        }

        private void copySplitFlagFromSecondLine(bool withKey = false)
        {
            long key = 0;
            ReviewFlagPopover popover = null!;

            AddStep("keep an unsent split suggestion on the second line's \"line\"", () =>
            {
                var draft = ReviewAnchors.CaptureWord(lyricLines(), 1, 1, ReviewFlagPart.Whole);
                draft.Kind = MapReviewWire.KIND_SUBDIVISIONS;
                draft.Severity = MapReviewWire.SEVERITY_SUGGESTION;
                draft.TargetSplit = "li|ne";
                key = ReviewSession.AddDraft(draft);
            });
            AddStep("open it", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(key), rowOf(1)));
            AddUntilStep("open for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                   && popover.IsEditor && !popover.Target.IsNew);
            AddAssert("with Save, Remove and Copy", () => buttonTexts(popover), () => Is.EqualTo(new[] { "Save", "Remove", "Copy" }));

            if (withKey)
                AddStep("press the copy key", () => pressControl(Key.C));
            else
                AddStep("copy it", () => popover.CopyButton.TriggerClick());

            AddAssert("the clipboard holds the flag", () => ReviewFlagClipboard.TryParse(Editor.Clipboard.Content.Value) is ReviewFlagClipboard.FlagPayload copied
                                                            && copied.Kind == MapReviewWire.KIND_SUBDIVISIONS && copied.TargetSplit == "li|ne");
            AddStep("close it", () => compose().LineList.PopoverAnchor.Close());
            AddUntilStep("closed", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));
        }

        /// <summary>Unsent flags are kept on disk, so the next test would start with them.</summary>
        private void removeUnsentFlags() => AddStep("remove the unsent flags", () =>
        {
            foreach (var draft in ReviewSession.VisibleFlags.Where(f => f.IsDraft).ToList())
                ReviewSession.RemoveDraft(draft.Key);
        });

        private static string[] buttonTexts(ReviewFlagPopover popover) => popover.ChildrenOfType<RoundedButton>().Select(b => b.Text.ToString()).ToArray();

        [Resolved]
        private osu.Framework.Platform.Clipboard osClipboard { get; set; } = null!;

        private void pressControl(Key key)
        {
            InputManager.PressKey(Key.ControlLeft);
            InputManager.Key(key);
            InputManager.ReleaseKey(Key.ControlLeft);
        }

        [Test]
        public void TestAnUnsentFlagGoesBackOntoWhatWasPicked()
        {
            ReviewFlagPopover popover = null!;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddStep("flag the end of the first word", () => compose().LineList.PopoverAnchor.Open(
                ReviewFlagTarget.ForNew(ReviewAnchors.CaptureWord(lyricLines(), 0, 0, ReviewFlagPart.End)), rowOf(0)));
            AddUntilStep("popover open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible);
            AddStep("as other, which takes the whole word", () =>
            {
                popover.KindButton(ReviewFlagKind.Other).TriggerClick();
                popover.CommitButton.TriggerClick();
            });
            AddUntilStep("kept on the whole word", () => ReviewSession.VisibleFlags.SingleOrDefault()?.Part, () => Is.EqualTo(MapReviewWire.PART_WHOLE));

            AddStep("open it again", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(ReviewSession.VisibleFlags.Single().Key), rowOf(0)));
            AddUntilStep("open for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible && popover.IsEditor);
            AddStep("make it too late", () => popover.KindButton(ReviewFlagKind.Late).TriggerClick());
            AddAssert("it goes back onto the word's end", () => popover.BuildFlag(out _) is APIMapReviewFlag flag
                                                                && flag.Part == MapReviewWire.PART_END && flag.AnchorMs == 1900);

            // Unsent flags are kept on disk, so the next test would start with this one.
            AddStep("remove it", () => popover.RemoveButton.TriggerClick());
            AddUntilStep("gone", () => ReviewSession.UnsentCount, () => Is.Zero);
        }

        [Test]
        public void TestARefusalClearsAndASplitLeftAsTheWordIsSaysNothing()
        {
            ReviewFlagPopover popover = null!;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddStep("flag the first word", () => compose().LineList.PopoverAnchor.Open(
                ReviewFlagTarget.ForNew(ReviewAnchors.CaptureWord(lyricLines(), 0, 0, ReviewFlagPart.Whole)), rowOf(0)));
            AddUntilStep("popover open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible);

            AddStep("try to add it with no kind", () => popover.CommitButton.TriggerClick());
            AddAssert("refused with a reason", () => popover.MessageText, () => Is.Not.Empty);

            AddStep("pick too early", () => popover.KindButton(ReviewFlagKind.Early).TriggerClick());
            AddAssert("the reason goes with the kind it was about", () => popover.MessageText, () => Is.Empty);

            AddStep("add it with a comment too long to keep", () =>
            {
                popover.DetailBox.Text = new string('x', 501);
                popover.CommitButton.TriggerClick();
            });
            AddAssert("refused with a reason", () => popover.MessageText, () => Is.Not.Empty);
            AddStep("write a comment with a time in it", () => popover.DetailBox.Text = "should be at 00:01:100.");
            AddAssert("the reason goes with the text it was about", () => popover.MessageText, () => Is.Empty);
            AddAssert("kept as the comment, with its time read out", () =>
                popover.BuildFlag(out _) is APIMapReviewFlag f && f.Text == "should be at 00:01:100." && f.TargetMs == 1100);
            AddStep("a comment with no time", () => popover.DetailBox.Text = "a little soon");
            AddAssert("kept, with no time", () => popover.BuildFlag(out _) is APIMapReviewFlag f && f.Text == "a little soon" && f.TargetMs == null);
            AddStep("a time on its own", () => popover.DetailBox.Text = "00:01:100");
            AddAssert("is only the time", () => popover.BuildFlag(out _) is APIMapReviewFlag f && f.Text == null && f.TargetMs == 1100);

            AddStep("pick subdivisions", () => popover.KindButton(ReviewFlagKind.Subdivisions).TriggerClick());
            AddAssert("the box holds the word as it is", () => popover.DetailInput == ReviewDetailInput.Split && popover.DetailBox.Text == "hello");
            AddAssert("which is not sent as how it should split", () => popover.BuildFlag(out _)?.TargetSplit, () => Is.Null);

            AddStep("say how it should split", () => popover.DetailBox.Text = "hel|lo");
            AddAssert("which is", () => popover.BuildFlag(out _)?.TargetSplit, () => Is.EqualTo("hel|lo"));
            AddStep("say how many pieces instead", () => popover.DetailBox.Text = "3");
            AddAssert("which is a count, not a split", () => popover.BuildFlag(out _) is APIMapReviewFlag f && f.TargetCount == 3 && f.TargetSplit == null);
        }

        [TestCase("24")]
        [TestCase("1999")]
        public void TestASubdivisionFlagOnANumberAsksForNoCount(string word)
        {
            ReviewFlagPopover popover = null!;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddStep($"flag \"{word}\"", () =>
            {
                var place = ReviewAnchors.CaptureWord(lyricLines(), 0, 0, ReviewFlagPart.Whole);
                place.WordText = word;
                compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForNew(place), rowOf(0));
            });
            AddUntilStep("popover open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible);
            AddStep("pick subdivisions", () => popover.KindButton(ReviewFlagKind.Subdivisions).TriggerClick());
            AddAssert("the box holds the word as it is", () => popover.DetailBox.Text, () => Is.EqualTo(word));
            AddAssert("which says nothing", () => popover.BuildFlag(out _) is APIMapReviewFlag f && f.TargetSplit == null && f.TargetCount == null);

            AddStep("say how many pieces", () => popover.DetailBox.Text = "3");
            AddAssert("which is a count", () => popover.BuildFlag(out _)?.TargetCount, () => Is.EqualTo(3));
        }

        [Test]
        public void TestASubdivisionFlagStartsFromTheWordsSubdivisions()
        {
            ReviewFlagPopover popover = null!;
            string shown = string.Empty;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddAssert("the line list shows the word cut", () =>
            {
                shown = TypeBeatEditorOperations.PipeDisplayText(lyricLines()[1]).Split(' ')[0];
                return shown.Replace("|", string.Empty) == "second" && shown.Contains('|');
            });

            AddStep("flag that word", () => compose().LineList.PopoverAnchor.Open(
                ReviewFlagTarget.ForNew(ReviewAnchors.CaptureWord(lyricLines(), 1, 0, ReviewFlagPart.Whole)), rowOf(1)));
            AddUntilStep("popover open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible);
            AddStep("pick subdivisions", () => popover.KindButton(ReviewFlagKind.Subdivisions).TriggerClick());
            AddAssert("the box holds the same cuts", () => popover.DetailBox.Text, () => Is.EqualTo(shown));
            AddAssert("which say nothing until changed", () => popover.BuildFlag(out _) is APIMapReviewFlag f && f.TargetSplit == null && f.TargetCount == null);

            AddStep("take the cut out", () => popover.DetailBox.Text = "second");
            AddAssert("which asks for the word whole", () => popover.BuildFlag(out _)?.TargetSplit, () => Is.EqualTo("second"));
        }

        [Test]
        public void TestTheEditorsTimestampFillsTheDetailBox()
        {
            ReviewFlagPopover popover = null!;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddStep("flag the first word too early", () => compose().LineList.PopoverAnchor.Open(
                ReviewFlagTarget.ForNew(ReviewAnchors.CaptureWord(lyricLines(), 0, 0, ReviewFlagPart.Whole)), rowOf(0)));
            AddUntilStep("popover open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible);
            AddStep("pick too early", () => popover.KindButton(ReviewFlagKind.Early).TriggerClick());

            AddStep("put the clock at 1234", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(1234);
            });
            clickTimestamp();
            AddUntilStep("the box takes the time", () => popover.DetailBox.Text, () => Is.EqualTo(ReviewFlagText.FormatTime(1234)));
            AddAssert("and the popover stays open", () => popover.State.Value == Visibility.Visible);
            AddAssert("the timestamp's own seek box did not open", () => timestampBox().Alpha, () => Is.Zero);

            AddStep("write a comment instead", () => popover.DetailBox.Text = "should start at");
            AddStep("put the clock at 1500", () => EditorClock.Seek(1500));
            clickTimestamp();
            AddUntilStep("the time is added to the comment", () => popover.DetailBox.Text, () => Is.EqualTo("should start at " + ReviewFlagText.FormatTime(1500)));
            AddAssert("which reads as that time", () => popover.BuildFlag(out _) is APIMapReviewFlag f && f.TargetMs == 1500);

            // How osu!'s modders write.
            AddStep("write the comment after a time", () => popover.DetailBox.Text = "00:01:234 - it drags");
            AddAssert("both are kept", () => popover.BuildFlag(out _) is APIMapReviewFlag f ? (f.Text, f.TargetMs) : default, () => Is.EqualTo(("00:01:234 - it drags", (double?)1234)));
            clickTimestamp();
            AddUntilStep("the clock's time does not replace the comment", () => popover.DetailBox.Text, () => Is.EqualTo("00:01:234 - it drags " + ReviewFlagText.FormatTime(1500)));

            AddStep("close the popover", () => compose().LineList.PopoverAnchor.Close());
            AddUntilStep("closed", () => popover.State.Value == Visibility.Hidden);
            clickTimestamp();
            AddUntilStep("with no popover the timestamp opens its seek box as always", () => timestampBox().Alpha, () => Is.EqualTo(1));
        }

        private void clickTimestamp() => AddStep("click the editor's timestamp", () =>
        {
            var timestamp = Editor.ChildrenOfType<TimeInfoContainer>().Single().ChildrenOfType<OsuClickableContainer>().First();
            InputManager.MoveMouseTo(timestamp);
            InputManager.Click(MouseButton.Left);
        });

        private OsuTextBox timestampBox() => Editor.ChildrenOfType<TimeInfoContainer>().Single().ChildrenOfType<OsuTextBox>().Single();

        [Test]
        public void TestAnUnsentBoundaryFlagKeepsItsTimeForASplit()
        {
            ReviewFlagPopover popover = null!;
            long key = 0;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddStep("keep a too early flag on a subdivision boundary, dragged to 00:01:500", () =>
            {
                var draft = ReviewAnchors.CaptureWord(lyricLines(), 0, 0, ReviewFlagPart.Whole);
                draft.Part = MapReviewWire.PART_BOUNDARY;
                draft.BoundaryIndex = 0;
                draft.AnchorMs = 1400;
                draft.Kind = MapReviewWire.KIND_EARLY;
                draft.Severity = MapReviewWire.SEVERITY_MUST_FIX;
                draft.TargetMs = 1500;
                key = ReviewSession.AddDraft(draft);
            });

            AddStep("open it", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(key), rowOf(0)));
            AddUntilStep("open for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible && popover.IsEditor);

            AddStep("make it a subdivision flag", () => popover.KindButton(ReviewFlagKind.Subdivisions).TriggerClick());
            AddAssert("the dragged time is still its detail", () => popover.DetailInput == ReviewDetailInput.Time && popover.DetailBox.Text == ReviewFlagText.FormatTime(1500));

            // Unsent flags are kept on disk, so the next test would start with this one.
            AddStep("remove it", () => popover.RemoveButton.TriggerClick());
            AddUntilStep("gone", () => ReviewSession.UnsentCount, () => Is.Zero);
        }

        [Test]
        public void TestACommentOnADraggedSubdivisionIsThereWhenItsFlagIsOpenedAgain()
        {
            const string comment = "cut after the vowel";

            ReviewFlagPopover popover = null!;
            long key = 0;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddStep("drag the cut of \"second\" to 00:03:500", () => compose().LineList.PopoverAnchor.Open(
                ReviewFlagTarget.ForNew(ReviewAnchors.CaptureWord(lyricLines(), 1, 0, ReviewFlagPart.Boundary, 0), 3500, ReviewFlagKind.Early), rowOf(1)));
            untilOpen();
            AddStep("say in words how it should be cut", () =>
            {
                popover.KindButton(ReviewFlagKind.Subdivisions).TriggerClick();
                popover.DetailBox.Text = comment;
                popover.CommitButton.TriggerClick();
            });
            AddUntilStep("placed", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));
            AddStep("note the flag", () => key = ReviewSession.VisibleFlags.Single(f => f.IsDraft).Key);
            AddUntilStep("the popover closes", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));

            AddStep("open it again", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(key), rowOf(1)));
            untilOpen();
            AddAssert("the comment is in the box", () => popover.DetailBox.Text, () => Is.EqualTo(comment));

            AddStep("make it a suggestion and save", () =>
            {
                popover.SuggestionButton.TriggerClick();
                popover.CommitButton.TriggerClick();
            });
            AddAssert("the flag still says it", () => ReviewSession.VisibleFlags.Where(f => f.Key == key).Select(f => (f.Severity, f.Text)).Single(), () => Is.EqualTo((MapReviewWire.SEVERITY_SUGGESTION, comment)));

            removeUnsentFlags();

            void untilOpen() => AddUntilStep("open for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                                         && popover.IsEditor);
        }

        [Test]
        public void TestUndoAndRedoStepThroughTheUnsentFlagsOnly()
        {
            const long sent = 9100;

            ReviewFlagPopover popover = null!;
            long first = 0;
            string sentAsEdited = string.Empty;
            string map = string.Empty;

            // What the unsent flags were after each step, the first entry before any.
            string[] states = new string[6];

            AddStep("have an earlier submission of their own, on \"second\"", () =>
            {
                var flag = ReviewTestSetup.CreateFlag(sent);
                flag.LineIndex = 1;
                flag.LineText = "second line";
                flag.WordText = "second";
                flag.AnchorMs = 3000;
                flag.WordStartMs = 3000;
                flag.WordEndMs = 3900;
                flag.TargetMs = 3100;

                server.List.Reviews.Add(ReviewTestSetup.CreateReview(600, DummyAPIAccess.DUMMY_USER_ID, flag));
                ReviewSession.Refresh();
            });
            AddUntilStep("read", () => ReviewSession.List?.Reviews.Any(r => r.Id == 600) == true && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            AddStep("note the map", () => map = snapshot());
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddUntilStep("compose is read-only", () => state().ReadOnly.Value);
            AddAssert("nothing to undo or redo", () => menu(CommonStrings.Undo).Action.Disabled && menu(CommonStrings.Redo).Action.Disabled);
            AddStep("note no flags", () => states[0] = unsentFlags());

            // 1: place.
            AddStep("flag the start of \"hello\"", () => compose().LineList.PopoverAnchor.Open(
                ReviewFlagTarget.ForNew(ReviewAnchors.CaptureWord(lyricLines(), 0, 0, ReviewFlagPart.Start)), rowOf(0)));
            AddUntilStep("popover open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible);
            AddStep("too early, should start at 00:01:100", () =>
            {
                popover.KindButton(ReviewFlagKind.Early).TriggerClick();
                popover.DetailBox.Text = ReviewFlagText.FormatTime(1100);
                popover.CommitButton.TriggerClick();
            });
            AddUntilStep("kept", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));
            AddStep("note it", () =>
            {
                first = ReviewSession.VisibleFlags.Single(f => f.IsDraft).Key;
                states[1] = unsentFlags();
            });
            AddAssert("undo is on", () => !menu(CommonStrings.Undo).Action.Disabled && menu(CommonStrings.Redo).Action.Disabled);

            // 2: move, a drag across two spots that is one step.
            AddUntilStep("its flag stands on the start", () => strip().ReviewPinFor(first) != null);
            grabPin(() => first);
            dragPinTo(() => first, 1450);
            dragPinTo(() => first, 1900);
            AddStep("let go", () => InputManager.ReleaseButton(MouseButton.Left));
            AddUntilStep("moved to the end, now too late", () => ReviewSession.VisibleFlags.Single(f => f.Key == first) is APIMapReviewFlag f
                                                                  && f.Part == MapReviewWire.PART_END && f.Kind == MapReviewWire.KIND_LATE);
            AddStep("note it", () => states[2] = unsentFlags());

            // 3: edit kind, severity and detail.
            AddStep("open it", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(first), rowOf(0)));
            AddUntilStep("open for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                   && popover.IsEditor && !popover.Target.IsNew);
            AddStep("make it a written suggestion", () =>
            {
                popover.KindButton(ReviewFlagKind.Other).TriggerClick();
                popover.SuggestionButton.TriggerClick();
                popover.DetailBox.Text = "say it again";
                popover.CommitButton.TriggerClick();
            });
            AddUntilStep("saved", () => ReviewSession.VisibleFlags.Single(f => f.Key == first).Kind, () => Is.EqualTo(MapReviewWire.KIND_OTHER));
            AddStep("note it", () => states[3] = unsentFlags());

            // 4: paste.
            AddStep("open it", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(first), rowOf(0)));
            AddUntilStep("open for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                   && popover.IsEditor && !popover.Target.IsNew);
            AddStep("copy it and close", () =>
            {
                popover.CopyButton.TriggerClick();
                compose().LineList.PopoverAnchor.Close();
            });
            AddStep("flag \"third\"", () => compose().LineList.PopoverAnchor.Open(
                ReviewFlagTarget.ForNew(ReviewAnchors.CaptureWord(lyricLines(), 2, 0, ReviewFlagPart.Whole)), rowOf(2)));
            AddUntilStep("popover open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                               && popover.Target.IsNew && popover.PasteButton.IsPresent);
            AddStep("paste", () => popover.PasteButton.TriggerClick());
            AddUntilStep("pasted", () => ReviewSession.UnsentCount, () => Is.EqualTo(2));
            AddStep("note it", () => states[4] = unsentFlags());

            // 5: delete.
            AddStep("open the first", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(first), rowOf(0)));
            AddUntilStep("open for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                   && popover.IsEditor && !popover.Target.IsNew);
            AddStep("remove it", () => popover.RemoveButton.TriggerClick());
            AddUntilStep("removed", () => ReviewSession.UnsentCount, () => Is.EqualTo(1));
            AddStep("note it", () => states[5] = unsentFlags());

            AddAssert("every step changed something", () => states.Distinct().Count(), () => Is.EqualTo(6));

            // A change to the sent flag is the server's and is never undone.
            AddStep("change the sent flag", () =>
            {
                var edited = flag(sent).Clone();
                edited.Severity = MapReviewWire.SEVERITY_SUGGESTION;
                ReviewSession.EditSent(sent, edited);
            });
            AddUntilStep("changed", () => flag(sent).Severity, () => Is.EqualTo(MapReviewWire.SEVERITY_SUGGESTION));
            AddStep("note it", () => sentAsEdited = describe(flag(sent)));

            for (int i = 4; i >= 0; i--)
            {
                int step = i;

                AddStep("press undo", () => pressControl(Key.Z));
                expectUnsent(() => states[step], $"back to step {step}");
                AddAssert("the sent flag is as it was changed", () => describe(flag(sent)), () => Is.EqualTo(sentAsEdited));
            }

            AddAssert("nothing more to undo, all to redo", () => menu(CommonStrings.Undo).Action.Disabled && !menu(CommonStrings.Redo).Action.Disabled);
            AddStep("press undo once more", () => pressControl(Key.Z));
            AddAssert("still no flags", () => unsentFlags(), () => Is.EqualTo(states[0]));

            for (int i = 1; i <= 5; i++)
            {
                int step = i;

                // Both redo keys.
                if (step % 2 == 1)
                    AddStep("press ctrl+y", () => pressControl(Key.Y));
                else
                {
                    AddStep("press ctrl+shift+z", () =>
                    {
                        InputManager.PressKey(Key.ShiftLeft);
                        pressControl(Key.Z);
                        InputManager.ReleaseKey(Key.ShiftLeft);
                    });
                }

                expectUnsent(() => states[step], $"forward to step {step}");
            }

            AddAssert("nothing more to redo", () => !menu(CommonStrings.Undo).Action.Disabled && menu(CommonStrings.Redo).Action.Disabled);

            // An open popover holds the flag as it was, so a step that changes the flag closes it.
            AddStep("undo from the menu", () => menu(CommonStrings.Undo).Action.Value?.Invoke());
            expectUnsent(() => states[4], "back to step 4");
            AddStep("open the first", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(first), rowOf(0)));
            AddUntilStep("open for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                   && popover.IsEditor && !popover.Target.IsNew);
            AddStep("undo the paste from the menu", () => menu(CommonStrings.Undo).Action.Value?.Invoke());
            expectUnsent(() => states[3], "back to step 3");
            AddAssert("the popover stays open on the untouched flag", () => popover.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddStep("undo the edit from the menu", () => menu(CommonStrings.Undo).Action.Value?.Invoke());
            expectUnsent(() => states[2], "back to step 2");
            AddUntilStep("the popover closes", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));

            AddAssert("the sent flag was only ever edited once", () => server.RequestsOf<EditMapReviewFlagRequest>().Count() == 1
                                                                        && !server.RequestsOf<WithdrawMapReviewFlagRequest>().Any());
            AddAssert("the map is as it was", snapshot, () => Is.EqualTo(map));

            // Outside placing, Undo is the map's again and leaves the unsent flags alone.
            AddStep("stop placing", () => ReviewSession.StopPlacing());
            AddUntilStep("compose is editable", () => !state().ReadOnly.Value);
            typeIntoRow(1, "edited text");
            AddUntilStep("the map changed", snapshot, () => Is.Not.EqualTo(map));
            AddStep("press undo", () => InputManager.Keys(PlatformAction.Undo));
            AddUntilStep("the map is back", snapshot, () => Is.EqualTo(map));
            AddAssert("the unsent flags are untouched", () => onDisk(), () => Is.EqualTo(states[2]));
        }

        [Test]
        public void TestTheUndoKeysInAFocusedTextBoxLeaveTheFlagsAlone()
        {
            ReviewFlagPopover popover = null!;
            long first = 0;
            string before = string.Empty;

            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddStep("place two flags and undo the second", () =>
            {
                first = ReviewSession.AddDraft(ReviewTestSetup.CreateDraft());

                var note = ReviewAnchors.CaptureWord(lyricLines(), 2, 0, ReviewFlagPart.Whole);
                note.Kind = MapReviewWire.KIND_OTHER;
                note.Severity = MapReviewWire.SEVERITY_SUGGESTION;
                note.Text = "a note";
                ReviewSession.AddDraft(note);

                ReviewSession.UndoDraftChange();
            });
            AddAssert("one step to undo and one to redo", () => ReviewSession.UnsentCount == 1 && ReviewSession.CanUndoDrafts.Value && ReviewSession.CanRedoDrafts.Value);
            AddStep("note the flags", () => before = unsentFlags());

            AddStep("open the first", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(first), rowOf(0)));
            AddUntilStep("open for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                   && popover.IsEditor && !popover.Target.IsNew);
            AddStep("pick other, which takes a note", () => popover.KindButton(ReviewFlagKind.Other).TriggerClick());
            AddStep("focus the note box", () =>
            {
                InputManager.MoveMouseTo(popover.DetailBox);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it has focus", () => popover.DetailBox.HasFocus);
            AddStep("type into it", () => popover.DetailBox.Text = "typed");

            AddStep("press ctrl+z", () => pressControl(Key.Z));
            AddStep("press ctrl+y", () => pressControl(Key.Y));
            AddStep("press ctrl+shift+z", () =>
            {
                InputManager.PressKey(Key.ShiftLeft);
                pressControl(Key.Z);
                InputManager.ReleaseKey(Key.ShiftLeft);
            });

            AddAssert("the flags did not step", () => unsentFlags(), () => Is.EqualTo(before));
            AddAssert("both steps are still there", () => ReviewSession.CanUndoDrafts.Value && ReviewSession.CanRedoDrafts.Value);
            AddAssert("the popover is still open", () => popover.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddAssert("the box still has focus", () => popover.DetailBox.HasFocus);
        }

        [Test]
        public void TestEnterInTheDetailBoxSaves()
        {
            const long sent = 9100;

            ReviewFlagPopover popover = null!;
            long key = 0;
            double clock = 0;
            string map = string.Empty;

            AddStep("have an earlier submission of their own", () =>
            {
                server.List.Reviews.Add(ReviewTestSetup.CreateReview(600, DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.CreateFlag(sent)));
                ReviewSession.Refresh();
            });
            AddUntilStep("read", () => ReviewSession.List?.Reviews.Any(r => r.Id == 600) == true && ReviewSession.FetchState.Value == ReviewFetchState.Loaded);
            AddAssert("placing starts", () => ReviewSession.StartPlacing());
            AddStep("select the second line and note the playhead and the map", () =>
            {
                state().SelectLine(lineAt(1));
                clock = EditorClock.CurrentTime;
                map = snapshot();
            });

            // A new flag: Enter adds it.
            AddStep("flag \"third\"", () => compose().LineList.PopoverAnchor.Open(
                ReviewFlagTarget.ForNew(ReviewAnchors.CaptureWord(lyricLines(), 2, 0, ReviewFlagPart.Whole)), rowOf(2)));
            AddUntilStep("popover open", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                               && popover.Target.IsNew);
            AddStep("pick other, which takes a note", () => popover.KindButton(ReviewFlagKind.Other).TriggerClick());
            focusAndType(() => popover, "first note");
            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddUntilStep("added with what was typed", () => ReviewSession.VisibleFlags.SingleOrDefault(f => f.IsDraft)?.Text, () => Is.EqualTo("first note"));
            AddUntilStep("the popover closes", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddStep("note its key", () => key = ReviewSession.VisibleFlags.Single(f => f.IsDraft).Key);

            // An unsent flag: Enter saves it.
            AddStep("open it", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(key), rowOf(2)));
            AddUntilStep("open for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                   && popover.IsEditor && !popover.Target.IsNew);
            focusAndType(() => popover, "second note");
            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddUntilStep("saved with what was typed", () => ReviewSession.VisibleFlags.Single(f => f.Key == key).Text, () => Is.EqualTo("second note"));
            AddUntilStep("the popover closes", () => popover.State.Value, () => Is.EqualTo(Visibility.Hidden));

            AddAssert("the press went to the popover alone", () => EditorClock.CurrentTime == clock && state().SelectedLine.Value == lineAt(1) && snapshot() == map);
            AddAssert("two steps on the history, the edit and the add", () =>
                ReviewSession.UndoDraftChange() && ReviewSession.VisibleFlags.Single(f => f.Key == key).Text == "first note"
                                                && ReviewSession.UndoDraftChange() && ReviewSession.UnsentCount == 0
                                                && !ReviewSession.CanUndoDrafts.Value);

            // The player's own sent flag while a write is in flight: Save is off, and Enter does nothing.
            AddStep("hold writes", () => server.HoldWrites = true);
            AddStep("open their sent flag", () => compose().LineList.PopoverAnchor.Open(ReviewFlagTarget.ForFlag(sent), rowOf(0)));
            AddUntilStep("open for editing", () => (popover = compose().LineList.PopoverAnchor.Popover!) != null && popover.State.Value == Visibility.Visible
                                                   && popover.EditsSentFlag);
            AddStep("send a change to it and leave it in flight", () =>
            {
                var edited = flag(sent).Clone();
                edited.Severity = MapReviewWire.SEVERITY_SUGGESTION;
                ReviewSession.EditSent(sent, edited);
            });
            AddUntilStep("save is off", () => !popover.CommitButton.Enabled.Value);
            focusAndType(() => popover, ReviewFlagText.FormatTime(1200));
            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddAssert("the popover stays open", () => popover.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddAssert("nothing more was sent", () => server.RequestsOf<EditMapReviewFlagRequest>().Count(), () => Is.EqualTo(1));
        }

        private void focusAndType(Func<ReviewFlagPopover> popover, string text)
        {
            AddStep("focus the detail box", () =>
            {
                InputManager.MoveMouseTo(popover().DetailBox);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it has focus", () => popover().DetailBox.HasFocus);
            AddStep($"type \"{text}\"", () => popover().DetailBox.Text = text);
        }

        /// <summary>
        /// Waits for the unsent flags to read <paramref name="expected"/>, and checks the draft file says the same.
        /// </summary>
        private void expectUnsent(Func<string> expected, string what)
        {
            AddUntilStep(what, unsentFlags, () => Is.EqualTo(expected()));
            AddAssert("and so does the draft file", onDisk, () => Is.EqualTo(expected()));
        }

        private string unsentFlags() => string.Join("|", ReviewSession.VisibleFlags.Where(f => f.IsDraft).Select(describe));

        private string onDisk() => string.Join("|", new ReviewDraftStore(storage).Load(DummyAPIAccess.DUMMY_USER_ID, ReviewTestSetup.SET_ID)!.Value.Flags.Select(describe));

        private static string describe(APIMapReviewFlag f) =>
            $"{f.Key}:{f.Kind}/{f.Severity}/{f.Scope}/{f.Part}@{f.LineIndex}.{f.UnitIndex}/{f.AnchorMs}/{f.TargetMs}/{f.TargetCount}/{f.TargetSplit}/{f.Text}/{f.BeatmapId}";

        private IEnumerable<MenuItem> allMenuItems() => flatten(Editor.ChildrenOfType<EditorMenuBar>().Single().Items);

        private static IEnumerable<MenuItem> flatten(IEnumerable<MenuItem> items) => items.SelectMany(i => new[] { i }.Concat(flatten(i.Items)));

        private MenuItem menu(LocalisableString text) => allMenuItems().Single(i => i.Text.Value.ToString() == text.ToString());

        private void grabPin(Func<long> key) => AddStep("grab its flag", () =>
        {
            InputManager.MoveMouseTo(strip().ReviewPinFor(key())!);
            InputManager.PressButton(MouseButton.Left);
        });

        /// <summary>Drags the held pin of the flag with <paramref name="key"/> across to <paramref name="time"/>, keeping its height.</summary>
        private void dragPinTo(Func<long> key, double time) => AddStep($"drag it to {time}", () =>
        {
            float y = strip().ReviewPinFor(key())!.ScreenSpaceDrawQuad.Centre.Y;
            float x = strip().ToScreenSpace(new Vector2(strip().PositionOf(time), 0)).X;
            InputManager.MoveMouseTo(new Vector2(x, y));
        });

        /// <summary>
        /// Focuses a row's text box with a click, types into it once it has focus (focusing swaps in the line's editing
        /// text), and commits with Enter unless told not to.
        /// </summary>
        private void typeIntoRow(int index, string text, bool commit = true)
        {
            AddStep($"click row {index}'s text", () =>
            {
                InputManager.MoveMouseTo(rowOf(index).TextBox);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it has focus", () => rowOf(index).TextBox.HasFocus);
            AddStep($"type \"{text}\"", () => rowOf(index).TextBox.Text = text);
            AddAssert("the box holds it", () => rowOf(index).TextBox.Text, () => Is.EqualTo(text));

            if (commit)
                AddStep("commit", () => InputManager.Key(Key.Enter));
        }

        private APIMapReviewFlag flag(long id) => ReviewSession.VisibleFlags.Single(f => f.Id == id);

        private LyricComposeScreen compose() => Editor.ChildrenOfType<LyricComposeScreen>().Single();

        private LyricEditState state() => compose().EditState;

        private ReviewBanner banner() => compose().ReviewBanner;

        private LyricTimeline strip() => Editor.ChildrenOfType<LyricTimeline>().Single();

        private List<LyricLine> lyricLines() => TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(h => h.Line).ToList();

        private TypeBeatHitObject lineAt(int index) => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[index];

        private IEnumerable<LineListPanel.LineRow> rows() => Editor.ChildrenOfType<LineListPanel.LineRow>();

        private LineListPanel.LineRow rowOf(int index) => rows().Single(r => r.HitObject == lineAt(index));

        private Drawable detailButton(string text) =>
            Editor.ChildrenOfType<ActiveLineDetailPanel>().Single().ChildrenOfType<RoundedButton>().Single(b => b.Text.ToString() == text);

        /// <summary>
        /// Everything the lines are made of that an edit could touch.
        /// </summary>
        private string snapshot() => string.Join("|", EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>()
                                                                  .Select(h => $"{h.StartTime}:{h.Line.RawText}:{string.Join(",", h.Line.Units.Select(u => $"{u.Text}@{u.StartTime}-{u.EndTime}/{string.Join(";", u.SyllableBoundaries)}/{string.Join(";", u.Pauses)}"))}"));
    }
}

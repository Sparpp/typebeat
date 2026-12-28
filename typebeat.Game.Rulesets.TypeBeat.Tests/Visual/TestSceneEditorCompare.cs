// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osu.Framework.Utils;
using osuTK;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Edit.Compare;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Components.Menus;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;
using static typebeat.Game.Rulesets.TypeBeat.Tests.ReviewCopyTestPackages;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// View > Compare, on a set with an easier difficulty that has freestyle characters in place of some words and a word of its
    /// own: both are shown over one another and in the line list, what differs lit and nothing else, and neither can be edited,
    /// though the words of either can be flagged for a review.
    /// </summary>
    public partial class TestSceneEditorCompare : EditorTestScene
    {
        private const long easy_id = 5513;

        private static readonly string hard = Chart(HARD_ID, @"Hard", new[]
        {
            line(1000, 4000, word("green", 1000, 1500),
                new TimedUnit { Text = "apples", StartTime = 1500, EndTime = 2000, SyllableBoundaries = new[] { 1750.0 }, SyllableSplits = new[] { 2 }, Source = TimingSource.Explicit },
                word("grow", 2000, 2500), word("here", 2500, 3000)),
            line(4000, 7000, new[] { new BackingVocal("ooh", 4200, 4700, 0), new BackingVocal("aah", 4500, 5200, 1) },
                word("birds", 4000, 4500), word("sing", 4500, 5000), word("at", 5000, 5250), word("dawn", 5250, 6000)),
            line(7000, 10000, word("quiet", 7000, 7500), word("rivers", 7500, 8200), word("run", 8200, 9000)),
        });

        private static readonly string normal = Chart(NORMAL_ID, @"Normal", new[]
        {
            line(1000, 4000, word("green", 1000, 1500), word("&&&&", 1500, 2500), word("here", 2500, 3000)),
            line(4000, 6900, new[] { new BackingVocal("ooh", 4200, 4700, 0), new BackingVocal("aah", 4600, 5300, 1) },
                word("birds", 4000, 4500), word("sing", 4500, 5000), word("at", 5000, 5250), word("dusk", 5250, 6000)),
            line(6900, 10000, word("quiet", 7000, 7500), word("rivers", 7500, 8200), word("run", 8200, 9000)),
        });

        private static readonly string easy = Chart(easy_id, @"Easy", new[]
        {
            line(1000, 4000, word("&&&&", 1000, 3000)),
            line(4000, 7000, word("birds", 4000, 4500), word("sing", 4500, 5000), word("at", 5000, 5250), word("dawn", 5250, 6000)),
        });

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess database { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        private bool imported;

        protected override bool IsolateSavingFromDatabase => false;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            if (!imported)
            {
                ImportSet(storage, database, Media(seconds: 11).Concat(new[] { (@"hard.osu", Bytes(hard)), (@"normal.osu", Bytes(normal)), (@"easy.osu", Bytes(easy)) }),
                    (@"Hard", HARD_ID), (@"Normal", NORMAL_ID), (@"Easy", easy_id));
                imported = true;
            }

            return beatmaps.GetWorkingBeatmap(difficulty(HARD_ID));
        }

        public override void SetUpSteps()
        {
            AddStep("serve the map's reviews", () =>
            {
                var api = (DummyAPIAccess)API;
                api.SetState(APIState.Online);
                api.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"Local user" };

                var list = Listing(2, (HARD_ID, hard), (NORMAL_ID, normal), (easy_id, easy));

                foreach (var (beatmap, name) in list.Beatmaps.Zip(new[] { @"Hard", @"Normal", @"Easy" }))
                    beatmap.Version = name;

                new ReviewTestSetup { List = list }.Install(api);
                ReviewTestSetup.ClearReviewFiles(storage);

                imported = false;
            });

            base.SetUpSteps();

            AddUntilStep("compose loaded", () => Editor.ChildrenOfType<LyricComposeScreen>().SingleOrDefault()?.IsLoaded == true);
            AddStep("put the playhead among the lines", () =>
            {
                EditorClock.Stop();
                EditorClock.Seek(4000);
            });
        }

        [Test]
        public void TestWhatDiffersIsLitInBothRowsAndTheList()
        {
            AddAssert("the menu has the other difficulties", () => compareItems().Select(i => i.Text.Value.ToString()), () => Is.EquivalentTo(new[] { "Normal", "Easy" }));
            AddAssert("no bar yet", () => bar().DrawHeight, () => Is.Zero);
            compareWith(NORMAL_ID);
            AddAssert("ticked in the menu", () => compareItems().Where(i => i.State.Value).Select(i => i.BeatmapInfo.OnlineID), () => Is.EqualTo(new[] { (int)NORMAL_ID }));

            AddAssert("the bar has both names, the open one first", () => bar().ChildrenOfType<TruncatingSpriteText>().OrderBy(t => t.ScreenSpaceDrawQuad.TopLeft.X).Select(t => t.Text.ToString()),
                () => Is.EqualTo(new[] { "Hard", "Normal" }));

            assertLit("apples grow dawn", "&&&& dusk");
            AddAssert("nothing is left to edit on the strip", () => (strip().MainTrackAlpha, strip().BackingLaneAlpha), () => Is.EqualTo((0f, 0f)));
            AddAssert("one row over the other", () => quad(false, "green").Bottom < quad(true, "green").Top
                                                      && quad(false, "green").Top > strip().ScreenSpaceDrawQuad.TopLeft.Y && quad(true, "green").Bottom < strip().ScreenSpaceDrawQuad.BottomLeft.Y);
            AddAssert("aligned in time", () => Precision.AlmostEquals(quad(true, "green").Left, quad(false, "green").Left, 0.5f)
                                               && Precision.AlmostEquals(quad(true, "&&&&").Left, quad(false, "apples").Left, 0.5f)
                                               && Precision.AlmostEquals(quad(true, "&&&&").Right, quad(false, "grow").Right, 0.5f));

            assertListed(
                "Hard: green [ap|ples grow] here",
                "Normal: green [&&&&] here",
                "Hard: birds sing at [dawn]",
                "Normal: birds sing at [dusk]",
                "Hard: quiet rivers run");
            AddAssert("in place of the list to edit", () => Editor.ChildrenOfType<LineListPanel.LineRow>().Any(row => row.Parent!.Parent!.IsPresent && isOnScreen(row)), () => Is.False);

            AddStep("select a word all the same", () =>
            {
                state().SelectLine(EditorBeatmap.HitObjects.OfType<Objects.TypeBeatHitObject>().First());
                state().SelectUnit(0);
            });
            assertLit("apples grow dawn", "&&&& dusk");
        }

        [Test]
        public void TestHidingFreestyleSwapsLeavesTheOtherChangesToStepThrough()
        {
            compareWith(NORMAL_ID);
            AddStep("go to the start", () => EditorClock.Seek(0));

            step("Next change", 1500);
            step("Next change", 5250);
            AddUntilStep("which is in the middle of the strip", () => strip().TimeAt(strip().DrawWidth / 2), () => Is.EqualTo(5250).Within(1));
            step("Previous change", 1500);

            clickSwitch("Hide freestyle");
            AddStep("back among the lines", () => EditorClock.Seek(4000));
            assertLit("dawn", "dusk");
            assertListed(
                "Hard: green apples grow here",
                "Normal: green &&&& here",
                "Hard: birds sing at [dawn]",
                "Normal: birds sing at [dusk]",
                "Hard: quiet rivers run");

            AddStep("go to the start", () => EditorClock.Seek(0));
            step("Next change", 5250);
        }

        [Test]
        public void TestComparingBackingVocals()
        {
            compareWith(NORMAL_ID);
            clickSwitch("Backing vocals");

            AddUntilStep("the backing vocals are in the rows", () => (words(false), words(true)), () => Is.EqualTo(("ooh aah", "ooh aah")));
            assertLit("aah", "aah");
            AddAssert("the ones that overlap one above the other", () => quad(false, "aah").Bottom <= quad(false, "ooh").Top + 0.5f && quad(true, "aah").Bottom <= quad(true, "ooh").Top + 0.5f);
            AddAssert("within their own row", () => quad(false, "ooh").Bottom < quad(true, "aah").Top);
            assertListed("Hard: ooh [aah]", "Normal: ooh [aah]");

            clickSwitch("Backing vocals");
            assertLit("apples grow dawn", "&&&& dusk");
        }

        [Test]
        public void TestThePaceOfBoth()
        {
            string open = string.Empty;
            string other = string.Empty;

            AddStep("go to the first line", () => EditorClock.Seek(1100));
            AddUntilStep("the pace of the open one", () => paces().Length, () => Is.EqualTo(1));
            AddStep("note it", () => open = paces().Single());

            compareWith(NORMAL_ID);
            // The other one has freestyle characters there, which ask for no typing speed.
            AddUntilStep("that and a lower one", () => paces() is [var first, var second] && first == open && int.Parse(second.Split(' ')[0]) < int.Parse(first.Split(' ')[0]));
            AddStep("note that too", () => other = paces()[1]);

            clickSwitch("Backing vocals");
            AddUntilStep("the backing vocals are compared", () => words(false), () => Is.EqualTo("ooh aah"));
            AddAssert("still the pace of the typed words", paces, () => Is.EqualTo(new[] { open, other }));

            AddStep("switch to the other difficulty", () => Editor.SwitchToDifficulty(difficulty(NORMAL_ID)));
            AddUntilStep("which is up", names, () => Is.EqualTo(new[] { "Normal", "Hard" }));
            AddStep("go to the first line", () => EditorClock.Seek(1100));
            AddUntilStep("the other way round", paces, () => Is.EqualTo(new[] { other, open }));

            clickButton("Close");
            AddUntilStep("its own is left", paces, () => Is.EqualTo(new[] { other }));
        }

        [Test]
        public void TestNothingCanBeEditedUntilItIsClosed()
        {
            compareWith(NORMAL_ID);

            foreach (bool other in new[] { false, true })
            {
                AddStep("click, double click and drag a word", () =>
                {
                    InputManager.MoveMouseTo(centre(other, "at"));
                    InputManager.Click(MouseButton.Left);
                    InputManager.Click(MouseButton.Left);
                    InputManager.PressButton(MouseButton.Left);
                    InputManager.MoveMouseTo(centre(other, "at") + new Vector2(40, 0));
                    InputManager.ReleaseButton(MouseButton.Left);
                });
                AddStep("drag its edge", () =>
                {
                    var end = quad(other, "dawn", "dusk");
                    InputManager.MoveMouseTo(new Vector2(end.Right - 2, end.Centre.Y));
                    InputManager.PressButton(MouseButton.Left);
                    InputManager.MoveMouseTo(new Vector2(end.Right + 40, end.Centre.Y));
                    InputManager.ReleaseButton(MouseButton.Left);
                });
                AddStep("double click between the words, right click and press the editing keys", () =>
                {
                    InputManager.MoveMouseTo(new Vector2(quad(other, "here").Right + 30, quad(other, "here").Centre.Y));
                    InputManager.Click(MouseButton.Left);
                    InputManager.Click(MouseButton.Left);
                    InputManager.Click(MouseButton.Right);

                    foreach (var key in new[] { Key.D, Key.P, Key.M, Key.Q, Key.Delete, Key.BackSpace })
                        InputManager.Key(key);
                });
            }

            AddWaitStep("let any edit land", 3);
            AddAssert("nothing changed", () => !Editor.HasUnsavedChanges);
            AddAssert("and nothing is selected", () => state().SelectedUnitIndices.Count, () => Is.Zero);

            clickButton("Close");
            AddUntilStep("the strip is back", () => strip().MainTrackAlpha > 0 && strip().ComparedWords(false).Count == 0 && bar().DrawHeight == 0 && !state().ReadOnly.Value);
            AddUntilStep("with its list", () => Editor.ChildrenOfType<LineListPanel.LineRow>().Any(isOnScreen) && !listed().Any());
            AddStep("drag a word", () =>
            {
                var block = strip().WordBlockOf(EditorBeatmap.HitObjects.OfType<Objects.TypeBeatHitObject>().ElementAt(1), 3).ScreenSpaceDrawQuad.Centre;
                InputManager.MoveMouseTo(block);
                InputManager.PressButton(MouseButton.Left);
                InputManager.MoveMouseTo(block + new Vector2(40, 0));
                InputManager.ReleaseButton(MouseButton.Left);
            });
            AddUntilStep("which edits again", () => Editor.HasUnsavedChanges);
        }

        [Test]
        public void TestAReviewFlagsTheWordsOfEither()
        {
            long onNormal = 0;

            startReview();
            compareWith(NORMAL_ID);

            flag("the other difficulty's word", () => centre(true, "dusk"), f => f.WordText == "dusk" && f.Part == MapReviewWire.PART_WHOLE, NORMAL_ID);
            AddStep("note it", () => onNormal = flagsOn(NORMAL_ID).Single().Key);
            AddAssert("not among the open one's", () => ReviewSession.VisibleFlags, () => Is.Empty);
            AddUntilStep("it stands on its word", () => strip().ComparePinFor(onNormal) is Drawable pin
                                                        && Precision.AlmostEquals(pin.ScreenSpaceDrawQuad.BottomLeft.Y, quad(true, "dusk").Top, 1f)
                                                        && pin.ScreenSpaceDrawQuad.Centre.X >= quad(true, "dusk").Left - 1 && pin.ScreenSpaceDrawQuad.Centre.X <= quad(true, "dusk").Right);
            AddUntilStep("and is on its row of the list", () => flaggedRows(onNormal), () => Is.EqualTo(new[] { "Normal: birds sing at [dusk]" }));

            step("Previous change", 1500);
            flag("a subdivision of the open one's word", () => new Vector2(quad(false, "apples").Centre.X + 3, quad(false, "apples").Centre.Y),
                f => f.WordText == "apples" && f.Part == MapReviewWire.PART_BOUNDARY && f.BoundaryIndex == 0, HARD_ID);
            AddAssert("among the open one's", () => ReviewSession.VisibleFlags.Select(f => f.WordText), () => Is.EqualTo(new[] { "apples" }));

            step("Next change", 5250);
            AddStep("undo the last flag", () => InputManager.Keys(PlatformAction.Undo));
            AddUntilStep("only the first is left", () => (flagsOn(HARD_ID).Count, flagsOn(NORMAL_ID).Count), () => Is.EqualTo((0, 1)));
            AddStep("undo that too", () => InputManager.Keys(PlatformAction.Undo));
            AddUntilStep("gone from the other difficulty", () => flagsOn(NORMAL_ID), () => Is.Empty);
            AddStep("put it back", () => InputManager.Keys(PlatformAction.Redo));
            AddUntilStep("on its word again", () => strip().ComparePinFor(onNormal), () => Is.Not.Null);

            AddStep("click it", () =>
            {
                InputManager.MoveMouseTo(strip().ComparePinFor(onNormal)!);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("it opens", () => popover() is ReviewFlagPopover open && open.State.Value == Visibility.Visible && open.Target.Key == onNormal);
            AddStep("close it", () => strip().ComparePopoverAnchor.Close());

            AddStep("switch to the other difficulty", () => Editor.SwitchToDifficulty(difficulty(NORMAL_ID)));
            AddUntilStep("its flag is there without comparing too", () => Editor.ReadyForUse && Editor.IsCurrentScreen() && ReviewSession.VisibleFlags.Select(f => f.Key).SequenceEqual(new[] { onNormal }));
        }

        [Test]
        public void TestTheSameMistakeIsAskedAboutOnBoth()
        {
            startReview();
            compareWith(NORMAL_ID);

            AddStep("go to a line that is the same on both", () => EditorClock.Seek(7000));
            flag("a word of it", () => centre(false, "rivers"), f => f.WordText == "rivers", HARD_ID);
            AddUntilStep("asked about the other difficulty's, which is on show too", asked, () => Is.EqualTo("[Normal 1]; Flag 1"));
            AddUntilStep("it is framed in its own row", () => strip().CompareRepeatFrames.Single().ScreenSpaceDrawQuad.AABBFloat is var frame
                                                              && Precision.AlmostEquals(frame.Centre, centre(true, "rivers"), 1f) && Precision.AlmostEquals(frame.Height, quad(true, "rivers").Height, 1f));
            AddUntilStep("which is clear of the card", () => card().Card.Alpha == 1 && quad(true, "rivers").Bottom < card().Card.ScreenSpaceDrawQuad.TopLeft.Y);
            AddUntilStep("and marked in the one row of the list", () => listed().Last(), () => Is.EqualTo("Hard: quiet <rivers> run"));

            AddStep("click it there", () => click(rows().Last().Runs.Single(run => run.Places.Count > 0).ScreenSpaceDrawQuad.Centre));
            AddUntilStep("it is left out", () => (asked(), listed().Last()), () => Is.EqualTo(("[Normal 1]; Flag 0", "Hard: quiet (rivers) run")));
            AddStep("click the framed word", () => click(centre(true, "rivers")));
            AddUntilStep("it is back in", asked, () => Is.EqualTo("[Normal 1]; Flag 1"));
            AddAssert("nothing else was opened", () => !strip().ComparePopoverAnchor.IsOpen);

            AddStep("flag it", () => card().FlagButton.TriggerClick());
            AddUntilStep("flagged on its difficulty", () => (asked(), flagsOn(NORMAL_ID).Count, flagsOn(HARD_ID).Count), () => Is.EqualTo(((string?)null, 1, 1)));
            AddUntilStep("the rows have the strip to themselves again", () => quad(true, "rivers").Bottom > card().Card.ScreenSpaceDrawQuad.TopLeft.Y);
            AddStep("undo", () => InputManager.Keys(PlatformAction.Undo));
            AddUntilStep("which takes it back from there", () => (flagsOn(NORMAL_ID).Count, flagsOn(HARD_ID).Count), () => Is.EqualTo((0, 1)));

            AddStep("go to a line all three have a word of", () => EditorClock.Seek(4000));
            flag("that word", () => centre(false, "sing"), f => f.WordText == "sing", HARD_ID);
            AddUntilStep("asked about both", asked, () => Is.EqualTo("[Normal 1] Easy 1; Flag all 2"));

            clickSwitch("Backing vocals");
            AddStep("next", () => card().NextButton.TriggerClick());
            AddUntilStep("the words are back, at the other difficulty's", () => (words(true), EditorClock.CurrentTimeAccurate), () => Is.EqualTo(("green &&&& here birds sing at dusk quiet rivers run", 4500.0)));
            AddAssert("without switching to it", () => names(), () => Is.EqualTo(new[] { "Hard", "Normal" }));

            clickSwitch("Backing vocals");
            AddStep("next", () => card().NextButton.TriggerClick());
            AddUntilStep("the third is switched to for its own", names, () => Is.EqualTo(new[] { "Easy", "Normal" }));
            AddUntilStep("and the word is on show", () => (words(false), EditorClock.CurrentTimeAccurate), () => Is.EqualTo(("&&&& birds sing at dawn", 4500.0)));
            AddUntilStep("both of them framed, this one brighter", () => strip().CompareRepeatFrames.Count(), () => Is.EqualTo(2));
            AddAssert("nothing is selected", () => state().SelectedLine.Value, () => Is.Null);
        }

        [Test]
        public void TestItStaysOnWhenTheDifficultyIsChanged()
        {
            compareWith(NORMAL_ID);
            clickSwitch("Hide freestyle");

            AddStep("switch to a third difficulty", () => Editor.SwitchToDifficulty(difficulty(easy_id)));
            AddUntilStep("which is compared with the same one", () => names(), () => Is.EqualTo(new[] { "Easy", "Normal" }));
            AddAssert("with the swaps still hidden", () => Editor.Comparison.HideFreestyle.Value);

            AddStep("switch to that one", () => Editor.SwitchToDifficulty(difficulty(NORMAL_ID)));
            AddUntilStep("which is compared with the one before", () => names(), () => Is.EqualTo(new[] { "Normal", "Easy" }));

            // Lines only one of them has are on their own.
            assertListed(
                "Normal: green &&&& here",
                "Easy: &&&&",
                "Normal: birds sing at [dusk]",
                "Easy: birds sing at [dawn]",
                "Normal: [quiet rivers run]");
        }

        private static LyricLine line(double start, double end, params TimedUnit[] words) => line(start, end, Array.Empty<BackingVocal>(), words);

        private static LyricLine line(double start, double end, BackingVocal[] backing, params TimedUnit[] words) => new LyricLine
        {
            RawText = string.Join(' ', words.Select(w => w.Text)),
            StartTime = start,
            EndTime = end,
            SingEndTime = words[^1].EndTime,
            Units = words,
            BackingVocals = backing,
        };

        private static TimedUnit word(string text, double start, double end) => new TimedUnit { Text = text, StartTime = start, EndTime = end, Source = TimingSource.Explicit };

        private void startReview()
        {
            AddUntilStep("reviews read", () => ReviewSession.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
            AddStep("start a review", () => ReviewSession.StartReview());
            AddUntilStep("placing", () => ReviewSession.Locked.Value && Editor.ReadyForUse);
        }

        private void compareWith(long id)
        {
            AddStep("compare with another difficulty", () => compareItems().Single(i => i.BeatmapInfo.OnlineID == id).Action.Value?.Invoke());
            AddUntilStep("both are shown", () => strip().ComparedWords(false).Count > 0 && strip().ComparedWords(true).Count > 0);
        }

        private void assertLit(string open, string other)
            => AddUntilStep("what differs is lit", () => (words(false, true), words(true, true)), () => Is.EqualTo((open, other)));

        private void assertListed(params string[] rows) => AddUntilStep("and listed", listed, () => Is.EqualTo(rows));

        private void clickButton(string tooltip) => AddStep($"click \"{tooltip}\"", () =>
        {
            InputManager.MoveMouseTo(bar().ChildrenOfType<LyricSearchBar.BarButton>().Single(b => b.TooltipText == tooltip));
            InputManager.Click(MouseButton.Left);
        });

        private void clickSwitch(string label) => AddStep($"flip \"{label}\"", () =>
        {
            InputManager.MoveMouseTo(bar().ChildrenOfType<OsuSpriteText>().Single(t => t.Text == label));
            InputManager.Click(MouseButton.Left);
        });

        private void step(string button, double to)
        {
            clickButton(button);
            AddUntilStep($"the playhead is at {to}", () => EditorClock.CurrentTimeAccurate, () => Is.EqualTo(to).Within(1));
        }

        private void flag(string description, Func<Vector2> at, Func<APIMapReviewFlag, bool> expected, long on)
        {
            int before = 0;

            AddStep($"click {description}", () =>
            {
                before = ReviewSession.UnsentCount;
                click(at());
            });
            AddUntilStep("it opens to be flagged", () => popover() is ReviewFlagPopover open && open.State.Value == Visibility.Visible && open.Target.IsNew && expected(open.Target.Anchor!));
            AddStep("flag it", () =>
            {
                popover()!.Kind.Value = ReviewFlagKind.Early;
                popover()!.CommitButton.TriggerClick();
            });
            AddUntilStep("one more flag", () => ReviewSession.UnsentCount, () => Is.EqualTo(before + 1));
            AddAssert("on its own difficulty", () => flagsOn(on).Count(expected), () => Is.EqualTo(1));
        }

        private void click(Vector2 position)
        {
            InputManager.MoveMouseTo(position);
            InputManager.Click(MouseButton.Left);
        }

        private BeatmapInfo difficulty(long id) => beatmaps.QueryBeatmap(b => b.OnlineID == id)!;

        private List<APIMapReviewFlag> flagsOn(long id)
        {
            var flags = new List<APIMapReviewFlag>();
            ReviewSession.CollectFlagsOn(difficulty(id), flags);
            return flags;
        }

        private IEnumerable<CompareMenuItem> compareItems() => flatten(Editor.ChildrenOfType<EditorMenuBar>().Single().Items).OfType<CompareMenuItem>();

        private static IEnumerable<MenuItem> flatten(IEnumerable<MenuItem> items) => items.SelectMany(i => flatten(i.Items).Prepend(i));

        /// <summary>The WPM shown over the strip, from left to right.</summary>
        private string[] paces() => Editor.ChildrenOfType<ActiveLineDetailPanel>().Single().ChildrenOfType<OsuSpriteText>()
                                          .Where(text => text.Text.ToString().EndsWith(" WPM", StringComparison.Ordinal)).OrderBy(text => text.ScreenSpaceDrawQuad.TopLeft.X).Select(text => text.Text.ToString()).ToArray();

        private LyricTimeline strip() => Editor.ChildrenOfType<LyricTimeline>().Single();

        private CompareBar bar() => Editor.ChildrenOfType<CompareBar>().Single();

        private LyricEditState state() => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState;

        private ReviewFlagPopover? popover() => strip().ComparePopoverAnchor.Popover;

        private ReviewRepeatCard card() => Editor.ChildrenOfType<ReviewRepeatCard>().Single();

        /// <summary>What the card asks about: its difficulties, those on show in brackets, and its button. Null while it is not there.</summary>
        private string? asked() => card().Card.IsPresent
            ? $"{string.Join(' ', card().Difficulties.Select(d => d.Open ? $"[{d.Text}]" : d.Text))}; {card().FlagButton.Text}"
            : null;

        /// <summary>The names in the bar, once the editor is up and comparing.</summary>
        private string[] names() => Editor.ReadyForUse && Editor.IsCurrentScreen() && Editor.ChildrenOfType<CompareBar>().SingleOrDefault() is { DrawHeight: > 0 } shown
            ? shown.ChildrenOfType<TruncatingSpriteText>().Select(t => t.Text.ToString()).ToArray()
            : Array.Empty<string>();

        /// <summary>The words in a row of the strip, or only the lit ones, which stand out as the words of the active line do.</summary>
        private string words(bool other, bool lit = false)
            => string.Join(' ', strip().ComparedWords(other).Where(w => !lit || w.Block.Parent!.Alpha == 1).OrderBy(w => w.Word.StartTime).Select(w => w.Word.Text));

        private RectangleF quad(bool other, params string[] text) => strip().ComparedWords(other).Single(w => text.Contains(w.Word.Text)).Block.ScreenSpaceDrawQuad.AABBFloat;

        private Vector2 centre(bool other, string text) => quad(other, text).Centre;

        private IEnumerable<CompareLineList.DrawableLine> rows() => Editor.ChildrenOfType<CompareLineList.DrawableLine>().Where(isOnScreen).OrderBy(row => row.ScreenSpaceDrawQuad.TopLeft.Y);

        private bool isOnScreen(Drawable row)
        {
            for (Drawable? d = row; d != null && d != Editor; d = d.Parent)
            {
                if (!d.IsPresent)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// The rows of the list, each with its difficulty and with what is lit in square brackets. A word that is asked about is in angle
        /// ones, or in round ones once it was left out.
        /// </summary>
        private string[] listed() => rows().Select(describe).ToArray();

        private string describe(CompareLineList.DrawableLine row) => $"{names()[row.Current.Value.OnOther ? 1 : 0]}: {string.Join(' ', row.Runs.Select(describe))}";

        private static string describe(CompareLineList.DrawableLine.Run run)
            => run.Places.Count > 0 ? run.Places.All(place => place.LeftOut) ? $"({run.Text})" : $"<{run.Text}>"
                : run.Lit ? $"[{run.Text}]" : run.Text;

        private string[] flaggedRows(long key) => rows().Where(row => row.Flags.MarkerFor(key) != null).Select(describe).ToArray();
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework;
using osu.Framework.Allocation;
using osu.Framework.Input.Bindings;
using osu.Framework.Testing;
using typebeat.Game.Database;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Overlays.Settings.Sections.Input;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Backlog 183's settings half: the key configuration screen carries type!beat's own bindings
    /// again (first in its gameplay section), with a rebindable row per ruleset action. They were dropped when its only rows were the
    /// two vestigial buttons; the two word-level typing gestures (erase word, select back to typo)
    /// are what brought it back, so this pins that they are actually reachable there rather than only
    /// declared in <see cref="TypeBeatRuleset.GetDefaultKeyBindings"/>.
    /// </summary>
    [TestFixture]
    public partial class TestSceneTypeBeatKeyBindings : OsuTestScene
    {
        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        private KeyBindingPanel panel = null!;

        /// <summary>
        /// The modifier the ruleset's default recovery chords carry on the platform under test: Ctrl,
        /// or the Command key on macOS (<see cref="TypeBeatRuleset.RecoveryGestureModifier"/>). The
        /// rows below are built straight out of those defaults, so this is what the screen is
        /// expected to be SHOWING, not a second place the choice is made.
        /// </summary>
        private static readonly InputKey recovery_modifier = TypeBeatRuleset.RecoveryGestureModifier;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("open the key configuration panel", () =>
            {
                Child = panel = new KeyBindingPanel();
                panel.Show();
            });

            AddUntilStep("panel loaded", () => panel.IsLoaded && rows().Any());
        }

        [Test]
        public void TestBothGesturesHaveARebindableRow()
        {
            AddAssert("erase word has a row", () => rowFor(TypeBeatAction.EraseWord) != null);
            AddAssert("select back to typo has a row", () => rowFor(TypeBeatAction.SelectBackToTypo) != null);

            AddAssert("erase word shows its default chord", () =>
                rowFor(TypeBeatAction.EraseWord)!.Defaults,
                () => Is.EqualTo(new[] { new KeyCombination(recovery_modifier, InputKey.BackSpace) }));

            AddAssert("select back to typo shows its default chord", () =>
                rowFor(TypeBeatAction.SelectBackToTypo)!.Defaults,
                () => Is.EqualTo(new[] { new KeyCombination(recovery_modifier, InputKey.A) }));

            // A row only takes a rebind while it can be focused; the ruleset subsection is the one
            // that also allows the main mouse buttons (a gameplay binding may legitimately be a click).
            AddAssert("the rows accept a rebind", () =>
                rowFor(TypeBeatAction.EraseWord)!.AllowMainMouseButtons
                && rowFor(TypeBeatAction.SelectBackToTypo)!.AllowMainMouseButtons);
        }

        /// <summary>
        /// The line skip (backlog 241) gets a row of its own, and it is the first action here with
        /// TWO defaults: one row, both Enter keys in it, which is what a player has to see before
        /// they can move the skip somewhere else.
        /// </summary>
        [Test]
        public void TestTheLineSkipHasOneRowCarryingBothEnterKeys()
        {
            AddAssert("skip line has a row", () => rowFor(TypeBeatAction.SkipLine) != null);

            AddAssert("showing both of its defaults", () =>
                rowFor(TypeBeatAction.SkipLine)!.Defaults,
                () => Is.EqualTo(new[] { new KeyCombination(InputKey.Enter), new KeyCombination(InputKey.KeypadEnter) }));

            AddAssert("and it accepts a rebind", () => rowFor(TypeBeatAction.SkipLine)!.AllowMainMouseButtons);
        }

        /// <summary>
        /// An install from before the placeholder buttons were dropped still has them saved on Z and X.
        /// They get no row, and must not be reported as a conflict when a gesture is moved onto Z.
        /// </summary>
        [Test]
        public void TestSavedPlaceholderButtonsAreIgnored()
        {
            AddStep("save the old buttons", () => realm.Write(r =>
            {
                r.Add(new RealmKeyBinding(TypeBeatAction.Button1, new KeyCombination(InputKey.Z), "typebeat", 0));
                r.Add(new RealmKeyBinding(TypeBeatAction.Button2, new KeyCombination(InputKey.X), "typebeat", 0));
            }));

            AddAssert("no rows for them", () => rowFor(TypeBeatAction.Button1) == null && rowFor(TypeBeatAction.Button2) == null);

            AddAssert("conflicts are checked against the gestures only", () =>
                rowFor(TypeBeatAction.SkipLine)!.GetAllSectionBindings().Select(b => (TypeBeatAction)b.ActionInt).Distinct(),
                () => Is.EquivalentTo(new[] { TypeBeatAction.EraseWord, TypeBeatAction.SelectBackToTypo, TypeBeatAction.SkipLine }));

            AddStep("remove them again", () => realm.Write(r =>
            {
                foreach (var b in r.All<RealmKeyBinding>().Where(b => b.RulesetName == "typebeat" && b.ActionInt < 2).ToList())
                    r.Remove(b);
            }));
        }

        /// <summary>
        /// The scroll speed does not exist here: a row for it could be bound and never did anything, and held its key against the
        /// actions that do.
        /// </summary>
        [Test]
        public void TestActionsThatDoNothingHaveNoRow()
        {
            GlobalAction[] dead = { GlobalAction.IncreaseScrollSpeed, GlobalAction.DecreaseScrollSpeed, GlobalAction.EditorTimingMode };

            AddStep("an install from before still has them saved", () => realm.Write(r =>
            {
                foreach (var action in dead.Where(a => !r.All<RealmKeyBinding>().AsEnumerable().Any(b => b.RulesetName == null && b.ActionInt == (int)a)))
                    r.Add(new RealmKeyBinding(action, new KeyCombination(InputKey.F8)));
            }));

            AddAssert("no rows for them", () => rows().Any(r => r.Action is GlobalAction action && dead.Contains(action)), () => Is.False);

            foreach (var neighbour in new[] { GlobalAction.ToggleNowPlaying, GlobalAction.SaveReplay })
            {
                AddAssert($"none of them conflicts with {neighbour}", () => rows().Single(r => r.Action is GlobalAction action && action == neighbour)
                                                                                 .GetAllSectionBindings().Any(b => dead.Contains((GlobalAction)b.ActionInt)), () => Is.False);
            }
        }

        /// <summary>
        /// The chat overlay opens on F8, as in osu!, and F8 is no other action's default, so it takes no key from anything.
        /// </summary>
        [Test]
        public void TestChatIsOnF8()
        {
            AddAssert("chat has a row", () => rows().Count(r => r.Action is GlobalAction action && action == GlobalAction.ToggleChat), () => Is.EqualTo(1));

            AddAssert("its default is F8", () => rows().Single(r => r.Action is GlobalAction action && action == GlobalAction.ToggleChat).Defaults,
                () => Is.EqualTo(new[] { new KeyCombination(InputKey.F8) }));

            AddAssert("no other action defaults to F8", () => new GlobalActionContainer(null).DefaultKeyBindings
                                                                                              .Where(b => b.KeyCombination.Equals(new KeyCombination(InputKey.F8)))
                                                                                              .Select(b => (GlobalAction)b.Action),
                () => Is.EqualTo(new[] { GlobalAction.ToggleChat }));
        }

        /// <summary>The danmu box opens on F7, in the In game list, and F7 is no other action's default.</summary>
        [Test]
        public void TestWriteDanmuIsOnF7()
        {
            AddAssert("writing a danmu has a row", () => rows().Count(r => r.Action is GlobalAction action && action == GlobalAction.WriteDanmu), () => Is.EqualTo(1));

            AddAssert("its default is F7", () => rows().Single(r => r.Action is GlobalAction action && action == GlobalAction.WriteDanmu).Defaults,
                () => Is.EqualTo(new[] { new KeyCombination(InputKey.F7) }));

            AddAssert("in the In game list", () => GlobalActionContainer.GetGlobalActionsFor(GlobalActionCategory.InGame), () => Does.Contain(GlobalAction.WriteDanmu));

            AddAssert("no other action defaults to F7", () => new GlobalActionContainer(null).DefaultKeyBindings
                                                                                              .Where(b => b.KeyCombination.Equals(new KeyCombination(InputKey.F7)))
                                                                                              .Select(b => (GlobalAction)b.Action),
                () => Is.EqualTo(new[] { GlobalAction.WriteDanmu }));
        }

        /// <summary>The editor copies with the platform's own chord, so it pastes, clones and finds with the same modifier.</summary>
        [TestCase(RuntimeInfo.Platform.macOS, InputKey.Super)]
        [TestCase(RuntimeInfo.Platform.Windows, InputKey.Control)]
        [TestCase(RuntimeInfo.Platform.Linux, InputKey.Control)]
        public void TestTheEditorsClipboardChordsFollowThePlatform(RuntimeInfo.Platform platform, InputKey modifier)
        {
            KeyCombination chordFor(GlobalAction action) => GlobalActionContainer.EditorKeyBindingsFor(platform).Single(b => (GlobalAction)b.Action == action).KeyCombination;

            AddAssert("paste", () => chordFor(GlobalAction.EditorPaste), () => Is.EqualTo(new KeyCombination(modifier, InputKey.V)));
            AddAssert("paste timings", () => chordFor(GlobalAction.EditorPasteTimings), () => Is.EqualTo(new KeyCombination(modifier, InputKey.Shift, InputKey.V)));
            AddAssert("clone", () => chordFor(GlobalAction.EditorCloneSelection), () => Is.EqualTo(new KeyCombination(modifier, InputKey.D)));
            AddAssert("find", () => chordFor(GlobalAction.EditorFind), () => Is.EqualTo(new KeyCombination(modifier, InputKey.F)));
        }

        /// <summary>
        /// What an existing macOS install goes through (<see cref="RealmAccess"/>'s version 72): a chord still on the old Ctrl
        /// default is dropped, for the store to put the new default there, and one the mapper chose stays.
        /// </summary>
        [Test]
        public void TestOldEditorClipboardChordsAreDropped()
        {
            GlobalAction[] actions = { GlobalAction.EditorPaste, GlobalAction.EditorPasteTimings, GlobalAction.EditorCloneSelection, GlobalAction.EditorFind, GlobalAction.EditorAddBookmark };
            GlobalAction[]? left = null;

            AddStep("migrate and undo it", () => realm.Run(r =>
            {
                using var transaction = r.BeginWrite();

                r.RemoveAll<RealmKeyBinding>();
                r.Add(new RealmKeyBinding(GlobalAction.EditorPaste, new KeyCombination(InputKey.Control, InputKey.V)));
                r.Add(new RealmKeyBinding(GlobalAction.EditorPasteTimings, new KeyCombination(InputKey.Control, InputKey.Shift, InputKey.V)));
                r.Add(new RealmKeyBinding(GlobalAction.EditorCloneSelection, new KeyCombination(InputKey.Control, InputKey.D)));
                r.Add(new RealmKeyBinding(GlobalAction.EditorFind, new KeyCombination(InputKey.F3)));
                r.Add(new RealmKeyBinding(GlobalAction.EditorAddBookmark, new KeyCombination(InputKey.Control, InputKey.B)));

                RealmAccess.DropOldEditorClipboardBindings(r);

                left = r.All<RealmKeyBinding>().AsEnumerable().Select(b => (GlobalAction)b.ActionInt).Where(actions.Contains).ToArray();

                transaction.Rollback();
            }));

            AddAssert("the moved one and the others are left", () => left, () => Is.EquivalentTo(new[] { GlobalAction.EditorFind, GlobalAction.EditorAddBookmark }));
        }

        private IEnumerable<KeyBindingRow> rows() => panel.ChildrenOfType<KeyBindingRow>();

        private KeyBindingRow? rowFor(TypeBeatAction action) => rows().SingleOrDefault(r => r.Action is TypeBeatAction bound && bound == action);
    }
}

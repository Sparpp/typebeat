// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using osu.Framework;
using osu.Framework.Allocation;
using osu.Framework.Input.Bindings;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Input;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Backlog 182 through the REAL input stack: the two word-level recovery chords - Ctrl+Backspace
    /// and Ctrl+A, which are Command+Backspace and Command+A on macOS (see
    /// <see cref="TypeBeatRuleset.RecoveryGestureModifier"/>) - erase the previous word and select
    /// back to the nearest unfixed typo, both driven here as actual key presses on a live
    /// <see cref="typebeat.Game.Screens.Play.Player"/> with the standard record target.
    ///
    /// <para>Two things are being pinned that the headless <c>WordInputTest</c> cannot reach. The
    /// GESTURES themselves: which keys the handler carves out of the Ctrl fall-through, that the
    /// selection is UI state the next effective input consumes, and what Gatekeeper does to each
    /// (it swallows both, and since backlog 244 the SELECT width still works there over a word a
    /// skip gave up, because skipping is orthogonal to the input model). And the REPLAY: because both gestures decompose
    /// into ordinary engine calls, the recording is a plain run of backspace frames plus at most one
    /// character frame, at the one timestamp the live engine judged them at, and re-deriving that
    /// recording through the legacy encode/decode has to reproduce the live run exactly. No new frame
    /// vocabulary, no new era bit, and equal-time frames whose ORDER the .osr format preserves (it
    /// stores integral deltas, a run of zeroes here, and its decoder keeps same-time frames in
    /// written order).</para>
    /// </summary>
    public partial class TestSceneTypeBeatWordInput : PlayerTestScene
    {
        private LyricLine recordedLine = null!;
        private LyricLine trailingLine = null!;

        /// <summary>The lines the next load uses in place of the long one, for the tests that need others.</summary>
        private (string text, int start, int sungUntil, int end)[]? otherLines;

        protected override Ruleset CreatePlayerRuleset() => new TypeBeatRuleset();

        private Configuration.TypeBeatRulesetConfigManager config
            => (Configuration.TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        /// <summary>
        /// Every pin in this scene was written on the skip-OFF arm (a mid-word space is a typo, a
        /// gap typo takes the gap and carries the caret on), and since backlog 198 the game SHIPS
        /// with <see cref="Configuration.TypeBeatRulesetSetting.SpaceSkipsWord"/> ON, so the arm is
        /// declared here rather than inherited from the shipped default. The playfield reads the
        /// value once at load, which is why this runs before the base queues the player.
        /// </summary>
        public override void SetUpSteps()
        {
            AddStep("the long line", () => otherLines = null);
            AddStep("word skipping off", () => config.SetValue(Configuration.TypeBeatRulesetSetting.SpaceSkipsWord, false));

            // AUTOMATIC NEWLINES, declared for the same reason: the game now ships with
            // ManualNewlines ON, and under it Enter is the newline, so a mid-line Enter hands the
            // caret straight to the next line instead of parking it past the end of this one. The
            // line-skip pins below were written on the automatic arm, where the park IS the skip;
            // the manual arm's Enter is pinned by ManualNewlinesTest. Every other test here runs on
            // the pinned caret, where the setting is inert.
            AddStep("manual newlines off", () => config.SetValue(Configuration.TypeBeatRulesetSetting.ManualNewlines, false));
            base.SetUpSteps();

            // FLETCHER, i.e. the caret PINNED to the playhead (backlog 208 reversed the mod and made
            // the unpinned caret the default). Every gesture below acts on a caret sitting ON a
            // fully typed line, and an unpinned caret does not sit there: it is handed to the next
            // line the instant the last character lands. So the scene declares the arm it was
            // written on rather than inheriting one, exactly as it does for word skipping above, and
            // loads the player by hand because CreateTest passes no mods.
            AddStep("load player with Fletcher (pinned caret)", () => LoadPlayer(new Mod[] { new TypeBeatModFletcher() }));
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
        }

        /// <summary>The player is loaded by <see cref="SetUpSteps"/> above, with mods.</summary>
        protected override bool HasCustomSteps => true;

        private TypeBeatPlayfield playfield => (TypeBeatPlayfield)Player.DrawableRuleset.Playfield;

        private TypingEngine engine => playfield.Engine;

        /// <summary>The recorded engine frames; the key frames (KEY_DOWN, KEY_UP) record the keyboard and are TestSceneTypeBeatReplayRecording's.</summary>
        private List<TypeBeatReplayFrame> frames => Player.GameplayState.Score.Replay.Frames.OfType<TypeBeatReplayFrame>().Where(f => !f.IsKeyEvent).ToList();

        private LyricLineDisplay activeDisplay => playfield.ChildrenOfType<LyricLineDisplay>().Single(d => d.Line == engine.Lines[0]);

        /// <summary>
        /// "ab cd ef": cells a b ' ' c d ' ' e f, so the gaps are 2 and 5 and the words start at 0, 3
        /// and 6. Three words, because the point of Ctrl+Backspace is that it takes exactly one. The
        /// windows are deliberately enormous so nothing here is timing-sensitive.
        ///
        /// <para>A second, far-away line follows it purely so the first one can be SEALED without
        /// finishing the map (see <see cref="TestTheSelectionDropsWhenTheLineDeactivates"/>): the run
        /// then lands in the dead zone before the next cue, with nothing active, which is the state
        /// that has to drop a held selection.</para>
        /// </summary>
        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Test";
            beatmap.BeatmapInfo.Metadata.Title = "WordInput";

            if (otherLines != null)
            {
                foreach (var (text, start, sungUntil, end) in otherLines)
                {
                    string[] words = text.Split(' ');
                    double wordLength = (double)(sungUntil - start) / words.Length;

                    beatmap.HitObjects.Add(new TypeBeatHitObject
                    {
                        StartTime = start,
                        LineIndex = beatmap.HitObjects.Count,
                        Line = new LyricLine
                        {
                            RawText = text,
                            StartTime = start,
                            EndTime = end,
                            SingEndTime = sungUntil,
                            Units = words.Select((word, i) => new TimedUnit { Text = word, StartTime = start + i * wordLength, EndTime = start + (i + 1) * wordLength }).ToArray(),
                        },
                        Granularity = TimingGranularity.Word,
                    });
                }

                return beatmap;
            }

            recordedLine = new LyricLine
            {
                RawText = "ab cd ef",
                StartTime = 0,
                EndTime = 600000,
                SingEndTime = 300000,
                Units = new[]
                {
                    new TimedUnit { Text = "ab", StartTime = 0, EndTime = 100000 },
                    new TimedUnit { Text = "cd", StartTime = 100000, EndTime = 200000 },
                    new TimedUnit { Text = "ef", StartTime = 200000, EndTime = 300000 },
                },
            };

            trailingLine = new LyricLine
            {
                RawText = "g",
                StartTime = 700000,
                EndTime = 1200000,
                SingEndTime = 800000,
                Units = new[] { new TimedUnit { Text = "g", StartTime = 750000, EndTime = 800000 } },
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = recordedLine.StartTime,
                LineIndex = 0,
                Line = recordedLine,
                Granularity = TimingGranularity.Word,
            });

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = trailingLine.StartTime,
                LineIndex = 1,
                Line = trailingLine,
                Granularity = TimingGranularity.Word,
            });

            return beatmap;
        }

        // -----------------------------------------------------------------------------------------
        // The erase-word chord (Ctrl+Backspace, Command+Backspace on macOS)
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// The headline gesture: from the end of a fully typed line, one press per word walks the
        /// caret back word by word, and a press at the head of the line does nothing at all (and,
        /// crucially, records nothing: the composed loop never calls the engine).
        /// </summary>
        [Test]
        public void TestCtrlBackspaceWalksBackOneWordPerPress()
        {
            waitForLine();

            type("ab cd ef");
            AddAssert("line complete", () => engine.IsLineComplete);

            recoveryChord(Key.BackSpace);
            AddAssert("\"ef\" is gone", () => engine.CaretIndex == 6 && cell(6).State == CellState.Untyped && cell(7).State == CellState.Untyped);

            recoveryChord(Key.BackSpace);
            AddAssert("the gap before it and \"cd\" are gone", () =>
                engine.CaretIndex == 3
                && cell(5).State == CellState.Untyped
                && cell(3).State == CellState.Untyped
                && cell(2).State == CellState.Correct);

            recoveryChord(Key.BackSpace);
            AddAssert("the whole line is open again", () => engine.CaretIndex == 0 && engine.Lines[0].Cells.All(c => c.State == CellState.Untyped));

            int recorded = 0;
            AddStep("capture frame count", () => recorded = frames.Count);
            recoveryChord(Key.BackSpace);
            AddAssert("a press at the head of the line recorded nothing", () => frames.Count == recorded);
            AddAssert("and changed nothing", () => engine.CaretIndex == 0);
        }

        /// <summary>
        /// At the head of a line it goes back up to the line before, as the plain key does, and says so in the replay with
        /// the plain key's one frame.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TestCtrlBackspaceAtTheHeadOfALineGoesBackUp(bool word)
        {
            AddStep("two lines close together, closed by hand", () =>
            {
                otherLines = new[] { ("ab", 0, 4000, 4000), ("cd", 4000, 600000, 600000) };
                config.SetValue(Configuration.TypeBeatRulesetSetting.ManualNewlines, true);
            });
            reloadWithoutFletcher();
            waitForLine();

            type("ab ");
            AddAssert("on the second line", () => (engine.ActiveLineIndex, engine.CaretIndex), () => Is.EqualTo((1, 0)));

            if (word)
                recoveryChord(Key.BackSpace);
            else
                AddStep("press Backspace", () => InputManager.Key(Key.BackSpace));

            AddAssert("back at the end of the first", () => (engine.ActiveLineIndex, engine.CaretIndex), () => Is.EqualTo((0, 2)));
            AddAssert("by one backspace", () => frames.Count(f => f.IsBackspace), () => Is.EqualTo(1));
            AddAssert("and the run re-derives exactly", reDerivedMatchesLive);
        }

        /// <summary>
        /// The gesture is CARVED OUT of the Ctrl fall-through, not bolted onto the plain key: a plain
        /// backspace still erases exactly one cell, and Ctrl+Backspace erases the word, from the same
        /// caret position.
        /// </summary>
        [Test]
        public void TestPlainBackspaceStillErasesOneCell()
        {
            waitForLine();

            type("ab cd");
            AddStep("press Backspace", () => InputManager.Key(Key.BackSpace));
            AddAssert("one cell erased", () => engine.CaretIndex == 4);

            recoveryChord(Key.BackSpace);
            AddAssert("the rest of the word erased", () => engine.CaretIndex == 3);
        }

        // -----------------------------------------------------------------------------------------
        // The select-back-to-typo chord (Ctrl+A, Command+A on macOS) and the consume paths
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// A typo two cells back, a Ctrl+A to offer the run holding it, and a LETTER to consume the
        /// offer: the selection collapses to the anchor and the key is typed there through the normal
        /// judged path. The selection is highlighted on the active line's display while it is held
        /// and gone the moment it is consumed.
        /// </summary>
        [Test]
        public void TestCtrlASelectsBackToTheTypoAndALetterConsumesIt()
        {
            waitForLine();

            type("a");
            AddStep("press X (wrong for 'b')", () => InputManager.Key(Key.X));
            type(" c");

            AddAssert("the typo landed", () => cell(1).State == CellState.Wrong && engine.CaretIndex == 4);

            recoveryChord(Key.A);

            AddAssert("the run back to the typo's word is selected", () =>
                playfield.CurrentRetypeSelection is TypeBeatPlayfield.RetypeSelection { LineIndex: 0, StartCell: 0, EndCell: 4 });
            AddAssert("and highlighted", () =>
                activeDisplay.SelectionStart == 0 && activeDisplay.SelectionEnd == 4 && activeDisplay.SelectionVisible);

            AddStep("press A (the first char of the selected run)", () => InputManager.Key(Key.A));

            AddAssert("the selection collapsed and the key landed on its anchor", () =>
                engine.CaretIndex == 1
                && cell(0).State == CellState.Correct
                && engine.Lines[0].Cells.Skip(1).All(c => c.State == CellState.Untyped));
            AddAssert("the selection is gone", () => playfield.CurrentRetypeSelection == null && !activeDisplay.SelectionVisible);

            AddStep("retype the word", () =>
            {
                InputManager.Key(Key.B);
                InputManager.Key(Key.Space);
            });
            AddAssert("the typo is fixed", () => cell(1).State == CellState.Correct && engine.CaretIndex == 3);
        }

        [Resolved]
        private OsKeyboardLayout osLayout { get; set; } = null!;

        [TearDownSteps]
        public void RestoreLayoutAfter() => AddStep("QWERTY keycaps", () => osLayout.Current.Value = KeyboardLayout.Qwerty);

        /// <summary>
        /// Backlog 371: the select-back chord answers to the A KEYCAP, which on AZERTY is QWERTY's Q
        /// position, and Ctrl plus the physical A position (the Q keycap) is no longer the chord. The
        /// physical keys are pressed here, and the scene's input manager rewrites them exactly as the
        /// game's root does. Typing is the OS's (backlog 383): an AZERTY OS commits 'a' for the physical
        /// Q key, which the scene's emulated text input does too.
        /// </summary>
        [Test]
        public void TestCtrlAFollowsTheAKeycapOnAzerty()
        {
            AddStep("AZERTY keycaps", () => osLayout.Current.Value = KeyboardLayout.Azerty);
            waitForLine();

            AddStep("press the physical Q key (the A keycap)", () => InputManager.Key(Key.Q));
            AddAssert("it typed 'a' exactly as before", () => cell(0).State == CellState.Correct && cell(0).TypedChar == 'a');

            AddStep("press X (wrong for 'b')", () => InputManager.Key(Key.X));
            type(" c");
            AddAssert("the typo landed", () => cell(1).State == CellState.Wrong && engine.CaretIndex == 4);

            recoveryChord(Key.A);
            AddAssert("the physical A key (the Q keycap) is not the chord", () => playfield.CurrentRetypeSelection == null && engine.CaretIndex == 4);

            recoveryChord(Key.Q);
            AddAssert("the A keycap is", () =>
                playfield.CurrentRetypeSelection is TypeBeatPlayfield.RetypeSelection { LineIndex: 0, StartCell: 0, EndCell: 4 });

            AddStep("press the physical Q key again (consumes the selection)", () => InputManager.Key(Key.Q));
            AddAssert("'a' landed on the anchor", () => engine.CaretIndex == 1 && cell(0).State == CellState.Correct && cell(0).TypedChar == 'a');
            AddAssert("and the run re-derives exactly", reDerivedMatchesLive);
        }

        /// <summary>
        /// A plain BACKSPACE over a selection collapses it and types nothing, which is the other
        /// consume path: the player asked to throw the run away rather than to retype it in place.
        /// </summary>
        [Test]
        public void TestPlainBackspaceCollapsesASelectionWithoutTyping()
        {
            waitForLine();

            type("a");
            AddStep("press X (wrong for 'b')", () => InputManager.Key(Key.X));
            type(" c");

            recoveryChord(Key.A);
            AddAssert("selection held", () => playfield.CurrentRetypeSelection != null);

            AddStep("press Backspace", () => InputManager.Key(Key.BackSpace));

            AddAssert("the whole selection was erased and nothing typed", () =>
                engine.CaretIndex == 0 && engine.Lines[0].Cells.All(c => c.State == CellState.Untyped));
            AddAssert("the selection is gone", () => playfield.CurrentRetypeSelection == null);
        }

        /// <summary>
        /// SPACELESS (backlog 470): the spacebar is not input, so it must not consume a selection
        /// either. A letter or a backspace collapses a selection (the two tests above), and without
        /// the mod a space does too; under it the space is dropped BEFORE the collapse, so the
        /// selection, the caret and the recording are all untouched, and the next letter still
        /// consumes the selection as usual. Driven through the real key handler, since the engine's
        /// own refusal comes after the collapse and so cannot pin this.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TestUnderSpacelessASpaceLeavesASelectionAlone(bool spaceless)
        {
            AddStep("load player with Fletcher" + (spaceless ? " and Spaceless" : string.Empty), () => LoadPlayer(spaceless
                ? new Mod[] { new TypeBeatModFletcher(), new TypeBeatModSpaceless() }
                : new Mod[] { new TypeBeatModFletcher() }));
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
            AddAssert("the engine runs the mod as asked", () => engine.Spaceless == spaceless);

            waitForLine();

            type("a");
            AddStep("press X (wrong for 'b')", () => InputManager.Key(Key.X));
            type(spaceless ? "c" : " c");
            AddAssert("the typo landed", () => cell(1).State == CellState.Wrong && engine.CaretIndex == 4);

            recoveryChord(Key.A);
            AddAssert("the run back to the typo's word is selected", () =>
                playfield.CurrentRetypeSelection is TypeBeatPlayfield.RetypeSelection { LineIndex: 0, StartCell: 0, EndCell: 4 });

            int recorded = 0;
            AddStep("capture frame count", () => recorded = frames.Count);
            AddStep("press Space", () => InputManager.Key(Key.Space));

            if (spaceless)
            {
                AddAssert("the selection is still held", () =>
                    playfield.CurrentRetypeSelection is TypeBeatPlayfield.RetypeSelection { LineIndex: 0, StartCell: 0, EndCell: 4 });
                AddAssert("nothing was erased or recorded", () => engine.CaretIndex == 4 && cell(1).State == CellState.Wrong && frames.Count == recorded);

                AddStep("press A (the first char of the selected run)", () => InputManager.Key(Key.A));
                AddAssert("the letter still consumes it", () =>
                    playfield.CurrentRetypeSelection == null && engine.CaretIndex == 1 && cell(0).State == CellState.Correct && cell(1).State == CellState.Untyped);
            }
            else
            {
                AddAssert("the space consumed the selection", () => playfield.CurrentRetypeSelection == null && frames.Count > recorded);
            }

            AddAssert("the recording re-derives the live run", reDerivedMatchesLive);
        }

        /// <summary>
        /// A typo on the word gap selects the preceding word as well as the gap.
        /// </summary>
        [Test]
        public void TestAGapTypoAnchorsOnThePrecedingWord()
        {
            waitForLine();

            type("ab");
            AddStep("press X on the word gap", () => InputManager.Key(Key.X));
            type("c");

            AddAssert("the gap holds the typo", () => cell(2).State == CellState.Wrong && cell(2).TypedChar == 'x');

            recoveryChord(Key.A);

            AddAssert("the preceding word and gap are selected", () =>
                playfield.CurrentRetypeSelection is TypeBeatPlayfield.RetypeSelection { StartCell: 0, EndCell: 4 });
        }

        /// <summary>
        /// With no typo behind the caret Ctrl+A is a no-op: nothing is selected, nothing is erased,
        /// and (because the key is still swallowed) nothing else in the game acts on it either.
        /// </summary>
        [Test]
        public void TestCtrlAWithNothingWrongIsANoOp()
        {
            waitForLine();

            type("ab cd");

            int recorded = 0;
            AddStep("capture frame count", () => recorded = frames.Count);

            recoveryChord(Key.A);

            AddAssert("nothing selected", () => playfield.CurrentRetypeSelection == null);
            AddAssert("nothing recorded", () => frames.Count == recorded);
            AddAssert("nothing typed", () => engine.CaretIndex == 5);
        }

        /// <summary>
        /// The selection is a gesture held open on the ACTIVE line, so the seal that ends that line
        /// drops it, highlight and all. Forced here by ticking the engine past the line's deadline,
        /// which is what the clock does on its own a few minutes into this (deliberately enormous)
        /// window; the line is typed out first so the seal resolves one unfixed typo rather than a
        /// screenful of misses.
        /// </summary>
        [Test]
        public void TestTheSelectionDropsWhenTheLineDeactivates()
        {
            waitForLine();

            type("a");
            AddStep("press X (wrong for 'b')", () => InputManager.Key(Key.X));
            type(" cd ef");

            recoveryChord(Key.A);
            AddAssert("selection held", () => playfield.CurrentRetypeSelection != null && activeDisplay.SelectionVisible);

            AddStep("run the engine past the line's deadline", () => engine.Update(700000));
            AddUntilStep("the line deactivated", () => engine.ActiveLineIndex == -1);

            AddAssert("the selection dropped", () => playfield.CurrentRetypeSelection == null);
            AddAssert("and so did its highlight", () => !activeDisplay.SelectionVisible);
        }

        /// <summary>
        /// Gatekeeper swallows both gestures whole and neither does anything, on a run where nothing
        /// is owed: with no wrong character able to land there is nothing to erase back over, and
        /// with no word given up there is nothing to select either. Since backlog 244 the second half
        /// of that is the QUERY's answer rather than the gate's (see the skip case below), and the
        /// swallow is unchanged: neither key starts triggering its meaning elsewhere in the game just
        /// because the model is strict.
        /// </summary>
        [Test]
        public void TestGatekeeperSwallowsBothGestures()
        {
            waitForLine();

            AddStep("switch to the Gatekeeper (strict) model", () => engine.AllowWrongInput = false);

            type("ab cd");

            int recorded = 0;
            AddStep("capture frame count", () => recorded = frames.Count);

            recoveryChord(Key.BackSpace);
            recoveryChord(Key.A);

            AddAssert("neither gesture touched the engine", () =>
                engine.CaretIndex == 5 && engine.Lines[0].Cells.Take(5).All(c => c.State == CellState.Correct));
            AddAssert("neither gesture recorded anything", () => frames.Count == recorded);
            AddAssert("no selection exists", () => playfield.CurrentRetypeSelection == null);
        }

        /// <summary>
        /// The other half of that, and the reason backlog 244 took the gate off the SELECT width:
        /// a skipped word prepared before switching to Gatekeeper remains recoverable. Strict input
        /// refuses new mid-word skips, so the fixture creates the skipped cells first. The chord offers
        /// the skipped word, a letter consumes the offer, and the cells are open to be typed again.
        /// </summary>
        [Test]
        public void TestGatekeeperStillSelectsBackOverASkippedWord()
        {
            waitForLine();

            AddStep("prepare a skipped word", () =>
            {
                engine.AllowWrongInput = true;
                engine.SpaceSkipsWord = true;
            });

            type("a ");
            AddStep("switch to Gatekeeper", () => engine.AllowWrongInput = false);

            AddAssert("the rest of \"ab\" was given up", () =>
                cell(1).State == CellState.Abandoned && cell(2).State == CellState.Correct && engine.CaretIndex == 3);

            recoveryChord(Key.A);

            AddAssert("the skipped word is offered back", () =>
                playfield.CurrentRetypeSelection is TypeBeatPlayfield.RetypeSelection { LineIndex: 0, StartCell: 0, EndCell: 3 });
            AddAssert("and highlighted", () => activeDisplay.SelectionVisible);

            AddStep("press A (the first char of the selected run)", () => InputManager.Key(Key.A));

            AddAssert("the selection collapsed and the key landed on its anchor", () =>
                engine.CaretIndex == 1
                && cell(0).State == CellState.Correct
                && engine.Lines[0].Cells.Skip(1).All(c => c.State == CellState.Untyped));
            AddAssert("the selection is gone", () => playfield.CurrentRetypeSelection == null);

            AddStep("retype the word", () =>
            {
                InputManager.Key(Key.B);
                InputManager.Key(Key.Space);
            });

            AddAssert("the abandoned cell was earned back", () => cell(1).State == CellState.Correct && engine.CaretIndex == 3);
        }

        /// <summary>
        /// The one thing an ERASE key does under Gatekeeper: consume a selection the player has
        /// already asked for. Without this the gesture could offer a run the erase key alone could
        /// not take back. Nothing else about the erase opens, which the second press pins: with the
        /// selection gone the key is inert again and the reclaimed cells stay where they are.
        /// </summary>
        [Test]
        public void TestGatekeeperBackspaceOnlyCollapsesALiveSelection()
        {
            waitForLine();

            AddStep("prepare a skipped word", () =>
            {
                engine.AllowWrongInput = true;
                engine.SpaceSkipsWord = true;
            });

            type("a ");
            AddStep("switch to Gatekeeper", () => engine.AllowWrongInput = false);
            recoveryChord(Key.A);
            AddAssert("selection held", () => playfield.CurrentRetypeSelection != null);

            AddStep("press Backspace", () => InputManager.Key(Key.BackSpace));

            AddAssert("the whole selection was erased and nothing typed", () =>
                engine.CaretIndex == 0 && engine.Lines[0].Cells.All(c => c.State == CellState.Untyped));
            AddAssert("the selection is gone", () => playfield.CurrentRetypeSelection == null);

            int recorded = 0;
            AddStep("capture frame count", () => recorded = frames.Count);
            AddStep("press Backspace again", () => InputManager.Key(Key.BackSpace));

            AddAssert("with no selection the key is inert again", () => frames.Count == recorded && engine.CaretIndex == 0);
        }

        // -----------------------------------------------------------------------------------------
        // The replay: live == replay, with no new frame vocabulary
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// The determinism contract for both gestures at once. A run containing a Ctrl+Backspace
        /// burst AND a Ctrl+A consume records as nothing but the existing frames (0x08 backspaces and
        /// one character), and re-deriving those frames through the legacy .osr encode/decode
        /// reproduces the live engine cell for cell and total for total.
        ///
        /// <para>The burst's frames all carry ONE timestamp, the time the live engine was advanced to
        /// and judged at, so an equal-time run is exactly what has to survive the round trip: it does,
        /// because the format stores integral deltas (zeroes) and its decoder never reorders frames of
        /// equal time.</para>
        /// </summary>
        [Test]
        public void TestBothGesturesRecordAndReDeriveExactly()
        {
            waitForLine();

            type("ab cd ");

            // A Ctrl+Backspace burst: three erases (the gap, 'd', 'c') out of one key press.
            recoveryChord(Key.BackSpace);
            AddAssert("the gap and \"cd\" went", () => engine.CaretIndex == 3);

            type("cd ");
            AddStep("press X (wrong for 'e')", () => InputManager.Key(Key.X));
            type("f");

            // A Ctrl+A consume: two erases back to the head of "ef", then the letter at the anchor.
            recoveryChord(Key.A);
            AddAssert("the typo's word is selected", () =>
                playfield.CurrentRetypeSelection is TypeBeatPlayfield.RetypeSelection { StartCell: 6, EndCell: 8 });
            AddStep("press E (consumes the selection)", () => InputManager.Key(Key.E));

            AddAssert("the typo is fixed in place", () =>
                cell(6).State == CellState.Correct && cell(6).TypedChar == 'e' && engine.CaretIndex == 7);

            // The whole frame surface: the three sentinels plus the printable characters this run
            // could produce. The exact sequence below pins which of them actually appeared, so
            // naming the line-skip sentinel here costs this assert nothing and keeps it honest
            // about what a frame may legally carry.
            AddAssert("nothing but existing frame kinds was recorded", () =>
                frames.All(f => f.IsConfig || f.IsConfigExtended || f.IsConfigThird || f.IsBackspace || f.IsEnter || f.Character is >= 'a' and <= 'z' or ' '));

            AddAssert("the frame sequence is the calls the engine actually took", () =>
                string.Concat(frames.Select(f => f.Character)) == "\0\u0001\u0002ab cd \b\b\bcd xf\b\be");

            AddAssert("times are integral and monotonic", () =>
                frames.All(f => f.Time == Math.Round(f.Time))
                && frames.Zip(frames.Skip(1)).All(pair => pair.First.Time <= pair.Second.Time));

            AddAssert("each burst's frames share the one timestamp the engine judged them at", () =>
            {
                var all = frames.Where(f => !f.IsConfig && !f.IsConfigExtended && !f.IsConfigThird).ToList();

                // Counting inputs only (the three header frames are left out): the Ctrl+Backspace burst is frames 6..8, and the
                // Ctrl+A consume is 14..16 (its two erases plus the letter that landed at the anchor,
                // all produced by the single press that consumed the selection).
                return all[6].Time == all[7].Time && all[7].Time == all[8].Time
                       && all[14].Time == all[15].Time && all[15].Time == all[16].Time;
            });

            AddAssert("the recorded run re-derives to the live one", () =>
            {
                var live = engine;
                var replayed = reDerive();

                bool cellsMatch = live.Lines[0].Cells.Zip(replayed.Lines[0].Cells)
                                      .All(pair => pair.First.State == pair.Second.State
                                                   && pair.First.TypedChar == pair.Second.TypedChar
                                                   && Nullable.Equals(pair.First.JudgedDelta, pair.Second.JudgedDelta));

                return cellsMatch
                       && replayed.CaretIndex == live.CaretIndex
                       && replayed.MaxCombo == live.MaxCombo
                       && replayed.Combo == live.Combo
                       && replayed.Mistypes == live.Mistypes
                       && replayed.LiveAccuracy == live.LiveAccuracy;
            });
        }

        // -----------------------------------------------------------------------------------------
        // Backlog 241: the line skip
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// ENTER GIVES UP THE REST OF THE LINE, through the real input stack. The caret parks past
        /// the last cell (from where the roll or the snap would carry it on, though the line after
        /// this one is far away, so nothing does until the seal), nothing about the cells left behind
        /// is judged at the press, and the whole gesture records as ONE frame of the new sentinel
        /// kind, which re-derives through the legacy encode/decode exactly.
        ///
        /// <para>THE PLAYER IS RELOADED WITHOUT THE SCENE'S FLETCHER MOD for this one, because the
        /// skip is CARET MOVEMENT and only an UNPINNED caret has anywhere to be moved to: pinned, the
        /// press is inert and records nothing
        /// (<see cref="TestEnterIsInertUnderTheFletcherCaret"/>), which is the same rule
        /// <c>TypingEngine.ProcessEnter</c> enforces. The gesture is pinned on the stack it exists
        /// on.</para>
        ///
        /// <para>It is also the one gesture here that is NOT composed out of existing engine calls,
        /// which is why it needs a frame kind of its own: nothing in the engine's vocabulary moved a
        /// caret forward over cells the player never typed.</para>
        /// </summary>
        [Test]
        public void TestEnterGivesUpTheLineAndRecordsOneFrame()
        {
            reloadWithoutFletcher();
            waitForLine();

            type("ab ");
            AddAssert("a word and its gap are in", () => engine.CaretIndex == 3 && engine.Combo == 3);

            int recorded = 0;
            AddStep("capture frame count", () => recorded = frames.Count);

            AddStep("press Enter", () => InputManager.Key(Key.Enter));

            AddAssert("the caret parked past the end of the line", () => engine.CaretIndex == 8 && engine.IsLineComplete);

            AddAssert("and nothing was judged for the cells it gave up", () =>
                engine.Lines[0].Cells.Skip(3).All(c => c.State == CellState.Untyped)
                && engine.Combo == 3
                && engine.BuildResults().Counts[JudgementType.Miss] == 0);

            AddAssert("one line-skip frame was recorded", () =>
            {
                var burst = frames.Skip(recorded).ToList();
                return burst.Count == 1 && burst[0].IsEnter && burst[0].Time == Math.Round(burst[0].Time);
            });

            // A second press has nothing left to give up. The engine no-ops, so the handler does not
            // swallow the key and records nothing: an ineffective skip behaves exactly as Enter did
            // before the gesture existed.
            AddStep("press Enter again", () => InputManager.Key(Key.Enter));
            AddAssert("the no-op recorded nothing", () => frames.Count == recorded + 1);
            AddAssert("and moved nothing", () => engine.CaretIndex == 8);

            AddAssert("the recorded run re-derives to the live one", reDerivedMatchesLive);
        }

        /// <summary>One press of Enter is one newline: held down, it does not go on to give up the line it landed on.</summary>
        [Test]
        public void TestHoldingEnterGivesUpNoFurtherLine()
        {
            double pressedAt = 0;

            AddStep("two lines close together, closed by hand", () =>
            {
                otherLines = new[] { ("ab", 0, 4000, 4000), ("cd", 4000, 600000, 600000) };
                config.SetValue(Configuration.TypeBeatRulesetSetting.ManualNewlines, true);
            });
            reloadWithoutFletcher();
            waitForLine();

            type("ab");
            AddUntilStep("the next line may be typed", () => engine.LastUpdateTime > 3000);

            AddStep("hold Enter", () =>
            {
                pressedAt = engine.LastUpdateTime!.Value;
                InputManager.PressKey(Key.Enter);
            });
            AddUntilStep("for longer than a key takes to repeat", () => engine.LastUpdateTime > pressedAt + 600);
            AddStep("let go", () => InputManager.ReleaseKey(Key.Enter));

            AddAssert("the next line is there to be typed", () => engine.ActiveLineIndex == 1 && engine.CaretIndex == 0);
            AddAssert("one newline was recorded", () => frames.Count(f => f.IsEnter), () => Is.EqualTo(1));

            AddStep("a second press", () => InputManager.Key(Key.Enter));
            AddAssert("gives that line up", () => engine.CaretIndex, () => Is.EqualTo(2));
        }

        /// <summary>
        /// AND WITH THE SCENE'S OWN FLETCHER CARET, ENTER IS NOT A GESTURE AT ALL: the caret does not
        /// move, the cells the press would have given up are still the player's, and the handler
        /// records nothing, because the engine reported that it did nothing. Pinned, the skip could
        /// only hand the rest of the line to the misses, with the song moving the caret on its own
        /// time regardless.
        /// </summary>
        [Test]
        public void TestEnterIsInertUnderTheFletcherCaret()
        {
            waitForLine();
            type("ab ");

            AddAssert("a word and its gap are in", () => engine.CaretIndex == 3 && engine.Combo == 3);

            int recorded = 0;
            AddStep("capture frame count", () => recorded = frames.Count);

            AddStep("press Enter", () => InputManager.Key(Key.Enter));
            AddStep("press Keypad Enter", () => InputManager.Key(Key.KeypadEnter));

            AddAssert("nothing moved", () => engine.CaretIndex == 3 && !engine.IsLineComplete);
            AddAssert("nothing was given up", () => engine.Lines[0].Cells.Skip(3).All(c => c.State == CellState.Untyped));
            AddAssert("and nothing was recorded", () => frames.Count == recorded);

            AddStep("type the next character", () => InputManager.Key(Key.C));
            AddAssert("it is still the player's to type", () => cell(3).State != CellState.Untyped);
        }

        // -----------------------------------------------------------------------------------------
        // Backlog 183: the gestures are rebindable ruleset actions, not hardcoded chords
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// The whole point of backlog 183: the gesture follows the USER'S binding. Rebound through
        /// realm exactly as the key configuration screen rebinds it, the DEFAULT chord goes inert (it
        /// is an unclaimed modifier combo again, so it falls through to the framework untouched) and
        /// the new one erases the word. What it records is unchanged by any of that, because the
        /// binding only decides WHICH press starts the gesture, never what the gesture then does.
        /// </summary>
        [Test]
        public void TestEraseWordFollowsARebind()
        {
            waitForLine();

            type("ab cd");

            rebind(TypeBeatAction.EraseWord, new KeyCombination(InputKey.Shift, InputKey.BackSpace));

            int recorded = 0;
            AddStep("capture frame count", () => recorded = frames.Count);

            AddStep($"press the default chord ({default_chord_modifier}+Backspace)", () =>
            {
                InputManager.PressKey(default_chord_modifier);
                InputManager.Key(Key.BackSpace);
                InputManager.ReleaseKey(default_chord_modifier);
            });

            AddAssert("the old chord did nothing", () => engine.CaretIndex == 5);
            AddAssert("and recorded nothing", () => frames.Count == recorded);

            AddStep("press the NEW chord (Shift+Backspace)", () =>
            {
                InputManager.PressKey(Key.ShiftLeft);
                InputManager.Key(Key.BackSpace);
                InputManager.ReleaseKey(Key.ShiftLeft);
            });

            AddAssert("the new chord erased the word", () => engine.CaretIndex == 3);

            AddAssert("through the ordinary frames, at one timestamp", () =>
            {
                var burst = frames.Skip(recorded).ToList();
                return burst.Count == 2 && burst.All(f => f.IsBackspace) && burst[0].Time == burst[1].Time;
            });

            AddAssert("and the recorded run still re-derives to the live one", reDerivedMatchesLive);
        }

        /// <summary>
        /// TYPING ALWAYS WINS. A gesture rebound onto a bare typeable key is shadowed for as long as
        /// that key would type, which is the only survivable answer: the whole lyric surface is
        /// typeable, so a letter that silently stopped typing could not be recovered from mid-run.
        ///
        /// <para>Non-vacuous by construction: 'a' is the first cell of this line, so if the gesture
        /// won the press the line could never be completed at all.</para>
        /// </summary>
        [Test]
        public void TestAGestureReboundOntoALetterIsShadowedByTyping()
        {
            waitForLine();

            rebind(TypeBeatAction.SelectBackToTypo, new KeyCombination(InputKey.A));

            type("ab cd ef");

            AddAssert("every key typed", () =>
                engine.IsLineComplete && engine.Lines[0].Cells.All(c => c.State == CellState.Correct));
            AddAssert("and no selection was ever offered", () => playfield.CurrentRetypeSelection == null);
        }

        /// <summary>
        /// Hold to erase, still by the WORD (backlog 182's repeat behaviour, unchanged by the binding
        /// rework: repeats are handled on the raw key path exactly as the plain backspace's are).
        /// Proved from the recording rather than by watching the caret, because that is what
        /// distinguishes word erases from character ones: each gesture invocation stamps its whole
        /// burst with the one timestamp it was judged at, so three presses of a fully typed
        /// "ab cd ef" leave three groups of 2, 3 and 3 backspaces, not eight groups of one.
        /// </summary>
        [Test]
        public void TestHoldingEraseWordRepeatsWordByWord()
        {
            waitForLine();

            type("ab cd ef");

            int recorded = 0;
            AddStep("capture frame count", () => recorded = frames.Count);

            AddStep($"hold {default_chord_modifier}+Backspace", () =>
            {
                InputManager.PressKey(default_chord_modifier);
                InputManager.PressKey(Key.BackSpace);
            });

            AddUntilStep("the line was erased", () => engine.CaretIndex == 0);

            AddStep("release", () =>
            {
                InputManager.ReleaseKey(Key.BackSpace);
                InputManager.ReleaseKey(default_chord_modifier);
            });

            AddAssert("in three word-sized bursts", () =>
            {
                var burst = frames.Skip(recorded).ToList();

                return burst.All(f => f.IsBackspace)
                       && burst.GroupBy(f => f.Time).Select(g => g.Count()).SequenceEqual(new[] { 2, 3, 3 });
            });
        }

        /// <summary>
        /// The delay before a held Backspace repeats, and the time between repeats, are real time whatever the song's speed:
        /// at a high speed a slightly long tap still erases one letter.
        /// </summary>
        [TestCase(1.0)]
        [TestCase(2.0)]
        public void TestHeldBackspaceKeepsRealTimeAtEverySpeed(double rate)
        {
            const int cells = 8;

            Stopwatch held = null!;
            var erasedAt = new List<double>();

            AddStep("load player", () => LoadPlayer(rate == 1 ? Array.Empty<Mod>() : new Mod[] { new TypeBeatModDoubleTime { SpeedChange = { Value = rate } } }));
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
            waitForLine();
            type("ab cd ef");

            AddStep("hold Backspace", () =>
            {
                playfield.OnUpdate += _ =>
                {
                    while (held != null && erasedAt.Count < cells - engine.CaretIndex)
                        erasedAt.Add(held.Elapsed.TotalMilliseconds);
                };

                held = Stopwatch.StartNew();
                InputManager.PressKey(Key.BackSpace);
            });
            AddUntilStep("the line was erased", () => erasedAt.Count == cells);
            AddStep("let go", () => InputManager.ReleaseKey(Key.BackSpace));

            // Lower bounds only: a busy machine is late, never early.
            AddAssert("the first repeat waits a quarter of a second", () => erasedAt[1], () => Is.GreaterThan(240));
            AddAssert("and the rest follow one by one", () => erasedAt[^1], () => Is.GreaterThan(240 + (cells - 2) * 65));
        }

        /// <summary>Under Conductor a caret gone back behind the song all but stops it, and a held Backspace erases on.</summary>
        [Test]
        public void TestHeldBackspaceErasesOnWhileConductorWaits()
        {
            AddStep("a line sung in its first moments", () => otherLines = new[] { ("ab cd ef", 0, 900, 600000), ("g", 700000, 800000, 1200000) });
            AddStep("load player with Conductor", () => LoadPlayer(new Mod[] { new TypeBeatModPuppeteer() }));
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
            waitForLine();
            type("ab cd ef");
            AddAssert("line complete", () => engine.CaretIndex, () => Is.EqualTo(8));
            AddUntilStep("the song has passed it", () => engine.LastUpdateTime > 1500);

            AddStep("hold Backspace", () => InputManager.PressKey(Key.BackSpace));
            AddUntilStep("the line was erased", () => engine.CaretIndex == 0);
            AddStep("let go", () => InputManager.ReleaseKey(Key.BackSpace));
        }

        /// <summary>Another key ends the erasing, though Backspace is still down.</summary>
        [Test]
        public void TestAHeldBackspaceStopsForAnotherKey()
        {
            Stopwatch since = null!;

            waitForLine();
            type("ab cd ef");
            AddStep("hold Backspace, then type a letter", () =>
            {
                InputManager.PressKey(Key.BackSpace);
                InputManager.Key(Key.F);
                since = Stopwatch.StartNew();
            });
            AddUntilStep("wait past the delay", () => since.ElapsedMilliseconds > 400);
            AddAssert("nothing more was erased", () => engine.CaretIndex, () => Is.EqualTo(8));
            AddStep("let go", () => InputManager.ReleaseKey(Key.BackSpace));
        }

        #region Harness

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        /// <summary>
        /// The key bindings live in the shared test realm, so a rebind made by one test would
        /// otherwise be inherited by every test after it (and by every other fixture in the run).
        /// Put back on both sides of each test rather than one, so a test that fails part way through
        /// still leaves the defaults behind.
        ///
        /// <para>Grouped by ACTION rather than walked binding by binding, because since backlog 241
        /// an action can have more than one default (the line skip takes both Enter keys). Walking
        /// the defaults flat wrote every one of an action's combinations onto the same first row and
        /// left the rest of its rows holding the last one, which unbound plain Enter.</para>
        /// </summary>
        [SetUpSteps]
        public void RestoreBindingsBefore() => restoreDefaultBindings();

        [TearDownSteps]
        public void RestoreBindingsAfter() => restoreDefaultBindings();

        private void restoreDefaultBindings() => AddStep("restore default bindings", () => realm.Write(r =>
        {
            foreach (var defaults in new TypeBeatRuleset().GetDefaultKeyBindings().GroupBy(b => (int)(TypeBeatAction)b.Action))
            {
                var rows = r.All<RealmKeyBinding>()
                            .Where(b => b.RulesetName == "typebeat" && b.ActionInt == defaults.Key)
                            .ToList();

                foreach ((var row, var binding) in rows.Zip(defaults))
                    row.KeyCombination = binding.KeyCombination;
            }
        }));

        private TypeBeatInputManager rulesetInput => Player.ChildrenOfType<TypeBeatInputManager>().Single();

        /// <summary>
        /// Move <paramref name="action"/> onto <paramref name="combination"/> the way the key
        /// configuration screen does: write the ruleset's realm row and let the gameplay key-binding
        /// container's own realm subscription pick it up. Waits on the container actually holding the
        /// new binding, which is also what proves gameplay is reading THAT list and not a hardcoded
        /// chord or a stale copy of the defaults.
        /// </summary>
        private void rebind(TypeBeatAction action, KeyCombination combination)
        {
            AddStep($"rebind {action} to {combination}", () => realm.Write(r =>
            {
                var row = r.All<RealmKeyBinding>()
                           .First(b => b.RulesetName == "typebeat" && b.ActionInt == (int)action);

                row.KeyCombination = combination;
            }));

            AddUntilStep("gameplay picked the rebind up", () => rulesetInput.CurrentGestureBindings
                                                                           .Any(b => b.GetAction<TypeBeatAction>() == action && b.KeyCombination.Equals(combination)));
        }

        /// <summary>
        /// Whether re-deriving the recorded frames through the legacy encode/decode reproduces the
        /// live engine. The same contract <see cref="TestBothGesturesRecordAndReDeriveExactly"/>
        /// pins under the default binds, reused to show a rebind changes none of it.
        /// </summary>
        private bool reDerivedMatchesLive()
        {
            var live = engine;
            var replayed = reDerive();

            bool cellsMatch = live.Lines[0].Cells.Zip(replayed.Lines[0].Cells)
                                  .All(pair => pair.First.State == pair.Second.State
                                               && pair.First.TypedChar == pair.Second.TypedChar
                                               && Nullable.Equals(pair.First.JudgedDelta, pair.Second.JudgedDelta));

            return cellsMatch
                   && replayed.CaretIndex == live.CaretIndex
                   && replayed.MaxCombo == live.MaxCombo
                   && replayed.Combo == live.Combo
                   && replayed.Mistypes == live.Mistypes
                   && replayed.LiveAccuracy == live.LiveAccuracy;
        }

        private void waitForLine() => AddUntilStep("line 0 active", () => engine.ActiveLineIndex == 0);

        /// <summary>
        /// Load the player again WITHOUT the scene's Fletcher mod. The scene pins the caret with that
        /// mod for every gesture that acts on a fully typed line, but the line skip is CARET MOVEMENT
        /// and only an unpinned caret has anywhere to be moved to, so the two Enter tests pick the
        /// stack the gesture exists on. LoadPlayer is the same per-test idiom the push-warning scene
        /// uses for the same reason.
        ///
        /// <para>The wait is part of the reload, not an optional extra (backlog 341): LoadPlayer swaps
        /// <c>Player</c> for a NEW instance synchronously but loads it asynchronously, and that
        /// instance's <c>DrawableRuleset</c> stays null until its load has run. Without the wait the
        /// very next read of <see cref="engine"/> (the first poll of <see cref="waitForLine"/>) raced
        /// the load and threw from <see cref="playfield"/> whenever the machine was busy enough for
        /// the load to lose. Same wait as <see cref="SetUpSteps"/> and every other scene's reload.</para>
        /// </summary>
        private void reloadWithoutFletcher()
        {
            AddStep("load player without Fletcher (unpinned caret)", () => LoadPlayer());
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
        }

        private TypingCell cell(int index) => engine.Lines[0].Cells[index];

        /// <summary>Type a run of characters as real key presses (letters and spaces only).</summary>
        private void type(string characters) => AddStep($"type \"{characters}\"", () =>
        {
            foreach (char c in characters)
                InputManager.Key(c == ' ' ? Key.Space : Key.A + (c - 'a'));
        });

        /// <summary>
        /// The raw modifier the SHIPPED defaults chord the two recovery gestures with on this
        /// platform: Control everywhere, and the Command key - which osuTK calls
        /// <see cref="Key.LWin"/> and the framework reports as <c>SuperPressed</c> - on macOS. Kept
        /// as a raw key because that is what the input manager presses; the two cannot drift apart
        /// silently, since a modifier that disagreed with the ruleset's default would simply stop
        /// triggering the gesture and every pin below would fail.
        /// </summary>
        private static readonly Key default_chord_modifier = RuntimeInfo.OS == RuntimeInfo.Platform.macOS ? Key.LWin : Key.ControlLeft;

        /// <summary>
        /// One press of <paramref name="key"/> on the shipped DEFAULT recovery chord (<see
        /// cref="default_chord_modifier"/>), released again after. Every pin that drives a default
        /// chord goes through here, so the scene exercises the chord the platform under test
        /// actually ships rather than one hardcoded for Windows.
        /// </summary>
        private void recoveryChord(Key key) => AddStep($"press {default_chord_modifier}+{key}", () =>
        {
            InputManager.PressKey(default_chord_modifier);
            InputManager.Key(key);
            InputManager.ReleaseKey(default_chord_modifier);
        });

        /// <summary>
        /// One press of <paramref name="key"/> with Control held, released again after - a literal
        /// Ctrl chord, for the pins that REBIND a gesture onto one and then press it. The default
        /// chord is <see cref="recoveryChord"/>'s to press.
        /// </summary>
        private void ctrl(Key key) => AddStep($"press Ctrl+{key}", () =>
        {
            InputManager.PressKey(Key.ControlLeft);
            InputManager.Key(key);
            InputManager.ReleaseKey(Key.ControlLeft);
        });

        /// <summary>
        /// Re-derive the recorded run into a fresh engine THROUGH the legacy frame mapping (encode,
        /// then decode the way <c>LegacyScoreDecoder.convertFrame</c> does), fed by
        /// <see cref="ReplayEngineFeed.Apply"/>, which is the one definition of how a recorded frame
        /// reaches an engine. Nothing about the two gestures is reconstructed here: they left behind
        /// ordinary frames, so this is the ordinary playback path.
        /// </summary>
        private TypingEngine reDerive()
        {
            var dummy = new Beatmap();

            var map = Player.GameplayState.Beatmap;
            var replayed = TypeBeatReplayScorer.CreateEngine(map,
                map.HitObjects.OfType<TypeBeatHitObject>().ToList(), Player.GameplayState.Mods, RateWindowRule.ScaledByRate);

            foreach (var frame in frames)
            {
                var legacy = frame.ToLegacy(dummy);
                double storedTime = Math.Round(legacy.Time);

                var decoded = new TypeBeatReplayFrame();
                decoded.FromLegacy(new LegacyReplayFrame(storedTime, legacy.MouseX, legacy.MouseY, legacy.ButtonState), dummy);
                decoded.Time = storedTime;

                ReplayEngineFeed.Apply(replayed, decoded);
            }

            return replayed;
        }

        #endregion
    }
}

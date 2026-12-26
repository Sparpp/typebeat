// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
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
    /// End-to-end recording coverage: real key presses through the whole input stack (a live
    /// <see cref="typebeat.Game.Screens.Play.Player"/> with the standard record target) must land
    /// in the score's replay as one frame per EFFECTIVE input, in order, with integral times that
    /// are exactly the times the engine judged at. Feeding the recorded frames into a fresh
    /// <see cref="TypingEngine"/> (the same call sequence replay playback makes) must then
    /// reproduce the live engine's state, which is the determinism contract that makes both replay
    /// watching and future score recalculation possible.
    ///
    /// <para>Since backlog 180 it also covers the one live mod stack that records a DIFFERENT
    /// judgement era: Hard Rock reverts to the classic point-target rule, so its CONFIG frame
    /// carries flags bit 2 clear. That is why the player is loaded per test rather than by the base
    /// fixture's automatic step (<see cref="HasCustomSteps"/>), and why the shared invariants take
    /// the era as an argument.</para>
    /// </summary>
    public partial class TestSceneTypeBeatReplayRecording : PlayerTestScene
    {
        private LyricLine recordedLine = null!;

        protected override Ruleset CreatePlayerRuleset() => new TypeBeatRuleset();

        // Each test loads its own player, because one of them loads it under Hard Rock.
        protected override bool HasCustomSteps => true;

        private TypeBeatPlayfield playfield => (TypeBeatPlayfield)Player.DrawableRuleset.Playfield;

        private List<TypeBeatReplayFrame> frames => Player.GameplayState.Score.Replay.Frames.OfType<TypeBeatReplayFrame>().ToList();

        /// <summary>The recorded frames without the key frames (KEY_DOWN, KEY_UP): the header and the engine's inputs.</summary>
        private List<TypeBeatReplayFrame> inputFrames => frames.Where(f => !f.IsKeyEvent).ToList();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Test";
            beatmap.BeatmapInfo.Metadata.Title = "ReplayRecording";

            // 'z' first proves the vestigial Z action binding does not eat recorded typing. The
            // window is deliberately huge so the test is timing-insensitive.
            recordedLine = new LyricLine
            {
                RawText = "za b",
                StartTime = 0,
                EndTime = 600000,
                SingEndTime = 300000,
                Units = new[]
                {
                    new TimedUnit { Text = "za", StartTime = 0, EndTime = 150000 },
                    new TimedUnit { Text = "b", StartTime = 150000, EndTime = 300000 },
                },
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = recordedLine.StartTime,
                LineIndex = 0,
                Line = recordedLine,
                Granularity = TimingGranularity.Word,
            });

            return beatmap;
        }

        [Test]
        public void TestKeystrokesAreRecordedAndReproduceTheLiveRun()
        {
            CreateTest();

            AddUntilStep("line 0 active", () => playfield.Engine.ActiveLineIndex == 0);

            AddAssert("typing wrong chars through is the default", () => playfield.Engine.AllowWrongInput);

            // Switch to the Gatekeeper (strict) model, which is what this test is about: a rejected
            // key IS recorded (it is an effective engine call) while a gated-off backspace is not.
            AddStep("switch to the strict model", () => playfield.Engine.AllowWrongInput = false);

            AddStep("press Z (correct)", () => InputManager.Key(Key.Z));
            AddStep("press X (wrong, rejected)", () => InputManager.Key(Key.X));
            AddStep("press A (correct)", () => InputManager.Key(Key.A));

            // Strict play never writes an erasable char, so backspace is gated off at the key
            // handler: no engine call, and nothing reaches the recorder.
            int framesBeforeBackspace = 0;
            AddStep("capture frame count", () => framesBeforeBackspace = inputFrames.Count);
            AddStep("press Backspace (gated off)", () => InputManager.Key(Key.BackSpace));
            AddAssert("backspace recorded no input", () => inputFrames.Count == framesBeforeBackspace);
            AddAssert("backspace changed no engine state", () =>
                playfield.Engine.CaretIndex == 2
                && playfield.Engine.Lines[0].Cells[1].State == CellState.Correct
                && playfield.Engine.Lines[0].Cells[1].TypedChar == 'a');

            AddStep("press Space (correct)", () => InputManager.Key(Key.Space));
            AddStep("press B (correct)", () => InputManager.Key(Key.B));

            // EARLY FINISH (bit 4 of the second CONFIG flags word, set by every live stack): this is
            // the map's only line and every typeable cell of it is now typed correctly, so it seals
            // at once and the run finishes, long before the line's own end at 600000. The caret
            // leaves the line with the seal, so IsLineComplete (a caret read) is false here.
            AddAssert("the final line sealed early and the run finished", () => playfield.Engine.IsFinished);

            // The two header frames, then one frame per effective input, in press order.
            AddAssert("frame sequence recorded", () =>
                string.Concat(inputFrames.Select(f => f.Character)) == "\0\u0001\u0002zxa b");

            assertCommonRecordingInvariants(syllableEra: true);
        }

        /// <summary>
        /// With allow-wrong-input on, a wrong char lands in the cell and backspace is live again:
        /// the erase must reach the engine AND be recorded as a 0x08 frame, so the replay still
        /// reproduces the run exactly.
        /// </summary>
        [Test]
        public void TestBackspaceIsRecordedWhenWrongInputIsAllowed()
        {
            CreateTest();

            AddUntilStep("line 0 active", () => playfield.Engine.ActiveLineIndex == 0);

            AddStep("allow wrong input", () => playfield.Engine.AllowWrongInput = true);

            AddStep("press Z (correct)", () => InputManager.Key(Key.Z));
            AddStep("press Q (wrong, typed through)", () => InputManager.Key(Key.Q));
            AddAssert("wrong char landed in the cell", () =>
                playfield.Engine.Lines[0].Cells[1].State == CellState.Wrong
                && playfield.Engine.Lines[0].Cells[1].TypedChar == 'q');

            AddStep("press Backspace (erases 'q')", () => InputManager.Key(Key.BackSpace));
            AddAssert("cell reopened", () =>
                playfield.Engine.Lines[0].Cells[1].State == CellState.Untyped
                && playfield.Engine.CaretIndex == 1);

            AddStep("press A (correct)", () => InputManager.Key(Key.A));
            AddStep("press Space (correct)", () => InputManager.Key(Key.Space));
            AddStep("press B (correct)", () => InputManager.Key(Key.B));

            // EARLY FINISH: the map's only line is fully typed, so it seals now and the run ends
            // (see TestKeystrokesAreRecordedAndReproduceTheLiveRun for why the caret read is false).
            AddAssert("the final line sealed early and the run finished", () => playfield.Engine.IsFinished);

            AddAssert("frame sequence records the erase", () =>
                string.Concat(inputFrames.Select(f => f.Character)) == "\0\u0001\u0002zq\ba b");

            AddAssert("config frame carries allow-wrong-input on", () => frames[0].IsConfig && frames[0].AllowWrongInput);

            assertCommonRecordingInvariants(syllableEra: true);
        }

        /// <summary>
        /// Backlog 180, end to end: a Hard Rock run really is judged on the classic per-character
        /// point targets, and the CONFIG frame it records says so (flags bit 2 CLEAR), so every
        /// future re-derivation of it grades the run the way the player's fingers were graded. The
        /// mod list is the only difference from
        /// <see cref="TestBackspaceIsRecordedWhenWrongInputIsAllowed"/>.
        ///
        /// <para>Backlog 264 end to end as well: the windows are NOT halved any more, so the live
        /// engine's scale is the plain 1.0 and the frame records bit 13 SET to say which era this run
        /// belongs to. The mod fact reaches the engine all the same, because the halved era still has
        /// to be re-derivable for the rows stored under it.</para>
        /// </summary>
        [Test]
        public void TestHardRockRecordsAndReproducesTheClassicEra()
        {
            AddStep("load player under Hard Rock", () => LoadPlayer(new Mod[] { new TypeBeatModHardRock() }));
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);

            AddUntilStep("line 0 active", () => playfield.Engine.ActiveLineIndex == 0);

            AddAssert("Hard Rock is live", () => Player.GameplayState.Mods.OfType<TypeBeatModHardRock>().Any());
            AddAssert("the engine judges on point targets", () => !playfield.Engine.SyllableTiming);
            AddAssert("the windows are no longer halved", () =>
                playfield.Engine.WindowScale == 1
                && playfield.Engine.HardRockFromMod
                && playfield.Engine.UnhalvedHardRockWindows);

            AddStep("allow wrong input", () => playfield.Engine.AllowWrongInput = true);

            AddStep("press Z (correct)", () => InputManager.Key(Key.Z));
            AddStep("press A (correct)", () => InputManager.Key(Key.A));
            AddStep("press Space (correct)", () => InputManager.Key(Key.Space));
            AddStep("press B (correct)", () => InputManager.Key(Key.B));

            // EARLY FINISH: the map's only line is fully typed, so it seals now and the run ends
            // (see TestKeystrokesAreRecordedAndReproduceTheLiveRun for why the caret read is false).
            AddAssert("the final line sealed early and the run finished", () => playfield.Engine.IsFinished);
            AddAssert("frame sequence recorded", () => string.Concat(inputFrames.Select(f => f.Character)) == "\0\u0001\u0002za b");

            // The load-bearing difference, on a cell whose point target is nowhere near the press:
            // 'a' is timed at 75000 and is typed within a second of the line starting, yet it sits
            // inside the span "za" is sung over ([0, 150000]). The syllable rule would call that
            // delta 0; Hard Rock prices the whole 75 seconds, which is emphatically not 0.
            AddAssert("an in-span press is judged tens of seconds off its point target", () =>
            {
                var line = playfield.Engine.Lines[0];
                var span = line.Syllables[line.SyllableIndexOf(1)];
                double pressed = frames.First(f => f.Character == 'a').Time;

                return pressed >= span.StartTime
                       && pressed <= span.EndTime
                       && line.Cells[1].JudgedDelta == pressed - line.Cells[1].TargetTime
                       && line.Cells[1].JudgedDelta < -1000;
            });

            assertCommonRecordingInvariants(syllableEra: false);
        }

        /// <summary>
        /// The KEY frames, end to end through the real input stack: every key the handler receives
        /// going down and coming up (a lone modifier included), numbered 1, 2, 3 in the order each
        /// key is first pressed in the run, the same number again for a key pressed again, each down
        /// frame ahead of the character its press typed and stamped at the same time, and overlapping
        /// keys in the order they went down and came up.
        /// </summary>
        [Test]
        public void TestKeyFramesAreRecordedInEventOrderWithRunNumbers()
        {
            CreateTest();

            AddUntilStep("line 0 active", () => playfield.Engine.ActiveLineIndex == 0);

            AddStep("press and release Left Shift", () =>
            {
                InputManager.PressKey(Key.LShift);
                InputManager.ReleaseKey(Key.LShift);
            });
            AddStep("press Z", () => InputManager.Key(Key.Z));
            AddStep("hold A", () => InputManager.PressKey(Key.A));
            AddStep("hold Space", () => InputManager.PressKey(Key.Space));
            AddStep("release A and Space", () =>
            {
                InputManager.ReleaseKey(Key.A);
                InputManager.ReleaseKey(Key.Space);
            });
            AddStep("press and release Left Shift again", () =>
            {
                InputManager.PressKey(Key.LShift);
                InputManager.ReleaseKey(Key.LShift);
            });
            AddStep("press B", () => InputManager.Key(Key.B));

            AddAssert("the final line sealed early and the run finished", () => playfield.Engine.IsFinished);

            AddAssert("key frames and characters in event order", () => describe(frames.Skip(3)),
                () => Is.EqualTo("+1 -1 +2 z -2 +3 a +4 _ -3 -4 +1 -1 +5 b -5"));

            AddAssert("each down frame is stamped with its character's time", () =>
                "zab".All(c => frames.Single(f => f.Character == c).Time == frames[frames.FindIndex(f => f.Character == c) - 1].Time));

            assertCommonRecordingInvariants(syllableEra: true);
        }

        /// <summary>
        /// A press whose text commit lands a frame after its key, with the key already back up by
        /// then: the character is written at the key's own time, so the up frame (made earlier, in
        /// the key's own frame) is held until the character is written and the stream stays in
        /// order: down, character, up.
        /// </summary>
        [Test]
        public void TestAKeyUpWaitsForItsLateCharacter()
        {
            CreateTest();

            AddUntilStep("line 0 active", () => playfield.Engine.ActiveLineIndex == 0);

            AddStep("tap Z, its commit a frame late", () =>
            {
                ((KeycapManualInputManager)InputManager).TextInput.CommitLateOnNextPress("z");
                InputManager.Key(Key.Z);
            });
            AddUntilStep("typed", () => inputFrames.Count == 4);
            AddStep("press A", () => InputManager.Key(Key.A));
            AddStep("press Space", () => InputManager.Key(Key.Space));
            AddStep("press B", () => InputManager.Key(Key.B));

            AddAssert("the run finished", () => playfield.Engine.IsFinished);
            AddAssert("down, character, up", () => describe(frames.Skip(3)),
                () => Is.EqualTo("+1 z -1 +2 a -2 +3 _ -3 +4 b -4"));

            assertCommonRecordingInvariants(syllableEra: true);
        }

        /// <summary>Key frames as +n (down) and -n (up), characters as themselves, a space as '_'.</summary>
        private static string describe(IEnumerable<TypeBeatReplayFrame> recorded) =>
            string.Join(" ", recorded.Select(f => f.IsKeyDown ? $"+{f.KeyNumber}" : f.IsKeyUp ? $"-{f.KeyNumber}" : f.Character == ' ' ? "_" : f.Character.ToString()));

        /// <summary>
        /// <paramref name="syllableEra"/> is the judgement rule the run was played under, which
        /// since backlog 180 is a property of the MOD STACK: every stack but Hard Rock judges on
        /// syllable spans, Hard Rock on classic point targets. It decides what the CONFIG frame must
        /// say and what ladder the re-derivation below has to use.
        /// </summary>
        private void assertCommonRecordingInvariants(bool syllableEra)
        {
            AddAssert("config frame leads and captures allow-wrong-input", () =>
                frames[0].IsConfig && frames[0].AllowWrongInput == playfield.Engine.AllowWrongInput);

            AddAssert("extended header records editor-aligned targets", () =>
                frames[1].IsConfigExtended && frames[1].AlignSubdivisionTargets && playfield.Engine.AlignSubdivisionTargets);

            // EARLY FINISH, bit 4 of the second CONFIG flags word: stamped for EVERY live stack, so
            // the extended header has to say so or a re-derivation would seal the final line at its
            // end instead of at the player's last word.
            AddAssert("extended header records the early finish", () =>
                frames[1].IsConfigExtended && frames[1].EarlyFinish && playfield.Engine.EarlyFinish);

            AddAssert("times are integral and monotonic", () =>
                frames.All(f => f.Time == Math.Round(f.Time))
                && frames.Zip(frames.Skip(1)).All(pair => pair.First.Time <= pair.Second.Time));

            // The config frame is the ERA carrier (backlog 179, flags bit 2), and since backlog 180
            // the era is whatever the mod stack selected: the header has to say which, or every
            // re-derivation of this run would judge it on a rule it was not played under.
            AddAssert($"config frame records the {(syllableEra ? "syllable-span" : "classic point-target")} era", () =>
                frames[0].IsConfig
                && frames[0].SyllableTiming == syllableEra
                && playfield.Engine.SyllableTiming == syllableEra);

            // Backlog 181's era bit (flags bit 3), which unlike the one above is NOT a property of
            // the mod stack: live play types a wrong letter on a word gap through under every stack,
            // Hard Rock included, because it is the input model rather than a judgement window. A
            // replay written before it exists carries the bit clear and keeps its rejections.
            AddAssert("config frame records the gap-typo input model", () =>
                frames[0].IsConfig
                && frames[0].WrongInputOnWordGaps
                && playfield.Engine.WrongInputOnWordGaps);

            // Backlog 184's era bit (flags bit 4), on the same terms as the one above: live play owes
            // a space at every gap under every mod stack, and a replay written before it carries the
            // bit clear so its misplaced spaces keep the caret they were played with.
            AddAssert("config frame records the strict-space rules", () =>
                frames[0].IsConfig
                && frames[0].StrictSpaces
                && playfield.Engine.StrictSpaces);

            // Backlog 247's era bit (flags bit 8), stamped for EVERY stack, Hard Rock included,
            // where it is inert (SyllableTiming is off there): recording it uniformly is the same
            // convention bits 3, 4, 6 and 7 follow, and a replay written before it exists carries
            // the bit clear so its burst first chars keep the whole span they were paid on.
            AddAssert("config frame records the first-char hybrid", () =>
                frames[0].IsConfig
                && frames[0].FirstCharTiming
                && playfield.Engine.FirstCharTiming);

            // Backlog 259's era bit (flags bit 10), stamped for EVERY stack: no mod has an opinion
            // about when a line's combo break lands, and a replay written before it exists carries
            // the bit clear so its seals still wipe the whole run they were played to wipe.
            AddAssert("config frame records the back-dated seal break", () =>
                frames[0].IsConfig
                && frames[0].BackDatedSealBreak
                && playfield.Engine.BackDatedSealBreak);

            // Backlog 260's era bit (flags bit 11), stamped for EVERY stack on the same terms: no mod
            // has an opinion about what a word skip costs, and a replay written before it exists
            // carries the bit clear so its skips still drop the gap increment they were played to drop.
            AddAssert("config frame records the lossless skip reclaim", () =>
                frames[0].IsConfig
                && frames[0].LosslessSkipReclaim
                && playfield.Engine.LosslessSkipReclaim);

            // Backlog 262's era bit (flags bit 12), stamped for EVERY stack on the same terms: no mod
            // has an opinion about what a second accident costs, and a replay written before it exists
            // carries the bit clear so its breaks still throw away the claim they displaced.
            AddAssert("config frame records the displaced-claim fold", () =>
                frames[0].IsConfig
                && frames[0].FoldsDisplacedClaim
                && playfield.Engine.FoldsDisplacedClaim);

            // Backlog 264's era bit (flags bit 13), stamped for EVERY stack on the same terms even
            // though only Hard Rock reads it: a replay written before it exists carries the bit clear
            // so a stored Hard Rock run is still graded against the halved windows it was played on.
            AddAssert("config frame records the unhalved Hard Rock windows", () =>
                frames[0].IsConfig
                && frames[0].UnhalvedHardRockWindows
                && playfield.Engine.UnhalvedHardRockWindows);

            // The first line's head start (flags bit 16), stamped for EVERY stack on the same terms:
            // where the first line opens is not a mod's business, and a replay written before it
            // exists carries the bit clear so its first line re-derives on the old gate.
            AddAssert("config frame records the first line's head start", () =>
                frames[0].IsConfig
                && frames[0].FirstLineLeadIn
                && playfield.Engine.FirstLineLeadIn);

            // Backlog 347's era, the first bit of the SECOND flags word: the extended header follows
            // the CONFIG frame directly, at the same time, stamped for EVERY stack. A replay written
            // before it has no such frame, which reads as the combo break at five. Bit 1, the second
            // input era (no rush cap, the word-skip undo, the Gatekeeper space and the retype
            // anchor), rides the same frame on the same terms.
            AddAssert("extended config frame follows and records both second-word eras", () =>
                frames[1].IsConfigExtended
                && frames[1].Time == frames[0].Time
                && frames[1].RushCapCostsAccuracy
                && playfield.Engine.RushCapCostsAccuracy
                && frames[1].InputEra2
                && playfield.Engine.InputEra2
                && frames.Count(f => f.IsConfigExtended) == 1);

            // The THIRD flags word follows it at the same time, again under every stack. A replay written
            // before it has no such frame, and plays by the rules InputEra3 replaced.
            AddAssert("third config frame follows and records the third input era", () =>
                frames[2].IsConfigThird
                && frames[2].Time == frames[0].Time
                && frames[2].InputEra3
                && playfield.Engine.InputEra3
                && frames.Count(f => f.IsConfigThird) == 1);

            // The recorded time IS the time the cell was judged at. Under the live rule that no
            // longer reads as "target + delta": 'z' OPENS its syllable, so since backlog 247 its
            // judged delta is the recorded time's distance from the span's start (here equal to the
            // point delta, because the span opens on the cell's own target), and Hard Rock prices
            // the same press off the point target outright. The cell that tells the two eras apart
            // is 'a', the span's NON-first cell: in the syllable era an in-span press on it judges
            // 0, and under Hard Rock its distance from a point target tens of seconds away (the
            // Hard Rock test pins that half). The determinism assertion below is what turns either
            // into a check, by re-deriving every delta from these times alone.
            AddAssert("the recorded press landed inside its syllable and was judged on the era's rule", () =>
            {
                var line = playfield.Engine.Lines[0];
                var span = line.Syllables[line.SyllableIndexOf(0)];

                bool inSpan = frames.First(f => f.Character == 'z').Time >= span.StartTime && frames.First(f => f.Character == 'z').Time <= span.EndTime;

                return inSpan
                       && line.Cells[0].JudgedDelta == frames.First(f => f.Character == 'z').Time - (syllableEra ? span.StartTime : line.Cells[0].TargetTime)
                       && line.Cells[1].JudgedDelta == (syllableEra ? 0 : frames.First(f => f.Character == 'a').Time - line.Cells[1].TargetTime);
            });

            // Determinism: replaying the recorded frames into a fresh engine (the exact call
            // sequence the replay feeder makes) reproduces the live engine's state.
            AddAssert("recorded frames reproduce the live engine state", () =>
            {
                var live = playfield.Engine;

                var map = Player.GameplayState.Beatmap;
                var replayed = TypeBeatReplayScorer.CreateEngine(map,
                    map.HitObjects.OfType<TypeBeatHitObject>().ToList(), Player.GameplayState.Mods, RateWindowRule.ScaledByRate);

                foreach (var frame in frames)
                    ReplayEngineFeed.Apply(replayed, frame);

                // A real playback keeps ticking its clock past the last recorded frame (the feeder
                // drives it up to the playhead every tick), and since EARLY FINISH the final line
                // seals on the first Update AFTER its last cell is typed. Feeding the frames alone
                // stops one tick short of that seal, so tick the replayed engine to the last frame's
                // own time, which is what the live playfield did the instant the player's last
                // keystroke landed. Time-independent under the seal (finishedEarly reads no clock),
                // so any time at or past the last press reproduces the live result.
                replayed.Update(frames[^1].Time);

                bool cellsMatch = live.Lines[0].Cells.Zip(replayed.Lines[0].Cells)
                                      .All(pair => pair.First.State == pair.Second.State
                                                   && pair.First.TypedChar == pair.Second.TypedChar
                                                   && Nullable.Equals(pair.First.JudgedDelta, pair.Second.JudgedDelta));

                return cellsMatch
                       && replayed.MaxCombo == live.MaxCombo
                       && replayed.CaretIndex == live.CaretIndex
                       && replayed.ConsecutiveWrongKeys == live.ConsecutiveWrongKeys
                       && replayed.LiveAccuracy == live.LiveAccuracy;
            });
        }
    }
}

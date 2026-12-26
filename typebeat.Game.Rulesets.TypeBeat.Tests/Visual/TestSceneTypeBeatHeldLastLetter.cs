// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using NUnit.Framework;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Play;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A held last letter keeps the caret on its line (<see cref="TypingEngine.CaretWaitsOnHold"/>) through the
    /// real key handler, with the automatic hand-over (Manual Newlines off). "ho" holds its 'o' over
    /// [2000, 3000], and "a" starts at 3500, so its entry window is open from 2000.
    /// </summary>
    public partial class TestSceneTypeBeatHeldLastLetter : PlayerTestScene
    {
        protected override bool HasCustomSteps => true;

        protected override Ruleset CreatePlayerRuleset() => new TypeBeatRuleset();

        protected override TestPlayer CreatePlayer(Ruleset ruleset) => new HeldPlayer();

        private DrawableTypeBeatRuleset drawableRuleset => (DrawableTypeBeatRuleset)Player.DrawableRuleset;

        private TypingEngine engine => drawableRuleset.Engine;

        private EmulatedTextInput os => ((KeycapManualInputManager)InputManager).TextInput;

        private TypeBeatRulesetConfigManager config => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };
            beatmap.BeatmapInfo.Ruleset = ruleset;

            var held = new LyricLine
            {
                RawText = "ho", StartTime = 1000, EndTime = 3500, SingEndTime = 3000,
                Units = new[]
                {
                    new TimedUnit
                    {
                        Text = "ho", StartTime = 1000, EndTime = 3000, Source = TimingSource.Explicit,
                        Objects = new WordObjects { Holds = new[] { new WordHold(1, 2000, 3000) } },
                    },
                },
            };

            var next = new LyricLine
            {
                RawText = "a", StartTime = 3500, EndTime = 6000, SingEndTime = 4500,
                Units = new[] { new TimedUnit { Text = "a", StartTime = 3500, EndTime = 4500, Source = TimingSource.Explicit } },
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = held.StartTime, LineIndex = 0, Line = held, Granularity = TimingGranularity.Word });
            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = next.StartTime, LineIndex = 1, Line = next, Granularity = TimingGranularity.Word });

            return beatmap;
        }

        private void load()
        {
            AddStep("no key left down by an earlier test", () =>
            {
                InputManager.ReleaseKey(Key.O);
                InputManager.ReleaseKey(Key.A);
            });
            AddStep("space to skip off, manual newlines off", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.SpaceSkipsWord, false);
                config.SetValue(TypeBeatRulesetSetting.ManualNewlines, false);
            });
            AddStep("load", () => LoadPlayer());
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
        }

        private void holdAt(double time)
        {
            AddStep($"hold the clock at {time}", () => ((HeldGameplayClock)Player.GameplayClockContainer).HoldAt(time));
            AddUntilStep($"the clock is at {time}", () => drawableRuleset.FrameStableClock.CurrentTime == time);
        }

        [Test]
        public void TestTheCaretWaitsOnTheHeldLetterUntilItIsLetGo()
        {
            load();
            holdAt(1000);
            AddStep("type h", () => InputManager.Key(Key.H));
            holdAt(2100);
            AddStep("press and hold o", () => InputManager.PressKey(Key.O));
            AddUntilStep("the hold is down", () => engine.ActiveHold != null);
            holdAt(2400);
            AddAssert("the caret waits on the line", () => (engine.ActiveLineIndex, engine.CaretIndex), () => Is.EqualTo((0, 2)));
            AddStep("let go of o", () => InputManager.ReleaseKey(Key.O));
            AddAssert("the caret moved on at the release", () => engine.ActiveHold == null && engine.ActiveLineIndex == 1 && engine.CaretIndex == 0);
        }

        /// <summary>
        /// Two keys down in one frame whose text both arrives a frame late: the 'o' opens the hold when its text
        /// resolves, and the 'a' resolves after it with the hold down and no release before it. The engine moves
        /// the waiting caret on first and types the 'a' on the next line, as the immediate roll did, rather than
        /// the key handler dropping it on a line that reads finished.
        /// </summary>
        [Test]
        public void TestALetterResolvedAfterTheHoldOpenedLandsOnTheNextLine()
        {
            load();
            holdAt(1000);
            AddStep("type h", () => InputManager.Key(Key.H));
            holdAt(2100);
            AddStep("press o and a together, their text a frame late", () =>
            {
                os.CommitLateOnNextPress("o");
                os.CommitLateOnNextPress("a");
                InputManager.PressKey(Key.O);
                InputManager.PressKey(Key.A);
            });
            AddUntilStep("the 'o' resolved and opened its hold", () => engine.ActiveHold != null);
            AddWaitStep("the 'a' resolves in the same pairing", 1);
            AddAssert("the 'a' is typed on the next line", () => engine.Lines[1].Cells[0].State, () => Is.EqualTo(CellState.Correct));
            AddAssert("with the hold still down", () => engine.ActiveHold?.LineIndex, () => Is.EqualTo(0));
            AddStep("let go", () =>
            {
                InputManager.ReleaseKey(Key.A);
                InputManager.ReleaseKey(Key.O);
            });
        }

        /// <summary>
        /// With the 'o' held down, a key that types nothing (the volume, Caps Lock, a mark these lyrics do not ask for)
        /// leaves the hold down, and one the play uses ends it.
        /// </summary>
        [TestCase(Key.VolumeUp, false)]
        [TestCase(Key.CapsLock, false)]
        [TestCase(Key.Up, false)]
        [TestCase(Key.Semicolon, false)]
        [TestCase(Key.X, true)]
        [TestCase(Key.BackSpace, true)]
        public void TestOnlyAKeyThatTypesEndsTheHold(Key other, bool ends)
        {
            load();
            holdAt(1000);
            AddStep("type h", () => InputManager.Key(Key.H));
            holdAt(2100);
            AddStep("press and hold o", () => InputManager.PressKey(Key.O));
            AddUntilStep("the hold is down", () => engine.ActiveHold != null);
            holdAt(2400);
            AddStep($"press {other}", () => InputManager.Key(other));
            AddWaitStep("let its text resolve", 2);
            AddAssert(ends ? "the hold ended" : "the hold is still down", () => engine.ActiveHold == null, () => Is.EqualTo(ends));
            AddStep("let go of o", () => InputManager.ReleaseKey(Key.O));
        }

        private partial class HeldPlayer : TestPlayer
        {
            protected override GameplayClockContainer CreateGameplayClockContainer(WorkingBeatmap beatmap, double gameplayStart)
                => new HeldGameplayClock(beatmap, gameplayStart);
        }

        private partial class HeldGameplayClock : MasterGameplayClockContainer
        {
            public HeldGameplayClock(WorkingBeatmap beatmap, double gameplayStart)
                : base(beatmap, gameplayStart)
            {
            }

            /// <summary>Stops time without pausing, so input stays live.</summary>
            public void HoldAt(double time)
            {
                GameplayClock.Stop();
                Seek(time);
            }
        }
    }
}

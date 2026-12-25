// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Testing;
using osu.Framework.Utils;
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
    /// While a hold is down, the player's caret rides the held letter's track with the hold, as the sung caret does,
    /// rather than jumping to the next letter and waiting there. "hoe" holds its 'o' over [2000, 3000].
    /// </summary>
    public partial class TestSceneTypeBeatHoldCaretRide : PlayerTestScene
    {
        protected override bool HasCustomSteps => true;

        protected override Ruleset CreatePlayerRuleset() => new TypeBeatRuleset();

        protected override TestPlayer CreatePlayer(Ruleset ruleset) => new HeldPlayer();

        private DrawableTypeBeatRuleset drawableRuleset => (DrawableTypeBeatRuleset)Player.DrawableRuleset;

        private TypingEngine engine => drawableRuleset.Engine;

        private LyricStage stage => drawableRuleset.ChildrenOfType<LyricStage>().Single();

        /// <summary>The two lines the sweep test plays in place of the caret test's one.</summary>
        private bool holdsOnFirstLetters;

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            if (holdsOnFirstLetters)
                return firstLetterHolds(ruleset);

            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };
            beatmap.BeatmapInfo.Ruleset = ruleset;

            var line = new LyricLine
            {
                RawText = "hoe", StartTime = 1000, EndTime = 5000, SingEndTime = 3500,
                Units = new[]
                {
                    new TimedUnit
                    {
                        Text = "hoe", StartTime = 1000, EndTime = 3500, Source = TimingSource.Explicit,
                        Objects = new WordObjects { Holds = new[] { new WordHold(1, 2000, 3000) } },
                    },
                },
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = line.StartTime, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word });
            return beatmap;
        }

        private static IBeatmap firstLetterHolds(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };
            beatmap.BeatmapInfo.Ruleset = ruleset;

            for (int i = 0; i < 2; i++)
            {
                double start = 1000 + i * 4000;
                var line = new LyricLine
                {
                    RawText = "ooh", StartTime = start, EndTime = start + 4000, SingEndTime = start + 3500,
                    Units = new[]
                    {
                        new TimedUnit
                        {
                            Text = "ooh", StartTime = start + 1000, EndTime = start + 3500, Source = TimingSource.Explicit,
                            Objects = new WordObjects { Holds = new[] { new WordHold(0, start + 1000, start + 2000) } },
                        },
                    },
                };

                beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = start, LineIndex = i, Line = line, Granularity = TimingGranularity.Word });
            }

            return beatmap;
        }

        /// <summary>
        /// The sung underline of a line that opens on a held letter is empty before the song gets there, once the song has
        /// left the line, and throughout with no playhead.
        /// </summary>
        [TestCase(CaretStyle.None)]
        [TestCase(CaretStyle.Line)]
        public void TestTheUnderlineIsEmptyBeforeAHeldFirstLetterIsSung(CaretStyle style)
        {
            AddStep("playhead style", () =>
            {
                holdsOnFirstLetters = true;
                config.SetValue(TypeBeatRulesetSetting.SungCaretStyle, style);
            });
            AddStep("load", () => LoadPlayer());
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);

            holdAt(1500);
            AddAssert("nothing underlined yet", () => (swept(0), swept(1)), () => Is.EqualTo((0f, 0f)));

            holdAt(2500);
            AddUntilStep("underlined during the hold only with a playhead", () => swept(0) > 0, () => Is.EqualTo(style != CaretStyle.None));
            AddAssert("the next line is not", () => swept(1), () => Is.Zero);

            holdAt(5500);
            AddUntilStep("nothing underlined between the lines", () => (swept(0), swept(1)), () => Is.EqualTo((0f, 0f)));

            AddStep("restore", () =>
            {
                holdsOnFirstLetters = false;
                config.SetValue(TypeBeatRulesetSetting.SungCaretStyle, TypeBeatRulesetConfigManager.DEFAULT_SUNG_CARET_STYLE);
            });

            float swept(int line) => stage.DisplayAt(line)!.SweepFillWidth;
        }

        private TypeBeatRulesetConfigManager config => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        [Test]
        public void TestTheCaretRidesTheHoldTrack()
        {
            AddStep("no key left down by an earlier test", () =>
            {
                InputManager.ReleaseKey(Key.O);
                InputManager.ReleaseKey(Key.E);
            });
            AddStep("load", () => LoadPlayer());
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);

            // The caret glides on the gameplay clock, which these steps hold still: with no smoothing it stands on its
            // target. Each check steps the clock up to its time from 10 ms before, so the stage has a frame to aim it.
            AddStep("no caret smoothing", () =>
            {
                foreach (var caret in stage.ChildrenOfType<Caret>())
                    caret.SmoothingHalfTime.Value = 0;
            });
            holdAt(1000);
            AddStep("type h", () => InputManager.Key(Key.H));
            holdAt(2000);
            AddStep("press and hold o", () => InputManager.PressKey(Key.O));
            AddUntilStep("the hold is down", () => engine.ActiveHold != null);
            AddAssert("the engine's caret is already past the 'o'", () => engine.CaretIndex, () => Is.EqualTo(2));

            holdAt(2390);
            holdAt(2400);
            AddUntilStep("the caret is 40% along the track", () => Precision.AlmostEquals(stage.PlayerCaretPosition.X, rideX(0.4), 1));
            holdAt(2790);
            holdAt(2800);
            AddUntilStep("and 80% along it later", () => Precision.AlmostEquals(stage.PlayerCaretPosition.X, rideX(0.8), 1));
            AddAssert("short of the 'e', where it is typed next", () => stage.PlayerCaretPosition.X < cellX(2) - 1);

            AddStep("let go of o", () => InputManager.ReleaseKey(Key.O));
            AddUntilStep("the caret moves on to the 'e'", () => Precision.AlmostEquals(stage.PlayerCaretPosition.X, cellX(2), 1));
        }

        private void holdAt(double time)
        {
            AddStep($"hold the clock at {time}", () => ((HeldGameplayClock)Player.GameplayClockContainer).HoldAt(time));
            AddUntilStep($"the clock is at {time}", () => drawableRuleset.FrameStableClock.CurrentTime == time);
        }

        private float rideX(double fill)
        {
            var display = stage.DisplayAt(0)!;
            return display.ToSpaceOfOtherDrawable(display.HoldRidePoint(1, fill), stage).X;
        }

        private float cellX(int cellIndex)
        {
            var display = stage.DisplayAt(0)!;
            return display.ToSpaceOfOtherDrawable(display.PositionOfCell(cellIndex), stage).X;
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

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using NUnit.Framework;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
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
    /// The audio offset can be changed from the pause menu, and a lower one moves the song's clock back. What was judged
    /// before the pause stays judged, as the engine has the letters typed and the line closed and never does either again.
    /// Lines of a second each, "a" and "b", from <see cref="start"/> on.
    /// </summary>
    public partial class TestSceneTypeBeatPausedOffset : PlayerTestScene
    {
        /// <summary>Late enough that the song has not reached it when a step takes hold of the clock.</summary>
        private const double start = 60000;

        protected override bool HasCustomSteps => true;

        protected override Ruleset CreatePlayerRuleset() => new TypeBeatRuleset();

        protected override TestPlayer CreatePlayer(Ruleset ruleset) => new HeldPlayer();

        private DrawableTypeBeatRuleset drawableRuleset => (DrawableTypeBeatRuleset)Player.DrawableRuleset;

        private TypingEngine engine => drawableRuleset.Engine;

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap
            {
                HitObjects = new List<Rulesets.Objects.HitObject> { line(0, "a", start), line(1, "b", start + 1000) },
            };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            return beatmap;
        }

        private static TypeBeatHitObject line(int index, string text, double from) => new TypeBeatHitObject
        {
            StartTime = from,
            LineIndex = index,
            Granularity = TimingGranularity.Word,
            Line = new LyricLine
            {
                RawText = text,
                StartTime = from,
                EndTime = from + 1000,
                SingEndTime = from + 500,
                Units = new[] { new TimedUnit { Text = text, StartTime = from, EndTime = from + 500, Source = TimingSource.Explicit } },
            },
        };

        private TypeBeatRulesetConfigManager config => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        private void load(bool manualNewlines = true)
        {
            AddStep("no audio offset", () => LocalConfig.SetValue(OsuSetting.AudioOffset, 0.0));
            AddStep("set the newlines", () => config.SetValue(TypeBeatRulesetSetting.ManualNewlines, manualNewlines));
            AddStep("load", () => LoadPlayer());
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
        }

        [Test]
        public void TestALetterTypedJustBeforeThePauseStaysTyped()
        {
            load();
            holdAt(start + 200);
            AddStep("type a", () => InputManager.Key(Key.A));
            AddUntilStep("it counts", () => Player.ScoreProcessor.JudgedHits, () => Is.EqualTo(1));
            lowerTheOffsetInAPause();
            AddUntilStep("the play goes on", () => drawableRuleset.FrameStableClock.CurrentTime > start + 250);
            AddAssert("the engine has the letter", () => engine.Lines[0].Cells[0].State, () => Is.EqualTo(CellState.Correct));
            AddAssert("the score still has it", () => Player.ScoreProcessor.JudgedHits, () => Is.EqualTo(1));
        }

        [Test]
        public void TestThePlayEndsWhenALineClosedJustBeforeThePause()
        {
            int judged = 0;

            // With automatic newlines a typed line closes at its end; with manual ones it would wait for the player.
            load(manualNewlines: false);
            holdAt(start + 200);
            AddStep("type a", () => InputManager.Key(Key.A));
            AddUntilStep("it counts", () => Player.ScoreProcessor.JudgedHits, () => Is.EqualTo(1));
            holdAt(start + 1200);
            AddUntilStep("the first line is closed", () => engine.ActiveLineIndex, () => Is.EqualTo(1));
            AddStep("note what is judged", () => judged = Player.ScoreProcessor.JudgedHits);
            AddAssert("more than the letter", () => judged, () => Is.GreaterThan(1));
            lowerTheOffsetInAPause();
            AddUntilStep("the play goes on", () => drawableRuleset.FrameStableClock.CurrentTime > start + 1250);
            AddAssert("nothing was taken back", () => Player.ScoreProcessor.JudgedHits, () => Is.GreaterThanOrEqualTo(judged));
            AddUntilStep("the play ends", () => Player.ScoreProcessor.HasCompleted.Value);
        }

        private void holdAt(double time)
        {
            AddStep($"hold the clock at {time}", () => ((HeldGameplayClock)Player.GameplayClockContainer).HoldAt(time));
            AddUntilStep($"the clock is at {time}", () => drawableRuleset.FrameStableClock.CurrentTime == time);
        }

        private void lowerTheOffsetInAPause()
        {
            AddAssert("pause", () => Player.Pause());
            AddStep("lower the audio offset", () => LocalConfig.SetValue(OsuSetting.AudioOffset, -400.0));
            AddStep("resume", () => Player.Resume());
        }

        private partial class HeldPlayer : TestPlayer
        {
            public HeldPlayer()
                : base(showResults: false)
            {
            }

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

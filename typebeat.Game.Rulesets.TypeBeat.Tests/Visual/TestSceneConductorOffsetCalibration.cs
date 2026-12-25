// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Configuration;
using typebeat.Game.Overlays.Settings;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play.PlayerSettings;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The suggested audio offset is an average over the session's plays. In a Conductor play the song trails the typing,
    /// so its presses are early whatever the audio does, and the play has no part in it. Of any other play only the presses
    /// that had one moment to hit do (<see cref="HitEvent.MeasuresOffset"/>), the first letters of the syllables.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneConductorOffsetCalibration : OsuTestScene
    {
        [Cached]
        private readonly SessionStatics statics = new SessionStatics();

        /// <summary>
        /// 60 first letters 40 ms late, 30 ms apart from each other, among 200 letters that counted as on time wherever they
        /// landed: the suggestion is the 40, not the 0 of the others, and in full.
        /// </summary>
        [Test]
        public void TestOnlyFirstLettersCount()
        {
            SessionAverageHitErrorTracker tracker = null!;
            BeatmapOffsetControl control = null!;

            AddStep("start a session", () =>
            {
                statics.SetValue(Static.LastLocalUserScore, (ScoreInfo?)null);
                Child = tracker = new SessionAverageHitErrorTracker();
            });
            AddStep("finish a play", () => statics.SetValue(Static.LastLocalUserScore, (ScoreInfo?)play()));
            AddAssert("the session's offset", () => tracker.AverageHitErrorHistory.Single().SuggestedGlobalAudioOffset, () => Is.EqualTo(-40));

            AddStep("the map's offset", () => Child = control = new BeatmapOffsetControl());
            AddStep("after the play", () => control.ReferenceScore.Value = play());
            AddStep("take the suggestion", () => control.ChildrenOfType<SettingsButton>().Single().TriggerClick());
            AddAssert("is the same", () => control.Current.Value, () => Is.EqualTo(-40));

            ScoreInfo play() => new ScoreInfo
            {
                Ruleset = new TypeBeatRuleset().RulesetInfo,
                BeatmapInfo = Beatmap.Value.BeatmapInfo,
                HitEvents = Enumerable.Range(0, 60).Select(i => press(40 + 30 * (i % 3 - 1), true)).Concat(Enumerable.Range(0, 200).Select(_ => press(0, false))).ToList(),
            };

            static HitEvent press(double offset, bool measuresOffset)
            {
                var letter = new TypeBeatCharObject();
                letter.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty());
                return new HitEvent(offset, 1, HitResult.Great, letter, null, null, measuresOffset);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestPlaysTheSuggestedOffsetIsMadeFrom(bool conductor)
        {
            SessionAverageHitErrorTracker tracker = null!;

            AddStep("start a session", () =>
            {
                statics.SetValue(Static.LastLocalUserScore, (ScoreInfo?)null);
                Child = tracker = new SessionAverageHitErrorTracker();
            });
            AddStep("finish a play typed ahead of the song", () => statics.SetValue(Static.LastLocalUserScore, (ScoreInfo?)new ScoreInfo
            {
                Ruleset = new TypeBeatRuleset().RulesetInfo,
                Mods = conductor ? new Mod[] { new TypeBeatModPuppeteer() } : Array.Empty<Mod>(),
                HitEvents = Enumerable.Range(0, 60).Select(_ => new HitEvent(-70, 1, HitResult.Great, new TypeBeatCharObject(), null, null)).ToList(),
            }));
            AddAssert("it counts only without the mod", () => tracker.AverageHitErrorHistory.Count, () => Is.EqualTo(conductor ? 0 : 1));
        }
    }
}

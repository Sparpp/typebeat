// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Scoring;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The suggested audio offset is an average over the session's plays. In a Conductor play the song trails the typing,
    /// so its presses are early whatever the audio does, and the play has no part in it.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneConductorOffsetCalibration : OsuTestScene
    {
        [Cached]
        private readonly SessionStatics statics = new SessionStatics();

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

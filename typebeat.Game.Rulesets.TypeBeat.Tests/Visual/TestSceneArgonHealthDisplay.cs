// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Containers;
using osu.Framework.Timing;
using osu.Framework.Utils;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>The health bar is as full as the player's health, and only looks empty when that is.</summary>
    public partial class TestSceneArgonHealthDisplay : OsuTestScene
    {
        [Cached(typeof(HealthProcessor))]
        private readonly HealthProcessor healthProcessor = new TypeBeatHealthProcessor();

        private ArgonHealthDisplay display = null!;

        [Test]
        public void TestBarFollowsHealth()
        {
            AddStep("full bar", () =>
            {
                healthProcessor.Health.Value = 1;
                Child = display = createDisplay();
            });
            AddUntilStep("filled", () => isFilled(1));

            AddStep("lose some", () => healthProcessor.Health.Value = 0.6);
            AddUntilStep("follows", () => isFilled(0.6f));

            AddStep("nearly empty", () => healthProcessor.Health.Value = 0.002);
            AddUntilStep("a round end is left", () => isFilled(ArgonHealthDisplay.DEFAULT_BAR_HEIGHT / 200));

            AddStep("empty", () => healthProcessor.Health.Value = 0);
            AddUntilStep("nothing left", () => display.FilledShare == 0);

            AddStep("recover", () => healthProcessor.Health.Value = 0.5);
            AddUntilStep("follows", () => isFilled(0.5f));
        }

        [Test]
        public void TestLowHealth()
        {
            bool lowWhileFilling = false;

            AddStep("full bar", () =>
            {
                healthProcessor.Health.Value = 1;
                Child = display = createDisplay();
                lowWhileFilling = false;
                display.OnUpdate += _ => lowWhileFilling |= display.LowHealth;
            });
            AddUntilStep("filled", () => isFilled(1));
            AddAssert("not low while it filled up", () => !lowWhileFilling);

            AddStep("at the threshold", () => healthProcessor.Health.Value = ArgonHealthDisplay.LOW_HEALTH_THRESHOLD);
            AddWaitStep("wait", 2);
            AddAssert("not low", () => !display.LowHealth);

            AddStep("below it", () => healthProcessor.Health.Value = ArgonHealthDisplay.LOW_HEALTH_THRESHOLD - 0.01);
            AddUntilStep("low", () => display.LowHealth);

            AddStep("recover", () => healthProcessor.Health.Value = 0.5);
            AddUntilStep("not low any more", () => !display.LowHealth);
        }

        [Test]
        public void TestBarIsRightAfterGoingBack()
        {
            ManualClock clock = null!;

            AddStep("half a bar", () =>
            {
                healthProcessor.Health.Value = 0.5;
                Child = new Container
                {
                    Clock = new FramedClock(clock = new ManualClock { CurrentTime = 10000 }),
                    Child = display = createDisplay(),
                };
            });
            AddUntilStep("loaded", () => display.IsLoaded);
            AddUntilStep("half filled", () =>
            {
                clock.CurrentTime += 50;
                return isFilled(0.5f);
            });
            AddStep("go back to a full bar", () =>
            {
                healthProcessor.Health.Value = 1;
                clock.CurrentTime -= 5000;
            });
            AddUntilStep("filled", () => isFilled(1));
        }

        private static ArgonHealthDisplay createDisplay() => new ArgonHealthDisplay
        {
            UseRelativeSize = { Value = false },
            Width = 200,
        };

        private bool isFilled(float share) => Precision.AlmostEquals(display.FilledShare, share, 0.005f);
    }
}

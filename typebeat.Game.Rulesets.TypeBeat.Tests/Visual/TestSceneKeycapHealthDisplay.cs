// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Containers;
using osu.Framework.Timing;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>The health display's keys follow the bar in whole keys, and only an empty bar has none left.</summary>
    public partial class TestSceneKeycapHealthDisplay : OsuTestScene
    {
        [Cached(typeof(HealthProcessor))]
        private readonly HealthProcessor healthProcessor = new TypeBeatHealthProcessor();

        private ArgonHealthDisplay display = null!;

        [Test]
        public void TestKeysFollowHealth()
        {
            AddStep("full bar", () =>
            {
                healthProcessor.Health.Value = 1;
                Child = display = new ArgonHealthDisplay();
            });
            AddUntilStep("every key in place", () => display.KeysShown == display.KeyCount);

            AddStep("lose less than a key", () => healthProcessor.Health.Value = 1 - 0.5 / display.KeyCount);
            AddWaitStep("wait", 5);
            AddAssert("none gone", () => display.KeysShown == display.KeyCount);

            AddStep("lose one key", () => healthProcessor.Health.Value = 1 - 1.0 / display.KeyCount);
            AddUntilStep("one gone", () => display.KeysShown == display.KeyCount - 1);

            AddStep("nearly empty", () => healthProcessor.Health.Value = 0.002);
            AddUntilStep("the last key stays", () => display.KeysShown == 1);
            AddWaitStep("wait", 5);
            AddAssert("still there", () => display.KeysShown == 1);

            AddStep("empty", () => healthProcessor.Health.Value = 0);
            AddUntilStep("none left", () => display.KeysShown == 0);

            AddStep("recover", () => healthProcessor.Health.Value = 0.5);
            AddUntilStep("half are back", () => display.KeysShown == (display.KeyCount + 1) / 2);
        }

        [Test]
        public void TestKeysAreBackAtOnceWhenTakenBack()
        {
            ManualClock clock = null!;

            AddStep("half a bar", () =>
            {
                healthProcessor.Health.Value = 0.5;
                Child = new Container
                {
                    Clock = new FramedClock(clock = new ManualClock { CurrentTime = 10000 }),
                    Child = display = new ArgonHealthDisplay(),
                };
            });
            AddUntilStep("loaded", () => display.IsLoaded);
            AddUntilStep("half the keys", () =>
            {
                clock.CurrentTime += 50;
                return display.KeysShown == (display.KeyCount + 1) / 2;
            });
            AddStep("go back to a full bar", () =>
            {
                healthProcessor.Health.Value = 1;
                clock.CurrentTime -= 5000;
            });
            AddUntilStep("every key in place", () => display.KeysShown == display.KeyCount);
        }
    }
}

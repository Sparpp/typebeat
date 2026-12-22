// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Screens.Menu;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The keycaps lighting up on the intro's keyboard, building up to the reveal.
    /// </summary>
    [TestFixture]
    public class IntroKeyLightsTest
    {
        private const int duration = 1675;

        [Test]
        public void TheyBuildUpToTheEnd([Values(1, 2, 3)] int seed)
        {
            var lights = new IntroKeyLights(duration, new Random(seed).Next);
            var lit = new List<IReadOnlyCollection<int>>();

            for (int time = 0; time < duration; time++)
                lit.Add(lights.LitAt(time));

            var parts = lit.Chunk(duration / 5).ToList();
            var atATime = parts.Select(part => part.Average(keys => keys.Count)).ToList();
            var newOnes = parts.Select(part => part.Zip(part.Skip(1), (before, after) => after.Except(before).Count()).Sum()).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(lit[0], Has.Count.EqualTo(1), "the first lights up straight away");
                Assert.That(lit, Has.Some.Empty, "with nothing lit for a while after it");
                Assert.That(atATime, Is.Ordered.Ascending, "more at a time");
                Assert.That(newOnes, Is.Ordered.Ascending, "and more often");
                Assert.That(lit[^1].Count, Is.InRange(IntroKeyboard.KeyPositions.Count / 2, IntroKeyboard.KeyPositions.Count - 1), "until most are lit, but never all");
                Assert.That(lit.All(keys => keys.Distinct().Count() == keys.Count), "each lit once at a time");
            });
        }

        [Test]
        public void TheyKeepApartWhileThereIsRoom([Values(1, 2, 3)] int seed)
        {
            var lights = new IntroKeyLights(duration, new Random(seed).Next);

            for (int time = 0; time < duration; time++)
            {
                var lit = lights.LitAt(time);

                if (lit.Count <= 6)
                    Assert.That(lit.Any(a => lit.Any(b => a != b && IntroKeyboard.KeysTouch(a, b))), Is.False, $"{string.Join(", ", lit)} at {time} ms");
            }
        }

        [Test]
        public void EachTimeOneLightsUpItSendsOutARayOfItsOwnUntilTheyCoverTheScreen([Values(1, 2, 3)] int seed)
        {
            var lights = new IntroKeyLights(duration, new Random(seed).Next);
            var sent = new List<int>();

            for (int time = 0; time < duration; time++)
            {
                var rays = lights.RaysAt(time);

                Assert.That(rays.Take(sent.Count).Select(r => r.Ray), Is.EqualTo(sent), "those that are out stay");
                sent = rays.Select(r => r.Ray).ToList();
            }

            Assert.Multiple(() =>
            {
                Assert.That(lights.RaysAt(duration).Select(r => r.Ray), Is.EquivalentTo(Enumerable.Range(0, lights.Count)));
                Assert.That(lights.RaysAt(duration).Select(r => r.Reach), Is.All.EqualTo(1));
                Assert.That(lights.RayBrightnessAt(duration), Is.GreaterThan(lights.RayBrightnessAt(0)), "brighter than they started");
            });
        }

        [Test]
        public void SkippedFramesDoNotChangeWhatIsLit([Values(1, 2, 3)] int seed)
        {
            var smooth = new IntroKeyLights(duration, new Random(seed).Next);
            var choppy = new IntroKeyLights(duration, new Random(seed).Next);

            for (int time = 0; time < duration; time++)
            {
                var expected = (smooth.LitAt(time), smooth.RaysAt(time));

                if (time % 250 == 249)
                    Assert.That((choppy.LitAt(time), choppy.RaysAt(time)), Is.EqualTo(expected));
            }
        }
    }
}

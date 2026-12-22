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
                Assert.That(lit[^1].Count, Is.InRange(IntroKeyboard.KeyPositions.Count / 2, IntroKeyboard.KeyPositions.Count - 1), "until about half are lit or more, but never all");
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
        public void TheSpaceBarLightsUpTwoToFourTimes()
        {
            var times = new HashSet<int>();

            for (int seed = 0; seed < 100; seed++)
            {
                var lights = new IntroKeyLights(duration, new Random(seed).Next);
                var lit = Enumerable.Range(0, duration).Select(time => lights.LitAt(time).Contains(IntroKeyboard.SPACE_BAR)).ToList();

                Assert.That(lit[^1], Is.False, "the last time is over before the end");
                times.Add(lit.Zip(lit.Prepend(false), (now, before) => now && !before).Count(started => started));
            }

            Assert.That(times, Is.EquivalentTo(new[] { 2, 3, 4 }));
        }

        [Test]
        public void EachLightsUpAsALineOfItsOwnReachesTheKeyboard([Values(1, 2, 3)] int seed)
        {
            var lights = new IntroKeyLights(duration, new Random(seed).Next);
            IReadOnlyList<(float Direction, float Edge, float Left)> sent = Array.Empty<(float, float, float)>();

            for (int time = -(int)IntroKeyLights.TRAVEL; time < duration; time++)
            {
                var lines = lights.LinesAt(time);

                Assert.That(lines.Take(sent.Count).Select(line => line.Direction), Is.EqualTo(sent.Select(line => line.Direction)), "they fly straight");
                Assert.That(lines.Zip(sent, (now, before) => now.Left < before.Left), Is.All.True, "and keep coming in");
                Assert.That(lines.Skip(sent.Count).Select(line => line.Left), Is.All.InRange(0.99f, 1), "from off the screen");

                int justArrived = lines.Count(line => line.Left <= 0 && line.Left > (float)(-IntroKeyLights.LIGHT_LENGTH / IntroKeyLights.TRAVEL));
                Assert.That(lights.LitAt(time), Has.Count.EqualTo(justArrived), $"at {time} ms");

                sent = lines;
            }

            Assert.That(sent.Select(line => line.Direction).Distinct().Count(), Is.EqualTo(sent.Count));
            Assert.That(sent.Count(line => line.Left > 0), Is.GreaterThan(30), "and more are still on their way at the end");
        }

        [Test]
        public void SkippedFramesDoNotChangeWhatIsLit([Values(1, 2, 3)] int seed)
        {
            var smooth = new IntroKeyLights(duration, new Random(seed).Next);
            var choppy = new IntroKeyLights(duration, new Random(seed).Next);

            for (int time = 0; time < duration; time++)
            {
                var expected = (smooth.LitAt(time), smooth.LinesAt(time));

                if (time % 250 == 249)
                    Assert.That((choppy.LitAt(time), choppy.LinesAt(time)), Is.EqualTo(expected));
            }
        }
    }
}

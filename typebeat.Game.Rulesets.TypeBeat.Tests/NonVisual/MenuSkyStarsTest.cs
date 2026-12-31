// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osuTK;
using typebeat.Game.Screens.Menu;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The way of the stars behind the main menu.
    /// </summary>
    [TestFixture]
    public class MenuSkyStarsTest
    {
        private MenuSkyStars stars = null!;

        [SetUp]
        public void SetUp()
        {
            using var stream = typeof(MenuSkyStars).Assembly.GetManifestResourceStream("typebeat.Game.Resources.Menu.sky-stars.txt")!;
            using var reader = new StreamReader(stream);

            stars = new MenuSkyStars(reader);
        }

        [Test]
        public void TestLoopStartsWhereItEnds()
        {
            var end = bounds(MenuSkyStars.LOOP - 1e-6);
            var start = bounds(0);

            Assert.That(end, Is.Not.Empty);
            Assert.That(end, Has.Length.EqualTo(start.Length));

            foreach (var star in end)
                Assert.That(start.Min(other => Vector2.Distance(star.Min, other.Min) + Vector2.Distance(star.Max, other.Max)), Is.LessThan(1));
        }

        [Test]
        public void TestStarsOnlyComeAndGoOutOfThePicture()
        {
            var last = bounds(0);

            for (double time = 0.05; time < MenuSkyStars.LOOP; time += 0.05)
            {
                var now = bounds(time);

                // None goes further than a few pixels in this time.
                foreach (var star in last.Where(s => isInPicture(s) && !now.Any(other => Vector2.Distance(s.Min, other.Min) + Vector2.Distance(s.Max, other.Max) < 12)))
                    Assert.Fail($"The star at {star} is gone at {time}.");

                foreach (var star in now.Where(s => isInPicture(s) && !last.Any(other => Vector2.Distance(s.Min, other.Min) + Vector2.Distance(s.Max, other.Max) < 12)))
                    Assert.Fail($"The star at {star} came out of nowhere at {time}.");

                last = now;
            }

            static bool isInPicture((Vector2 Min, Vector2 Max) star) => star.Max.X > -966 && star.Min.X < 950 && star.Max.Y > -635 && star.Min.Y < 641;
        }

        [Test]
        public void TestWhirlLeavesTheOtherStarsAlone()
        {
            var without = bounds(20);

            stars.Catch(20, 0.4f, view);

            var during = bounds(20, new MenuSkyStars.Whirl(MenuSkyStars.Whirl.DURATION / 2, whirl_place, 0.5));
            var others = bounds(20, new MenuSkyStars.Whirl(MenuSkyStars.Whirl.DURATION, whirl_place, 0.5));

            Assert.That(others, Is.Not.Empty);
            Assert.That(others, Is.SubsetOf(without));
            Assert.That(others, Is.SubsetOf(during));
            Assert.That(during.Intersect(without), Is.EquivalentTo(others));
        }

        [TestCase(20)]
        [TestCase(MenuSkyStars.LOOP + 1)]
        public void TestStarsThatFallCanBeBehind(double time)
        {
            var before = bounds(time - 2);

            stars.Catch(time - 2, 1, view);
            var now = bounds(time, new MenuSkyStars.Whirl(0, whirl_place, 2));

            Assert.That(now, Has.Length.EqualTo(before.Length));

            foreach (var star in now)
                Assert.That(distanceToClosest(star, before), Is.LessThan(1));
        }

        [Test]
        public void TestStarsThatFellDoNotComeBack()
        {
            double[] times = Enumerable.Range(10, 90).Select(i => i * 2.0).ToArray();
            int[] before = times.Select(t => bounds(t).Length).ToArray();

            stars.Catch(20, 1, view);

            // Stopped before any was there.
            bounds(20, new MenuSkyStars.Whirl(MenuSkyStars.Whirl.DURATION / 2, whirl_place));
            Assert.That(times.Select(t => bounds(t).Length), Is.EqualTo(before));

            // Stopped when some were.
            int left = bounds(20, new MenuSkyStars.Whirl(MenuSkyStars.Whirl.DURATION * 0.95f, whirl_place)).Length;
            Assert.That(left, Is.GreaterThan(0).And.LessThan(before[0]));
            Assert.That(bounds(20), Has.Length.EqualTo(left));

            bounds(20, new MenuSkyStars.Whirl(MenuSkyStars.Whirl.DURATION, whirl_place));
            Assert.That(times.Select(t => bounds(t).Length), Is.All.Zero);
        }

        [TestCase(0.06f)]
        [TestCase(0.2f)]
        [TestCase(0.4f)]
        [TestCase(0.6f)]
        [TestCase(0.8f)]
        public void TestTheClosestStarsFall(float share)
        {
            var all = bounds(20);

            stars.Catch(20, share, view);

            var left = bounds(20, new MenuSkyStars.Whirl(MenuSkyStars.Whirl.DURATION, whirl_place));
            var fell = all.Except(left).ToArray();

            Assert.That((float)fell.Count(isSeen) / all.Count(isSeen), Is.EqualTo(share).Within(0.03f));

            // These go by the middle of what is not quite round.
            Assert.That(fell.Max(orbitOf), Is.LessThan(left.Min(orbitOf) + 20));
        }

        [Test]
        public void TestTheOthersGoOnWhereTheLoopStartsOver()
        {
            stars.Catch(20, 0.4f, view);
            bounds(20, new MenuSkyStars.Whirl(MenuSkyStars.Whirl.DURATION, whirl_place));

            for (int loop = 1; loop <= 3; loop++)
            {
                var end = bounds(MenuSkyStars.LOOP * loop - 1e-6);
                var start = bounds(MenuSkyStars.LOOP * loop);

                Assert.That(end, Is.Not.Empty);
                Assert.That(end, Has.Length.EqualTo(start.Length));

                foreach (var star in end)
                    Assert.That(distanceToClosest(star, start), Is.LessThan(1));
            }
        }

        private static readonly Vector2 whirl_place = new Vector2(20, -10);
        private static readonly Vector2 view = new Vector2(952, 536);

        private static bool isSeen((Vector2 Min, Vector2 Max) star) => (star.Min + star.Max) / 2 is var middle && Math.Abs(middle.X) < view.X && Math.Abs(middle.Y) < view.Y;

        private static float distanceToClosest((Vector2 Min, Vector2 Max) star, (Vector2 Min, Vector2 Max)[] others)
            => others.Min(other => Vector2.Distance(star.Min, other.Min) + Vector2.Distance(star.Max, other.Max));

        /// <summary>
        /// How far out the ellipse is that a star is on.
        /// </summary>
        private static float orbitOf((Vector2 Min, Vector2 Max) star)
        {
            var middle = (star.Min + star.Max) / 2;
            float closer = -100, further = 2000;

            while (further - closer > 0.1f)
            {
                float orbit = (closer + further) / 2;

                if (Vector2.Divide(middle, new Vector2(690 + orbit, 107 + orbit)).LengthSquared > 1)
                    closer = orbit;
                else
                    further = orbit;
            }

            return closer;
        }

        private (Vector2 Min, Vector2 Max)[] bounds(double time, MenuSkyStars.Whirl? whirl = null)
        {
            var moves = new List<MenuSkyStars.Move>();
            stars.GetMoves(time, 1, moves, whirl);

            return moves.Select(move =>
            {
                float progress = (float)((time % MenuSkyStars.LOOP - move.From) / (move.To - move.From));
                var points = move.Points.Select(p => Vector2.Lerp(p.From, p.To, progress)).ToArray();

                return (points.Aggregate(Vector2.ComponentMin), points.Aggregate(Vector2.ComponentMax));
            }).ToArray();
        }
    }
}

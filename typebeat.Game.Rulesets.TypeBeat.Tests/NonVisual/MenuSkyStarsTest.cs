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

            var during = bounds(20, new MenuSkyStars.Whirl(MenuSkyStars.Whirl.DURATION / 2, whirl_place));
            var others = bounds(20, new MenuSkyStars.Whirl(MenuSkyStars.Whirl.DURATION, whirl_place));

            Assert.That(others, Is.Not.Empty);
            Assert.That(others, Is.SubsetOf(without));
            Assert.That(others, Is.SubsetOf(during));
            Assert.That(during.Intersect(without), Is.EquivalentTo(others));
        }

        [TestCase(20)]
        [TestCase(MenuSkyStars.LOOP - 1)]
        public void TestStarsGoOnUntilTheyFall(double start)
        {
            stars.Catch(start, 1, view);

            // Also when they are let go again after a while.
            foreach (double passed in new[] { 0, 0.05, 1.5, 3 })
            {
                var without = bounds(start + passed).Where(isSeen).ToArray();
                var during = bounds(start + passed, new MenuSkyStars.Whirl(passed > 1 ? 0 : (float)passed, whirl_place)).Where(isSeen).ToArray();

                Assert.That(during, Has.Length.EqualTo(without.Length));

                foreach (var star in during)
                    Assert.That(distanceToClosest(star, without), Is.LessThan(0.5f));
            }
        }

        [TestCase(20)]
        [TestCase(MenuSkyStars.LOOP - 1)]
        public void TestStarsNeitherComeNorGoAsTheyFall(double start)
        {
            stars.Catch(start, 1, view);

            int count = bounds(start, new MenuSkyStars.Whirl(0, whirl_place)).Length;

            for (float passed = 0; passed < MenuSkyStars.Whirl.DURATION * 0.85f; passed += 0.05f)
                Assert.That(bounds(start + passed, new MenuSkyStars.Whirl(passed, whirl_place)), Has.Length.EqualTo(count));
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
            int during = bounds(20, new MenuSkyStars.Whirl(MenuSkyStars.Whirl.DURATION * 0.95f, whirl_place)).Length;
            int left = bounds(20).Length;
            Assert.That(left, Is.GreaterThan(0).And.LessThan(before[0]));

            // Those that were about to come into the sky are only there in the whirl.
            Assert.That(during, Is.EqualTo(left).Within(4).And.GreaterThanOrEqualTo(left));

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

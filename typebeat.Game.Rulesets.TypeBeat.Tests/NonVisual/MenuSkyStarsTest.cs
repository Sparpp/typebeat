// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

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

        private (Vector2 Min, Vector2 Max)[] bounds(double time)
        {
            var moves = new List<MenuSkyStars.Move>();
            stars.GetMoves(time, 1, moves);

            return moves.Select(move =>
            {
                float progress = (float)((time - move.From) / (move.To - move.From));
                var points = move.Points.Select(p => Vector2.Lerp(p.From, p.To, progress)).ToArray();

                return (points.Aggregate(Vector2.ComponentMin), points.Aggregate(Vector2.ComponentMax));
            }).ToArray();
        }
    }
}

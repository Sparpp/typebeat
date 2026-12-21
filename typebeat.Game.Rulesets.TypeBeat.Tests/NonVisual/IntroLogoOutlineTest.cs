// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osuTK;
using SixLabors.ImageSharp.PixelFormats;
using typebeat.Game.Resources;
using typebeat.Game.Screens.Menu;
using Image = SixLabors.ImageSharp.Image;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The outline the intro closes in on the logo with (<see cref="IntroLogoOutline"/>), at the size it ends at: it is the edges
    /// of the logo that comes up in its place.
    /// </summary>
    [TestFixture]
    public class IntroLogoOutlineTest
    {
        private static bool onCircle(Vector2 point) => Math.Abs(point.Length - IntroLogoOutline.CIRCLE_RADIUS) < 0.01f;

        [Test]
        public void TheSquaresLieOnTheEdgesOfTheLogosPicture()
        {
            using var stream = OsuResources.ResourceAssembly.GetManifestResourceStream("typebeat.Game.Resources.Textures.Menu.logo.png") ?? throw new FileNotFoundException();
            using var picture = Image.Load<Rgba32>(stream);

            // The picture is drawn at half its size in pixels, about its middle.
            bool solid(Vector2 point) => picture[(int)(picture.Width / 2f + point.X * 2), (int)(picture.Height / 2f + point.Y * 2)].A > 127;

            var points = IntroLogoOutline.EDGES.Where(e => !e.All(onCircle)).SelectMany(e => e).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(points, Has.Count.GreaterThan(100));

                foreach (var point in points)
                    Assert.That(solid(point * (1 - 1 / point.Length)), Is.Not.EqualTo(solid(point * (1 + 1 / point.Length))), $"an edge at {point}");
            });
        }

        [Test]
        public void TheOuterSquareShowsOnlyWhereItSticksOutFromTheCircle()
        {
            var circle = IntroLogoOutline.EDGES.Where(e => e.All(onCircle)).ToList();
            var corners = IntroLogoOutline.EDGES.Except(circle).Where(e => e.Any(p => p.Length > IntroLogoOutline.CIRCLE_RADIUS + 1)).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(circle, Has.Count.EqualTo(1));
                Assert.That(corners, Has.Count.EqualTo(4));
                Assert.That(corners.All(c => c.All(p => p.Length > IntroLogoOutline.CIRCLE_RADIUS - 0.01f)), "none of it inside the circle");
                Assert.That(corners.All(c => onCircle(c[0]) && onCircle(c[^1])), "and each meets it at both ends");
            });
        }

        [Test]
        public void ItEndsAtTheLogosSize()
        {
            var outline = new IntroLogoOutline();

            outline.Converge(1000);
            outline.FinishTransforms();

            Assert.That(outline.Approach * outline.Collapse, Is.EqualTo(1));
        }
    }
}

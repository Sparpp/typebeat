// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using NUnit.Framework;
using typebeat.Game.Screens.Select;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The pose of a card in song select's hand (<see cref="HandGeometry.Fan"/>).
    /// </summary>
    [TestFixture]
    public class HandGeometryTest
    {
        private static readonly Vector2 screen = new Vector2(1366, 768);

        /// <summary>
        /// The middle of the circle the arc is a part of: below the hand while it is raised, above it at rest.
        /// </summary>
        private static Vector2 pivot(float raise) => new Vector2(screen.X / 2, HandGeometry.MiddleTop(screen, raise) + side(raise) * HandGeometry.RADIUS);

        private static int side(float raise) => raise == 1 ? 1 : -1;

        [TestCase(0)]
        [TestCase(1)]
        public void TheMiddleCardIsUprightAndLowestAtRestHighestRaised(float raise)
        {
            var middle = HandGeometry.Fan(0, 0, screen, raise);

            Assert.Multiple(() =>
            {
                Assert.That(middle.Rotation, Is.Zero, "upright");
                Assert.That(middle.Position.X, Is.EqualTo(screen.X / 2).Within(0.001f), "horizontally centred");
                Assert.That(screen.Y - middle.Position.Y, Is.EqualTo(raise == 1 ? HandGeometry.RAISED_TOP_FROM_BOTTOM : HandGeometry.TOP_FROM_BOTTOM).Within(0.001f), "at its height");

                foreach (float slot in new[] { -2f, -1f, -0.5f, 0.5f, 1f, 2f })
                    Assert.That((HandGeometry.Fan(slot, 0, screen, raise).Position.Y - middle.Position.Y) * side(raise), Is.GreaterThan(0), $"slot {slot}");
            });
        }

        [Test]
        public void LeftAndRightAreMirrored([Values(0.5f, 1f, 2.5f)] float slot, [Values(0f, 0.3f, 0.5f, 1f)] float raise)
        {
            var left = HandGeometry.Fan(-slot, 20, screen, raise);
            var right = HandGeometry.Fan(slot, 20, screen, raise);

            Assert.Multiple(() =>
            {
                Assert.That(screen.X / 2 - left.Position.X, Is.EqualTo(right.Position.X - screen.X / 2).Within(0.001f), "same distance either side of the middle");
                Assert.That(left.Position.Y, Is.EqualTo(right.Position.Y).Within(0.001f), "same height");
                Assert.That(left.Rotation, Is.EqualTo(-right.Rotation).Within(0.001f), "opposite tilt");
            });
        }

        [TestCase(0)]
        [TestCase(1)]
        public void OneSlotIsOneStepAroundThePivot(float raise)
        {
            for (int slot = -3; slot < 3; slot++)
            {
                var a = HandGeometry.Fan(slot, 0, screen, raise).Position - pivot(raise);
                var b = HandGeometry.Fan(slot + 1, 0, screen, raise).Position - pivot(raise);

                double angle = Math.Atan2(b.X, -b.Y * side(raise)) - Math.Atan2(a.X, -a.Y * side(raise));

                Assert.That(angle * 180 / Math.PI, Is.EqualTo(HandGeometry.STEP_DEGREES).Within(0.01), $"slot {slot} to {slot + 1}");
                Assert.That(a.Length, Is.EqualTo(HandGeometry.RADIUS).Within(0.05f), "on the arc");
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        public void LiftIsUpwardsAndAwayFromTheArc(float raise)
        {
            var resting = HandGeometry.Fan(1.5f, 0, screen, raise).Position - pivot(raise);
            var lifted = HandGeometry.Fan(1.5f, HandGeometry.SELECTED_LIFT, screen, raise).Position - pivot(raise);

            Assert.Multiple(() =>
            {
                Assert.That(Vector2.Normalize(lifted).X, Is.EqualTo(Vector2.Normalize(resting).X).Within(0.0001f), "same direction from the pivot");
                Assert.That((lifted.Length - resting.Length) * side(raise), Is.EqualTo(HandGeometry.SELECTED_LIFT).Within(0.05f), "by the lift");
                Assert.That(lifted.Y, Is.LessThan(resting.Y), "upwards");
            });
        }

        /// <summary>
        /// The arc turns over on the way up, through a straight line. No card may jump anywhere along it.
        /// </summary>
        [Test]
        public void CardsMoveSmoothlyAsTheHandRises([Values(-5f, -1f, 0f, 2.5f, 6f)] float slot)
        {
            const float step = 0.001f;
            var last = HandGeometry.Fan(slot, 50, screen, 0);

            for (float raise = step; raise <= 1; raise += step)
            {
                var pose = HandGeometry.Fan(slot, 50, screen, raise);

                Assert.That(Vector2.Distance(pose.Position, last.Position), Is.LessThan(1.5f), $"position at {raise}");
                Assert.That(Math.Abs(pose.Rotation - last.Rotation), Is.LessThan(0.2f), $"rotation at {raise}");
                last = pose;
            }
        }

        [TestCase(0)]
        [TestCase(0.5f)]
        [TestCase(1)]
        public void TheRaiseAreaStartsAboveEverySelectedCard(float raise)
        {
            for (float distance = 0; distance <= screen.X / 2; distance += 10)
            {
                float above = HandGeometry.ReachAt(distance, HandGeometry.SELECTED_LIFT, screen, raise) - HandGeometry.RaiseAreaTop(distance, screen, raise);
                Assert.That(above, Is.InRange(10, HandGeometry.RAISE_AREA_ABOVE + 1), $"{distance} from the middle");
            }
        }
    }
}

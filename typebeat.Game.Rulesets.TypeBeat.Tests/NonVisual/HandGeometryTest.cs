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
        /// 1 while the pivot is below the hand, -1 while the arc is turned over and it is above (<see cref="HandGeometry.INVERTED"/>).
        /// Everything here holds either way round.
        /// </summary>
        private const float arc_side = HandGeometry.INVERTED ? -1 : 1;

        [Test]
        public void MiddleSlotStandsUprightAtTheMiddleOfTheArc()
        {
            var middle = HandGeometry.Fan(0, 0, screen);

            Assert.Multiple(() =>
            {
                Assert.That(middle.Rotation, Is.Zero, "upright");
                Assert.That(middle.Position.X, Is.EqualTo(screen.X / 2).Within(0.001f), "horizontally centred");

                foreach (float slot in new[] { -2f, -1f, -0.5f, 0.5f, 1f, 2f })
                    Assert.That((HandGeometry.Fan(slot, 0, screen).Position.Y - middle.Position.Y) * arc_side, Is.GreaterThan(0), $"slot {slot} sits on the pivot's side of the middle");
            });
        }

        [TestCase(0.5f)]
        [TestCase(1f)]
        [TestCase(2.5f)]
        public void LeftAndRightAreMirrored(float slot)
        {
            var left = HandGeometry.Fan(-slot, 0, screen);
            var right = HandGeometry.Fan(slot, 0, screen);

            Assert.Multiple(() =>
            {
                Assert.That(screen.X / 2 - left.Position.X, Is.EqualTo(right.Position.X - screen.X / 2).Within(0.001f), "same distance either side of the middle");
                Assert.That(left.Position.Y, Is.EqualTo(right.Position.Y).Within(0.001f), "same height");
                Assert.That(left.Rotation, Is.EqualTo(-right.Rotation).Within(0.001f), "opposite tilt");
                Assert.That(right.Rotation * arc_side, Is.GreaterThan(0), "a card right of the middle leans away from the middle, or towards it with the arc turned over");
            });
        }

        [Test]
        public void OneSlotIsOneStepAroundThePivot()
        {
            var pivot = HandGeometry.Pivot(screen);

            for (int slot = -3; slot < 3; slot++)
            {
                var a = HandGeometry.Fan(slot, 0, screen).Position - pivot;
                var b = HandGeometry.Fan(slot + 1, 0, screen).Position - pivot;

                double angle = Math.Atan2(b.X, -b.Y * arc_side) - Math.Atan2(a.X, -a.Y * arc_side);

                Assert.That(angle * 180 / Math.PI, Is.EqualTo(HandGeometry.STEP_DEGREES).Within(0.001), $"slot {slot} to {slot + 1}");
                Assert.That(a.Length, Is.EqualTo(HandGeometry.RADIUS).Within(0.01f), "on the arc");
            }
        }

        [Test]
        public void LiftIsRadial()
        {
            var pivot = HandGeometry.Pivot(screen);
            var resting = HandGeometry.Fan(1.5f, 0, screen).Position - pivot;
            var lifted = HandGeometry.Fan(1.5f, HandGeometry.SELECTED_LIFT, screen).Position - pivot;

            Assert.Multiple(() =>
            {
                Assert.That(Vector2.Normalize(lifted).X, Is.EqualTo(Vector2.Normalize(resting).X).Within(0.0001f), "same direction from the pivot");
                Assert.That((lifted.Length - resting.Length) * arc_side, Is.EqualTo(HandGeometry.SELECTED_LIFT).Within(0.01f), "along the radius by the lift");
                Assert.That(lifted.Y, Is.LessThan(resting.Y), "upwards");
            });
        }
    }
}

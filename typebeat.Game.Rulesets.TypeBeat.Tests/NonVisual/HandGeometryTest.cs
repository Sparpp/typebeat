// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Screens.Select;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The pose of a card in song select's hand (<see cref="HandGeometry.Fan"/>): a straight row at the middle card's height.
    /// </summary>
    [TestFixture]
    public class HandGeometryTest
    {
        private static readonly Vector2 screen = new Vector2(1366, 768);

        private static readonly float[] slots = { -3f, -2f, -1.5f, -1f, -0.5f, 0f, 0.5f, 1f, 2.5f, 3f };

        [Test]
        public void EveryCardStandsUprightAtTheMiddleCardsHeight()
        {
            var middle = HandGeometry.Fan(0, 0, screen);

            Assert.Multiple(() =>
            {
                Assert.That(middle.Position.X, Is.EqualTo(screen.X / 2).Within(0.001f), "the middle card is horizontally centred");

                foreach (float slot in slots)
                {
                    var pose = HandGeometry.Fan(slot, 0, screen);

                    Assert.That(pose.Position.Y, Is.EqualTo(middle.Position.Y).Within(0.001f), $"slot {slot} is as high as the middle card");
                    Assert.That(pose.Rotation, Is.Zero, $"slot {slot} is upright");
                }
            });
        }

        [Test]
        public void NeighbouringCardsAreOneSlotApart()
        {
            Assert.Multiple(() =>
            {
                foreach (float slot in slots)
                {
                    float distance = HandGeometry.Fan(slot + 1, 0, screen).Position.X - HandGeometry.Fan(slot, 0, screen).Position.X;
                    Assert.That(distance, Is.EqualTo(HandGeometry.SLOT_LENGTH).Within(0.001f), $"slot {slot} to {slot + 1}");
                }
            });
        }

        [Test]
        public void LiftIsStraightUp()
        {
            Assert.Multiple(() =>
            {
                foreach (float slot in slots)
                {
                    var resting = HandGeometry.Fan(slot, 0, screen);
                    var lifted = HandGeometry.Fan(slot, HandGeometry.SELECTED_LIFT, screen);

                    Assert.That(lifted.Position.X, Is.EqualTo(resting.Position.X).Within(0.001f), $"slot {slot} does not move sideways");
                    Assert.That(resting.Position.Y - lifted.Position.Y, Is.EqualTo(HandGeometry.SELECTED_LIFT).Within(0.001f), $"slot {slot} rises by the lift");
                    Assert.That(lifted.Rotation, Is.Zero, $"slot {slot} stays upright");
                }
            });
        }

        [TestCase(HandGeometry.DEFAULT_SCALE)]
        [TestCase(1)]
        public void TabsLieInARowAboveTheSelectedCard(float handScale)
        {
            float selectedTop = HandGeometry.Fan(0, HandGeometry.SELECTED_LIFT, screen / handScale).Position.Y * handScale;

            Assert.Multiple(() =>
            {
                foreach (float distance in new[] { -400f, -50f, 0f, 120f, 600f })
                {
                    var tab = HandGeometry.TabPosition(distance, screen, handScale);

                    Assert.That(tab.X, Is.EqualTo(screen.X / 2 + distance).Within(0.001f), $"a tab {distance} from the middle of the strip");
                    Assert.That(tab.Y, Is.EqualTo(selectedTop - HandGeometry.TAB_LIFT).Within(0.001f), $"a tab {distance} from the middle of the strip");
                }
            });
        }

        [Test]
        public void TheHandReachesTheRowWhereverACardCanBe()
        {
            float lastCard = HandGeometry.Fan(HandGeometry.VisibleSlots(screen.X) + 1, 0, screen).Position.X - screen.X / 2 + HandGeometry.CARD_WIDTH / 2;

            Assert.Multiple(() =>
            {
                foreach (float distance in new[] { 0f, 100f, -250f, screen.X / 2, -lastCard, lastCard })
                {
                    Assert.That(HandGeometry.ReachAt(distance, 0, screen), Is.EqualTo(HandGeometry.MiddleTop(screen)).Within(0.001f), $"{distance} from the middle");
                    Assert.That(HandGeometry.ReachAt(distance, HandGeometry.SELECTED_LIFT, screen), Is.EqualTo(HandGeometry.Fan(0, HandGeometry.SELECTED_LIFT, screen).Position.Y).Within(0.001f), $"{distance} from the middle, lifted");
                }

                Assert.That(HandGeometry.ReachAt(lastCard + 1, 0, screen), Is.EqualTo(screen.Y), "past the last card a card can be");
            });
        }

        [TestCase(1440)]
        [TestCase(2730)] // 32:9
        [TestCase(7200)] // the lowest UI scale, 0.2
        public void TestThereAreCardsAcrossTheWholeScreen(float width)
        {
            var screen = new Vector2(width, 768);
            float lastCard = HandGeometry.Fan(HandGeometry.VisibleSlots(width), 0, screen).Position.X;

            // The card after it starts where the screen has ended.
            Assert.That(lastCard + HandGeometry.SLOT_LENGTH - HandGeometry.CARD_WIDTH / 2, Is.GreaterThanOrEqualTo(width));
        }

        [Test]
        public void TestCardsSitALittleAboveAndBelowTheRow()
        {
            // Ids like the ones maps get, but the same ones every time.
            var random = new Random(1);
            float[] offsets = Enumerable.Range(0, 200).Select(_ =>
            {
                byte[] id = new byte[16];
                random.NextBytes(id);
                return HandGeometry.HeightOffset(new Guid(id));
            }).ToArray();

            Assert.That(offsets, Is.All.InRange(-HandGeometry.HEIGHT_VARIATION, HandGeometry.HEIGHT_VARIATION));
            Assert.That(offsets.Min(), Is.LessThan(0));
            Assert.That(offsets.Max(), Is.GreaterThan(0));
        }

        private static RingShape ringShape => HandGeometry.RingShapeFor(screen.X, 1);

        /// <summary>
        /// The ring fills the space between the wedges near the sides of the screen, whatever its shape, and a wider screen has more
        /// cards round it, about as far apart at the front.
        /// </summary>
        [TestCase(1366, 768, 1)]
        [TestCase(1920, 1080, 1)]
        [TestCase(2560, 1080, 1)]
        [TestCase(1440, 1080, 1)]
        [TestCase(3440, 1440, 1.33f)]
        public void TheRingReachesJustToTheWedges(float width, float height, float handScale)
        {
            float handWidth = width / handScale;
            var shape = HandGeometry.RingShapeFor(handWidth, handScale);
            float wedgeInner = (width / 2 - HandGeometry.RING_WEDGE_MARGIN - HandWedge.WIDTH) / handScale;

            Assert.That(shape.HalfExtent, Is.LessThan(wedgeInner), "clear of the wedges");
            Assert.That(shape.HalfExtent, Is.GreaterThan(wedgeInner - 2 * HandGeometry.RING_WEDGE_GAP / handScale), "right next to them");

            var front = HandGeometry.Ring(1, 0, new Vector2(handWidth, height / handScale), shape).Position.X - handWidth / 2;
            Assert.That(front, Is.EqualTo(HandGeometry.RING_FRONT_SPACING).Within(HandGeometry.RING_FRONT_SPACING * 0.1f), "the front cards as far apart");
        }

        [Test]
        public void AWiderScreenShowsMoreCards()
        {
            Assert.That(HandGeometry.RingShapeFor(2560, 1).VisibleSlots, Is.GreaterThan(HandGeometry.RingShapeFor(1920, 1).VisibleSlots + 1));
            Assert.That(HandGeometry.RingShapeFor(1920, 1).VisibleSlots, Is.GreaterThan(HandGeometry.RingShapeFor(1440, 1).VisibleSlots + 1));
        }

        private static readonly float[] ring_slots = { -7.5f, -6f, -4f, -2.5f, -1f, -0.5f, 0f, 0.5f, 1f, 2.5f, 4f, 6f, 7.5f };

        [Test]
        public void TheRingsFrontCardIsTheMiddleCardOfTheRow()
        {
            var front = HandGeometry.Ring(0, HandGeometry.SELECTED_LIFT, screen, ringShape);
            var row = HandGeometry.Fan(0, HandGeometry.SELECTED_LIFT, screen);

            Assert.That(front.Position.X, Is.EqualTo(row.Position.X).Within(0.001f));
            Assert.That(front.Position.Y, Is.EqualTo(row.Position.Y).Within(0.001f));
            Assert.That(front.Scale, Is.EqualTo(Vector2.One));
            Assert.That(front.Brightness, Is.EqualTo(1).Within(0.001f));
            Assert.That(front.Opacity, Is.EqualTo(1).Within(0.001f));
            Assert.That(front.Facing, Is.EqualTo(1).Within(0.001f));
        }

        [Test]
        public void TheRingIsTheSameEitherSide()
        {
            foreach (float slot in ring_slots)
            {
                var right = HandGeometry.Ring(slot, 0, screen, ringShape);
                var left = HandGeometry.Ring(-slot, 0, screen, ringShape);

                Assert.That(right.Position.X - screen.X / 2, Is.EqualTo(screen.X / 2 - left.Position.X).Within(0.01f), $"slot {slot}");
                Assert.That(right.Position.Y, Is.EqualTo(left.Position.Y).Within(0.01f), $"slot {slot}");
                Assert.That(right.Scale, Is.EqualTo(left.Scale), $"slot {slot}");
            }
        }

        [Test]
        public void CardsFurtherRoundTheRingAreSmallerDarkerAndBehind()
        {
            for (float slot = 0; slot + 0.5f < ringShape.SlotsPerTurn / 2; slot += 0.5f)
            {
                var nearer = HandGeometry.Ring(slot, 0, screen, ringShape);
                var further = HandGeometry.Ring(slot + 0.5f, 0, screen, ringShape);

                Assert.That(further.Scale.Y, Is.LessThan(nearer.Scale.Y), $"slot {slot}");
                Assert.That(further.Brightness, Is.LessThan(nearer.Brightness), $"slot {slot}");
                Assert.That(further.Opacity, Is.LessThanOrEqualTo(nearer.Opacity), $"slot {slot}");
                Assert.That(HandGeometry.RingDepth(slot + 0.5f, ringShape), Is.GreaterThan(HandGeometry.RingDepth(slot, ringShape)), $"slot {slot}: drawn behind");
            }
        }

        [Test]
        public void EveryCardInTheRingFacesForward()
        {
            foreach (float slot in ring_slots)
            {
                var pose = HandGeometry.Ring(slot, 0, screen, ringShape);
                Assert.That(pose.Scale.X, Is.EqualTo(pose.Scale.Y), $"slot {slot}: not narrowed as if turned");
            }
        }

        [Test]
        public void CardsComeIntoViewUnseen()
        {
            Assert.That(HandGeometry.Ring(ringShape.VisibleSlots, 0, screen, ringShape).Opacity, Is.EqualTo(0).Within(0.001f));
            Assert.That(ringShape.VisibleSlots, Is.LessThan(ringShape.SlotsPerTurn / 2), "no two cards meet round the back");
        }

        /// <summary>
        /// The panels beside the hand stay clear of the highest a card in the row reaches (<see cref="HandGeometry.ReachAt"/>);
        /// no card in the ring goes higher or further out, hovered or, at the front, selected.
        /// </summary>
        [TestCase(1366, 768)]
        [TestCase(2560, 1440)]
        public void NoCardInTheRingReachesFurtherThanTheRow(float width, float height)
        {
            var size = new Vector2(width, height);
            float highest = HandGeometry.Fan(0, HandGeometry.SELECTED_LIFT, size).Position.Y;

            var shape = HandGeometry.RingShapeFor(width, 1);

            Assert.That(HandGeometry.Ring(0, HandGeometry.SELECTED_LIFT, size, shape).Position.Y, Is.GreaterThanOrEqualTo(highest - 0.001f));

            foreach (float slot in ring_slots.Where(s => Math.Abs(s) <= shape.VisibleSlots))
            {
                var pose = HandGeometry.Ring(slot, HandGeometry.HOVER_LIFT, size, shape);

                Assert.That(pose.Position.Y, Is.GreaterThanOrEqualTo(highest), $"slot {slot}");
                Assert.That(Math.Abs(pose.Position.X - width / 2) + HandGeometry.CARD_WIDTH / 2,
                    Is.LessThanOrEqualTo((HandGeometry.VisibleSlots(width) + 1) * HandGeometry.SLOT_LENGTH + HandGeometry.CARD_WIDTH / 2), $"slot {slot}");
            }
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The shape of song select's hand of cards, in one place so it can be tuned. The cards stand upright in a straight row across
    /// the screen, their top edges at the same height but for <see cref="HEIGHT_VARIATION"/>, and a card that is lifted rises straight up.
    ///
    /// The hand is drawn at a scale of its own, which a skin can change (see <see cref="SongSelectHand"/>). The lengths of the cards and of everything they do
    /// are in the hand's own units, as is a <c>handSize</c>. Those of what goes around it (the tabs, the buttons and the panels) are in
    /// the units of the screen, as is a <c>screenSize</c>.
    /// </summary>
    public static class HandGeometry
    {
        /// <summary>
        /// The size of the hand compared to the rest of the screen, unless the skin has another. The cards and their contents look as they
        /// would at this UI scale.
        /// </summary>
        public const float DEFAULT_SCALE = 0.75f;

        public const float MIN_SCALE = 0.5f;
        public const float MAX_SCALE = 1.5f;

        public const float CARD_WIDTH = 215;
        public const float CARD_HEIGHT = 311;

        public const float CORNER_RADIUS = 12;

        /// <summary>
        /// The distance between the middles of two neighbouring cards, which is also the length of one item along the list axis.
        /// </summary>
        public const float SLOT_LENGTH = 198;

        /// <summary>
        /// How far the hand can be pulled away from the side of the screen at either end of it, before it goes back.
        /// </summary>
        public const float MAX_PULL = SLOT_LENGTH / 2;

        /// <summary>
        /// How far the top edges of the cards sit above the bottom edge of the screen.
        /// </summary>
        public const float TOP_FROM_BOTTOM = 215;

        /// <summary>
        /// The most a card sits above or below the height of the row, so that the hand looks held rather than lined up.
        /// </summary>
        public const float HEIGHT_VARIATION = 4;

        /// <summary>
        /// How far above the height of the row (below it when negative) the card of the mapset or difficulty with this id sits.
        /// It looks random, but a card always gets the same, so it keeps its height while the hand turns and whenever it is back.
        /// </summary>
        public static float HeightOffset(Guid id)
        {
            const int steps = 1000;

            return HEIGHT_VARIATION * (2f * ((uint)id.GetHashCode() % (steps + 1)) / steps - 1);
        }

        /// <summary>
        /// How far the hovered card is lifted. The selected card keeps its own lift when hovered: the two do not add up.
        /// </summary>
        public const float HOVER_LIFT = 34;

        /// <summary>
        /// How far the selected card is lifted.
        /// </summary>
        public const float SELECTED_LIFT = 73;

        /// <summary>
        /// The band of the screen the hand claims for input reaches this far above the top of the cards.
        /// </summary>
        public const float INPUT_BAND_ABOVE = 110;

        /// <summary>
        /// How many slots either side of the middle count as on screen, for which items get a card: enough to fill a hand
        /// <paramref name="handWidth"/> wide, which is much wider than usual at a low UI scale.
        /// </summary>
        public static float VisibleSlots(float handWidth) => Math.Max(6.5f, (handWidth + CARD_WIDTH) / 2 / SLOT_LENGTH);

        /// <summary>
        /// How much higher the group label stands (see <see cref="HandGroupLabel"/>) while the selected mapset's difficulties stand in a
        /// second ring behind it (see <see cref="HandDifficultyTab"/>), in the hand's units: clear of
        /// their tops, hovered.
        /// </summary>
        public const float GROUP_LABEL_RING_CLEARANCE = DIFFICULTY_RING_PEEK + HandDifficultyTab.SELECTED_LIFT + 8;

        /// <summary>
        /// How wide the pocket of a group's sleeve is (see <see cref="HandCardGroup"/>): enough for a card to go in out of sight.
        /// </summary>
        public const float SLEEVE_POCKET_WIDTH = 222;

        /// <summary>
        /// How far the back of a sleeve shows past the opening of its pocket.
        /// </summary>
        public const float SLEEVE_LIP = 36;

        public const float SLEEVE_WIDTH = SLEEVE_POCKET_WIDTH + SLEEVE_LIP;

        /// <summary>
        /// The length of a sleeve along the list axis: less than its width, so that neighbouring sleeves overlap as the cards do.
        /// </summary>
        public const float SLEEVE_LENGTH = 236;

        /// <summary>
        /// Where along the list axis, from the middle of a sleeve, the middle of a card in it is, whose right edge is
        /// <paramref name="peek"/> out of the pocket. At the front of the ring, cards are further apart than they are along the axis.
        /// </summary>
        public static float StowedOffset(float peek, bool ring)
            => (SLEEVE_POCKET_WIDTH + peek - CARD_WIDTH / 2 - SLEEVE_WIDTH / 2) * (ring ? SLOT_LENGTH / RING_FRONT_SPACING : 1);

        /// <summary>
        /// The half time with which the strip moves to where it should rest, and with which a card moves to its pose.
        /// </summary>
        public const double SETTLE_HALF_TIME = 70;

        /// <summary>
        /// The half time with which a card's lift (hover and selected) follows what it should be.
        /// </summary>
        public const double LIFT_HALF_TIME = 30;

        /// <summary>
        /// The half time with which the hand follows a turn of the mouse wheel or a jump to a card.
        /// </summary>
        public const double TURN_HALF_TIME = 65;

        /// <summary>
        /// How many slots further out along the row a card coming into view starts from.
        /// </summary>
        public const float SLIDE_IN_SLOTS = 0.6f;

        /// <summary>
        /// How far the group label (see <see cref="HandGroupLabel"/>) stands above the top of a selected card.
        /// </summary>
        public const float TAB_LIFT = 22;

        public const float GROUP_LABEL_HEIGHT = 28;

        /// <summary>
        /// The pose of a card <paramref name="slot"/> slots from the middle of the hand (negative to the left),
        /// lifted straight up by <paramref name="lift"/>, on a hand of <paramref name="handSize"/>.
        /// </summary>
        /// <returns>The position of the top centre of the card and its rotation in degrees (clockwise), which is always none.</returns>
        public static HandPose Fan(float slot, float lift, Vector2 handSize)
            => new HandPose(new Vector2(handSize.X / 2 + slot * SLOT_LENGTH, MiddleTop(handSize) - lift), 0);

        /// <summary>
        /// How far from the middle of the hand a selected difficulty may rest on a hand <paramref name="handWidth"/> wide:
        /// it is all on screen there, and so is most of the card after it.
        /// </summary>
        public static float SelectedDifficultyReach(float handWidth) => Math.Max(0, handWidth / 2 - SLOT_LENGTH * 1.5f);

        /// <summary>
        /// Where the bottom centre of the group label lies, <paramref name="distance"/> from the middle of the screen (negative to the left),
        /// on a screen of <paramref name="screenSize"/>: <see cref="TAB_LIFT"/> above the top of a selected card.
        /// </summary>
        public static Vector2 TabPosition(float distance, Vector2 screenSize, float handScale)
            => new Vector2(screenSize.X / 2 + distance, RowTop(screenSize, handScale) - SELECTED_LIFT * handScale - TAB_LIFT);

        /// <summary>
        /// The top edge of the cards when they are not lifted, the middle card's included.
        /// </summary>
        public static float MiddleTop(Vector2 handSize) => handSize.Y - TOP_FROM_BOTTOM;

        /// <summary>
        /// Where <see cref="MiddleTop"/> is on a screen of <paramref name="screenSize"/>.
        /// </summary>
        public static float RowTop(Vector2 screenSize, float handScale) => MiddleTop(screenSize / handScale) * handScale;

        /// <summary>
        /// How far each card of a mapset's stack shows past the one in front of it, to the right.
        /// </summary>
        public const float STACK_EDGE = 9;

        /// <summary>
        /// The most a stack shows past its front card. A mapset with more difficulties than fit has its edges closer together.
        /// </summary>
        public const float STACK_MAX_WIDTH = 63;

        /// <summary>
        /// How far a stack of <paramref name="cards"/> cards shows past its front card.
        /// </summary>
        public static float StackWidth(int cards) => Math.Clamp((cards - 1) * STACK_EDGE, 0, STACK_MAX_WIDTH);

        /// <summary>
        /// How far to the right of the front card the <paramref name="index"/>th card of a stack of <paramref name="cards"/> lies.
        /// </summary>
        public static float StackOffset(int index, int cards) => cards < 2 ? 0 : StackWidth(cards) * index / (cards - 1);

        /// <summary>
        /// How long the difficulties of a mapset stay in view while they gather into its stack, and how long they then take to fade away
        /// behind it. They are most of the way there by then.
        /// </summary>
        public const double GATHERED_AFTER = 180;

        public const double GATHERED_FADE = 100;

        /// <summary>
        /// The space left between the lowest point of a panel beside the hand and the highest point a selected card reaches below it.
        /// </summary>
        public const float PANEL_GAP = 10;

        /// <summary>
        /// How high the hand's cards reach at <paramref name="distanceFromCentre"/> from the horizontal centre of a hand of
        /// <paramref name="handSize"/>, with every card lifted by <paramref name="lift"/>. The hand turns, so a card may
        /// rest anywhere along the row, and the row is straight: wherever a card can be, it reaches the same height, give or take
        /// <see cref="HEIGHT_VARIATION"/>.
        /// </summary>
        /// <returns>The y of the cards' top edge there, or the bottom of the screen where no card can reach.</returns>
        public static float ReachAt(float distanceFromCentre, float lift, Vector2 handSize)
            => Math.Abs(distanceFromCentre) <= (VisibleSlots(handSize.X) + 1) * SLOT_LENGTH + CARD_WIDTH / 2 ? MiddleTop(handSize) - lift : handSize.Y;

        /// <summary>
        /// The top of the band of the screen the hand claims for input: <see cref="INPUT_BAND_ABOVE"/> above the top of the cards.
        /// </summary>
        public static float BandTop(Vector2 handSize) => MiddleTop(handSize) - INPUT_BAND_ABOVE;

        /// <summary>
        /// The lowest a panel may reach at <paramref name="distanceFromCentre"/> from the horizontal centre of a screen of
        /// <paramref name="screenSize"/> and still stay clear of the hand, a selected card included.
        /// </summary>
        public static float PanelBottomAt(float distanceFromCentre, Vector2 screenSize, float handScale)
            => ReachAt(distanceFromCentre / handScale, SELECTED_LIFT, screenSize / handScale) * handScale - PANEL_GAP;

        /// <summary>
        /// The lowest point a panel over the middle of the hand may reach while the group label stands above the row.
        /// </summary>
        public static float PanelBottomAboveGroupLabel(Vector2 screenSize, float handScale)
            => TabPosition(0, screenSize, handScale).Y - GROUP_LABEL_HEIGHT - PANEL_GAP;

        #region Ring

        // The cards stand in a ring seen from the front and a little above:
        // the one in the middle of the hand is at the front, and the rest go round to either side and away behind it, smaller,
        // darker and fainter. Every card faces the player whatever its place in the ring. It is drawn in 2D: depth is given by
        // size, height, shade and drawing order. The selected card is kept in the middle of the hand (see BeatmapCarousel).

        // The ring fills the screen between song select's wedges (see HandWedge), which stand near its edges, whatever its shape: a
        // wider screen has a wider ring, with more cards round it rather than the same cards further apart (see RingShape).

        /// <summary>
        /// How far in from the sides of the screen the faces of the wedges stand: right at them.
        /// </summary>
        public const float RING_WEDGE_MARGIN = 0;

        /// <summary>
        /// The space left between a wedge and the ring.
        /// </summary>
        public const float RING_WEDGE_GAP = 12;

        /// <summary>
        /// How far apart round the ring the cards are, at the front: about a card's width, so the front cards just meet.
        /// </summary>
        public const float RING_FRONT_SPACING = 205;

        /// <summary>
        /// The fewest slots that go once round the ring, however narrow the screen.
        /// </summary>
        public const float RING_MIN_SLOTS_PER_TURN = 10;

        /// <summary>
        /// The size of the card right at the back of the ring compared to the one at the front.
        /// </summary>
        public const float RING_BACK_SCALE = 0.5f;

        /// <summary>
        /// How much higher the middle of the card right at the back sits than that of the card at the front: the ring is seen from a little above.
        /// </summary>
        public const float RING_ELEVATION = 130;

        /// <summary>
        /// How bright the card right at the back of the ring is drawn.
        /// </summary>
        public const float RING_BACK_BRIGHTNESS = 0.3f;

        /// <summary>
        /// How much nearer the middle a card right at the back of the ring is drawn than it would be seen straight on, as the ring is
        /// seen in perspective: its back looks narrower than its front.
        /// </summary>
        public const float RING_PERSPECTIVE = 0.3f;

        /// <summary>
        /// The half time with which a card goes over from the row to the ring, or back, when the setting is changed.
        /// </summary>
        public const double RING_BLEND_HALF_TIME = 90;

        /// <summary>
        /// The half time with which the ring follows a turn: a little slower than the row (<see cref="TURN_HALF_TIME"/>), as a ring
        /// of cards has more to swing round.
        /// </summary>
        public const double RING_TURN_HALF_TIME = 90;

        /// <summary>
        /// How far either side of the middle of a hand <paramref name="handWidth"/> wide, drawn at <paramref name="handScale"/>, the ring
        /// may reach: to just beside the wedges, near the sides of the screen.
        /// </summary>
        public static float RingSpaceHalfWidth(float handWidth, float handScale)
            => Math.Max(CARD_WIDTH, handWidth / 2 - (RING_WEDGE_MARGIN + HandWedge.WIDTH + RING_WEDGE_GAP) / Math.Max(handScale, 0.01f));

        private static RingShape? lastShape;

        /// <summary>
        /// The shape of the ring on a hand <paramref name="handWidth"/> wide drawn at <paramref name="handScale"/>: as wide as the space
        /// it has (see <see cref="RingSpaceHalfWidth"/>), and with as many cards round it as that width spaces
        /// <see cref="RING_FRONT_SPACING"/> apart.
        /// </summary>
        public static RingShape RingShapeFor(float handWidth, float handScale)
        {
            float space = RingSpaceHalfWidth(handWidth, handScale);

            // Worked out once for a size, and again only when it changes.
            var last = lastShape;

            if (last != null && last.Space == space)
                return last;

            // The radius whose cards, as far round as they are shown in full, reach just the edge of the space. How far they reach
            // grows with the radius, so it is found by halving.
            float low = 0, high = space * 2;

            for (int i = 0; i < 32; i++)
            {
                float mid = (low + high) / 2;

                if (ringReach(mid) > space)
                    high = mid;
                else
                    low = mid;
            }

            float slots = Math.Max(RING_MIN_SLOTS_PER_TURN, MathF.Tau * low / RING_FRONT_SPACING);
            return lastShape = new RingShape(space, low, slots, ringReach(low));
        }

        /// <summary>
        /// How far either side of the middle the cards of a ring of <paramref name="radius"/> that are shown in full reach.
        /// </summary>
        private static float ringReach(float radius)
        {
            float reach = CARD_WIDTH / 2;

            for (float angle = 0; angle <= MathF.PI; angle += MathF.PI / 120)
            {
                float facing = MathF.Cos(angle);

                if (ringOpacity(facing) < 0.5f)
                    break;

                float away = (1 - facing) / 2;
                float scale = 1 - (1 - RING_BACK_SCALE) * away;

                reach = Math.Max(reach, radius * MathF.Sin(angle) * (1 - RING_PERSPECTIVE * away) + CARD_WIDTH * scale / 2);
            }

            return reach;
        }

        /// <summary>
        /// The pose of a card <paramref name="slot"/> slots from the middle of the hand in a ring of <paramref name="shape"/>, lifted
        /// by <paramref name="lift"/> (less the further back it is), on a hand of <paramref name="handSize"/>.
        /// </summary>
        public static RingPose Ring(float slot, float lift, Vector2 handSize, RingShape shape)
        {
            float angle = slot * MathF.Tau / shape.SlotsPerTurn;

            float facing = MathF.Cos(angle);
            float away = (1 - facing) / 2;

            float scale = 1 - (1 - RING_BACK_SCALE) * away;
            float middle = MiddleTop(handSize) + CARD_HEIGHT / 2 - RING_ELEVATION * away;

            var position = new Vector2(
                handSize.X / 2 + shape.Radius * MathF.Sin(angle) * (1 - RING_PERSPECTIVE * away),
                middle - CARD_HEIGHT * scale / 2 - lift * scale);

            float brightness = 1 - (1 - RING_BACK_BRIGHTNESS) * MathF.Pow(away, 0.8f);

            // Fully shown on the front half and a little beyond; gone by the time a card nears the back, where cards come into view.
            float opacity = ringOpacity(facing);

            return new RingPose(position, new Vector2(scale), brightness, opacity, facing);
        }

        /// <summary>
        /// How big the second ring (of the selected mapset's difficulties, behind the first; see <see cref="HandDifficultyTab"/>) is,
        /// against the first.
        /// </summary>
        public const float DIFFICULTY_RING_RADIUS = 0.55f;

        /// <summary>
        /// How far apart round the second ring its cards are, at the front.
        /// </summary>
        public const float DIFFICULTY_RING_SPACING = 150;

        /// <summary>
        /// The size of the cards of the second ring, against the first's: a little smaller, as they are further away.
        /// </summary>
        public const float DIFFICULTY_RING_SCALE = 0.9f;

        /// <summary>
        /// How much of the front card of the second ring shows over the selected card in front of it.
        /// </summary>
        public const float DIFFICULTY_RING_PEEK = 58;

        /// <summary>
        /// How bright the cards of the second ring are, against the first's, as they are further back.
        /// </summary>
        public const float DIFFICULTY_RING_BRIGHTNESS = 0.85f;

        /// <summary>
        /// Where the cards of the second ring are drawn amongst the first's (see <see cref="RingDepth"/>): between its front half and its back.
        /// </summary>
        public const float DIFFICULTY_RING_DEPTH = -1000;

        /// <summary>
        /// The shape of the second ring, behind a first of <paramref name="main"/>.
        /// </summary>
        public static RingShape DifficultyRingShape(RingShape main)
        {
            float radius = main.Radius * DIFFICULTY_RING_RADIUS;
            return new RingShape(main.Space, radius, Math.Max(RING_MIN_SLOTS_PER_TURN, MathF.Tau * radius / DIFFICULTY_RING_SPACING), radius);
        }

        private static float ringOpacity(float facing) => smoothStep(-0.95f, -0.3f, facing);

        /// <summary>
        /// The drawing order of a card <paramref name="slot"/> slots from the middle of the hand in a ring of <paramref name="shape"/>:
        /// lower is further in front.
        /// </summary>
        public static float RingDepth(float slot, RingShape shape) => -1000 - 900 * MathF.Cos(slot * MathF.Tau / shape.SlotsPerTurn);

        private static float smoothStep(float from, float to, float x)
        {
            float t = Math.Clamp((x - from) / (to - from), 0, 1);
            return t * t * (3 - 2 * t);
        }

        #endregion
    }

    /// <summary>
    /// Where a card sits: <see cref="Position"/> is its top centre, <see cref="Rotation"/> is in degrees, clockwise.
    /// </summary>
    public readonly record struct HandPose(Vector2 Position, float Rotation);

    /// <summary>
    /// The shape of the ring of cards (see <see cref="HandGeometry.RingShapeFor"/>).
    /// </summary>
    /// <param name="Space">How far either side of the middle it may reach.</param>
    /// <param name="Radius">How far either side of the middle a card a quarter of the way round is, seen straight on.</param>
    /// <param name="SlotsPerTurn">How many slots go once round it.</param>
    /// <param name="HalfExtent">How far either side of the middle its cards that are shown in full reach.</param>
    public sealed record RingShape(float Space, float Radius, float SlotsPerTurn, float HalfExtent)
    {
        /// <summary>
        /// How many slots either side of the middle get a card: as far as it goes before a card would meet the one coming round
        /// from the other side.
        /// </summary>
        public float VisibleSlots => SlotsPerTurn / 2 - 0.5f;
    }

    /// <summary>
    /// Where and how a card in the ring is drawn (see <see cref="HandGeometry.Ring"/>): <see cref="Position"/> is its top centre,
    /// <see cref="Scale"/> its size, <see cref="Brightness"/> and <see cref="Opacity"/> how it is shaded, and <see cref="Facing"/>
    /// how far round the ring it is, from 1 at the front to -1 at the back.
    /// </summary>
    public readonly record struct RingPose(Vector2 Position, Vector2 Scale, float Brightness, float Opacity, float Facing);
}

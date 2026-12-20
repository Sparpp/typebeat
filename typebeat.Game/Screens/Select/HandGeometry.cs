// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The shape of song select's hand of cards, in one place so it can be tuned. Every length is in screen units
    /// (the game's 768 tall space). Cards sit on a big circle whose centre is far below the screen: the middle card
    /// stands upright at the top of the arc and the others tilt with it.
    /// </summary>
    public static class HandGeometry
    {
        /// <summary>
        /// EXPERIMENTAL. Turns the arc over: the pivot is above the hand, so the middle card sits lowest and the cards to
        /// either side rise and lean in towards the middle, where otherwise the middle card sits highest and they fall away.
        /// </summary>
        public const bool INVERTED = true;

        /// <summary>
        /// 1 while the pivot is below the hand, -1 while it is above (see <see cref="INVERTED"/>).
        /// </summary>
        private const float arc_side = INVERTED ? -1 : 1;

        public const float CARD_WIDTH = 215;
        public const float CARD_HEIGHT = 311;

        public const float CORNER_RADIUS = 12;

        /// <summary>
        /// The radius of the arc, from its pivot (far below the screen) to the top edge of a card.
        /// </summary>
        public const float RADIUS = 1570;

        /// <summary>
        /// The angle between two neighbouring cards.
        /// </summary>
        public const float STEP_DEGREES = 6.32f;

        /// <summary>
        /// How far the top edge of the middle card sits above the bottom edge of the screen.
        /// </summary>
        public const float TOP_FROM_BOTTOM = 155;

        /// <summary>
        /// How much a card's tilt follows the arc: 1 tilts it fully with its angle, 0 keeps every card upright.
        /// </summary>
        public const float TILT = 0.8f;

        /// <summary>
        /// Radial lift of the hovered card.
        /// </summary>
        public const float HOVER_LIFT = 22;

        /// <summary>
        /// Radial lift of the selected card.
        /// </summary>
        public const float SELECTED_LIFT = 50;

        /// <summary>
        /// The band of the screen the hand claims for input reaches this far above the top of the middle card.
        /// </summary>
        public const float INPUT_BAND_ABOVE = 110;

        /// <summary>
        /// Length of the whole shuffle (collapse, riffle and deal).
        /// </summary>
        public const double SHUFFLE_DURATION = 150;

        /// <summary>
        /// Shares of <see cref="SHUFFLE_DURATION"/> taken by gathering the cards, by the riffle, and by the deal.
        /// </summary>
        public const double COLLAPSE_SHARE = 0.6;

        public const double RIFFLE_SHARE = 0.32;
        public const double DEAL_SHARE = 0.08;

        /// <summary>
        /// The number of cards in the stack the shuffle gathers; plain face down cards pad it when fewer are on screen.
        /// </summary>
        public const int STACK_SIZE = 7;

        /// <summary>
        /// How many slots either side of the middle count as on screen, for which items get a card.
        /// </summary>
        public const float VISIBLE_SLOTS = 6.5f;

        /// <summary>
        /// How far the bottom of the group tabs sits above the top of the selected card, radially.
        /// </summary>
        public const float TAB_LIFT = 22;

        public const float TAB_HEIGHT = 26;

        /// <summary>
        /// The space between two neighbouring tabs, along the arc.
        /// </summary>
        public const float TAB_SPACING = 8;

        /// <summary>
        /// The space either side of a tab's text, inside the tab.
        /// </summary>
        public const float TAB_PADDING = 12;

        public const float TAB_TEXT_SIZE = 13;

        /// <summary>
        /// The size of a tab's item count, after its title.
        /// </summary>
        public const float TAB_COUNT_TEXT_SIZE = 11;

        /// <summary>
        /// The space between a tab's title and its item count.
        /// </summary>
        public const float TAB_COUNT_SPACING = 6;

        public const float TAB_COUNT_ALPHA = 0.65f;

        /// <summary>
        /// Tabs further than this from the middle of the strip, in degrees around the pivot, are not drawn.
        /// </summary>
        public const float TAB_VISIBLE_DEGREES = 36;

        /// <summary>
        /// How far one notch of the mouse wheel over a tab moves the strip, along the arc.
        /// </summary>
        public const float TAB_WHEEL_DISTANCE = 120;

        /// <summary>
        /// The half time with which the strip moves to where it should rest, and with which a card moves to its pose.
        /// </summary>
        public const double SETTLE_HALF_TIME = 70;

        /// <summary>
        /// The half time with which a card's lift (hover and selected) follows what it should be.
        /// </summary>
        public const double LIFT_HALF_TIME = 30;

        /// <summary>
        /// The half time with which cards gather into the shuffle's stack and riffle.
        /// </summary>
        public const double GATHER_HALF_TIME = 90;

        /// <summary>
        /// The half time with which the hand follows a turn of the mouse wheel or a jump to a card.
        /// </summary>
        public const double TURN_HALF_TIME = 65;

        /// <summary>
        /// The share of the deal over which the cards leave the stack one after another.
        /// </summary>
        public const double DEAL_SPREAD = 0.5;

        /// <summary>
        /// How far apart the two halves of the stack swing in the riffle, and how far each tilts, in degrees.
        /// </summary>
        public const float RIFFLE_SPREAD = 0;

        public const float RIFFLE_TILT = 10;

        /// <summary>
        /// How far below the top of the hand the shuffle's stack sits.
        /// </summary>
        public const float STACK_DROP = 26;

        /// <summary>
        /// How many slots further along the arc a card coming into view starts from.
        /// </summary>
        public const float SLIDE_IN_SLOTS = 0.6f;

        /// <summary>
        /// How long turning a card over takes.
        /// </summary>
        public const double FLIP_DURATION = 200;

        /// <summary>
        /// The radius of the circle the bottoms of the group tabs sit on.
        /// </summary>
        public static float TabRadius => RADIUS + arc_side * (SELECTED_LIFT + TAB_LIFT);

        public static float StepRadians => MathF.PI * STEP_DEGREES / 180;

        /// <summary>
        /// The arc length one card takes along the hand, which is also the length of one item along the list axis.
        /// </summary>
        public static float SlotLength => RADIUS * StepRadians;

        /// <summary>
        /// The pose of a card <paramref name="slot"/> slots from the middle of the hand (negative to the left),
        /// lifted along the radius by <paramref name="lift"/> (always upwards), on a screen of <paramref name="screenSize"/>.
        /// </summary>
        /// <returns>The position of the top centre of the card and its rotation in degrees (clockwise).</returns>
        public static HandPose Fan(float slot, float lift, Vector2 screenSize)
        {
            float angle = slot * StepRadians;
            float radius = RADIUS + arc_side * lift;
            float pivotY = Pivot(screenSize).Y;

            return new HandPose(
                new Vector2(screenSize.X / 2 + radius * MathF.Sin(angle), pivotY - arc_side * radius * MathF.Cos(angle)),
                arc_side * slot * STEP_DEGREES * TILT);
        }

        /// <summary>
        /// The pose of a group tab whose middle lies <paramref name="arc"/> along the tabs' circle from the middle of the
        /// strip (negative to the left), on a screen of <paramref name="screenSize"/>.
        /// </summary>
        /// <returns>The position of the bottom centre of the tab and its rotation in degrees (clockwise).</returns>
        public static HandPose TabPose(float arc, Vector2 screenSize)
        {
            float angle = arc / TabRadius;
            var pivot = Pivot(screenSize);

            return new HandPose(
                new Vector2(pivot.X + TabRadius * MathF.Sin(angle), pivot.Y - arc_side * TabRadius * MathF.Cos(angle)),
                arc_side * angle * 180 / MathF.PI * TILT);
        }

        /// <summary>
        /// The pivot of the arc: horizontally centred, <see cref="RADIUS"/> below the top of the middle card
        /// (above it while the arc is <see cref="INVERTED"/>).
        /// </summary>
        public static Vector2 Pivot(Vector2 screenSize) => new Vector2(screenSize.X / 2, MiddleTop(screenSize) + arc_side * RADIUS);

        /// <summary>
        /// The top edge of the middle card when it is not lifted.
        /// </summary>
        public static float MiddleTop(Vector2 screenSize) => screenSize.Y - TOP_FROM_BOTTOM;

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
        /// The distance along the arc between two neighbouring difficulties of the selected mapset, which lie closer together
        /// than mapsets do. Enough of each shows, at its left, for its rank and star rating.
        /// </summary>
        public const float DIFFICULTY_STEP = 96;

        /// <summary>
        /// The space the difficulties of a mapset leave at either side of the screen, from the middle of the first and of the last one, for
        /// the rest of those two and for the mapsets beside them. When there are more than fit, they lie closer together still.
        /// </summary>
        public const float DIFFICULTIES_SIDE_SPACE = 270;

        /// <summary>
        /// The distance along the arc between two neighbouring difficulties of a mapset with <paramref name="difficulties"/> of them, on a
        /// screen <paramref name="screenWidth"/> wide.
        /// </summary>
        public static float DifficultyStep(int difficulties, float screenWidth)
            => Math.Min(DIFFICULTY_STEP, Math.Max(CARD_WIDTH, screenWidth - DIFFICULTIES_SIDE_SPACE * 2) / Math.Max(1, difficulties - 1));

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
        /// The step, in slots, with which <see cref="ReachAt"/> follows the cards along the arc.
        /// </summary>
        private const float reach_step_slots = 0.02f;

        /// <summary>
        /// How high the hand's cards reach at <paramref name="distanceFromCentre"/> from the horizontal centre of a screen of
        /// <paramref name="screenSize"/>, with every card lifted by <paramref name="lift"/>. The hand turns, so a card may
        /// rest at any point along the arc: this is the highest point of any card's top edge there, wherever the cards are.
        /// </summary>
        /// <returns>The y of that point, or the bottom of the screen where no card can reach.</returns>
        public static float ReachAt(float distanceFromCentre, float lift, Vector2 screenSize)
        {
            float x = Math.Abs(distanceFromCentre);
            float pivotY = Pivot(screenSize).Y;
            float radius = RADIUS + arc_side * lift;
            float highest = screenSize.Y;

            // The hand is symmetric, so one side of it is enough.
            for (float slot = -VISIBLE_SLOTS - 1; slot <= VISIBLE_SLOTS + 1; slot += reach_step_slots)
            {
                float angle = slot * StepRadians;
                float tilt = arc_side * angle * TILT;

                // The top edge runs from the top centre of the card along its tilt, half a card either way.
                float along = (x - radius * MathF.Sin(angle)) / MathF.Cos(tilt);

                if (Math.Abs(along) > CARD_WIDTH / 2)
                    continue;

                highest = Math.Min(highest, pivotY - arc_side * radius * MathF.Cos(angle) + along * MathF.Sin(tilt));
            }

            return highest;
        }

        private static Vector2 bandTopSize;
        private static float bandTop;

        /// <summary>
        /// The top of the band of the screen the hand claims for input: <see cref="INPUT_BAND_ABOVE"/> above the highest point
        /// a card reaches anywhere across a screen of <paramref name="screenSize"/>.
        /// </summary>
        public static float BandTop(Vector2 screenSize)
        {
            if (screenSize != bandTopSize)
            {
                // The middle card is the highest of the hand, or the cards at the edges of the screen are.
                bandTop = Math.Min(MiddleTop(screenSize), ReachAt(screenSize.X / 2, 0, screenSize)) - INPUT_BAND_ABOVE;
                bandTopSize = screenSize;
            }

            return bandTop;
        }

        /// <summary>
        /// The lowest a panel may reach at <paramref name="distanceFromCentre"/> from the horizontal centre of a screen of
        /// <paramref name="screenSize"/> and still stay clear of the hand, a selected card included.
        /// </summary>
        public static float PanelBottomAt(float distanceFromCentre, Vector2 screenSize)
            => ReachAt(distanceFromCentre, SELECTED_LIFT, screenSize) - PANEL_GAP;

        /// <summary>
        /// The lowest point a panel over the middle of the hand may reach while the group tabs are shown above it.
        /// </summary>
        public static float PanelBottomAboveTabs(Vector2 screenSize)
            => MiddleTop(screenSize) - SELECTED_LIFT - TAB_LIFT - TAB_HEIGHT - PANEL_GAP;

        /// <summary>
        /// Where the <paramref name="n"/>th card of the shuffle's stack lies: gathered at the middle of the hand,
        /// each card a little askew so the stack reads as a pile.
        /// </summary>
        public static HandPose StackPose(int n, Vector2 screenSize)
            => new HandPose(
                new Vector2(screenSize.X / 2 + ((n * 37) % 9 - 4), MiddleTop(screenSize) + STACK_DROP + ((n * 53) % 7 - 3)),
                ((n * 29) % 7 - 3) * 0.9f);

        /// <summary>
        /// The riffle: in its first half the stack splits, alternate cards swinging out to either side.
        /// </summary>
        public static HandPose RifflePose(int n, bool split, Vector2 screenSize)
        {
            var stacked = StackPose(n, screenSize);

            if (!split)
                return stacked;

            int side = n % 2 == 1 ? 1 : -1;
            return new HandPose(stacked.Position + new Vector2(side * RIFFLE_SPREAD, 8), side * RIFFLE_TILT);
        }
    }

    /// <summary>
    /// Where a card sits: <see cref="Position"/> is its top centre, <see cref="Rotation"/> is in degrees, clockwise.
    /// </summary>
    public readonly record struct HandPose(Vector2 Position, float Rotation);
}

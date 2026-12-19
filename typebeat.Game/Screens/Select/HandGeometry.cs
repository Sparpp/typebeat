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
        public const float CARD_WIDTH = 278;
        public const float CARD_HEIGHT = 400;

        public const float CORNER_RADIUS = 12;

        /// <summary>
        /// The radius of the arc, from its pivot (far below the screen) to the top edge of a card.
        /// </summary>
        public const float RADIUS = 1200;

        /// <summary>
        /// The angle between two neighbouring cards.
        /// </summary>
        public const float STEP_DEGREES = 13.5f;

        /// <summary>
        /// How far the top edge of the middle card sits above the bottom edge of the screen.
        /// </summary>
        public const float TOP_FROM_BOTTOM = 290;

        /// <summary>
        /// How much a card's tilt follows the arc: 1 tilts it fully with its angle, 0 keeps every card upright.
        /// </summary>
        public const float TILT = 1;

        /// <summary>
        /// Radial lift of the hovered card.
        /// </summary>
        public const float HOVER_LIFT = 22;

        /// <summary>
        /// Radial lift of the selected card.
        /// </summary>
        public const float SELECTED_LIFT = 34;

        /// <summary>
        /// The band of the screen the hand claims for input reaches this far above the top of the middle card.
        /// </summary>
        public const float INPUT_BAND_ABOVE = 110;

        /// <summary>
        /// Length of the whole shuffle (collapse, riffle and deal).
        /// </summary>
        public const double SHUFFLE_DURATION = 600;

        /// <summary>
        /// Shares of <see cref="SHUFFLE_DURATION"/> taken by gathering the cards, by the riffle, and by the deal.
        /// </summary>
        public const double COLLAPSE_SHARE = 0.24;

        public const double RIFFLE_SHARE = 0.30;
        public const double DEAL_SHARE = 0.46;

        /// <summary>
        /// The number of cards in the stack the shuffle gathers; plain face down cards pad it when fewer are on screen.
        /// </summary>
        public const int STACK_SIZE = 7;

        /// <summary>
        /// How many slots either side of the middle count as on screen, for which items get a card.
        /// </summary>
        public const float VISIBLE_SLOTS = 5.5f;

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
        /// The radius of the circle the bottoms of the group tabs sit on.
        /// </summary>
        public static float TabRadius => RADIUS + SELECTED_LIFT + TAB_LIFT;

        public static float StepRadians => MathF.PI * STEP_DEGREES / 180;

        /// <summary>
        /// The arc length one card takes along the hand, which is also the length of one item along the list axis.
        /// </summary>
        public static float SlotLength => RADIUS * StepRadians;

        /// <summary>
        /// The pose of a card <paramref name="slot"/> slots from the middle of the hand (negative to the left),
        /// lifted radially by <paramref name="lift"/>, on a screen of <paramref name="screenSize"/>.
        /// </summary>
        /// <returns>The position of the top centre of the card and its rotation in degrees (clockwise).</returns>
        public static HandPose Fan(float slot, float lift, Vector2 screenSize)
        {
            float angle = slot * StepRadians;
            float radius = RADIUS + lift;
            float pivotY = MiddleTop(screenSize) + RADIUS;

            return new HandPose(
                new Vector2(screenSize.X / 2 + radius * MathF.Sin(angle), pivotY - radius * MathF.Cos(angle)),
                slot * STEP_DEGREES * TILT);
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
                new Vector2(pivot.X + TabRadius * MathF.Sin(angle), pivot.Y - TabRadius * MathF.Cos(angle)),
                angle * 180 / MathF.PI * TILT);
        }

        /// <summary>
        /// The pivot of the arc: horizontally centred, <see cref="RADIUS"/> below the top of the middle card.
        /// </summary>
        public static Vector2 Pivot(Vector2 screenSize) => new Vector2(screenSize.X / 2, MiddleTop(screenSize) + RADIUS);

        /// <summary>
        /// The top edge of the middle card when it is not lifted.
        /// </summary>
        public static float MiddleTop(Vector2 screenSize) => screenSize.Y - TOP_FROM_BOTTOM;

        /// <summary>
        /// Where the <paramref name="n"/>th card of the shuffle's stack lies: gathered at the middle of the hand,
        /// each card a little askew so the stack reads as a pile.
        /// </summary>
        public static HandPose StackPose(int n, Vector2 screenSize)
            => new HandPose(
                new Vector2(screenSize.X / 2 + ((n * 37) % 9 - 4), MiddleTop(screenSize) + 26 + ((n * 53) % 7 - 3)),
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
            return new HandPose(stacked.Position + new Vector2(side * 92, 8), side * 10);
        }
    }

    /// <summary>
    /// Where a card sits: <see cref="Position"/> is its top centre, <see cref="Rotation"/> is in degrees, clockwise.
    /// </summary>
    public readonly record struct HandPose(Vector2 Position, float Rotation);
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The shape of song select's hand of cards, in one place so it can be tuned. Every length is in screen units
    /// (the game's 768 tall space). Cards sit on a big arc and tilt with it, the middle card upright. The hand has two
    /// shapes and moves between them, by a "raise" from 0 to 1: at rest (0) it is low and the arc curves up to the sides,
    /// the middle card lowest; raised (1) it is higher up and the arc curves down to the sides, the middle card highest.
    /// </summary>
    public static class HandGeometry
    {
        public const float CARD_WIDTH = 215;
        public const float CARD_HEIGHT = 311;

        public const float CORNER_RADIUS = 12;

        /// <summary>
        /// The radius of the arc the top edges of the cards sit on, at rest and raised.
        /// </summary>
        public const float RADIUS = 1570;

        /// <summary>
        /// The angle between two neighbouring cards.
        /// </summary>
        public const float STEP_DEGREES = 6.32f;

        /// <summary>
        /// How far the top edge of the middle card sits above the bottom edge of the screen while the hand is at rest.
        /// </summary>
        public const float TOP_FROM_BOTTOM = 155;

        /// <summary>
        /// The same while the hand is raised.
        /// </summary>
        public const float RAISED_TOP_FROM_BOTTOM = 300;

        /// <summary>
        /// The half time with which the hand rises and goes back to rest.
        /// </summary>
        public const double RAISE_HALF_TIME = 60;

        /// <summary>
        /// How far above a selected card the mouse raises the hand from.
        /// </summary>
        public const float RAISE_AREA_ABOVE = 35;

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

        public static float StepRadians => MathF.PI * STEP_DEGREES / 180;

        /// <summary>
        /// The arc length one card takes along the hand, which is also the length of one item along the list axis.
        /// </summary>
        public static float SlotLength => RADIUS * StepRadians;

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
        /// How much further than usual along the arc the card right of a stack of <paramref name="cards"/> cards sits. Left of the
        /// middle of the hand that card lies in front, so it has to clear the whole stack for the edges to be seen.
        /// </summary>
        public static float StackPush(int cards) => cards < 2 ? 0 : CARD_WIDTH - SlotLength + StackWidth(cards);

        /// <summary>
        /// How much the arc curves down to the sides (one over its radius); negative where it curves up to them.
        /// </summary>
        private static float curvature(float raise) => (2 * raise - 1) / RADIUS;

        /// <summary>
        /// The pose of a card <paramref name="slot"/> slots from the middle of the hand (negative to the left),
        /// lifted off the arc by <paramref name="lift"/> (always upwards), on a screen of <paramref name="screenSize"/>.
        /// </summary>
        /// <returns>The position of the top centre of the card and its rotation in degrees (clockwise).</returns>
        public static HandPose Fan(float slot, float lift, Vector2 screenSize, float raise) => poseAt(slot * SlotLength, lift, screenSize, raise);

        /// <summary>
        /// The pose of a group tab whose middle lies <paramref name="along"/> along the line of tabs from the middle of the
        /// strip (negative to the left), on a screen of <paramref name="screenSize"/>.
        /// </summary>
        /// <returns>The position of the bottom centre of the tab and its rotation in degrees (clockwise).</returns>
        public static HandPose TabPose(float along, Vector2 screenSize, float raise)
            => poseAt(tabArcLength(along, raise), SELECTED_LIFT + TAB_LIFT, screenSize, raise);

        /// <summary>
        /// How far a tab lies from the middle of the strip, in degrees around the arc.
        /// </summary>
        public static float TabDegrees(float along, float raise) => tabArcLength(along, raise) / RADIUS * 180 / MathF.PI;

        /// <summary>
        /// The length along the cards' arc under a tab. The tabs' line lies above it, so it is longer or shorter depending on the curve.
        /// </summary>
        private static float tabArcLength(float along, float raise) => along / (1 + curvature(raise) * (SELECTED_LIFT + TAB_LIFT));

        /// <summary>
        /// The pose <paramref name="along"/> along the arc from its middle, <paramref name="lift"/> above it.
        /// </summary>
        private static HandPose poseAt(float along, float lift, Vector2 screenSize, float raise)
        {
            float angle = along * curvature(raise);

            float x = along;
            float y = along * angle / 2;

            // Halfway between the two shapes the arc is a straight line, which the circle's own formulas do not cover.
            if (MathF.Abs(angle) > 0.0001f)
            {
                x = along * MathF.Sin(angle) / angle;
                y = along * (1 - MathF.Cos(angle)) / angle;
            }

            return new HandPose(
                new Vector2(screenSize.X / 2 + x + lift * MathF.Sin(angle), MiddleTop(screenSize, raise) + y - lift * MathF.Cos(angle)),
                angle * 180 / MathF.PI * TILT);
        }

        /// <summary>
        /// How far the top edge of the middle card sits above the bottom edge of the screen.
        /// </summary>
        public static float TopFromBottom(float raise) => TOP_FROM_BOTTOM + (RAISED_TOP_FROM_BOTTOM - TOP_FROM_BOTTOM) * raise;

        /// <summary>
        /// The top edge of the middle card when it is not lifted.
        /// </summary>
        public static float MiddleTop(Vector2 screenSize, float raise) => screenSize.Y - TopFromBottom(raise);

        /// <summary>
        /// The top of the area the mouse raises the hand from, at <paramref name="distanceFromCentre"/> from the horizontal
        /// centre of the screen. It follows the arc, a little above the selected card.
        /// </summary>
        public static float RaiseAreaTop(float distanceFromCentre, Vector2 screenSize, float raise)
        {
            const float above = SELECTED_LIFT + RAISE_AREA_ABOVE;

            float curve = curvature(raise);
            float alongArc = distanceFromCentre / (1 + curve * above);
            float sin = alongArc * curve;
            float cos = MathF.Sqrt(Math.Max(0, 1 - sin * sin));

            return MiddleTop(screenSize, raise) + curve * alongArc * alongArc / (1 + cos) - above * cos;
        }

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
        public static float ReachAt(float distanceFromCentre, float lift, Vector2 screenSize, float raise)
        {
            float x = screenSize.X / 2 + Math.Abs(distanceFromCentre);
            float highest = screenSize.Y;

            // The hand is symmetric, so one side of it is enough.
            for (float slot = -VISIBLE_SLOTS - 1; slot <= VISIBLE_SLOTS + 1; slot += reach_step_slots)
            {
                var pose = Fan(slot, lift, screenSize, raise);
                float tilt = pose.Rotation * MathF.PI / 180;

                // The top edge runs from the top centre of the card along its tilt, half a card either way.
                float along = (x - pose.Position.X) / MathF.Cos(tilt);

                if (Math.Abs(along) > CARD_WIDTH / 2)
                    continue;

                highest = Math.Min(highest, pose.Position.Y + along * MathF.Sin(tilt));
            }

            return highest;
        }

        private static (Vector2, float) bandTopFor;
        private static float bandTop;

        /// <summary>
        /// The top of the band of the screen the hand claims for input: <see cref="INPUT_BAND_ABOVE"/> above the highest point
        /// a card reaches anywhere across a screen of <paramref name="screenSize"/>.
        /// </summary>
        public static float BandTop(Vector2 screenSize, float raise)
        {
            if (bandTopFor != (screenSize, raise))
            {
                // The middle card is the highest of the hand, or the cards at the edges of the screen are.
                bandTop = Math.Min(MiddleTop(screenSize, raise), ReachAt(screenSize.X / 2, 0, screenSize, raise)) - INPUT_BAND_ABOVE;
                bandTopFor = (screenSize, raise);
            }

            return bandTop;
        }

        /// <summary>
        /// The lowest a panel may reach at <paramref name="distanceFromCentre"/> from the horizontal centre of a screen of
        /// <paramref name="screenSize"/> and still stay clear of the hand, a selected card included.
        /// </summary>
        public static float PanelBottomAt(float distanceFromCentre, Vector2 screenSize, float raise)
            => ReachAt(distanceFromCentre, SELECTED_LIFT, screenSize, raise) - PANEL_GAP;

        /// <summary>
        /// The lowest point a panel over the middle of the hand may reach while the group tabs are shown above it.
        /// </summary>
        public static float PanelBottomAboveTabs(Vector2 screenSize, float raise)
            => MiddleTop(screenSize, raise) - SELECTED_LIFT - TAB_LIFT - TAB_HEIGHT - PANEL_GAP;

        /// <summary>
        /// Where the <paramref name="n"/>th card of the shuffle's stack lies: gathered at the middle of the hand,
        /// each card a little askew so the stack reads as a pile.
        /// </summary>
        public static HandPose StackPose(int n, Vector2 screenSize, float raise)
            => new HandPose(
                new Vector2(screenSize.X / 2 + ((n * 37) % 9 - 4), MiddleTop(screenSize, raise) + STACK_DROP + ((n * 53) % 7 - 3)),
                ((n * 29) % 7 - 3) * 0.9f);

        /// <summary>
        /// The riffle: in its first half the stack splits, alternate cards swinging out to either side.
        /// </summary>
        public static HandPose RifflePose(int n, bool split, Vector2 screenSize, float raise)
        {
            var stacked = StackPose(n, screenSize, raise);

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

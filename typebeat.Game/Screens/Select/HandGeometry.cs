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
        /// How many slots either side of the middle count as on screen, for which items get a card: enough to fill a hand
        /// <paramref name="handWidth"/> wide, which is much wider than usual at a low UI scale.
        /// </summary>
        public static float VisibleSlots(float handWidth) => Math.Max(6.5f, (handWidth + CARD_WIDTH) / 2 / SLOT_LENGTH);

        /// <summary>
        /// How far the bottom of the group tabs sits above the top of the selected card.
        /// </summary>
        public const float TAB_LIFT = 22;

        public const float TAB_HEIGHT = 26;

        /// <summary>
        /// How far the bottom of the mods and random buttons sits above the top of the cards, in the hand's units: clear of a hovered
        /// one. They look like the tabs (see <see cref="HandPill"/>).
        /// </summary>
        public const float BUTTONS_LIFT = 60;

        /// <summary>
        /// The space between two neighbouring tabs.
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
        /// Tabs whose middle lies further than this from the middle of the strip are not drawn.
        /// </summary>
        public const float TAB_VISIBLE_DISTANCE = 941;

        /// <summary>
        /// How far one notch of the mouse wheel over a tab moves the strip.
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
        /// How many slots further out along the row a card coming into view starts from.
        /// </summary>
        public const float SLIDE_IN_SLOTS = 0.6f;

        /// <summary>
        /// How long turning a card over takes.
        /// </summary>
        public const double FLIP_DURATION = 200;

        /// <summary>
        /// The pose of a card <paramref name="slot"/> slots from the middle of the hand (negative to the left),
        /// lifted straight up by <paramref name="lift"/>, on a hand of <paramref name="handSize"/>.
        /// </summary>
        /// <returns>The position of the top centre of the card and its rotation in degrees (clockwise), which is always none.</returns>
        public static HandPose Fan(float slot, float lift, Vector2 handSize)
            => new HandPose(new Vector2(handSize.X / 2 + slot * SLOT_LENGTH, MiddleTop(handSize) - lift), 0);

        /// <summary>
        /// Where the bottom centre of a group tab lies whose middle is <paramref name="distance"/> from the middle of the strip
        /// (negative to the left), on a screen of <paramref name="screenSize"/>: <see cref="TAB_LIFT"/> above the top of a selected card.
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
        /// How far from the middle of the hand a selected difficulty may rest on a hand <paramref name="handWidth"/> wide:
        /// it is all on screen there, and so is most of the card after it.
        /// </summary>
        public static float SelectedDifficultyReach(float handWidth) => Math.Max(0, handWidth / 2 - SLOT_LENGTH * 1.5f);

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
        /// The lowest point a panel over the middle of the hand may reach while the group tabs are shown above it.
        /// </summary>
        public static float PanelBottomAboveTabs(Vector2 screenSize, float handScale)
            => TabPosition(0, screenSize, handScale).Y - TAB_HEIGHT - PANEL_GAP;

        /// <summary>
        /// How far above the bottom of the screen the bottom of the mods and random buttons is.
        /// </summary>
        public static float ButtonsFromBottom(float handScale) => (TOP_FROM_BOTTOM + BUTTONS_LIFT) * handScale;

        /// <summary>
        /// The lowest point a panel over the mods button may reach, with the selected mods shown above that.
        /// </summary>
        public static float PanelBottomAboveButtons(Vector2 screenSize, float handScale)
            => screenSize.Y - ButtonsFromBottom(handScale) - TAB_HEIGHT - FooterButtonMods.DISPLAY_GAP - FooterButtonMods.DISPLAY_HEIGHT - PANEL_GAP;

        /// <summary>
        /// Where the <paramref name="n"/>th card of the shuffle's stack lies: gathered at the middle of the hand,
        /// each card a little askew so the stack reads as a pile.
        /// </summary>
        public static HandPose StackPose(int n, Vector2 handSize)
            => new HandPose(
                new Vector2(handSize.X / 2 + ((n * 37) % 9 - 4), MiddleTop(handSize) + STACK_DROP + ((n * 53) % 7 - 3)),
                ((n * 29) % 7 - 3) * 0.9f);

        /// <summary>
        /// The riffle: in its first half the stack splits, alternate cards swinging out to either side.
        /// </summary>
        public static HandPose RifflePose(int n, bool split, Vector2 handSize)
        {
            var stacked = StackPose(n, handSize);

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

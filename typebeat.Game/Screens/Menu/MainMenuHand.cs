// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The main menu's buttons, held as a fanned hand of cards along the bottom of the screen: one hand for each step of the menu.
    /// The main card of a hand is larger than the others, and stands higher and in front of them.
    /// </summary>
    public partial class MainMenuHand : Container<MainMenuCard>
    {
        /// <summary>
        /// The height of the hand above the bottom of the screen at its own scale, with the main card pointed at.
        /// </summary>
        public const float HEIGHT = main_card_bottom + (MainMenuCard.HEIGHT + MainMenuCard.HOVER_LIFT) * main_card_scale + turned_corner;

        /// <summary>
        /// How far the bottom of the main card is above the bottom of the screen.
        /// </summary>
        private const float main_card_bottom = 22;

        private const float main_card_scale = 1.12f;

        /// <summary>
        /// How much higher the upper corner of the main card is when it is turned, one place away from the middle.
        /// </summary>
        private const float turned_corner = 11;

        /// <summary>
        /// How far the middle of a card in the middle of the hand is above the bottom of the screen, if it is not the main card.
        /// </summary>
        private const float middle_height = 91;

        /// <summary>
        /// The distance between the middles of two neighbouring cards.
        /// </summary>
        private const float spacing = 128;

        /// <summary>
        /// How much further a card is turned than the one before it, in degrees.
        /// </summary>
        private const float angle = 9;

        /// <summary>
        /// How far a card next to the middle of the hand is below it. The cards further out go down by the square of their distance.
        /// </summary>
        private const float drop = 13;

        /// <summary>
        /// The time between two cards being dealt.
        /// </summary>
        private const double deal_interval = 45;

        /// <summary>
        /// How long the cards of the last hand have the screen to themselves on their way out.
        /// </summary>
        private const double change_delay = 120;

        private readonly Dictionary<ButtonSystemState, IReadOnlyList<MainMenuCard>> hands = new Dictionary<ButtonSystemState, IReadOnlyList<MainMenuCard>>();

        private IReadOnlyList<MainMenuCard>? shown;

        public MainMenuHand()
        {
            Anchor = Anchor.BottomCentre;
            Origin = Anchor.BottomCentre;

            // The cards are placed from the middle of the bottom whatever the size, but without one the hand can count as off the screen,
            // where nothing in it would move.
            Size = new Vector2(spacing * 5, HEIGHT);
        }

        /// <summary>
        /// Adds the hand for a step of the menu.
        /// </summary>
        /// <param name="state">The step the hand is for.</param>
        /// <param name="mainCard">The main card, one of <paramref name="cards"/>.</param>
        /// <param name="cards">The cards, from left to right.</param>
        public void AddHand(ButtonSystemState state, MainMenuCard mainCard, IReadOnlyList<MainMenuCard> cards)
        {
            hands.Add(state, cards);

            for (int i = 0; i < cards.Count; i++)
            {
                var card = cards[i];
                float offset = i - (cards.Count - 1) / 2f;

                card.HandPosition = new Vector2(offset * spacing, -middle_height + drop * offset * offset);
                card.HandRotation = offset * angle;
                card.Depth = Math.Abs(offset);

                if (card == mainCard)
                {
                    card.HandPosition.Y = -(main_card_bottom + MainMenuCard.HEIGHT * main_card_scale / 2);
                    card.Scale = new Vector2(main_card_scale);
                    card.Depth = -1;
                }

                Add(card);
            }
        }

        /// <summary>
        /// Changes to the hand of a step of the menu, dealing its cards one after the other. A step without a hand puts the cards away.
        /// </summary>
        public void ShowHand(ButtonSystemState state)
        {
            var next = hands.GetValueOrDefault(state);

            if (next == shown)
                return;

            double delay = shown == null ? 0 : change_delay;

            if (shown != null)
            {
                foreach (var card in shown)
                    card.PutAway();
            }

            shown = next;

            if (shown == null)
                return;

            for (int i = 0; i < shown.Count; i++)
                shown[i].Deal(delay + i * deal_interval);
        }
    }
}

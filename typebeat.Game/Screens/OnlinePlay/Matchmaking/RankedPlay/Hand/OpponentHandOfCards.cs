// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Online.RankedPlay;
using osuTK;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Hand
{
    /// <summary>
    /// Card hand representing the opponent's current hand, intended to be placed at the top edge of the screen.
    /// </summary>
    public partial class OpponentHandOfCards : HandOfCards
    {
        protected override bool Flipped => true;

        private readonly SortedDictionary<int, Dictionary<Guid, RankedPlayCardState>> states = new SortedDictionary<int, Dictionary<Guid, RankedPlayCardState>>();

        /// <summary>
        /// Moves the cards the way a player did in their own copy of this hand, which two of them share in 2v2.
        /// </summary>
        public void SetState(Dictionary<Guid, RankedPlayCardState> state, int userId = 0)
        {
            if (!states.TryGetValue(userId, out var userStates))
                states[userId] = userStates = new Dictionary<Guid, RankedPlayCardState>();

            foreach (var (id, cardState) in state)
                userStates[id] = cardState;

            foreach (var card in Cards)
            {
                if (state.ContainsKey(card.Item.Card.ID))
                    card.State = combineStates(card.Item.Card.ID);
            }
        }

        /// <summary>
        /// What either player does with a card is shown, but only the first one's order, for the cards not to jump back and forth.
        /// </summary>
        private RankedPlayCardState combineStates(Guid cardId)
        {
            var cardStates = states.Values.Where(s => s.ContainsKey(cardId)).Select(s => s[cardId]).ToArray();

            return cardStates.Aggregate((first, second) => first with
            {
                Hovered = first.Hovered || second.Hovered,
                Pressed = first.Pressed || second.Pressed,
                Selected = first.Selected || second.Selected,
                Dragged = first.Dragged || second.Dragged,
                DragPosition = first.Dragged ? first.DragPosition : second.DragPosition,
            });
        }

        protected override CardLayout CalculateDraggedCardLayout(Vector2 dragPosition)
        {
            // the opponent shouldn't be able to drag his card across the entire screen.
            // card movement is limited to roughly the width of the hand horizontally
            // and has a fixed vertical offset (extended slightly further than when hovered)
            float maxExtent = TotalLayoutWidth / 2;

            float x = float.Clamp(dragPosition.X, -maxExtent, maxExtent);

            return new CardLayout
            {
                Position = GetArcPosition(x) + new Vector2(0, -60),
                Rotation = 0,
                Scale = HOVER_SCALE,
            };
        }
    }
}

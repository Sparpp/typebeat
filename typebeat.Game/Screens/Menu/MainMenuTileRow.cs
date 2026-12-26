// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The main menu's buttons, next to each other: one row for each step of the menu.
    /// </summary>
    public partial class MainMenuTileRow : Container<MainMenuTile>
    {
        /// <summary>
        /// The space between two tiles.
        /// </summary>
        private const float gap = 18;

        /// <summary>
        /// The time between two tiles coming out.
        /// </summary>
        private const double interval = 45;

        /// <summary>
        /// How long the tiles of the last row have the screen to themselves on their way out.
        /// </summary>
        private const double change_delay = 120;

        private readonly Dictionary<ButtonSystemState, IReadOnlyList<MainMenuTile>> rows = new Dictionary<ButtonSystemState, IReadOnlyList<MainMenuTile>>();

        private IReadOnlyList<MainMenuTile>? shown;

        public MainMenuTileRow()
        {
            // The tiles are placed from the middle whatever the size, but without one the row can count as off the screen, where nothing
            // in it would move.
            Size = new Vector2((MainMenuTile.WIDTH + gap) * 5, MainMenuTile.HEIGHT);
        }

        /// <summary>
        /// Adds the row for a step of the menu.
        /// </summary>
        /// <param name="state">The step the row is for.</param>
        /// <param name="tiles">The tiles, from left to right.</param>
        /// <param name="places">How many tiles there is space for, in the middle of the screen. The tiles start from the left of it.</param>
        public void AddRow(ButtonSystemState state, IReadOnlyList<MainMenuTile> tiles, int places)
        {
            rows.Add(state, tiles);

            for (int i = 0; i < tiles.Count; i++)
            {
                tiles[i].RowX = (i - (places - 1) / 2f) * (MainMenuTile.WIDTH + gap);
                Add(tiles[i]);
            }
        }

        /// <summary>
        /// Changes to the row of a step of the menu, its tiles coming out one after the other. A step without a row puts the tiles away.
        /// </summary>
        public void ShowRow(ButtonSystemState state)
        {
            var next = rows.GetValueOrDefault(state);

            if (next == shown)
                return;

            double delay = shown == null ? 0 : change_delay;

            if (shown != null)
            {
                foreach (var tile in shown)
                    tile.PutAway();
            }

            shown = next;

            if (shown == null)
                return;

            for (int i = 0; i < shown.Count; i++)
                shown[i].BringOut(delay + i * interval);
        }
    }
}

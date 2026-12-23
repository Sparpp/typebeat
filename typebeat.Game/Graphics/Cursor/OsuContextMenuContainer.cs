// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterface;

namespace typebeat.Game.Graphics.Cursor
{
    [Cached(typeof(OsuContextMenuContainer))]
    public partial class OsuContextMenuContainer : ContextMenuContainer
    {
        private OsuContextMenu menu = null!;

        /// <summary>
        /// Whether the menu shows all of its items at once, and only scrolls when there is no room for them in this container.
        /// A menu opened from one of its items is not affected, as that may list anything.
        /// </summary>
        public bool ShowWholeMenu { get; init; }

        protected override Menu CreateMenu() => menu = new OsuContextMenu(true);

        protected override void Update()
        {
            base.Update();

            if (ShowWholeMenu)
                menu.MaxHeight = DrawHeight;
        }

        public void CloseMenu()
        {
            menu.Close();
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Input.Bindings;
using osu.Framework.Localisation;
using typebeat.Game.Graphics.UserInterface;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// The items of the lyric editor's right-click menus (the word strip's, see LyricTimeline.ContextMenus.cs, and the
    /// line list's). Each item runs the code path of the button or key it stands for, shows that key on its right as the
    /// editor's Edit menu does, and is greyed rather than left out when it does not apply.
    /// </summary>
    internal static class LyricMenuItems
    {
        /// <summary>An item running <paramref name="action"/>, greyed out unless <paramref name="enabled"/>.</summary>
        public static OsuMenuItem Item(LocalisableString text, bool enabled, Action action, Hotkey hotkey = default, MenuItemType type = MenuItemType.Standard)
        {
            var item = new OsuMenuItem(text, type, action) { Hotkey = hotkey };
            item.Action.Disabled = !enabled;
            return item;
        }

        /// <summary>The shortcut of an action bound to a bare key in the compose screen (S, M, D, P, Q, R, W).</summary>
        public static Hotkey Shortcut(InputKey key) => new Hotkey(new KeyCombination(key));

        /// <summary>A gap between two groups of items, as the Edit menu draws one.</summary>
        public static OsuMenuItem Separator() => new OsuMenuItemSpacer();
    }
}

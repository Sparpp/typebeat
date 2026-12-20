// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics.UserInterface;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// A plain face down card, padding the shuffle's stack when there are fewer cards on screen than it holds.
    /// It stands for no item and is never pooled.
    /// </summary>
    public partial class HandCardFiller : HandCard
    {
        public override MenuItem[]? ContextMenuItems => null;
    }
}

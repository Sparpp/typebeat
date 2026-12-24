// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Graphics.Containers
{
    /// <summary>
    /// For a part of a screen that is made to fit: its content scrolls on a screen too small for all of it. Wherever it does fit,
    /// this leaves the mouse and the keys to what is behind it.
    /// </summary>
    public partial class OverflowScrollContainer : OsuScrollContainer
    {
        private bool overflows => ScrollableExtent > 1;

        public override bool HandlePositionalInput => overflows && base.HandlePositionalInput;

        public override bool HandleNonPositionalInput => overflows && base.HandleNonPositionalInput;
    }
}

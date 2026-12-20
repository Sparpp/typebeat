// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;

namespace typebeat.Game.Screens.Select.Legacy
{
    /// <summary>A screen shown with the classic footer (<see cref="ScreenFooter"/>) in place of the game's.</summary>
    public interface IClassicFooterScreen
    {
        /// <summary>The buttons the classic footer shows for this screen.</summary>
        IReadOnlyList<ScreenFooterButton> CreateClassicFooterButtons();
    }
}

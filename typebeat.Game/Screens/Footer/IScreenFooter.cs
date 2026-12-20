// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Bindables;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Overlays.Mods;

namespace typebeat.Game.Screens.Footer
{
    /// <summary>
    /// The footer a sheared overlay (the mod selection) puts its content on: the game's <see cref="ScreenFooter"/>, or the
    /// classic song select's own (<see cref="Select.Legacy.ScreenFooter"/>) for the overlays that screen opens.
    /// </summary>
    public interface IScreenFooter
    {
        Bindable<Visibility> State { get; }

        void Show();

        void Hide();

        /// <summary>Puts <paramref name="overlay"/>'s footer content on the footer until the returned registration is disposed.</summary>
        IDisposable RegisterActiveOverlayContainer(ShearedOverlayContainer overlay, out VisibilityContainer? overlayContent);

        /// <summary>Performs a back action, as if the back key binding was pressed.</summary>
        void TriggerBack();
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Bindables;

namespace typebeat.Game.Input
{
    /// <summary>
    /// The keyboard a phone or a tablet draws over the game. Only the phone apps cache one, so resolve it as nullable.
    /// </summary>
    public interface IOnScreenKeyboard
    {
        /// <summary>
        /// The share of the window's height it covers, from the bottom up. 0 while it is closed, and when it floats free of the edge.
        /// </summary>
        IBindable<float> CoveredHeight { get; }
    }
}

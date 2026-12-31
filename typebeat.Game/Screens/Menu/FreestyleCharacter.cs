// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics.Containers;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// A freestyle character in the lyrics of the main menu, for which a play takes any key. Its size does not change with the letter it shows.
    /// </summary>
    public abstract partial class FreestyleCharacter : CompositeDrawable
    {
        /// <summary>
        /// Whether it has been typed, from which on it stays on one letter.
        /// </summary>
        public bool Typed { get; set; }
    }
}

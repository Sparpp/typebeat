// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics.Sprites;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// One letter of the intro's lyrics: a picture drawn beforehand at the size it lands on screen (see
    /// <see cref="IntroLockupFont"/>), hidden until its word, or its syllable of the word, starts being sung.
    /// </summary>
    public partial class IntroLyricLetter : Sprite
    {
        /// <summary>
        /// When it appears, on the intro's clock. It then stays to the reveal.
        /// </summary>
        public double AppearsAt { get; init; }
    }
}

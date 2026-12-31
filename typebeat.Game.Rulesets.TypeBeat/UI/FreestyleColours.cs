// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osuTK.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    /// <summary>
    /// The shades a FREESTYLE character moves through, from the one colour the map gives it: still open it is a
    /// dimmed <see cref="Open"/>, the indicators lift it as its moment comes (<see cref="Sung"/>), and filled in it
    /// is <see cref="Filled"/>, the map's colour itself. The same steps an ordinary letter takes from untyped to typed.
    ///
    /// <para>Half brightness is unreadable for a dark colour, so an open character never goes darker than
    /// <see cref="MIN_OPEN_LUMINANCE"/>, or than the colour itself when that is darker still. Where that raises the
    /// start, the lift ends the same distance above it, past the colour towards white, so it stays as easy to see.</para>
    /// </summary>
    public readonly struct FreestyleColours
    {
        /// <summary>The luminance (0 to 1) an open character is kept at or above, for colours that reach it.</summary>
        public const float MIN_OPEN_LUMINANCE = 0.06f;

        private const float gamma = 2.2f;

        /// <summary>The map's freestyle colour: a character the player has filled in.</summary>
        public Color4 Filled { get; }

        /// <summary>A character still to fill in.</summary>
        public Color4 Open { get; }

        private readonly float openBrightness;

        public FreestyleColours(Color4 colour)
        {
            Filled = new Color4(colour.R, colour.G, colour.B, 1f);

            float luminance = 0.2126f * MathF.Pow(colour.R, gamma) + 0.7152f * MathF.Pow(colour.G, gamma) + 0.0722f * MathF.Pow(colour.B, gamma);

            // Scaling a colour by x scales its luminance by x to the power of gamma.
            openBrightness = luminance <= MIN_OPEN_LUMINANCE
                ? 1f
                : Math.Max(LyricTextColours.UNTYPED_BRIGHTNESS, MathF.Pow(MIN_OPEN_LUMINANCE / luminance, 1 / gamma));

            Open = at(Filled, openBrightness);
        }

        /// <summary>An open character the vocals are on, lifted <paramref name="percent"/> of the way up.</summary>
        public Color4 Sung(float percent)
            => at(Filled, openBrightness + (1 - LyricTextColours.UNTYPED_BRIGHTNESS) * Math.Clamp(percent, 0f, 100f) / 100f);

        // The colour at a brightness: 0 is black, 1 the colour itself, 2 white.
        private static Color4 at(Color4 colour, float brightness)
        {
            return new Color4(channel(colour.R), channel(colour.G), channel(colour.B), 1f);

            float channel(float value) => brightness <= 1 ? value * brightness : value + (1 - value) * (brightness - 1);
        }
    }
}

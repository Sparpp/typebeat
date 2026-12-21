// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osuTK.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    /// <summary>
    /// The colours lyric text is painted in during gameplay, all from ONE picked colour (the game's Text colour
    /// setting): typed letters wear it, letters still to type wear a shade of it half as bright, and the sung
    /// highlight and a Shorthand onset blend between the two. Mistakes, freestyle letters, letters Shorthand
    /// completed and the caret keep their own colours, because each of those is a signal rather than the text.
    ///
    /// <para><see cref="Default"/> is the classic palette exactly (<see cref="TypeBeatStyle.TypedChar"/>,
    /// <see cref="TypeBeatStyle.UntypedChar"/> and the onset grey), and <see cref="For"/> returns it for the
    /// default colour, so a player who leaves the setting alone sees no change at all.</para>
    /// </summary>
    public readonly record struct LyricTextColours(Color4 Typed, Color4 Untyped, Color4 OnsetBase)
    {
        /// <summary>The untyped shade's brightness against the picked colour: the classic grey is about half the off-white.</summary>
        public const float UNTYPED_BRIGHTNESS = 0.5f;

        /// <summary>How far up the untyped-to-typed ramp a Shorthand onset starts, as the classic #8c8e91 sits.</summary>
        public const float ONSET_START_PERCENT = 38f;

        public static LyricTextColours Default { get; } = new LyricTextColours(TypeBeatStyle.TypedChar, TypeBeatStyle.UntypedChar,
            new Color4((byte)140, (byte)142, (byte)145, (byte)255));

        /// <summary>The palette for a picked typed-text colour (its alpha is ignored).</summary>
        public static LyricTextColours For(Color4 typed)
        {
            int r = toByte(typed.R), g = toByte(typed.G), b = toByte(typed.B);

            if (r == toByte(TypeBeatStyle.TypedChar.R) && g == toByte(TypeBeatStyle.TypedChar.G) && b == toByte(TypeBeatStyle.TypedChar.B))
                return Default;

            var opaque = new Color4((byte)r, (byte)g, (byte)b, (byte)255);
            var untyped = new Color4((byte)Math.Round(r * UNTYPED_BRIGHTNESS), (byte)Math.Round(g * UNTYPED_BRIGHTNESS),
                (byte)Math.Round(b * UNTYPED_BRIGHTNESS), (byte)255);

            return new LyricTextColours(opaque, untyped, blend(untyped, opaque, ONSET_START_PERCENT));
        }

        /// <summary>An untyped letter the vocals are on, lifted <paramref name="percent"/> of the way towards <see cref="Typed"/>.</summary>
        public Color4 Sung(float percent) => blend(Untyped, Typed, percent);

        /// <summary>A Shorthand onset still to type, lifted <paramref name="percent"/> of the way from <see cref="OnsetBase"/> towards <see cref="Typed"/>.</summary>
        public Color4 ShorthandOnset(float percent) => blend(OnsetBase, Typed, percent);

        // Walked in sRGB bytes, the way TypeBeatStyle.SungCharForBrightness always has, so the default palette
        // reproduces it exactly.
        private static Color4 blend(Color4 from, Color4 to, float percent)
        {
            float amount = Math.Clamp(percent, 0f, 100f) / 100f;

            return new Color4(lerp(from.R, to.R), lerp(from.G, to.G), lerp(from.B, to.B), (byte)255);

            byte lerp(float a, float b)
            {
                int start = toByte(a);
                return (byte)Math.Round(start + (toByte(b) - start) * amount);
            }
        }

        private static int toByte(float channel) => (int)Math.Round(Math.Clamp(channel, 0f, 1f) * 255);
    }
}

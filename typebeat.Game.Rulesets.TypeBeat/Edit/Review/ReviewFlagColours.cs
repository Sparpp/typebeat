// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// The colour of each flag kind, on the timeline and in the line list.
    /// </summary>
    /// <remarks>
    /// Early and late reuse the gameplay timing tints, a warm and cool pair that stays apart under red-green colour
    /// blindness. The other four keep clear of the timeline's own yellow (selection and line boundaries), light blue
    /// (explicit timing) and purple (holds), and differ from each other in lightness as well as hue, so they still
    /// read apart when hue does not: subdivisions a pale near-white, split a bright magenta, lyrics a deep teal and
    /// other a mid grey.
    /// </remarks>
    public static class ReviewFlagColours
    {
        private static readonly Colour4 subdivisions_colour = Colour4.FromHex(@"f2efe6");
        private static readonly Colour4 other_colour = Colour4.FromHex(@"8c9099");

        public static Colour4 For(ReviewFlagKind kind)
        {
            switch (kind)
            {
                case ReviewFlagKind.Early: return TypeBeatStyle.EarlyTint;
                case ReviewFlagKind.Late: return TypeBeatStyle.LateTint;
                case ReviewFlagKind.Subdivisions: return subdivisions_colour;
                default: return other_colour;
            }
        }
    }
}

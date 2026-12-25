// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using System.Text;

namespace typebeat.Game.Rulesets.TypeBeat.Beatmaps
{
    /// <summary>
    /// Backslash escapes in typed or imported lyrics: a <c>\</c> before one of <see cref="Typeability.ESCAPABLE"/>
    /// is read once, left to right, into that mark's stand-in. Any other <c>\</c> is left for the normaliser to drop.
    /// </summary>
    public static class LyricEscapes
    {
        /// <summary>Escapes to stand-ins.</summary>
        public static string Parse(string text) => Mask(text).Replace("\0", string.Empty);

        /// <summary>Stand-ins back to escapes; nothing else changes.</summary>
        public static string Escape(string text)
            => text.Any(Typeability.IsStandIn) ? string.Concat(text.Select(c => Typeability.IsStandIn(c) ? $@"\{Typeability.ToPlain(c)}" : c.ToString())) : text;

        /// <summary>
        /// <see cref="Parse"/> at the same length: each escape pair becomes <c>'\0'</c> plus the stand-in, so code that
        /// works by position can test the mask and copy from the original.
        /// </summary>
        public static string Mask(string boxText)
        {
            var sb = new StringBuilder(boxText);

            for (int i = 0; i + 1 < sb.Length; i++)
            {
                if (sb[i] != '\\' || Typeability.ESCAPABLE.IndexOf(sb[i + 1]) < 0)
                    continue;

                sb[i] = '\0';
                sb[i + 1] = Typeability.ToStandIn(sb[i + 1]);
                i++;
            }

            return sb.ToString();
        }
    }
}

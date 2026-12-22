// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace typebeat.Game.Graphics.Fonts
{
    /// <summary>
    /// What a font that came with a downloaded map goes through before SixLabors.Fonts reads it. That library follows composite
    /// glyphs, CFF subroutines and chained GSUB/GPOS lookups without a limit, so a font that refers to itself in one of them ends
    /// the game with a stack overflow, which cannot be caught. It also believes a font about how much there is to read.
    /// </summary>
    public static class MapFontSafety
    {
        /// <summary>The tables that drawing single TrueType glyphs needs.</summary>
        private static readonly string[] used_tables = { "OS/2", "cmap", "glyf", "head", "hhea", "hmtx", "loca", "maxp", "name", "post" };

        private const int max_depth = 8;
        private const int max_parts = 64;

        /// <summary>Below this a font may claim more than it holds. A real one of a few characters can: its names share their bytes.</summary>
        private const int min_bytes = 1 << 20;

        /// <summary>
        /// Hides every other table of <paramref name="font"/>. False when it is not a plain TrueType font, or a glyph is made of
        /// more parts than any real one; throws when it is cut short.
        /// </summary>
        public static bool MakeSafe(byte[] font)
        {
            if (u16(0) != 1 || u16(2) != 0)
                return false;

            var tables = new Dictionary<string, int>();

            for (int entry = 12; entry < 12 + u16(4) * 16; entry += 16)
            {
                string tag = Encoding.ASCII.GetString(font, entry, 4);

                if (used_tables.Contains(tag))
                    tables[tag] = offset(entry + 8);
                else
                    font.AsSpan(entry, 4).Clear();
            }

            // How much the library copies. Entries may share bytes, but real fonts of more than a few characters stay below their size.
            long limit = Math.Max(font.Length, min_bytes);
            long copied = 0;
            addCharacterMaps(tables["cmap"]);
            addNames(tables["name"]);

            int glyphs = u16(tables["maxp"] + 4);
            int parts = 0, points = 0;

            for (int i = 0; i < glyphs; i++)
            {
                parts = points = 0;

                if (!canFollow(i, 0) || copied > limit)
                    return false;
            }

            return copied <= limit;

            int u16(int at) => BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(at));
            int offset(int at) => checked((int)BinaryPrimitives.ReadUInt32BigEndian(font.AsSpan(at)));
            int location(int glyph) => u16(tables["head"] + 50) == 0 ? u16(tables["loca"] + glyph * 2) * 2 : offset(tables["loca"] + glyph * 4);

            void addCharacterMaps(int cmap)
            {
                for (int entry = cmap + 4; entry < cmap + 4 + u16(cmap + 2) * 8; entry += 8)
                {
                    int at = cmap + offset(entry + 4);
                    int format = u16(at);
                    copied += format == 12 ? offset(at + 12) * 12L : format == 14 ? offset(at + 6) * 11L : u16(at + 2);

                    // Variation selectors, each with two lists of its own.
                    for (int selector = at + 10; format == 14 && copied <= limit && selector < at + 10 + offset(at + 6) * 11; selector += 11)
                    {
                        copied += offset(selector + 3) == 0 ? 0 : offset(at + offset(selector + 3)) * 4L;
                        copied += offset(selector + 7) == 0 ? 0 : offset(at + offset(selector + 7)) * 5L;
                    }
                }
            }

            void addNames(int name)
            {
                for (int entry = name + 6; entry < name + 6 + u16(name + 2) * 12; entry += 12)
                    copied += u16(entry + 8);

                // Language tags follow in format 1.
                int tags = name + 6 + u16(name + 2) * 12;

                for (int i = 0; u16(name) == 1 && i < u16(tags); i++)
                    copied += u16(tags + 2 + i * 4);
            }

            bool canFollow(int glyph, int depth)
            {
                if (glyph >= glyphs || depth > max_depth || ++parts > max_parts)
                    return false;

                int at = tables["glyf"] + location(glyph);

                if (location(glyph) == location(glyph + 1))
                    return true;

                int contours = (short)u16(at);
                at += 10;

                if (contours == 0)
                    return true;

                // Drawn from its own points: the last contour ends with their number, and instructions follow.
                if (contours > 0)
                {
                    int own = u16(at + contours * 2 - 2) + 1;
                    copied += depth > 0 ? 0 : contours * 2 + own + u16(at + contours * 2);

                    // As many as the format can number, in all parts together.
                    return (points += own) <= 1 << 16;
                }

                int flags;

                do
                {
                    flags = u16(at);

                    if (!canFollow(u16(at + 2), depth + 1))
                        return false;

                    at += ((flags & 0x01) != 0 ? 8 : 6) + ((flags & 0x08) != 0 ? 2 : (flags & 0x40) != 0 ? 4 : (flags & 0x80) != 0 ? 8 : 0);
                } while ((flags & 0x20) != 0);

                copied += depth == 0 && (flags & 0x100) != 0 ? u16(at) : 0;
                return true;
            }
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Import;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay
{
    /// <summary>Recover missing word originals on a gameplay copy of a partially linked Japanese caption.</summary>
    internal static class JapaneseCaption
    {
        /// <param name="line">The authored line.</param>
        /// <param name="legacySyllables">The way older recordings divide a reading (see
        /// <see cref="JapaneseCharacterReadings.Split"/>), which can decide whether it fits.</param>
        internal static LyricLine Resolve(LyricLine line, bool legacySyllables = false)
        {
            if (string.IsNullOrWhiteSpace(line.Original) || line.UnromanisedWords.Count != 0
                || !line.Units.Any(u => string.IsNullOrWhiteSpace(u.Original)) || line.Units.All(u => string.IsNullOrWhiteSpace(u.Original)))
                return line;

            var units = line.Units.ToArray();
            string caption = compact(line.Original);
            if (string.Concat(units.Select(u => compact(u.Original ?? u.Text))) == caption)
                return line;

            // Prefer an exact reading alignment. Otherwise keep the linked words at either
            // end, then peel off recognisable words up to the unknown reading in between.
            var matches = OriginalLyricGenerator.MatchWords(line, line.Original, BeatmapLanguage.Japanese);
            if (matches.All(m => m != null))
            {
                for (int i = 0; i < units.Length; i++)
                    units[i] = LrcParser.WithOriginal(units[i], matches[i]);
            }
            else
            {
                // A mixed-language caption, freestyle slot or pending word is not a gap to fill.
                if (caption.Any(c => !isJapanese(c) && !char.IsPunctuation(c) && !Typeability.IsStandIn(c))
                    || units.Any(u => string.IsNullOrWhiteSpace(u.Original) && JapaneseRomaji.ReadAuthored(u.Text) == null))
                    return line;

                int left = 0, right = units.Length - 1;
                // A previous edit may have shifted all the stored links by a word. Prefer
                // verifiable readings on both sides before relying on those links.
                while (left < right)
                {
                    if (take(left, true))
                        left++;
                    else if (take(right, false))
                        right--;
                    else if (take(left, true, useLink: true))
                        left++;
                    else if (take(right, false, useLink: true))
                        right--;
                    else
                        break;
                }

                if (caption.Length == 0 || left == 0 && right == units.Length - 1)
                    return line;
                if (left == right && (compact(units[left].Original) == caption || fitsKana(units[left].Text, caption, legacySyllables)))
                    units[left] = LrcParser.WithOriginal(units[left], caption);
                else
                {
                    // The caption and the remaining timed words disagree. Keep the caption
                    // over their combined span without inventing character correspondences.
                    var run = new TimedUnit
                    {
                        Text = string.Empty, Original = caption,
                        StartTime = units[left].StartTime, EndTime = units[right].EndTime,
                    };
                    units = units.Take(left).Append(run).Concat(units.Skip(right + 1)).ToArray();
                }
            }

            return new LyricLine
            {
                RawText = line.RawText, Original = line.Original, Units = units,
                StartTime = line.StartTime, EndTime = line.EndTime, SingEndTime = line.SingEndTime,
                SealGraceMs = line.SealGraceMs, Estimated = line.Estimated, BackingVocals = line.BackingVocals,
            };

            bool take(int index, bool prefix, bool useLink = false)
            {
                var unit = units[index];
                string known = compact(unit.Original);
                if (useLink && known.Length == 0)
                    return false;

                for (int length = useLink ? known.Length : 1; length < caption.Length; length++)
                {
                    string part = prefix ? caption[..length] : caption[^length..];
                    if (useLink && known != part)
                        return false;
                    if (!useLink && !OriginalLyricAlignment.Matches(part, unit.Text, "japanese"))
                        continue;

                    units[index] = LrcParser.WithOriginal(unit, part);
                    caption = prefix ? caption[length..] : caption[..^length];
                    return true;
                }
                return false;
            }
        }

        // A non-dictionary kanji reading may still be exactly what the mapper intended.
        // Never let it assign another sound to a literal kana in the recovered text.
        private static bool fitsKana(string text, string original, bool legacySyllables)
        {
            string surface = JapaneseRomaji.Hiragana(string.Concat(original.Where(isJapanese)));
            string? reading = JapaneseRomaji.ReadAuthored(text);
            if (reading == null || surface.Length == 0 || surface.Length > reading.Length)
                return false;

            var parts = JapaneseCharacterReadings.Split(surface, reading, legacySyllables);
            // Kanji whose syllables cannot be divided over them are read together.
            if (parts.Length != surface.Length)
                return !surface.Any(Kawazu.Utilities.IsKana);
            return !surface.Where((c, i) => Kawazu.Utilities.IsKana(c) && parts[i] != c.ToString()).Any();
        }

        private static string compact(string? text) => string.Concat(PolyglotText.ToNfc(text).Where(c => !char.IsWhiteSpace(c)));

        private static bool isJapanese(char c) => Kawazu.Utilities.IsKana(c) || Kawazu.Utilities.IsKanji(c) || c is 'ー' or '々' or '〆';
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay.PolyglotKeys
{
    /// <summary>
    /// Chinese on the plain keyboard: each character is typed with its pinyin. The game has no dictionary, so the reading is
    /// the mapper's, cut into one syllable for each character (<see cref="ChinesePinyin"/>).
    /// </summary>
    internal sealed class ChineseKeyMethod : PolyglotKeyMethod
    {
        public override bool ShowsRemainingKeys => true;

        public override bool SpaceConfirms => true;

        public override PolyglotKeyPlan? PlanFor(TypingLine line, IReadOnlyList<PolyglotKeyWord> words, bool caseSensitive)
        {
            string?[] readings = new string?[line.Cells.Count];

            // An original given for the whole line, or shared out among the words another way than the typed text is, is read as a whole.
            if (!Enumerable.Range(0, words.Count).All(i => readWord(line, words[i], line.Words[i].StartTime, readings)) && !readLine(line, readings))
                return null;

            for (int i = 0; i < readings.Length; i++)
            {
                var cell = line.Cells[i];

                if (cell.IsTypeable && !cell.IsFreestyle && readings[i] == null && !char.IsAscii(cell.Expected) && ChineseKeyPlan.KeysOfMark(cell.Expected).Length == 0)
                    return null;
            }

            return new ChineseKeyPlan(line, readings);
        }

        private static bool readWord(TypingLine line, PolyglotKeyWord word, double startTime, string?[] readings)
        {
            if (word.Original == null)
                return true;

            var spelling = new ChinesePinyin.Spelling();

            if (word.Romanised != null)
                spelling.Add(word.Romanised, line.Authored.Units.FirstOrDefault(u => u.StartTime == startTime && u.Text == word.Romanised) is { } unit ? cutsOf(unit) : null);

            return read(line, word.StartCell, word.EndCellExclusive, PolyglotText.CellText(word.Original), spelling, readings);
        }

        private static bool readLine(TypingLine line, string?[] readings)
        {
            // A word the map has no typed text for would be given the letters of the words beside it.
            if (line.Authored.UnromanisedWords.Count > 0)
                return false;

            var spelling = new ChinesePinyin.Spelling();

            foreach (var unit in line.Authored.Units)
                spelling.Add(unit.Text, cutsOf(unit));

            return read(line, 0, line.Cells.Count, line.Source.RawText, spelling, readings);
        }

        /// <summary>Where the mapper has cut a word's typed text, which is mostly between two characters.</summary>
        private static IEnumerable<int> cutsOf(TimedUnit unit)
            => unit.SyllableSplits.Concat(unit.Pauses.Select(p => p.SplitChar)).Concat(unit.OriginalSplits.Select(s => s.TextIndex));

        /// <summary>Gives the cells from <paramref name="start"/>, which are <paramref name="text"/>, their part of <paramref name="spelling"/>.</summary>
        private static bool read(TypingLine line, int start, int end, string text, ChinesePinyin.Spelling spelling, string?[] readings)
        {
            var written = text.EnumerateRunes().Where(r => !Rune.IsWhiteSpace(r)).Select(ChinesePinyin.Written.Of).ToArray();
            string?[]? parts = written.All(w => w.Keys != null) ? new string?[written.Length] : ChinesePinyin.Cut(written, spelling);

            if (parts == null)
                return false;

            int cell = start;

            for (int i = 0; i < written.Length; i++)
            {
                while (cell < end && (!line.Cells[cell].IsTypeable || line.Cells[cell].Expected == ' '))
                    cell++;

                // Marks are no cells without Literate, and a character of two UTF-16 units never is.
                if (cell >= end || Typeability.Fold(written[i].Character) != Typeability.Fold(line.Cells[cell].Expected))
                    continue;

                string? reading = written[i].Keys ?? parts[i];

                if (!char.IsAscii(written[i].Character) && !string.IsNullOrEmpty(reading))
                    readings[cell] = reading;

                cell++;
            }

            return true;
        }
    }

    internal sealed class ChineseKeyPlan : PolyglotKeyPlan
    {
        private readonly TypingLine line;

        private readonly string?[] readings;

        /// <param name="line">The cells of the line.</param>
        /// <param name="readings">For each, what spells it, or null where the key is the character.</param>
        public ChineseKeyPlan(TypingLine line, string?[] readings)
        {
            this.line = line;
            this.readings = readings;
        }

        public override PolyglotKeyGroup? GroupAt(int cell)
            => readings[cell] is string reading
                ? new Character(cell, ChinesePinyin.SpellingsOf(reading, line.Cells[cell].Expected), cell > 0 && readings[cell - 1] != null)
                : null;

        public override char Translate(char key, int cell) => KeysOfMark(line.Cells[cell].Expected).Contains(key) ? line.Cells[cell].Expected : key;

        /// <summary>The keys that type a wide punctuation mark: the plain mark, and where it is on a Chinese layout. Empty when there are none.</summary>
        public static string KeysOfMark(char mark) => mark switch
        {
            '、' => ",\\/",
            '《' or '〈' => "<\"",
            '》' or '〉' => ">\"",
            '「' or '『' => "[{\"",
            '」' or '』' => "]}\"",
            '…' or '·' or '・' or '•' or '‧' => ".",
            >= '！' and <= '～' when char.IsPunctuation(mark) => ((char)(mark - 0xfee0)).ToString(),
            _ when Romaniser.PUNCTUATION_MARKS.TryGetValue(mark, out string? plain) => plain,
            _ when Typeability.FoldTypographic(mark) is var folded && folded != mark => folded.ToString(),
            _ => string.Empty,
        };

        private sealed class Character : PolyglotKeyGroup
        {
            private readonly string[] spellings;

            private readonly bool follows;

            /// <param name="cell">The character's cell.</param>
            /// <param name="spellings">What types it, the mapper's own spelling first.</param>
            /// <param name="follows">Whether another character is right before it, so an apostrophe can part the two (xi'an).</param>
            public Character(int cell, string[] spellings, bool follows)
                : base(cell, cell + 1)
            {
                this.spellings = spellings;
                this.follows = follows;
            }

            private string lettersOf(string keys)
                => (follows && keys.StartsWith('\'') ? keys[1..] : keys).ToLowerInvariant().Replace('ü', 'v');

            public override PolyglotKeyMatch Read(string keys)
            {
                string letters = lettersOf(keys);

                if (spellings.Contains(letters))
                    return new PolyglotKeyMatch(false, new[] { keys.Length - letters.Length });

                return spellings.Any(s => s.StartsWith(letters, StringComparison.Ordinal)) ? PolyglotKeyMatch.PREFIX : PolyglotKeyMatch.NONE;
            }

            public override string Remaining(string keys)
            {
                string letters = lettersOf(keys);
                return spellings.FirstOrDefault(s => s.StartsWith(letters, StringComparison.Ordinal))?[letters.Length..] ?? string.Empty;
            }
        }
    }
}

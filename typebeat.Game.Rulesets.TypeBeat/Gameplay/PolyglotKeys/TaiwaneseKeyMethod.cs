// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay.PolyglotKeys
{
    /// <summary>
    /// Taiwanese on the plain keyboard. A han character is typed as its syllable in the map's romanised text, in Tai-lo or POJ,
    /// with or without the tone's digit after it. Romanised lyrics are typed letter by letter, and a letter with a tone's
    /// accent waits for the digit, which goes anywhere from that letter to the end of its syllable.
    /// </summary>
    internal sealed class TaiwaneseKeyMethod : PolyglotKeyMethod
    {
        public override bool ShowsRemainingKeys => true;

        public override bool SpaceConfirms => true;

        public override PolyglotKeyPlan? PlanFor(TypingLine line, IReadOnlyList<PolyglotKeyWord> words, bool caseSensitive)
        {
            if (readingsOf(line, words) is not { } readings)
                return null;

            var cells = line.Cells;
            var plan = new Plan(cells, caseSensitive);
            int next = 0;

            for (int i = 0; i < cells.Count; i++)
            {
                if (!cells[i].IsTypeable || cells[i].IsFreestyle)
                    continue;

                if (TaiwaneseSyllables.IsCharacter(cells[i].Expected))
                {
                    if (next == readings.Count)
                        return null;

                    plan.AddCharacter(i, readings[next++]);
                }
                else if (isLetter(i))
                {
                    int start = i;

                    while (i + 1 < cells.Count && isLetter(i + 1))
                        i++;

                    if (!plan.AddLetters(start, i + 1))
                        return null;
                }
                else if (!plan.AddMark(i))
                    return null;
            }

            return next == readings.Count ? plan : null;

            bool isLetter(int i) => cells[i].IsTypeable && !cells[i].IsFreestyle && TaiwaneseSyllables.KeysOf(cells[i].Expected) != null;
        }

        /// <summary>The reading of each han character of the line, in order, or null when one has none.</summary>
        private static IReadOnlyList<string>? readingsOf(TypingLine line, IReadOnlyList<PolyglotKeyWord> words)
        {
            var spelled = words.Where(w => w.Original?.EnumerateRunes().Any(TaiwaneseSyllables.IsCharacter) == true).ToArray();
            var readings = new List<string>();

            // An original stored on the line alone, whose words are not the romanised ones, is read as a whole.
            if (spelled.Length > 0 && words.All(w => w.Romanised == null))
                return TaiwaneseSyllables.Share(string.Join(' ', line.Authored.Units.Select(u => u.Text)), words.Select(w => w.Original ?? string.Empty));

            foreach (var word in spelled)
            {
                if (TaiwaneseSyllables.Share(word.Romanised, new[] { word.Original! }) is not { } own)
                    return null;

                readings.AddRange(own);
            }

            return readings;
        }

        private class Plan : PolyglotKeyPlan
        {
            // Marks of the original script under Literate, and the keys they are typed with.
            private const string script_marks = "\u3002\u3001\u300C\u300D\u300E\u300F\u300A\u300B\u3008\u3009\u2026\u30FB\u00B7";
            private const string mark_keys = ".,[][]<><>...";

            private readonly IReadOnlyList<TypingCell> cells;
            private readonly bool caseSensitive;
            private readonly PolyglotKeyGroup?[] groups;

            /// <summary>The key of each cell that takes one press of another character than its own.</summary>
            private readonly char?[] keys;

            /// <summary>The cells after which a tone's digit means nothing.</summary>
            private readonly bool[] toneIsDone;

            public Plan(IReadOnlyList<TypingCell> cells, bool caseSensitive)
            {
                this.cells = cells;
                this.caseSensitive = caseSensitive;
                groups = new PolyglotKeyGroup?[cells.Count];
                keys = new char?[cells.Count];
                toneIsDone = new bool[cells.Count];
            }

            public override PolyglotKeyGroup? GroupAt(int cell) => groups[cell];

            public override char Translate(char key, int cell)
                => keys[cell] is char expected && (caseSensitive ? key == expected : Typeability.Fold(key) == Typeability.Fold(expected)) ? cells[cell].Expected : key;

            public override bool Ignores(char key, int cell)
            {
                if (!char.IsAsciiDigit(key))
                    return false;

                while (cell > 0 && !cells[cell - 1].IsTypeable)
                    cell--;

                // At a line's start it belongs to the end of the line before.
                return cell == 0 || toneIsDone[cell - 1];
            }

            public void AddCharacter(int cell, string reading)
            {
                groups[cell] = new CharacterGroup(cell, reading);
                toneIsDone[cell] = true;
            }

            /// <summary>Adds a cell that is no letter. False when no key types it.</summary>
            public bool AddMark(int cell)
            {
                char expected = cells[cell].Expected;
                char key = Typeability.FoldTypographic(Typeability.ToPlain(expected));

                if (key is >= '\uFF01' and <= '\uFF5E')
                    key = (char)(key - 0xFEE0);
                else if (script_marks.IndexOf(key) is >= 0 and int index)
                    key = mark_keys[index];

                if (key != expected)
                    keys[cell] = key;

                return key < 0x80;
            }

            /// <summary>Adds a run of Latin letters. False when it starts with an accent that has no letter.</summary>
            public bool AddLetters(int start, int end)
            {
                if (isAccent(start))
                    return false;

                var letters = Enumerable.Range(start, end - start).ToDictionary(i => i, i => TaiwaneseSyllables.KeysOf(cells[i].Expected)!.Value);
                bool taiwanese = TaiwaneseSyllables.IsTaiwanese(string.Concat(letters.Values.Select(l => l.Letters)));
                bool toned = false;

                for (int i = start; i < end; i++)
                {
                    int tone = toneFor(i);

                    if (tone >= 0)
                    {
                        // Up to the next letter with a tone, whose syllable has its own.
                        int next = tone + 1;
                        while (next < end && toneFor(next) < 0)
                            next++;

                        groups[i] = group(i, next, letters[tone].Tone, tone + 1 - i);
                    }
                    else
                    {
                        // Any other accent comes with its letter.
                        int next = i + 1;
                        while (next < end && isAccent(next) && letters[next].Letters.Length == 0 && !hasTone(next))
                            next++;

                        string typed = typedAt(i);

                        if (next > i + 1 || typed.Length > 1)
                            groups[i] = group(i, next, '\0', 0);
                        else if (typed[0] != cells[i].Expected)
                            keys[i] = typed[0];
                    }

                    toned |= hasTone(i);
                    toneIsDone[i] = taiwanese && (i + 1 == end || (toned && !(isAccent(i + 1) && hasTone(i + 1))));
                }

                return true;

                // Other words can have an accent too, which is no tone there.
                bool hasTone(int i) => taiwanese && letters[i].Tone != '\0';

                // The cell with the tone of the letter on this one: itself, or an accent after it that has no composed letter.
                // A held letter is typed on its own, since the accent then comes when the hold ends.
                int toneFor(int i)
                {
                    if (hasTone(i))
                        return i;

                    for (int j = i + 1; !isAccent(i) && cells[i].HoldEnd == null && j < end && isAccent(j) && letters[j].Letters.Length == 0; j++)
                    {
                        if (hasTone(j))
                            return j;
                    }

                    return -1;
                }

                string typedAt(int i) => letters[i].Letters.Length > 0 ? letters[i].Letters : baseOf(i).ToString();

                char baseOf(int i)
                {
                    while (isAccent(i))
                        i--;

                    return letters[i].Letters[0];
                }

                LetterGroup group(int from, int to, char tone, int tonedCells)
                {
                    string[] typed = Enumerable.Range(from, to - from).Select(i => letters[i].Letters).ToArray();

                    if (tonedCells == 0)
                        typed[0] = typedAt(from);

                    return new LetterGroup(cells, from, typed, tone, tonedCells, baseOf(from), caseSensitive);
                }
            }

            private bool isAccent(int cell) => OriginalHolds.IsAccent(cells[cell].Expected);
        }

        /// <summary>A han character, typed as one of the spellings of its syllable and judged at the first key.</summary>
        private class CharacterGroup : PolyglotKeyGroup
        {
            private readonly IReadOnlyList<string> spellings;

            public CharacterGroup(int cell, string reading)
                : base(cell, cell + 1)
            {
                spellings = TaiwaneseSyllables.SpellingsOf(reading);
            }

            public override PolyglotKeyMatch Read(string keys)
            {
                bool canContinue = from(keys).Any(s => s.Length > keys.Length);
                return from(keys).Any(s => s.Length == keys.Length) ? PolyglotKeyMatch.Whole(canContinue) : new PolyglotKeyMatch(canContinue, null);
            }

            public override string Remaining(string keys) => from(keys).First()[keys.Length..];

            private IEnumerable<string> from(string keys) => spellings.Where(s => s.StartsWith(keys, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Romanised letters typed with more than one key: from one with a tone to the end of its syllable, or a single one.
        /// Each is judged at its own key, and an accent that is a cell of its own at the key of its letter.
        /// </summary>
        private class LetterGroup : PolyglotKeyGroup
        {
            private readonly IReadOnlyList<TypingCell> cells;
            private readonly string letters;

            /// <summary>For each cell, how many letters are down once it is typed.</summary>
            private readonly int[] ends;

            private readonly char tone;
            private readonly int tonedCells;
            private readonly char plainLetter;
            private readonly bool caseSensitive;

            public LetterGroup(IReadOnlyList<TypingCell> cells, int start, string[] letters, char tone, int tonedCells, char plainLetter, bool caseSensitive)
                : base(start, start + letters.Length)
            {
                this.cells = cells;
                this.letters = string.Concat(letters);
                this.tone = tone;
                this.tonedCells = tonedCells;
                this.plainLetter = plainLetter;
                this.caseSensitive = caseSensitive;
                ends = letters.Select((_, i) => letters.Take(i + 1).Sum(l => l.Length)).ToArray();
            }

            public override PolyglotKeyMatch Read(string keys)
            {
                bool hasTone = tone != '\0' && TaiwaneseSyllables.ToneOf(keys[^1]) == tone;
                int typed = hasTone ? keys.Length - 1 : keys.Length;

                if (typed > letters.Length || string.Compare(keys, 0, letters, 0, typed, caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase) != 0)
                    return PolyglotKeyMatch.NONE;

                if (tone != '\0' && !hasTone)
                    return PolyglotKeyMatch.PREFIX;

                int finished = ends.Count(e => e <= typed);

                if (finished < (hasTone ? tonedCells : ends.Length) || ends[finished - 1] != typed)
                    return hasTone ? PolyglotKeyMatch.NONE : PolyglotKeyMatch.PREFIX;

                return new PolyglotKeyMatch(false, Enumerable.Range(0, finished).Select(keyOf).ToArray());

                // An accent that was typed as itself has its own key.
                int keyOf(int cell) => hasTone && cell == tonedCells - 1 && startOf(cell) == ends[cell] && !char.IsAsciiDigit(keys[^1]) ? typed : letterOf(cell);
            }

            public override IReadOnlyList<(char Letter, int Key)>? Unfinished(string keys)
                => Enumerable.Range(0, ends.Length).TakeWhile(cell => letterOf(cell) < keys.Length)
                             .Select(cell => (cell < tonedCells ? plainLetter : ends[cell] <= keys.Length ? cells[StartCell + cell].Expected : keys[^1], letterOf(cell))).ToArray();

            private int startOf(int cell) => cell == 0 ? 0 : ends[cell - 1];

            /// <summary>The key of a cell's first letter, or of the letter an accent is on.</summary>
            private int letterOf(int cell) => ends[cell] > startOf(cell) ? startOf(cell) : Math.Max(0, startOf(cell) - 1);
        }
    }
}

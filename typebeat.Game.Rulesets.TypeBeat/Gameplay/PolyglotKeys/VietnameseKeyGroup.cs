// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay.PolyglotKeys
{
    /// <summary>
    /// The rest of a syllable, from the caret. A key is its next letter or a mark one of its letters still owes. Where it could be
    /// both (the second e of êe) every reading is followed, and a letter is only typed once all of them have finished it.
    /// </summary>
    internal sealed class VietnameseKeyGroup : PolyglotKeyGroup
    {
        private readonly VietnameseSyllable syllable;

        public VietnameseKeyGroup(VietnameseSyllable syllable, int cell)
            : base(cell, syllable.Start + syllable.Letters.Length)
        {
            this.syllable = syllable;
        }

        public override PolyglotKeyMatch Read(string keys)
        {
            var readings = read(keys);

            if (readings.Count == 0)
                return PolyglotKeyMatch.NONE;

            int finished = readings.Min(r => r.Finished);

            string?[] kept = readings.Select(r => r.KeysFrom(finished) is { } rest ? string.Concat(rest.Select(k => keys[k])) : null).Distinct().ToArray();

            if (finished > 0 && kept is [not null])
                return new PolyglotKeyMatch(false, readings[0].LetterKeys.Take(finished).ToArray(), readings[0].KeysFrom(finished));

            // A space or the line's end may still settle it as it stands.
            return new PolyglotKeyMatch(true, readings.FirstOrDefault(r => r.IsComplete)?.LetterKeys.ToArray());
        }

        public override IReadOnlyList<(char Letter, int Key)>? Unfinished(string keys)
            => likeliest(keys) is { } reading ? reading.LetterKeys.Select((key, i) => (reading.LetterAt(i).Compose(), key)).ToArray() : null;

        public override string Typed(string keys) => likeliest(keys) is { LetterKeys.Count: > 0 } reading ? reading.ToString() : keys;

        /// <summary>The reading that leaves the fewest letters unfinished.</summary>
        private Reading? likeliest(string keys) => read(keys).MinBy(r => r.Unfinished);

        /// <summary>Every way to read the keys. A key that can be a mark is one in the first.</summary>
        private List<Reading> read(string keys)
        {
            var readings = new List<Reading> { new Reading(syllable, StartCell - syllable.Start) };

            for (int i = 0; i < keys.Length; i++)
            {
                var next = new List<Reading>();

                foreach (var reading in readings.SelectMany(r => r.With(keys[i], i)))
                {
                    if (!next.Any(reading.IsSameAs))
                        next.Add(reading);
                }

                readings = next;
            }

            return readings;
        }

        /// <summary>One way to read the keys pressed so far. Cells are counted from the caret's.</summary>
        private sealed class Reading
        {
            private readonly VietnameseSyllable syllable;

            /// <summary>The caret's letter in the syllable.</summary>
            private readonly int offset;

            /// <summary>The marks each cell still owes.</summary>
            private readonly VietnameseMarks[] owed;

            /// <summary>The letters typed, without their marks.</summary>
            private readonly List<char> letters;

            /// <summary>The first and the last cell each key had a part in.</summary>
            private readonly List<(int First, int Last)> spans;

            /// <summary>The key each letter was typed with.</summary>
            public readonly List<int> LetterKeys;

            public Reading(VietnameseSyllable syllable, int offset)
            {
                this.syllable = syllable;
                this.offset = offset;
                owed = syllable.Letters.Skip(offset).Select(l => l.Marks).ToArray();
                letters = new List<char>();
                spans = new List<(int, int)>();
                LetterKeys = new List<int>();
            }

            private Reading(Reading other)
            {
                syllable = other.syllable;
                offset = other.offset;
                owed = other.owed.ToArray();
                letters = other.letters.ToList();
                spans = other.spans.ToList();
                LetterKeys = other.LetterKeys.ToList();
            }

            /// <summary>How many cells from the first have their letter and all its marks.</summary>
            public int Finished => owed.Take(letters.Count).TakeWhile(m => m == VietnameseMarks.None).Count();

            /// <summary>How many of the letters typed still owe a mark.</summary>
            public int Unfinished => owed.Take(letters.Count).Count(m => m != VietnameseMarks.None);

            /// <summary>Whether every letter typed has its marks, and no mark waits for its letter.</summary>
            public bool IsComplete => Finished == letters.Count && KeysFrom(letters.Count) is { Length: 0 };

            public bool IsSameAs(Reading other) => letters.Count == other.letters.Count && owed.SequenceEqual(other.owed);

            /// <summary>The keys the cells from <paramref name="cell"/> on had a part in, or null when a letter that came with a mark gave it across.</summary>
            public int[]? KeysFrom(int cell)
                => LetterKeys.Any(k => spans[k].First < cell && spans[k].Last >= cell) ? null : Enumerable.Range(0, spans.Count).Where(k => spans[k].Last >= cell).ToArray();

            /// <summary>The letter typed on <paramref name="cell"/>, with the marks it has so far.</summary>
            public VietnameseLetter LetterAt(int cell) => new VietnameseLetter(letters[cell], marksOf(cell) & ~owed[cell]);

            public override string ToString()
            {
                var typed = Enumerable.Range(0, letters.Count).Select(LetterAt).ToArray();

                // A tone typed ahead of its vowel is shown on the one before, as an input method does.
                if (letters.Count < owed.Length)
                    typed[^1] = typed[^1] with { Marks = typed[^1].Marks | (marksOf(letters.Count) & ~owed[letters.Count]) };

                return string.Concat(typed.Select(l => l.Compose()));
            }

            /// <summary>What the reading becomes with one more key.</summary>
            public IEnumerable<Reading> With(char key, int index)
            {
                var marked = new Reading(this);
                bool isMark = marked.give(letter => VietnameseLetter.TypedBy(key, letter), index);

                if (isMark)
                    yield return marked;

                bool isWholeLetter = !isMark && letters.Count < owed.Length && (marksOf(letters.Count) & VietnameseMarks.Horn) != 0;

                var typed = VietnameseLetter.Of(key switch
                {
                    // Telex has keys for whole letters too.
                    'w' when isWholeLetter => 'ư',
                    'W' when isWholeLetter => 'Ư',
                    '[' => 'ơ',
                    '{' => 'Ơ',
                    ']' => 'ư',
                    '}' => 'Ư',
                    _ => key,
                });

                var next = new Reading(this);

                if (!next.type(typed, index))
                    yield break;

                yield return next;

                // Input methods make ưo into ươ when the syllable goes on. The player may still give the ơ its own horn.
                int before = letters.Count - 1;

                if (before >= 0 && isHornedPair(before) && (before == 0 || (owed[before - 1] & VietnameseMarks.Horn) == 0) && (owed[before] & VietnameseMarks.Horn) != 0)
                {
                    next = new Reading(next);
                    next.owed[before] &= ~VietnameseMarks.Horn;
                    yield return next;
                }
            }

            private bool type(VietnameseLetter letter, int index)
            {
                int cell = letters.Count;

                if (cell == owed.Length || !PolyglotText.Matches(letter.Base, syllable.Letters[offset + cell].Base, syllable.CaseSensitive))
                    return false;

                letters.Add(letter.Base);
                LetterKeys.Add(index);
                touch(index, cell);

                for (var mark = VietnameseMarks.Circumflex; mark <= VietnameseMarks.Dot; mark = (VietnameseMarks)((int)mark << 1))
                {
                    if ((letter.Marks & mark) != 0 && !give(_ => mark, index, cell))
                        return false;
                }

                return true;
            }

            /// <summary>
            /// Gives a mark to the cell <paramref name="own"/> if it owes it, and otherwise to the first typed letter that does. False when none does.
            /// </summary>
            /// <param name="marks">The marks the key puts on a letter.</param>
            /// <param name="index">The key.</param>
            /// <param name="own">The cell of the letter the mark came with, if it came with one.</param>
            private bool give(Func<char, VietnameseMarks> marks, int index, int own = 0)
            {
                foreach (int cell in Enumerable.Range(0, letters.Count).OrderBy(c => c != own))
                {
                    var given = owed[cell] & marks(syllable.Letters[offset + cell].Base);

                    if (given == VietnameseMarks.None)
                        continue;

                    owed[cell] &= ~given;
                    touch(index, cell);

                    // One horn is enough for ươ.
                    if (given == VietnameseMarks.Horn)
                    {
                        foreach (int other in new[] { cell - 1, cell + 1 })
                        {
                            if (other >= 0 && other < letters.Count && isHornedPair(Math.Max(cell, other)))
                            {
                                owed[other] &= ~VietnameseMarks.Horn;
                                touch(index, other);
                            }
                        }
                    }

                    return true;
                }

                // The tone may be typed on the vowel before, as in "hofa" for hoà.
                int next = letters.Count;

                if (next == owed.Length || offset + next == 0 || !syllable.Letters[offset + next - 1].IsVowel)
                    return false;

                var tone = owed[next] & VietnameseMarks.Tones & marks(syllable.Letters[offset + next].Base);

                if (tone == VietnameseMarks.None)
                    return false;

                owed[next] &= ~tone;
                touch(index, next);
                return true;
            }

            /// <summary>Whether <paramref name="cell"/> is the ơ of ươ.</summary>
            private bool isHornedPair(int cell)
                => offset + cell > 0 && syllable.Letters[offset + cell - 1] is { Base: 'u' or 'U' } u && syllable.Letters[offset + cell] is { Base: 'o' or 'O' } o
                   && (u.Marks & o.Marks & VietnameseMarks.Horn) != 0;

            private VietnameseMarks marksOf(int cell) => syllable.Letters[offset + cell].Marks;

            private void touch(int key, int cell)
            {
                if (key == spans.Count)
                    spans.Add((cell, cell));
                else
                    spans[key] = (Math.Min(spans[key].First, cell), Math.Max(spans[key].Last, cell));
            }
        }
    }
}

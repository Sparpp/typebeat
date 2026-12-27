// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.Beatmaps
{
    /// <summary>
    /// Where a word's holds are when Polyglot plays it in its original. The mapper marks the character
    /// (<see cref="WordHold.OriginalChar"/>) and the hold on the typed text gives the times; a hold with no mark is a
    /// plain press. The held cell is due when the typed text has the character's first letter due, so a character of
    /// several keys has its last one, the one held, due where the typed hold starts (<see cref="WordHold.KeyTime"/>).
    /// </summary>
    internal static class OriginalHolds
    {
        /// <summary>What a hold leaves to the letters either side of it, as the editor does.</summary>
        private const double edge_ms = 20;

        /// <summary>
        /// Characters of an original with the typed letters they are written for. Several characters share a run where
        /// the two scripts cannot be cut between them.
        /// </summary>
        /// <param name="FirstLetter">The run's first letter in the typed text.</param>
        /// <param name="LetterEnd">Just past its last one.</param>
        /// <param name="Characters">Where each of its characters starts in the original.</param>
        internal readonly record struct Run(int FirstLetter, int LetterEnd, IReadOnlyList<int> Characters);

        /// <summary>The runs of a word that has an original, in order.</summary>
        internal static IReadOnlyList<Run> RunsOf(TimedUnit unit, string? language)
        {
            var letters = new Dictionary<int, int>();

            for (int cut = 1; cut < unit.Text.Length; cut++)
            {
                if (OriginalLyricSubdivisions.SourceCut(unit, cut, language) is int source)
                    letters.TryAdd(source, cut);
            }

            var starts = new List<int> { 0 };
            var characters = new List<List<int>> { new List<int>() };

            foreach (int character in StringInfo.ParseCombiningCharacters(unit.Original ?? string.Empty))
            {
                if (character > 0 && letters.TryGetValue(character, out int letter) && letter > starts[^1])
                {
                    starts.Add(letter);
                    characters.Add(new List<int>());
                }

                characters[^1].Add(character);
            }

            return starts.Select((start, i) => new Run(start, i + 1 < starts.Count ? starts[i + 1] : unit.Text.Length, characters[i])).ToArray();
        }

        /// <summary>
        /// The marked holds of <paramref name="source"/> on <paramref name="word"/>, the same word cut from its original:
        /// each on the cell of its character, or left out when there is none. Not yet checked for use (<see cref="Resolve"/>).
        /// </summary>
        /// <param name="source">The word as typed, with its original.</param>
        /// <param name="word">The word as played: the cell text, the span and the cuts.</param>
        /// <param name="sourceIndex">For each cell, the character of the original in NFC it comes from.</param>
        /// <param name="language">The language the original is romanised under.</param>
        internal static IReadOnlyList<WordHold> InOriginal(TimedUnit source, TimedUnit word, IReadOnlyList<int> sourceIndex, string? language)
        {
            if (source.Original == null || source.Objects.Holds.All(h => h.OriginalChar == null))
                return Array.Empty<WordHold>();

            var result = new List<WordHold>();
            var runs = RunsOf(source, language);
            double[] due = TypingLine.HeldCellTargetsFor(source);
            double previousEnd = word.StartTime;
            int previous = -1;

            foreach (var hold in source.Objects.Holds.OrderBy(h => h.Char))
            {
                if (hold.OriginalChar is not int character || cellOf(source.Original, character, sourceIndex) is not int cell || cell <= previous
                    || sungOnInside(source, runs, character, hold))
                    continue;

                double start = word.StartTime;

                if (cell > 0)
                {
                    // The vowel of a hangul block is held, after its first consonant.
                    start = PolyglotText.IsHangulSyllable(source.Original[character]) ? hold.StartTime : dueAt(source, runs, due, character, hold) ?? word.StartTime;

                    if (start <= word.StartTime)
                        start = TypingLine.HoldFreeCellTarget(word, cell, Typeability.IsPolyglotTypeCell);

                    start = Math.Max(start, Math.Max(previousEnd, word.StartTime + edge_ms));
                }

                double end = cell + 1 < word.Text.Length ? Math.Min(hold.EndTime, word.EndTime - edge_ms) : Math.Min(hold.EndTime, word.EndTime);

                if (end <= start)
                    continue;

                result.Add(hold with { Char = cell, StartTime = start, EndTime = end, KeyTime = Math.Clamp(hold.StartTime, start, end) });
                previous = cell;
                previousEnd = end;
            }

            return result;
        }

        /// <summary>The marked holds of a word played as it is typed. Its mark is on the letter itself.</summary>
        internal static IReadOnlyList<WordHold> InText(TimedUnit unit)
            => unit.Original != null || unit.Objects.IsEmpty ? Array.Empty<WordHold>() : unit.Objects.Holds.Where(h => h.OriginalChar == h.Char).ToArray();

        /// <summary><paramref name="word"/> with those of <paramref name="holds"/> a play can honour, and no other.</summary>
        internal static TimedUnit Resolve(TimedUnit word, IReadOnlyList<WordHold> holds)
        {
            if (holds.Count == 0)
                return word.Objects.IsEmpty ? word : word.WithObjects(WordObjects.None);

            // Words can be joined into one, whose first letter is held from its start.
            var held = word.WithObjects(new WordObjects { Holds = holds.Select(h => h.Char == 0 ? h with { StartTime = word.StartTime } : h).ToArray() });
            return held.WithObjects(new WordObjects { Holds = HeldWord.UsableHolds(held, Typeability.IsPolyglotTypeCell) });
        }

        /// <summary>How many of <paramref name="line"/>'s marks Polyglot does not play: on a character that takes no key, or with no room for the hold.</summary>
        internal static int UnplayableMarks(LyricLine line, string? language)
        {
            int marks = line.Units.Sum(u => u.Objects.Holds.Count(h => h.OriginalChar != null));

            return marks == 0 ? 0 : Math.Max(0, marks - PolyglotLine.Derive(line, language, japaneseCharacterTiming: true).Line.Units.Sum(u => u.Objects.Holds.Count));
        }

        internal static bool IsAccent(char c) => CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

        /// <summary>The character an accent at <paramref name="character"/> is written over.</summary>
        internal static int BaseOf(string text, int character)
        {
            while (character > 0 && IsAccent(text[character]))
                character--;

            return character;
        }

        /// <summary>Roughly where in the original each of <paramref name="holds"/> is sung, to tell several apart.</summary>
        internal static double[] PlacesOf(TimedUnit unit, IReadOnlyList<WordHold> holds, string? language)
        {
            var runs = RunsOf(unit, language);

            return holds.Select(h =>
            {
                var run = runs.Last(r => r.FirstLetter <= h.Char);
                return run.Characters.Count == 0 ? 0
                    : (double)run.Characters[Math.Min(run.Characters.Count - 1, (h.Char - run.FirstLetter) * run.Characters.Count / Math.Max(1, run.LetterEnd - run.FirstLetter))];
            }).ToArray();
        }

        /// <summary>
        /// <paramref name="unit"/> with each unmarked hold marked that can only be meant for one character: the one its letters
        /// are written with, or the last of a kana and its small ones (きょ). The same unit when there is none.
        /// </summary>
        internal static TimedUnit Suggested(TimedUnit unit, string? language)
        {
            var usable = HeldWord.UsableHolds(unit);

            if (unit.Original?.Length == 0 || usable.All(h => h.OriginalChar != null))
                return unit;

            var runs = unit.Original == null ? null : RunsOf(unit, language);
            var holds = unit.Objects.Holds.OrderBy(h => h.Char).ToArray();
            bool changed = false;

            for (int i = 0; i < holds.Length; i++)
            {
                if (holds[i].OriginalChar != null || !usable.Contains(holds[i]) || onlyCharacter(holds[i]) is not int character)
                    continue;

                if (holds[..i].Any(h => h.OriginalChar >= character) || holds[(i + 1)..].Any(h => h.OriginalChar <= character))
                    continue;

                holds[i] = holds[i] with { OriginalChar = character };
                changed = true;
            }

            return changed ? unit.WithObjects(unit.Objects with { Holds = holds }) : unit;

            int? onlyCharacter(WordHold hold)
            {
                if (runs == null)
                    return hold.Char;

                var characters = runs.Last(r => r.FirstLetter <= hold.Char).Characters;

                // なぁぁ is no such pair: only the mapper can tell which of a drawn out vowel's characters is held.
                bool one = characters.Count == 1
                           || (characters.Count == 2 && JapaneseCharacterReadings.IsSmall(unit.Original![characters[1]])
                                                     && JapaneseRomaji.MoraLength(JapaneseRomaji.Hiragana(unit.Original!.Substring(characters[0], 2)), 0) == 2);

                return one ? characters[^1] : null;
            }
        }

        /// <summary>
        /// Whether <paramref name="character"/> is several syllables and one of them comes after the held one. It is held on
        /// its last key, so all of them would have to be typed before the first was sung.
        /// </summary>
        private static bool sungOnInside(TimedUnit source, IReadOnlyList<Run> runs, int character, WordHold hold)
        {
            var run = runs.Last(r => r.Characters.Count == 0 || r.Characters[0] <= character);

            if (run.Characters.Count == 0 || run.Characters[^1] > character || hold.Char < run.FirstLetter || hold.Char >= run.LetterEnd)
                return false;

            bool consonant = false;

            foreach (char c in source.Text[(hold.Char + 1)..run.LetterEnd])
            {
                bool vowel = "aeiouAEIOU".Contains(c);

                if (vowel && consonant)
                    return true;

                consonant |= !vowel && char.IsLetter(c);
            }

            return false;
        }

        /// <summary>The cell character <paramref name="character"/> of <paramref name="original"/> is held on, or null.</summary>
        private static int? cellOf(string original, int character, IReadOnlyList<int> sourceIndex)
        {
            if (character < 0 || character >= original.Length)
                return null;

            string before = PolyglotText.ToNfc(original[..(character + 1)]);

            for (int cell = 0; cell < sourceIndex.Count; cell++)
            {
                if (sourceIndex[cell] == before.Length - 1)
                    return PolyglotText.IsHangulSyllable(before[^1]) ? cell + PolyglotText.LastVowelKey(before[^1]) : cell;
            }

            return null;
        }

        /// <summary>
        /// When <paramref name="character"/>'s first letter is due in the typed text. A character that shares its run
        /// takes its share of the way from the run's first letter to the held one, or when they are more characters than
        /// letters (a drawn out なぁぁぁ typed "na"), no time of its own.
        /// </summary>
        private static double? dueAt(TimedUnit source, IReadOnlyList<Run> runs, IReadOnlyList<double> due, int character, WordHold hold)
        {
            var run = runs.Last(r => r.Characters.Count == 0 || r.Characters[0] <= character);
            int letter = source.Text.Take(run.FirstLetter).Count(Typeability.IsCell);
            double first = letter < due.Count ? due[letter] : source.EndTime;
            int index = Math.Max(0, run.Characters.Count(c => c <= character) - 1);

            if (index > hold.Char - run.FirstLetter)
                return null;

            return index == 0 || hold.StartTime <= first ? first : first + (hold.StartTime - first) * index / run.Characters.Count;
        }
    }
}

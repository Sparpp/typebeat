// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;

namespace typebeat.Game.Rulesets.TypeBeat.Beatmaps
{
    /// <summary>
    /// An input projection for difficulty and map pace. Latin/Cyrillic originals cost one cell per character;
    /// composition keys add demand at the Shift cost without inventing scoring cells. Japanese
    /// becomes the shortest accepted romaji stream at the live original-character targets.
    /// The authored beatmap and its scoring objects are never modified.
    /// </summary>
    internal static class PolyglotDifficulty
    {
        internal enum TypabilityMode
        {
            Standard,
            Cyrillic,
            JapaneseContinuous,
        }

        internal sealed record LineTypability(string DefaultText, string LiterateText, TypabilityMode Mode, string? DefaultOriginals = null, string? LiterateOriginals = null);

        internal sealed record InputSegment(string Text, double Start, double End, double[] Targets, bool IsJapaneseKana = false);
        private sealed record InputCost(double Extra, IReadOnlyList<InputSegment>? Segments = null);
        private static readonly ConditionalWeakTable<TimedUnit, InputCost> costs = new ConditionalWeakTable<TimedUnit, InputCost>();
        private static readonly ConditionalWeakTable<LyricLine, LineTypability> line_typability = new ConditionalWeakTable<LyricLine, LineTypability>();

        internal static double ExtraInputs(TimedUnit unit) => costs.TryGetValue(unit, out var cost) ? cost.Extra : 0;

        internal static IReadOnlyList<InputSegment>? SegmentsFor(TimedUnit unit)
            => costs.TryGetValue(unit, out var cost) ? cost.Segments : null;

        internal static LineTypability? TypabilityFor(LyricLine line)
            => line_typability.TryGetValue(line, out var typ) ? typ : null;

        internal static IReadOnlyList<LyricLine> LinesFor(IEnumerable<LyricLine> source, IReadOnlyList<Mod>? mods, string? language = null, bool forPace = false)
        {
            var lines = source as IReadOnlyList<LyricLine> ?? source.ToArray();
            if (!PolyglotRatingSupport.Enabled(mods))
                return lines;
            if (!PolyglotRatingSupport.Supports(lines, mods, language))
                return withoutWordObjects(lines);
            language = PolyglotRatingSupport.LanguageFor(lines, language);
            bool japanese = JapaneseReading.IsJapanese(language);
            bool literate = Scoring.PerformancePoints.IsLiterate(mods);
            return lines.Select(line => project(line, language, literate, japanese, forPace)).ToArray();
        }

        /// <summary><paramref name="lines"/> with every word's objects dropped; the same list when no word has any.</summary>
        private static IReadOnlyList<LyricLine> withoutWordObjects(IReadOnlyList<LyricLine> lines)
        {
            if (lines.All(line => line.Units.All(u => u.Objects.IsEmpty)))
                return lines;
            return lines.Select(line => line.Units.All(u => u.Objects.IsEmpty) ? line : new LyricLine
            {
                RawText = line.RawText, Original = line.Original, Units = line.Units.Select(u => u.Objects.IsEmpty ? u : u.WithObjects(WordObjects.None)).ToArray(),
                UnromanisedWords = line.UnromanisedWords, StartTime = line.StartTime, EndTime = line.EndTime, SingEndTime = line.SingEndTime,
                SealGraceMs = line.SealGraceMs, Estimated = line.Estimated, BackingVocals = line.BackingVocals,
            }).ToArray();
        }

        private static LyricLine project(LyricLine line, string? language, bool literate, bool japanese, bool forPace)
        {
            if (line.Original == null && line.UnromanisedWords.Count == 0 && line.Units.All(u => u.Original == null && u.Objects.IsEmpty))
                return line;
            var derivation = PolyglotLine.Derive(line, language, japaneseCharacterTiming: japanese);
            var derived = derivation.Line;
            if (derivation.NaturalSplits == null)
                return derived; // As typed, with the holds the mapper marked.
            if (japanese)
                return projectJapanese(line, language, literate, forPace);
            var units = new List<TimedUnit>();
            bool hasCyrillic = derived.Units.Any(u => u.Text.Any(isCyrillicLetter));
            var typDef = new StringBuilder();
            var typLit = new StringBuilder();
            var origDef = hasCyrillic ? new StringBuilder() : null;
            var origLit = hasCyrillic ? new StringBuilder() : null;

            foreach (var unit in derived.Units)
            {
                if (typDef.Length > 0)
                {
                    typDef.Append(' ');
                    origDef?.Append(' ');
                }
                if (typLit.Length > 0)
                {
                    typLit.Append(' ');
                    origLit?.Append(' ');
                }

                var text = new StringBuilder(unit.Text.Length);
                var positions = new int[unit.Text.Length + 1];
                for (int i = 0; i < unit.Text.Length; i++)
                {
                    char c = unit.Text[i];
                    char key = forPace && literate && Typeability.IsPolyglotPunctuation(c) ? 'a' : proxy(c, language);
                    // WPM counts a composed letter's extra inputs in full; SR weights them at the
                    // Shift surcharge rate. Ordinary Shift presses follow the nomod WPM convention.
                    int extra = forPace && char.IsLetter(c) ? CompositionInputs(c, language) : 0;
                    text.Append(key, 1 + extra);
                    positions[i + 1] = text.Length;

                    if (!forPace)
                    {
                        if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                            continue;

                        if (hasCyrillic)
                            appendCyrillicTypability(c, language, typDef, origDef!, typLit, origLit!);
                        else
                            appendLatinTypability(c, language, typDef, typLit);
                    }
                }
                var projected = new TimedUnit
                {
                    Text = text.ToString(),
                    StartTime = unit.StartTime, EndTime = unit.EndTime,
                    Source = unit.Source, Confidence = unit.Confidence,
                    SyllableSplits = forPace ? unit.SyllableSplits.Select(c => positions[Math.Clamp(c, 0, unit.Text.Length)]).ToArray() : unit.SyllableSplits,
                    SyllableBoundaries = unit.SyllableBoundaries,
                    Pauses = forPace ? unit.Pauses.Select(p => p with { SplitChar = positions[Math.Clamp(p.SplitChar, 0, unit.Text.Length)] }).ToArray() : unit.Pauses,
                    // A composed letter is held with its last key.
                    Objects = unit.Objects.IsEmpty ? WordObjects.None : new WordObjects { Holds = unit.Objects.Holds.Select(h => h with { Char = positions[h.Char + 1] - 1 }).ToArray() },
                };
                if (!forPace)
                    costs.Add(projected, new InputCost(unit.Text.Where(c => Typeability.IsPolyglotTypeCell(c) || literate && Typeability.IsPolyglotPunctuation(c)).Sum(c => CompositionInputs(c, language))));
                units.Add(projected);
            }
            var result = new LyricLine
            {
                RawText = string.Join(' ', units.Select(u => u.Text)), Units = units,
                StartTime = line.StartTime, EndTime = line.EndTime, SingEndTime = line.SingEndTime,
                SealGraceMs = line.SealGraceMs, Estimated = line.Estimated,
            };
            if (!forPace)
            {
                line_typability.Add(result, new LineTypability(
                    typDef.ToString().Trim(),
                    typLit.ToString().Trim(),
                    hasCyrillic ? TypabilityMode.Cyrillic : TypabilityMode.Standard,
                    origDef?.ToString().Trim(),
                    origLit?.ToString().Trim()));
            }
            return result;
        }

        private static LyricLine projectJapanese(LyricLine line, string? language, bool literate, bool forPace)
        {
            var typing = TypingLine.ForMods(line, literate, true, language, alignSubdivisionTargets: true, japaneseCharacterTiming: true, holdLeadIn: true);
            var plan = typing.JapaneseInput!;
            var inputs = new List<(char Key, double Start, double End)>();
            var segments = new List<(int First, int Count, double Start, double End, bool IsJapaneseKana)>();
            var holds = new List<WordHold>(); // Char is the held key's place in the inputs.
            var typDef = new StringBuilder();
            var typLit = new StringBuilder();
            var typDefWords = new StringBuilder();
            var typLitWords = new StringBuilder();
            JapaneseInputPlan.Word? lastWord = null;

            void ensureSpace(StringBuilder sb)
            {
                if (sb.Length > 0 && sb[^1] != ' ')
                    sb.Append(' ');
            }

            void ensureTypSpace()
            {
                ensureSpace(typDef);
                ensureSpace(typLit);
                ensureSpace(typDefWords);
                ensureSpace(typLitWords);
            }

            void appendJapaneseTypDef(StringBuilder target, string romaji)
            {
                foreach (char ch in romaji)
                {
                    // On the default (non-Literate) typability surface, the katakana long-vowel
                    // hyphen is a normal vowel extension rather than English Literate punctuation;
                    // folding it to the preceding letter avoids a spurious punctuation z-cliff.
                    if (ch == '-')
                    {
                        char prev = target.Length > 0 && char.IsLetter(target[^1]) ? target[^1] : 'o';
                        target.Append(prev);
                    }
                    else
                    {
                        target.Append(ch);
                    }
                }
            }

            for (int cell = 0; cell < typing.Cells.Count; cell++)
            {
                var current = typing.Cells[cell];
                if (!current.IsTypeable)
                    continue;
                var group = plan.At(cell);
                if (group == null)
                {
                    if (current.Expected == ' ')
                    {
                        double end = cell + 1 < typing.Cells.Count ? typing.Cells[cell + 1].TargetTime : typing.Source.SingEndTime;
                        inputs.Add((' ', current.TargetTime, end));
                        if (!forPace)
                        {
                            ensureTypSpace();
                            lastWord = null;
                        }
                        continue;
                    }

                    // Coalesce contiguous non-Japanese characters of the same word into one segment
                    // so embedded English/Latin words in a Japanese map are not shattered into
                    // single-character timing windows and rhythmic events.
                    int segFirst = inputs.Count;
                    double segStart = current.TargetTime;
                    double segEnd = segStart;

                    while (cell < typing.Cells.Count)
                    {
                        var cur = typing.Cells[cell];
                        if (!cur.IsTypeable)
                        {
                            cell++;
                            continue;
                        }
                        if (cur.Expected == ' ' || plan.At(cell) != null)
                        {
                            cell--;
                            break;
                        }

                        double end = cell + 1 < typing.Cells.Count ? typing.Cells[cell + 1].TargetTime : typing.Source.SingEndTime;
                        char c = literate ? typing.Source.RawText[cell] : cur.Expected; // the cell of an escaped mark no longer says it is one
                        char key = forPace && Typeability.IsPolyglotPunctuation(c) ? 'a' : proxy(c, language);
                        inputs.Add((key, cur.TargetTime, end));
                        addHold(cur);
                        segEnd = Math.Max(segEnd, end);

                        if (!forPace && CharUnicodeInfo.GetUnicodeCategory(cur.Expected) != UnicodeCategory.NonSpacingMark)
                        {
                            if (lastWord.HasValue)
                            {
                                ensureTypSpace();
                                lastWord = null;
                            }
                            appendLatinTypability(c, language, typDef, typLit);
                            appendLatinTypability(c, language, typDefWords, typLitWords);
                        }

                        cell++;
                    }

                    if (inputs.Count > segFirst)
                        segments.Add((segFirst, inputs.Count - segFirst, segStart, segEnd, false));

                    continue;
                }
                if (group.StartCell != cell)
                    continue;

                // Japanese Polyglot joins Japanese words without spacebars (LegacyJapaneseSpaces = false),
                // so typDef/typLit carry the continuous typed keystroke stream (real cross-word bigrams
                // and continuous same-hand runs) while typDefWords/typLitWords keep word boundaries for
                // word-length statistics in TypabilityModel.TryScoreContinuous.
                if (!forPace)
                {
                    JapaneseInputPlan.Word? curWord = plan.WordAt(cell);
                    if (curWord.HasValue)
                    {
                        if (!lastWord.HasValue || lastWord.Value != curWord.Value)
                        {
                            ensureSpace(typDefWords);
                            ensureSpace(typLitWords);
                        }
                        lastWord = curWord;
                    }
                    else
                    {
                        ensureSpace(typDefWords);
                        ensureSpace(typLitWords);
                    }
                }

                string input = JapaneseRomaji.ShortestInput(group.Reading, plan.Following(group)) ?? "a";
                if (!forPace)
                {
                    appendJapaneseTypDef(typDef, input);
                    typLit.Append(input);
                    appendJapaneseTypDef(typDefWords, input);
                    typLitWords.Append(input);
                }
                int[]? ends = JapaneseRomaji.InputEnds(group.Reading, input, plan.Following(group));
                int kana = 0, previous = 0;
                for (int g = group.StartCell; g < group.EndCellExclusive; g++)
                {
                    kana += (plan.CharacterReadingAt(g) ?? "").Length;
                    int end = ends != null && kana > 0 && kana <= ends.Length ? ends[kana - 1]
                        : g == group.EndCellExclusive - 1 ? input.Length : previous;
                    end = Math.Clamp(end, previous, input.Length);
                    double startTime = typing.Cells[g].TargetTime;
                    double endTime = typing.JapaneseSungEnd(g);
                    bool held = typing.Cells[g].HoldEnd != null;
                    // The keys of a held character lead up to its last one, the key that is held.
                    double lastKey = held ? typing.JapaneseCharacterEnd(g) : endTime;
                    int count = end - previous;
                    if (count > 0)
                        segments.Add((inputs.Count, count, startTime, endTime, true));
                    for (int key = 0; key < count; key++)
                    {
                        double target = startTime + Math.Max(0, lastKey - startTime) * key / Math.Max(1, held || count > 2 ? count - 1 : count);
                        // Romaji punctuation (the long-vowel hyphen) is an actual Japanese input,
                        // even without Literate. Give it a letter cell on the default rating surface.
                        char inputKey = input[previous + key];
                        inputs.Add(((!literate || forPace) && !Typeability.IsTypeable(inputKey) ? 'a' : inputKey, target, endTime));
                    }
                    if (count > 0)
                        addHold(typing.Cells[g]);
                    previous = end;
                }
                cell = group.EndCellExclusive - 1;
            }

            void addHold(TypingCell heldCell)
            {
                if (heldCell is { HoldStart: double start, HoldEnd: double end })
                    holds.Add(new WordHold(inputs.Count - 1, heldCell.HoldKeyTime ?? start, end) { Ticks = heldCell.HoldTickTimes ?? Array.Empty<double>() });
            }

            // Every input gets an authored subdivision, so rhythm sees the same key targets as
            // a regular map explicitly mapped with the shortest romaji spelling. Spaces remain
            // ordinary word separators; gaps between character windows remain actual pauses.
            var units = new List<TimedUnit>();
            int at = 0;
            while (at < inputs.Count)
            {
                if (inputs[at].Key == ' ')
                {
                    at++;
                    continue;
                }
                int first = at;
                while (at < inputs.Count && inputs[at].Key != ' ')
                    at++;
                var run = inputs.GetRange(first, at - first);
                double start = run[0].Start;
                double end = Math.Max(start + 0.001 * run.Count, Math.Max(run[^1].End, run[^1].Start + 0.001));
                var boundaries = new double[run.Count - 1];
                var pauses = new List<WordPause>();
                double previous = start;
                for (int i = 1; i < run.Count; i++)
                {
                    boundaries[i - 1] = inputBoundary(run[i].Start, previous, end, run.Count - i);
                    previous = boundaries[i - 1];
                    if (run[i].Start > run[i - 1].End + 0.001)
                        pauses.Add(new WordPause(run[i - 1].End, run[i].Start, i));
                }
                var unit = new TimedUnit
                {
                    Text = new string(run.Select(k => k.Key).ToArray()), StartTime = start, EndTime = end,
                    SyllableSplits = Enumerable.Range(1, boundaries.Length).ToArray(),
                    SyllableBoundaries = boundaries, Pauses = pauses,
                    Objects = new WordObjects { Holds = holds.Where(h => h.Char >= first && h.Char < at).Select(h => h with { Char = h.Char - first }).ToArray() },
                };
                var windows = segments.Where(s => s.First >= first && s.First < at).Select(s =>
                {
                    var keys = inputs.GetRange(s.First, s.Count);
                    return new InputSegment(new string(keys.Select(k => k.Key).ToArray()), s.Start, s.End,
                        keys.Select(k => k.Start).ToArray(), s.IsJapaneseKana);
                }).ToArray();
                costs.Add(unit, new InputCost(0, windows));
                units.Add(unit);
            }
            var result = new LyricLine
            {
                RawText = string.Join(' ', units.Select(u => u.Text)), Units = units,
                StartTime = line.StartTime, EndTime = line.EndTime, SingEndTime = line.SingEndTime,
                SealGraceMs = line.SealGraceMs, Estimated = line.Estimated,
            };
            if (!forPace)
            {
                line_typability.Add(result, new LineTypability(
                    typDef.ToString().Trim(),
                    typLit.ToString().Trim(),
                    TypabilityMode.JapaneseContinuous,
                    typDefWords.ToString().Trim(),
                    typLitWords.ToString().Trim()));
            }
            return result;
        }

        // One key's subdivision: after the key before it, and leaving room for the keys still to come.
        // Keys bunched against the word's end make those two limits meet, and rounding can then put the
        // lower one a hair above the upper one, which Math.Clamp throws on. The lower one wins.
        internal static double inputBoundary(double target, double previous, double end, int remaining)
        {
            double lowest = previous + 0.000001;
            return Math.Clamp(target, lowest, Math.Max(lowest, end - remaining * 0.000001));
        }

        // A fixed native-layout baseline, independent of the player's active OS layout. Cyrillic
        // letters and direct national-layout accents are native keys. ë accepts plain e in gameplay, so has no composition cost.
        internal static int CompositionInputs(char c, string? language = null)
        {
            if (Typeability.ToPlain(c) <= 127 || c is 'ë' or 'Ë'
                || PolyglotRatingSupport.IsNativeLetter(c, language)
                || !char.IsLetter(c) && !Typeability.IsPolyglotPunctuation(c))
                return 0;
            string decomposed = c.ToString().Normalize(NormalizationForm.FormD);
            int marks = decomposed.Count(x => CharUnicodeInfo.GetUnicodeCategory(x) == UnicodeCategory.NonSpacingMark);
            return c is >= '\u0400' and <= '\u052f' && marks == 0 ? 0 : Math.Max(1, marks);
        }

        private static char proxy(char c, string? language)
        {
            if (c <= 127)
                return c;
            // Physical keys on the standard Russian layout, preserving one key per letter.
            const string russian = "йцукенгшщзхъфывапролджэячсмитьбюё";
            const string keys = "qwertyuiop[]asdfghjkl;'zxcvbnm,.`";
            int index = russian.IndexOf(char.ToLowerInvariant(c));
            if (index >= 0)
            {
                // Punctuation-shaped physical keys still represent LETTER cells here.
                char key = keys[index];
                key = char.IsLetter(key) ? key : 'a';
                return char.IsUpper(c) ? char.ToUpperInvariant(key) : key;
            }
            if (Typeability.IsPolyglotPunctuation(c))
            {
                char foldedMark = Typeability.FoldTypographic(c);
                return Typeability.IsPunctuation(foldedMark) && foldedMark != '-' ? foldedMark : '.';
            }
            if (!Typeability.IsPolyglotTypeCell(c))
                return '|';
            string folded = Romaniser.Romanise(c.ToString(), language).Text;
            char keyProxy = folded.FirstOrDefault(Typeability.IsTypeable, 'a');
            return char.IsUpper(c) ? char.ToUpperInvariant(keyProxy) : char.ToLowerInvariant(keyProxy);
        }

        private static bool isCyrillicLetter(char c) => c is >= '\u0400' and <= '\u052f' or >= '\ua640' and <= '\ua69f';

        // Physical ЙЦУКЕН (JCUKEN) keycap for Cyrillic letters, preserving right-hand keys ([ ] ; ' , . `)
        // so biomechanical typability measures actual finger, hand, row, and SFB load.
        private static bool tryCyrillicPhysicalKey(char c, out char physicalKey)
        {
            char lc = char.ToLowerInvariant(c);
            const string jcuken = "йцукенгшщзхъфывапролджэячсмитьбюё";
            const string keys   = "qwertyuiop[]asdfghjkl;'zxcvbnm,.`";
            int idx = jcuken.IndexOf(lc);

            if (idx >= 0)
            {
                physicalKey = keys[idx];
                return true;
            }

            // Ukrainian, Belarusian, Serbian, Macedonian, Kazakh, Mongolian Cyrillic letters on standard layouts.
            physicalKey = lc switch
            {
                'і' or 'ѕ' => 's',
                'ї' or 'ђ' => ']',
                'є' or 'ћ' or 'ќ' => '\'',
                'ґ' => '\\',
                'ў' => 'o',
                'ј' => 'j',
                'љ' => 'q',
                'њ' => 'w',
                'џ' => 'x',
                'ѓ' => '[',
                'ә' => 'f',
                'ғ' => 'g',
                'қ' => 'r',
                'ң' => 'y',
                'ө' => 'j',
                'ұ' or 'ү' => 'e',
                'һ' => 'h',
                _ => '\0',
            };

            return physicalKey != '\0';
        }

        private static char shiftedPhysicalKey(char key) => key switch
        {
            '[' => '{', ']' => '}', ';' => ':', '\'' => '"', ',' => '<', '.' => '>', '`' => '~', '\\' => '|',
            _ => char.ToUpperInvariant(key),
        };

        private static void appendCyrillicTypability(char c, string? language, StringBuilder typDef, StringBuilder origDef, StringBuilder typLit, StringBuilder origLit)
        {
            if (c == Typeability.FREESTYLE_MARKER)
                return;

            if (tryCyrillicPhysicalKey(c, out char phys))
            {
                typDef.Append(phys);
                origDef.Append(char.ToLowerInvariant(c));
                typLit.Append(char.IsUpper(c) ? shiftedPhysicalKey(phys) : phys);
                origLit.Append(c);
                return;
            }

            if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                typDef.Append(char.ToLowerInvariant(c));
                origDef.Append(char.ToLowerInvariant(c));
                typLit.Append(c);
                origLit.Append(c);
            }
            else if (Typeability.IsPolyglotPunctuation(c))
            {
                if (c == '-')
                {
                    if (typDef.Length > 0 && typDef[^1] != ' ')
                    {
                        typDef.Append(' ');
                        origDef.Append(' ');
                    }
                }

                char mark = Typeability.FoldTypographic(c);
                char litMark = Typeability.IsPunctuation(mark) ? Typeability.ToPlain(mark) : '.';
                typLit.Append(litMark);
                origLit.Append(litMark);
            }
            else if (Typeability.IsPolyglotTypeCell(c))
            {
                char unaccented = foldAccentedLetter(c, language);
                typDef.Append(char.ToLowerInvariant(unaccented));
                origDef.Append(char.ToLowerInvariant(unaccented));
                typLit.Append(char.IsUpper(c) ? char.ToUpperInvariant(unaccented) : char.ToLowerInvariant(unaccented));
                origLit.Append(char.IsUpper(c) ? char.ToUpperInvariant(unaccented) : char.ToLowerInvariant(unaccented));
            }
        }

        private static void appendLatinTypability(char c, string? language, StringBuilder typDef, StringBuilder typLit)
        {
            if (c == Typeability.FREESTYLE_MARKER)
                return;

            if (c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                typDef.Append(char.ToLowerInvariant(c));
                typLit.Append(c);
            }
            else if (Typeability.IsPolyglotPunctuation(c))
            {
                if (c == '-' && typDef.Length > 0 && typDef[^1] != ' ')
                    typDef.Append(' ');

                char mark = Typeability.FoldTypographic(c);
                typLit.Append(Typeability.IsPunctuation(mark) ? mark : '.');
            }
            else if (Typeability.IsPolyglotTypeCell(c))
            {
                char unaccented = foldAccentedLetter(c, language);
                typDef.Append(char.ToLowerInvariant(unaccented));
                typLit.Append(char.IsUpper(c) ? char.ToUpperInvariant(unaccented) : char.ToLowerInvariant(unaccented));
            }
        }

        // Equivalent unaccented ASCII letter for accented Latin characters (since Polyglot already
        // charges a separate composition modifier surcharge via ExtraInputs).
        private static char foldAccentedLetter(char c, string? language)
        {
            if (c <= 127)
                return c;

            string decomposed = c.ToString().Normalize(NormalizationForm.FormD);

            foreach (char d in decomposed)
            {
                if (d is >= 'a' and <= 'z' or >= 'A' and <= 'Z')
                    return char.IsUpper(c) ? char.ToUpperInvariant(d) : char.ToLowerInvariant(d);
            }

            string folded = Romaniser.Romanise(c.ToString(), language).Text;
            char baseChar = folded.FirstOrDefault(ch => ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z', 'a');
            return char.IsUpper(c) ? char.ToUpperInvariant(baseChar) : char.ToLowerInvariant(baseChar);
        }
    }
}

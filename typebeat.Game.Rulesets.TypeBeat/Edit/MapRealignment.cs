// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Import;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// Song setup's "Generate timing" with no lyrics file chosen: the auto aligner run on the map's OWN lyrics, typed
    /// words and backing vocals alike, and only the TIMES taken back. Everything else the map holds (the text, the
    /// original script, freestyle cells, splits, rests, holds, backing anchors and pieces) is the mapper's and stays.
    ///
    /// <para>The aligner reads one lyrics line per map line, stamped with the line's start, the backing words of each
    /// line written in round brackets where they are sung now (before the first typed word that starts after them),
    /// so the aligner's words come back in a known order and pair one for one with the map's.</para>
    /// </summary>
    public sealed class MapRealignment
    {
        /// <summary>The lyrics document handed to the aligner.</summary>
        public string Lyrics { get; }

        /// <summary>How many lines the last <see cref="Apply"/> gave the aligner's times.</summary>
        public int TimedLines { get; private set; }

        /// <summary>The lines this run times, in map order: the map's lines that have a typed word.</summary>
        private readonly List<(LyricLine Line, IReadOnlyList<Token> Tokens)> aligned;

        private MapRealignment(string lyrics, List<(LyricLine, IReadOnlyList<Token>)> aligned)
        {
            Lyrics = lyrics;
            this.aligned = aligned;
        }

        /// <summary>One aligner word: typed unit <see cref="Index"/>, or the backing word starting at entry <see cref="Index"/>.</summary>
        private readonly record struct Token(bool Backing, int Index, string Text);

        /// <summary>The run for <paramref name="lines"/> in map order, or null when no line has a typed word. A backing word in another script is spelled under <paramref name="language"/>.</summary>
        public static MapRealignment? From(IReadOnlyList<LyricLine> lines, string? language)
        {
            var sb = new StringBuilder();
            var aligned = new List<(LyricLine, IReadOnlyList<Token>)>();

            foreach (var line in lines)
            {
                if (line.Units.Count == 0)
                    continue;

                var tokens = tokensOf(line, language);
                var written = new StringBuilder();
                bool inBracket = false;

                foreach (var token in tokens)
                {
                    if (token.Backing != inBracket)
                    {
                        written.Append(inBracket ? ") " : written.Length > 0 ? " (" : "(");
                        inBracket = token.Backing;
                    }
                    else if (written.Length > 0)
                        written.Append(' ');

                    written.Append(token.Text);
                }

                if (inBracket)
                    written.Append(')');

                sb.Append('[').Append(stamp(line.StartTime)).Append(']').Append(written).Append('\n');
                aligned.Add((line, tokens));
            }

            return aligned.Count == 0 ? null : new MapRealignment(sb.ToString(), aligned);
        }

        /// <summary>
        /// <paramref name="current"/> (the map's lines now, which the mapper may have edited while the aligner ran) with
        /// every line this run timed and the mapper left alone given the aligner's times; null when the document does not
        /// pair with the lyrics this run wrote. A line edited, retimed, added or removed meanwhile keeps its own times.
        /// </summary>
        public IReadOnlyList<LyricLine>? Apply(string timingJson, IReadOnlyList<LyricLine> current, string? language)
        {
            try
            {
                using var doc = JsonDocument.Parse(timingJson);
                return apply(doc.RootElement, current, language);
            }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return null;
            }
        }

        private IReadOnlyList<LyricLine>? apply(JsonElement root, IReadOnlyList<LyricLine> current, string? language)
        {
            TimedLines = 0;

            var alignerLines = root.GetProperty("lines").EnumerateArray().ToList();
            double? songEnd = number(root, "song_end_ms");

            if (alignerLines.Count != aligned.Count)
                return null;

            for (int i = 0; i < aligned.Count; i++)
            {
                if (!alignerLines[i].TryGetProperty("words", out var words) || words.ValueKind != JsonValueKind.Array
                    || words.GetArrayLength() != aligned[i].Tokens.Count)
                {
                    return null;
                }
            }

            // Which current line is which timed one: the longest common run of lines with the same words, so a line
            // edited, added or removed while the aligner ran neither takes nor shifts another line's times.
            var matches = Match(current.Select(signatureOf).ToArray(), aligned.Select(a => signatureOf(a.Line)).ToArray());

            // A line timed by hand while the aligner ran keeps the mapper's times.
            for (int i = 0; i < matches.Length; i++)
            {
                if (matches[i] is int timed && !sameTimes(current[i], aligned[timed].Line))
                    matches[i] = null;
            }

            TimedLines = matches.Count(m => m != null);

            var raws = current.Select((line, i) => matches[i] is int timed
                                   ? retimed(line, aligned[timed].Tokens, alignerLines[timed], language)
                                   : rawOf(line))
                              .OrderBy(r => r.StartMs)
                              .ToList();

            return TimingJsonLoader.BuildLines(raws, songEnd);
        }

        private static List<Token> tokensOf(LyricLine line, string? language)
        {
            var typed = line.Units.Select((u, i) => new Token(false, i, wordFor(u.Text, language))).ToList();
            var tokens = new List<Token>(typed);

            var backing = line.BackingVocals;

            for (int head = 0; head < backing.Count; head = BackingVocals.RunEnd(backing, head) + 1)
            {
                string text = string.Concat(backing.Skip(head).Take(BackingVocals.RunEnd(backing, head) - head + 1).Select(w => w.Text));
                var token = new Token(true, head, wordFor(text, language));

                // Before the first typed word that starts after it, behind the backing words already placed there.
                int at = line.Units.Count;

                for (int u = 0; u < line.Units.Count; u++)
                {
                    if (line.Units[u].StartTime > backing[head].StartTime)
                    {
                        at = u;
                        break;
                    }
                }

                int position = tokens.FindIndex(t => !t.Backing && t.Index == at);
                tokens.Insert(position < 0 ? tokens.Count : position, token);
            }

            return tokens;
        }

        /// <summary>
        /// One word as the aligner reads it: spelled in ASCII (a backing word may be in any script), with no character
        /// the lyrics format gives a meaning to (brackets are backing vocals, '|' a split, '&lt;' a word stamp) and no
        /// whitespace. Freestyle letters stay, so that they get a time when the document comes back (see
        /// <see cref="TimingJsonPostProcess.PlaceUntimedWords"/>). A word with nothing left is a dash, which the aligner
        /// keeps as an untimed word.
        /// </summary>
        private static string wordFor(string text, string? language)
        {
            string spelled = Typeability.Normalize(LyricOriginals.RomaniseWord(text, language, keepMarkers: true).Text, keepFreestyleMarkers: true);
            var sb = new StringBuilder(spelled.Length);

            foreach (char c in spelled)
            {
                if (!char.IsWhiteSpace(c) && "()[]<>|".IndexOf(c) < 0 && !Typeability.IsStandIn(c))
                    sb.Append(c);
            }

            return sb.Length > 0 ? sb.ToString() : "-";
        }

        private static string signatureOf(LyricLine line)
            => line.RawText + "\u0001" + BackingVocals.SpellOut(line.BackingVocals) + "\u0001" + line.Units.Count.ToString(CultureInfo.InvariantCulture);

        /// <summary>Whether two lines with the same words are timed the same, but for the rounding of a line stored and read back (undo does that).</summary>
        private static bool sameTimes(LyricLine a, LyricLine b)
        {
            var before = timesOf(a).ToArray();
            var after = timesOf(b).ToArray();

            return before.Length == after.Length && before.Zip(after).All(t => Math.Abs(t.First - t.Second) <= 1);
        }

        /// <summary>The times a mapper can set on the line. The words of a line nobody timed word by word only follow from its two ends.</summary>
        private static IEnumerable<double> timesOf(LyricLine line)
        {
            yield return line.StartTime;

            if (!wordTimed(line))
                yield return line.SingEndTime;
            else
            {
                foreach (var unit in line.Units)
                {
                    yield return unit.StartTime;
                    yield return unit.EndTime;

                    foreach (double boundary in unit.SyllableBoundaries)
                        yield return boundary;

                    foreach (var pause in unit.Pauses)
                    {
                        yield return pause.StartTime;
                        yield return pause.EndTime;
                    }

                    foreach (var hold in unit.Objects.Holds)
                    {
                        yield return hold.StartTime;
                        yield return hold.EndTime;
                    }
                }
            }

            foreach (var backing in line.BackingVocals)
            {
                yield return backing.StartTime;
                yield return backing.EndTime;
            }
        }

        private static bool wordTimed(LyricLine line)
            => line.UnromanisedWords.Count > 0 || line.Units.Any(u => u.Source == TimingSource.Explicit || u.Pauses.Count > 0 || !u.Objects.IsEmpty);

        private static string stamp(double ms)
        {
            ms = Math.Max(0, Math.Round(ms / 10) * 10);
            int minutes = (int)(ms / 60000);
            return string.Create(CultureInfo.InvariantCulture, $"{minutes:00}:{(ms - minutes * 60000) / 1000:00.00}");
        }

        /// <summary>For each current signature, the index of the timed line it is, by the longest common subsequence.</summary>
        internal static int?[] Match(string[] current, string[] timed)
        {
            int[,] lengths = new int[current.Length + 1, timed.Length + 1];

            for (int i = current.Length - 1; i >= 0; i--)
            {
                for (int j = timed.Length - 1; j >= 0; j--)
                {
                    lengths[i, j] = current[i] == timed[j]
                        ? lengths[i + 1, j + 1] + 1
                        : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
                }
            }

            var result = new int?[current.Length];

            for (int i = 0, j = 0; i < current.Length && j < timed.Length;)
            {
                if (current[i] == timed[j])
                    result[i++] = j++;
                else if (lengths[i + 1, j] >= lengths[i, j + 1])
                    i++;
                else
                    j++;
            }

            return result;
        }

        /// <summary><paramref name="line"/> on the aligner's times: each word and backing word moved to its own, what it holds inside scaled with it.</summary>
        private static TimingJsonLoader.RawLine retimed(LyricLine line, IReadOnlyList<Token> tokens, JsonElement alignerLine, string? language)
        {
            var words = alignerLine.GetProperty("words").EnumerateArray().ToArray();
            var spans = new (double Start, double End)[line.Units.Count];
            var wordNodes = new JsonElement[line.Units.Count];
            double[] scores = new double[line.Units.Count];
            var backingSpans = new Dictionary<int, (double Start, double End)>();

            for (int i = 0; i < tokens.Count; i++)
            {
                double start = number(words[i], "start_ms") ?? line.StartTime;
                var span = (start, Math.Max(start, number(words[i], "end_ms") ?? start));

                if (tokens[i].Backing)
                    backingSpans[tokens[i].Index] = span;
                else
                {
                    spans[tokens[i].Index] = span;
                    wordNodes[tokens[i].Index] = words[i];
                    scores[tokens[i].Index] = Math.Clamp(number(words[i], "score") ?? 1, 0, 1);
                }
            }

            double lineStart = number(alignerLine, "start_ms") ?? spans[0].Start;
            double lineEnd = Math.Max(lineStart, number(alignerLine, "end_ms") ?? spans[^1].End);
            bool estimated = alignerLine.TryGetProperty("estimated", out var est) && est.ValueKind == JsonValueKind.True;

            var units = new List<(TimedUnit Unit, double Score)>();

            for (int u = 0; u < line.Units.Count; u++)
            {
                var unit = line.Units[u];
                var (start, end) = spans[u];

                units.Add((unit.Source == TimingSource.Interpolated
                    ? firstTimed(unit, start, end, wordNodes[u], language)
                    : scaled(unit, start, end), scores[u]));
            }

            return rawOf(line, units, lineStart, lineEnd, estimated, retimedBacking(line.BackingVocals, backingSpans), retimedUnromanised(line, units.Select(x => x.Unit).ToList(), lineStart));
        }

        /// <summary>A word the map has timed: its cuts, rests and holds scaled from its old span into the new one.</summary>
        private static TimedUnit scaled(TimedUnit unit, double start, double end)
        {
            double oldStart = unit.StartTime, oldEnd = unit.EndTime;
            double factor = oldEnd > oldStart ? (end - start) / (oldEnd - oldStart) : 0;
            double map(double t) => start + (t - oldStart) * factor;

            return new TimedUnit
            {
                Text = unit.Text,
                Original = unit.Original,
                OriginalSplits = unit.OriginalSplits,
                StartTime = start,
                EndTime = end,
                Source = TimingSource.Explicit,
                Confidence = unit.Confidence,
                SyllableBoundaries = unit.SyllableBoundaries.Select(map).ToArray(),
                SyllableSplits = unit.SyllableSplits,
                Pauses = unit.Pauses.Select(p => new WordPause(map(p.StartTime), map(p.EndTime), p.SplitChar)).ToArray(),
                Objects = unit.Objects.Retimed(oldStart, oldEnd, start, end),
            };
        }

        /// <summary>
        /// A word nobody has timed yet (a line-timed map, a line typed in the editor): it takes the aligner's syllables, as
        /// an import would, when the aligner read the same word, else the import's own subdivision of it.
        /// </summary>
        private static TimedUnit firstTimed(TimedUnit unit, double start, double end, JsonElement word, string? language)
        {
            var boundaries = new List<double>();
            var splits = new List<int>();

            bool sameWord = word.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String && text.GetString() == unit.Text;

            if (sameWord && word.TryGetProperty("syllables", out var syllables) && syllables.ValueKind == JsonValueKind.Array)
            {
                foreach (var syllable in syllables.EnumerateArray())
                {
                    if (number(syllable, "start_ms") is double at && at > start && at < end)
                        boundaries.Add(at);
                }

                if (word.TryGetProperty("split_chars", out var chars) && chars.ValueKind == JsonValueKind.Array)
                    splits.AddRange(chars.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Number).Select(c => c.GetInt32()));
            }

            var timed = new TimedUnit
            {
                Text = unit.Text,
                Original = unit.Original,
                OriginalSplits = unit.OriginalSplits,
                StartTime = start,
                EndTime = end,
                Source = TimingSource.Explicit,
                Confidence = unit.Confidence,
                SyllableBoundaries = boundaries.Distinct().OrderBy(b => b).ToArray(),
                SyllableSplits = splits.Count == boundaries.Count && Gameplay.SyllableSegments.IsAuthoredValid(unit.Text, splits.Count + 1, splits)
                    ? splits.ToArray()
                    : Array.Empty<int>(),
                Objects = unit.Objects.Retimed(unit.StartTime, unit.EndTime, start, end),
            };

            return timed.SyllableBoundaries.Count > 0 ? timed : ImportSyllables.Apply(timed, language);
        }

        /// <summary>Each backing word moved to its aligner time, the pieces of a subdivided one scaled with it; anchors are positions and stay.</summary>
        private static List<BackingVocal> retimedBacking(IReadOnlyList<BackingVocal> backing, Dictionary<int, (double Start, double End)> spans)
        {
            var result = new List<BackingVocal>(backing.Count);

            for (int head = 0; head < backing.Count; head = BackingVocals.RunEnd(backing, head) + 1)
            {
                int tail = BackingVocals.RunEnd(backing, head);
                double oldStart = backing[head].StartTime, oldEnd = backing[tail].EndTime;
                var (start, end) = spans.TryGetValue(head, out var span) ? span : (oldStart, oldEnd);
                double factor = oldEnd > oldStart ? (end - start) / (oldEnd - oldStart) : 0;
                double map(double t) => start + (t - oldStart) * factor;

                for (int i = head; i <= tail; i++)
                    result.Add(backing[i] with { StartTime = map(backing[i].StartTime), EndTime = i == tail ? end : map(backing[i].EndTime) });
            }

            return result;
        }

        /// <summary>A word with no romanisation has no aligner word: it sits where it did, from the end of the word before it.</summary>
        private static List<UnromanisedWord> retimedUnromanised(LyricLine line, List<TimedUnit> units, double lineStart)
            => line.UnromanisedWords.Select(w =>
            {
                double start = w.Position > 0 && w.Position <= units.Count ? units[w.Position - 1].EndTime : lineStart;
                return w with { StartTime = start, EndTime = start + Math.Max(0, w.EndTime - w.StartTime) };
            }).ToList();

        /// <summary>
        /// A line this run does not time, as it is. A line nobody has timed word by word stays that way: its words are
        /// spread over it again, as the loader spreads a line-timed map.
        /// </summary>
        private static TimingJsonLoader.RawLine rawOf(LyricLine line)
            => rawOf(line, line.Units.Select(u => (u, u.Confidence)).ToList(), line.StartTime, line.SingEndTime, line.Estimated,
                line.BackingVocals.ToList(), line.UnromanisedWords.ToList(), line.SealGraceMs > 0 ? line.SealGraceMs : null,
                wordTimed: wordTimed(line));

        /// <summary>A line as the stored map reads it back, so the result is built exactly as a loaded map is.</summary>
        private static TimingJsonLoader.RawLine rawOf(LyricLine line, List<(TimedUnit Unit, double Score)> units, double start, double end, bool estimated,
                                                     List<BackingVocal> backing, List<UnromanisedWord> unromanised, double? sealGrace = null,
                                                     bool wordTimed = true)
        {
            var words = new List<(string Text, double Start, double End, double Score, List<double> Syllables)>();
            var splits = new List<List<int>>();
            var pauses = new List<List<(double Start, double End, int Split)>>();
            var originals = new List<string?>();
            var originalSplits = new List<List<OriginalLyricSplit>>();
            var objects = new List<WordObjects>();

            for (int u = 0; u <= units.Count; u++)
            {
                foreach (var pending in unromanised.Where(w => Math.Min(w.Position, units.Count) == u))
                {
                    words.Add((string.Empty, pending.StartTime, pending.EndTime, 1, new List<double>()));
                    splits.Add(new List<int>());
                    pauses.Add(new List<(double, double, int)>());
                    originals.Add(pending.Original);
                    originalSplits.Add(new List<OriginalLyricSplit>());
                    objects.Add(WordObjects.None);
                }

                if (u == units.Count)
                    break;

                var (unit, score) = units[u];
                words.Add((unit.Text, unit.StartTime, unit.EndTime, score, unit.SyllableBoundaries.ToList()));
                splits.Add(unit.SyllableSplits.ToList());
                pauses.Add(unit.Pauses.Select(p => (p.StartTime, p.EndTime, p.SplitChar)).ToList());
                originals.Add(unit.Original);
                originalSplits.Add(unit.OriginalSplits.ToList());
                objects.Add(unit.Objects);
            }

            if (!wordTimed)
                return new TimingJsonLoader.RawLine(line.RawText, start, end, estimated, new List<(string, double, double, double, List<double>)>(), sealGrace,
                    Original: line.Original, BackingVocals: backing.Count > 0 ? backing : null);

            return new TimingJsonLoader.RawLine(line.RawText, start, end, estimated, words, sealGrace,
                splits.Exists(s => s.Count > 0) ? splits : null,
                pauses.Exists(p => p.Count > 0) ? pauses : null,
                line.Original,
                originals.Exists(o => o != null) ? originals : null,
                originalSplits.Exists(o => o.Count > 0) ? originalSplits : null,
                backing.Count > 0 ? backing : null,
                objects.Exists(o => !o.IsEmpty) ? objects : null);
        }

        private static double? number(JsonElement element, string key)
            => element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double d) && double.IsFinite(d) ? d : null;
    }
}

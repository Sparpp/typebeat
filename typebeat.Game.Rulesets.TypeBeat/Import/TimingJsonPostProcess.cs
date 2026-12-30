// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using osu.Framework.Logging;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.Import
{
    /// <summary>
    /// The passes an imported timing.json goes through after the aligner (local or server) wrote it
    /// and before it is stored: freestyle flags, romanisation with the original text, and the
    /// import-side backing-vocal strip. Each returns its input verbatim when it has nothing to do.
    /// </summary>
    public static class TimingJsonPostProcess
    {
        /// <summary>
        /// The passes an import runs over the aligner's answer before it cuts the syllables, in their order.
        /// <paramref name="sent"/> is the lyrics the aligner was given, when some of them were romanised for it.
        /// </summary>
        public static string AfterAligner(string timingJson, string? language, AlignerLyrics? sent = null)
            => RomaniseLines(PlaceUntimedWords(FlagFreestyleLines(timingJson)), language, sent);

        /// <summary>
        /// Marks every line of an ALIGNER-produced timing.json whose text carries a '&amp;' with
        /// <c>"freestyle": true</c> (backlog 202). The aligner passes the mapper's markers through
        /// in the line text but knows nothing about the flag, and without it the decoder reads the
        /// ampersand as ordinary lyric punctuation and strips it. A document with no ampersand
        /// anywhere is returned VERBATIM, so nothing an aligner has ever produced before moves.
        /// Any parse problem also returns the input unchanged: this is a polish pass, not a gate.
        /// Any other failure does the same but is logged as an error.
        /// </summary>
        public static string FlagFreestyleLines(string timingJson)
        {
            // The writer used here spells the marker \u0026.
            if (string.IsNullOrEmpty(timingJson) || (!timingJson.Contains(Typeability.FREESTYLE_MARKER) && !timingJson.Contains(@"\u0026", StringComparison.Ordinal)))
                return timingJson;

            try
            {
                if (JsonNode.Parse(timingJson) is not JsonObject root
                    || root["lines"] is not JsonArray lines)
                {
                    return timingJson;
                }

                bool changed = false;

                foreach (JsonNode? node in lines)
                {
                    if (node is not JsonObject line || line["freestyle"] != null)
                        continue;

                    if (line["text"]?.GetValue<string>() is not string text || text.IndexOf(Typeability.FREESTYLE_MARKER) < 0)
                        continue;

                    line["freestyle"] = true;
                    changed = true;
                }

                return changed ? root.ToJsonString() : timingJson;
            }
            catch (JsonException)
            {
                return timingJson;
            }
            catch (Exception e)
            {
                Logger.Error(e, "Flagging freestyle lines in the aligner's timing failed; the lines keep their raw text");
                return timingJson;
            }
        }

        /// <summary>
        /// Gives a time to every word the ALIGNER could not hear in its a-z alphabet and left <c>"untimed"</c> (a character
        /// <see cref="AlignerLyrics"/> has no reading for, a freestyle "&amp;&amp;&amp;"). It writes such a word as one point at the end of the word
        /// before it, and a line of nothing else at 0 ms, where the line before that one had no time to be typed in.
        ///
        /// <para>A line starts at its own stamp (<c>ref_ms</c>) where that falls between its timed neighbours. The words
        /// up to the next known time share the room by their letters, each no longer than the vocal-density allowance;
        /// those ahead of a timed word of their own line, or of the first known time of the song, end where it starts.
        /// Where the aligner stretched the word before them over the room, they share that word's span with it. A line
        /// with no timed word becomes <c>"estimated"</c>. A document where nothing has to be placed is returned VERBATIM, and so is one that fails
        /// to parse (any other failure too, logged as an error).</para>
        /// </summary>
        public static string PlaceUntimedWords(string timingJson)
        {
            if (string.IsNullOrEmpty(timingJson) || !timingJson.Contains("\"untimed\"", StringComparison.Ordinal))
                return timingJson;

            try
            {
                if (JsonNode.Parse(timingJson) is not JsonObject root || root["lines"] is not JsonArray lines)
                    return timingJson;

                var words = new List<AlignedWord>();

                foreach (JsonNode? node in lines)
                {
                    if (node is not JsonObject line || line["words"] is not JsonArray array)
                        continue;

                    var ofLine = array.OfType<JsonObject>().Select(w => new AlignedWord(line, w)).ToList();

                    // A line with nothing to sing in it ("...") stays where it is: the loader drops it.
                    if (ofLine.Any(w => w.Timed || w.Letters > 0))
                        words.AddRange(ofLine);
                }

                var moved = new HashSet<JsonObject>();

                for (int i = 0; i < words.Count;)
                {
                    if (words[i].Timed)
                    {
                        i++;
                        continue;
                    }

                    int next = i;

                    while (next < words.Count && !words[next].Timed)
                        next++;

                    if (words.Skip(i).Take(next - i).Any(w => w.Letters > 0))
                    {
                        double songEnd = readMs(root["song_end_ms"], out double end) ? end : double.PositiveInfinity;
                        placeRun(words, i, next, songEnd, moved);
                    }

                    i = next;
                }

                if (moved.Count == 0)
                    return timingJson;

                foreach (JsonObject line in moved)
                {
                    var sung = words.Where(w => w.Line == line && (w.Timed || w.Letters > 0)).ToList();
                    line["start_ms"] = sung[0].Start;
                    line["end_ms"] = sung.Max(w => w.End);

                    if (!sung.Any(w => w.Timed))
                        line["estimated"] = true;
                }

                return root.ToJsonString();
            }
            catch (JsonException)
            {
                return timingJson;
            }
            catch (Exception e)
            {
                Logger.Error(e, "Placing the words the aligner left untimed failed; they keep its times");
                return timingJson;
            }
        }

        /// <summary>One word of an aligner document, written through to its node.</summary>
        private sealed class AlignedWord
        {
            public readonly JsonObject Line;
            public readonly bool Timed;

            /// <summary>The letters it takes room for: 0 for a word with nothing to type or romanise (a dash, a music note).</summary>
            public readonly int Letters;

            private readonly JsonObject node;

            public AlignedWord(JsonObject line, JsonObject word)
            {
                Line = line;
                node = word;
                Timed = !(word["untimed"] is JsonValue flag && flag.TryGetValue(out bool untimed) && untimed);

                string text = word["text"] is JsonValue value && value.TryGetValue(out string? t) ? t ?? string.Empty : string.Empty;

                Letters = LyricOriginals.CarriesOriginal(text)
                    ? StringInfo.ParseCombiningCharacters(text).Length
                    : Typeability.TypeableCount(SplitMarkers.Strip(Typeability.Normalize(text, keepFreestyleMarkers: true, keepSplitMarkers: true)).Text);
            }

            public double Start => readMs(node["start_ms"], out double ms) ? ms : 0;
            public double End => readMs(node["end_ms"], out double ms) ? ms : Start;

            public void Place(double start, double end)
            {
                node["start_ms"] = Math.Round(start);
                node["end_ms"] = Math.Round(end);
            }
        }

        /// <summary>The least room a letter is given before the word ahead of it has to share its own span.</summary>
        private const double min_ms_per_untimed_letter = 100;

        /// <summary>
        /// Places the untimed words <paramref name="from"/> to <paramref name="to"/> (exclusive) between the timed words
        /// around them (see <see cref="PlaceUntimedWords"/>), adding every line it changes to <paramref name="moved"/>.
        /// </summary>
        private static void placeRun(List<AlignedWord> words, int from, int to, double songEnd, HashSet<JsonObject> moved)
        {
            AlignedWord? before = from > 0 ? words[from - 1] : null;
            AlignedWord? after = to < words.Count ? words[to] : null;

            double floor = before?.Start ?? 0;
            double limit = Math.Max(floor, after?.Start ?? songEnd);

            // The run in parts, each opened by a line whose own stamp fits: past the one before it, ahead of the next timed word.
            var parts = new List<(int Index, double? Stamp)>();

            for (int i = from; i < to; i++)
            {
                double? stamp = stampOf(words, i) is double ms && ms > (parts.Count > 0 ? parts[^1].Stamp ?? floor : floor) && ms < limit ? ms : null;

                if (i == from || stamp != null)
                    parts.Add((i, stamp));
            }

            for (int p = 0; p < parts.Count; p++)
            {
                var (first, stamp) = parts[p];
                int last = p + 1 < parts.Count ? parts[p + 1].Index : to;
                double until = p + 1 < parts.Count ? parts[p + 1].Stamp!.Value : limit;
                int letters = words.Skip(first).Take(last - first).Sum(w => w.Letters);
                double at = stamp ?? Math.Min(before?.End ?? 0, until);

                if (p == 0 && before != null)
                {
                    // Too little room: the aligner stretched the word before over what these words sing.
                    if (stamp == null && until - at < min_ms_per_untimed_letter * letters)
                        at = Math.Min(at, before.Start + (until - before.Start) * before.Letters / Math.Max(1, before.Letters + letters));

                    if (before.End > at)
                    {
                        before.Place(before.Start, at);
                        moved.Add(before.Line);
                    }
                }

                double each = letters == 0 ? 0 : Math.Min(LrcParser.MAX_MS_PER_TYPEABLE_CHAR, (until - at) / letters);

                // Nothing is known before them: they lead up to the first known time, not away from the start of the audio.
                if (p == 0 && before == null && stamp == null && (after != null || p + 1 < parts.Count))
                    at = until - each * letters;

                for (int i = first; i < last; i++)
                {
                    // The words that open the next timed word's line lead up to it.
                    if (words[i].Line == after?.Line && (i > first || stamp == null) && (i == 0 || words[i - 1].Line != after.Line))
                        at = Math.Max(at, until - each * letters);

                    double end = at + each * words[i].Letters;
                    words[i].Place(at, end);
                    moved.Add(words[i].Line);
                    letters -= words[i].Letters;
                    at = end;
                }
            }
        }

        /// <summary>The stamp the lyrics gave the line that word <paramref name="index"/> opens, or null.</summary>
        private static double? stampOf(List<AlignedWord> words, int index)
            => (index == 0 || words[index - 1].Line != words[index].Line) && readMs(words[index].Line["ref_ms"], out double ms) ? ms : null;

        /// <summary>
        /// The timing.json as it is stored in a map, whose files are uploaded with it. The aligner's note on a failed
        /// pass ("failed: Type: message") names files by full path, the OS user name included: only "failed: Type" is kept.
        /// </summary>
        public static string DropLocalDetail(string timingJson)
            => Regex.Replace(timingJson, @"(""evidence_note"":\s*""failed:[^:""\\]*)(?:[^""\\]|\\.)*", "$1");

        /// <summary>
        /// THE ORIGINAL TEXT for an ALIGNER-produced timing.json (backlog 330): every line (and word)
        /// whose text needs romanising gets the romanisation as its <c>text</c> and the source as its
        /// <c>original</c>, instead of reaching the decode raw and being deleted there. The LRC and
        /// TTML paths romanise as they parse (<see cref="LrcParser.Parse(string, string?)"/>,
        /// <see cref="TtmlParser.TryParseRaw"/>); this is the same rule for the one document that
        /// arrives already written.
        ///
        /// <para>With words[], a line whose source tokens match its words one for one pairs them
        /// (the line text is authoritative for spelling, as the decode's pairing is), and otherwise
        /// each word is romanised from its own text; the line's text is then the romanised words
        /// joined, so the pairing still holds. A word the romaniser cannot spell is written with an
        /// empty text beside its original and its syllables dropped. A word whose syllables spell
        /// its source exactly carries its cuts into the romanisation through the romaniser's units
        /// (see <see cref="LyricOriginals.RomanisedWord.MapSplits"/>), merging the syllables whose
        /// cut does not carry. Without words[] the line is romanised as a whole and an unspellable
        /// word survives only in the line's original. A document with nothing to romanise is
        /// returned VERBATIM, and any parse problem returns the input unchanged (any other failure
        /// too, logged as an error).</para>
        ///
        /// <para>A word with nothing to type or romanise (a lone music note, a heart) leaves words[] on every line,
        /// romanised or not: the line text loses it on decode, and one entry too many there costs the whole line its
        /// aligned times.</para>
        ///
        /// <para>A line that <paramref name="sent"/> romanised for the aligner gets its original text back beside the
        /// words and the times the aligner found for them.</para>
        /// </summary>
        public static string RomaniseLines(string timingJson, string? language, AlignerLyrics? sent = null)
        {
            if (string.IsNullOrEmpty(timingJson))
                return timingJson;

            try
            {
                if (JsonNode.Parse(timingJson) is not JsonObject root || root["lines"] is not JsonArray lines)
                    return timingJson;

                bool changed = false;
                int nextSent = 0;

                foreach (JsonNode? node in lines)
                {
                    if (node is not JsonObject line || line["text"] is not JsonValue textValue || !textValue.TryGetValue(out string? text))
                        continue;

                    var words = line["words"] as JsonArray;

                    bool needs(string? s) => LyricOriginals.CarriesOriginal(s) || Romaniser.NeedsRomanising(s, language);

                    bool freestyle = line["freestyle"] is JsonValue flag && flag.TryGetValue(out bool on) && on;

                    var given = words != null && words.All(w => w is JsonObject) ? sent?.Take(text, words.Count, ref nextSent) : null;

                    if (given == null && !needs(text) && (words == null || !words.OfType<JsonObject>().Any(w => w["text"] is JsonValue v && v.TryGetValue(out string? t) && needs(t))))
                    {
                        if (words != null && dropEmptyWords(line, text, words, freestyle))
                            changed = true;

                        continue;
                    }

                    changed = true;
                    string[] sourceTokens = LyricOriginals.CollapseWhitespace(text).Split(' ');

                    if (words == null || words.Count == 0)
                    {
                        var romanisedLine = LyricOriginals.RomaniseLine(text, language);
                        line["text"] = romanisedLine.Text;

                        if (romanisedLine.Original != null)
                            setAfterText(line, romanisedLine.Original);

                        // Keep each original syllable even if the aligner only returned a line interval.
                        if (romanisedLine.Words.Any(w => !w.Flagged && ChineseImport.IsSyllable(w.Original, language))
                            && readMs(line["start_ms"], out double from) && readMs(line["end_ms"], out double to) && to > from)
                        {
                            var tokens = romanisedLine.Words.Where(w => w.Flagged || w.Text.Length > 0).ToArray();
                            var (units, pending) = LrcParser.InterpolateWords(tokens.Select(w => (w.Text, w.Flagged, w.Source, w.Original)).ToList(), from, to);
                            var entries = new JsonArray();
                            int u = 0, p = 0;
                            foreach (var token in tokens)
                            {
                                double start = token.Flagged ? pending[p].StartTime : units[u].StartTime;
                                double end = token.Flagged ? pending[p++].EndTime : units[u++].EndTime;
                                var entry = new JsonObject { ["text"] = token.Text, ["start_ms"] = start, ["end_ms"] = end };
                                if (token.Original != null)
                                    entry["original"] = token.Original;
                                entries.Add(entry);
                            }

                            line["words"] = entries;
                        }

                        continue;
                    }

                    bool byLineTokens = given == null && words.Count == sourceTokens.Length;
                    var expanded = new List<JsonObject>();
                    var following = new List<string?>();

                    for (int i = 0; i < words.Count; i++)
                    {
                        if (words[i] is not JsonObject sourceWord)
                            continue;

                        string source = byLineTokens
                            ? sourceTokens[i]
                            : sourceWord["text"] is JsonValue value && value.TryGetValue(out string? raw) ? raw ?? string.Empty : string.Empty;

                        var parts = given != null ? new[] { (JsonObject)sourceWord.DeepClone() } : splitTimedWord(sourceWord, source, language);

                        for (int p = 0; p < parts.Count; p++)
                        {
                            expanded.Add(parts[p]);
                            following.Add(p + 1 < parts.Count ? parts[p + 1]["text"]!.GetValue<string>() : null);
                        }
                    }

                    var kept = new JsonArray();
                    line["words"] = kept;
                    var typed = new List<string>();
                    bool anyFlagged = false;

                    var chinese = ChineseImport.ForLine(language, expanded.Select(w => w["text"]!.GetValue<string>()));
                    for (int i = 0; i < expanded.Count; i++)
                    {
                        var word = expanded[i];
                        string source = word["text"] is JsonValue wv && wv.TryGetValue(out string? wt) ? wt ?? string.Empty : string.Empty;

                        // A word that needs no romanising keeps its authoring marks, the ampersands only on a freestyle line.
                        var romanised = given?.Words[i].Romanised ?? ChineseImport.Read(chinese, source, following[i], language, keepMarkers: true);
                        string spelled = freestyle ? romanised.Text : romanised.Text.Replace(Typeability.FREESTYLE_MARKER.ToString(), string.Empty);

                        if (romanised.Flagged)
                        {
                            anyFlagged = true;
                            word["text"] = string.Empty;
                            setAfterText(word, romanised.Original);
                            word.Remove("syllables");
                            word.Remove("split_chars");
                            kept.Add(word);
                            continue;
                        }

                        if (holdsNothing(spelled) && word["original"] == null)
                            continue;

                        kept.Add(word);
                        word["text"] = spelled;

                        if (romanised.Original != null)
                            setAfterText(word, romanised.Original);

                        if (given?.Words[i].Respelled == true)
                            matchSyllables(word, given.Words[i], language);

                        // A word that stays as it was written keeps its syllables as they are.
                        else if (spelled != source)
                            carrySyllables(word, romanised);

                        if (spelled.Length > 0)
                            typed.Add(spelled);
                    }

                    line["text"] = string.Join(' ', typed);

                    string collapsed = given?.Source ?? LyricOriginals.CollapseWhitespace(text);

                    if ((anyFlagged || LyricOriginals.CarriesOriginal(collapsed)) && collapsed != string.Join(' ', typed))
                        setAfterText(line, collapsed);
                }

                return changed ? root.ToJsonString() : timingJson;
            }
            catch (JsonException)
            {
                return timingJson;
            }
            catch (Exception e)
            {
                Logger.Error(e, "Romanising the aligner's timing failed; the lines keep their raw text");
                return timingJson;
            }
        }

        /// <summary>
        /// Takes the words with nothing to type out of a line that needs no romanising, and out of its text where the
        /// two pair. A line of nothing else is left for the loader to drop. False when it has no such word.
        /// </summary>
        private static bool dropEmptyWords(JsonObject line, string text, JsonArray words, bool freestyle)
        {
            bool isEmpty(JsonNode? node)
                => node is JsonObject word && word["original"] == null && word["text"] is JsonValue value && value.TryGetValue(out string? source)
                   && holdsNothing(Typeability.Normalize(source ?? string.Empty, keepFreestyleMarkers: freestyle, keepSplitMarkers: true));

            if (!words.Any(isEmpty) || words.All(isEmpty))
                return false;

            string[] tokens = LyricOriginals.CollapseWhitespace(text).Split(' ');

            if (tokens.Length == words.Count)
                line["text"] = string.Join(' ', tokens.Where((_, i) => !isEmpty(words[i])));

            line["words"] = new JsonArray(words.Where(w => !isEmpty(w)).Select(w => w?.DeepClone()).ToArray());
            return true;
        }

        /// <summary>Whether a normalized word is stored as nothing at all (pipes are authoring marks, not text).</summary>
        private static bool holdsNothing(string normalized) => normalized.Trim(Typeability.SPLIT_MARKER).Length == 0;

        /// <summary>
        /// A timed Japanese phrase may arrive as one aligner word with its pieces listed as
        /// syllables. Move dictionary word boundaries into words[] before romanisation. Existing
        /// syllable times are retained inside each new word; a boundary inside a timed piece is
        /// interpolated across that piece.
        /// </summary>
        private static IReadOnlyList<JsonObject> splitTimedWord(JsonObject word, string source, string? language)
        {
            IReadOnlyList<string> parts = ChineseImport.Words(source, language);

            if (parts.Count == 1)
            {
                var unchanged = (JsonObject)word.DeepClone();
                unchanged["text"] = source;
                return new[] { unchanged };
            }

            if (!readMs(word["start_ms"], out double wordStart) || !readMs(word["end_ms"], out double wordEnd) || wordEnd <= wordStart)
            {
                var unchanged = (JsonObject)word.DeepClone();
                unchanged["text"] = source;
                return new[] { unchanged };
            }

            var syllables = new List<(string Text, double Start, double End)>();

            if (word["syllables"] is JsonArray authored)
            {
                foreach (JsonNode? node in authored)
                {
                    if (node is not JsonObject syllable || syllable["text"] is not JsonValue value
                        || !value.TryGetValue(out string? text) || text == null
                        || !readMs(syllable["start_ms"], out double start)
                        || !readMs(syllable["end_ms"], out double end))
                    {
                        syllables.Clear();
                        break;
                    }

                    syllables.Add((text, start, end));
                }
            }

            if (string.Concat(syllables.Select(s => s.Text)) != source)
                syllables.Clear();

            var result = new List<JsonObject>(parts.Count);
            int partStart = 0;

            foreach (string part in parts)
            {
                int partEnd = partStart + part.Length;
                var split = (JsonObject)word.DeepClone();
                split["text"] = part;
                split.Remove("original");
                split.Remove("split_chars");
                split.Remove("syllables");

                if (syllables.Count == 0)
                {
                    split["start_ms"] = wordStart + (wordEnd - wordStart) * partStart / source.Length;
                    split["end_ms"] = wordStart + (wordEnd - wordStart) * partEnd / source.Length;
                }
                else
                {
                    var pieces = new JsonArray();
                    int syllableStart = 0;

                    foreach (var syllable in syllables)
                    {
                        int syllableEnd = syllableStart + syllable.Text.Length;
                        int from = Math.Max(partStart, syllableStart);
                        int to = Math.Min(partEnd, syllableEnd);

                        if (from < to)
                        {
                            double duration = syllable.End - syllable.Start;
                            double start = syllable.Start + duration * (from - syllableStart) / syllable.Text.Length;
                            double end = syllable.Start + duration * (to - syllableStart) / syllable.Text.Length;
                            pieces.Add(new JsonObject
                            {
                                ["text"] = source.Substring(from, to - from),
                                ["start_ms"] = start,
                                ["end_ms"] = end,
                            });
                        }

                        syllableStart = syllableEnd;
                    }

                    split["start_ms"] = ((JsonObject)pieces[0]!)["start_ms"]!.DeepClone();
                    split["end_ms"] = ((JsonObject)pieces[^1]!)["end_ms"]!.DeepClone();
                    split["syllables"] = pieces;
                }

                result.Add(split);
                partStart = partEnd;
            }

            return result;
        }

        private static bool readMs(JsonNode? value, out double milliseconds)
            => double.TryParse(value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out milliseconds);

        /// <summary>
        /// Sets <c>"original"</c> on <paramref name="node"/> straight after its <c>"text"</c>, the
        /// position every writer of the format puts it in (see <see cref="LyricOriginals"/>).
        /// </summary>
        private static void setAfterText(JsonObject node, string? original)
        {
            var entries = node.Where(kv => kv.Key != "original").ToList();
            node.Clear();

            foreach (var (key, value) in entries)
            {
                node[key] = value;

                if (key == "text")
                    node["original"] = original;
            }
        }

        /// <summary>
        /// A romanised aligner word's syllables (see <see cref="RomaniseLines"/>): when the syllable
        /// texts spell the word's source exactly, the source cuts between them are carried into the
        /// romanisation as <c>split_chars</c>, a syllable whose cut does not carry merging into the
        /// one before it (its end becomes that syllable's end). Otherwise the syllables' times are
        /// left alone and the split is derived at decode, as for any word without one.
        /// </summary>
        private static void carrySyllables(JsonObject word, LyricOriginals.RomanisedWord romanised)
        {
            if (word["syllables"] is not JsonArray syllables || syllables.Count < 2)
                return;

            var texts = new List<string>();

            foreach (JsonNode? syllable in syllables)
            {
                if (syllable is not JsonObject s || s["text"] is not JsonValue v || !v.TryGetValue(out string? t) || t == null)
                    return;

                texts.Add(t);
            }

            if (string.Concat(texts) != romanised.Source)
                return;

            var cuts = new List<int>();
            int at = 0;

            for (int i = 0; i < texts.Count - 1; i++)
            {
                at += texts[i].Length;
                cuts.Add(at);
            }

            var kept = romanised.MapSplits(cuts);
            var keptCuts = new HashSet<int>(kept.Select(k => k.SourceCut));
            var merged = new JsonArray();
            JsonObject? current = null;

            for (int i = 0; i < syllables.Count; i++)
            {
                var syllable = (JsonObject)syllables[i]!.DeepClone();

                // Syllable i starts at cut i - 1; a cut that did not carry folds it into the one before.
                if (current != null && !keptCuts.Contains(i - 1))
                {
                    current["end_ms"] = syllable["end_ms"]?.DeepClone();
                    continue;
                }

                merged.Add(syllable);
                current = syllable;
            }

            // The syllable texts now spell the romanisation, cut where the kept splits say.
            var splits = kept.Select(k => k.TextSplit).ToList();
            var segmentStarts = new List<int> { 0 };
            segmentStarts.AddRange(splits);
            segmentStarts.Add(romanised.Text.Length);

            for (int i = 0; i < merged.Count && i + 1 < segmentStarts.Count; i++)
                ((JsonObject)merged[i]!)["text"] = romanised.Text.Substring(segmentStarts[i], segmentStarts[i + 1] - segmentStarts[i]);

            word["syllables"] = merged;

            if (splits.Count > 0)
            {
                var array = new JsonArray();

                foreach (int split in splits)
                    array.Add(split);

                word["split_chars"] = array;

                if (JapaneseImport.EndsInDoubledConsonant(romanised.Text, romanised.Original))
                    word["original_splits"] = SynthesizedTimingJson.OriginalSplits(kept.Select(k => new OriginalLyricSplit(k.TextSplit, cuts[k.SourceCut])));
            }
            else
            {
                word.Remove("split_chars");
            }
        }

        /// <summary>
        /// The syllables the aligner timed in a word that was romanised for it, kept where they also cut the original.
        /// A word left without any gets the import's own, as one the aligner heard no syllables in does.
        /// </summary>
        private static void matchSyllables(JsonObject word, AlignerLyrics.Word given, string? language)
        {
            var syllables = (word["syllables"] as JsonArray)?.OfType<JsonObject>().ToArray() ?? Array.Empty<JsonObject>();
            word.Remove("syllables");

            string text = given.Romanised.Text;

            if (syllables.Length < 2 || syllables.Any(s => string.IsNullOrEmpty(s["text"]?.ToString())) || ChineseImport.IsSyllable(given.Romanised.Original, language)
                || !readMs(word["start_ms"], out double start) || !readMs(word["end_ms"], out double end))
                return;

            var cuts = given.Cuts ?? cutsBetween(text, syllables.Select(s => s["text"]!.ToString()).ToArray());
            double[] boundaries = syllables.Skip(1).Select(s => readMs(s["start_ms"], out double ms) ? ms : double.NaN).ToArray();

            if (cuts == null || cuts.Count != boundaries.Length || !SyllableSegments.IsAuthoredValid(text, cuts.Count + 1, cuts)
                || boundaries.Append(end).Zip(boundaries.Prepend(start)).Any(b => !(b.First > b.Second)))
                return;

            var unit = OriginalLyricSubdivisions.AlignAutomaticCuts(JapaneseImport.WithOriginalCuts(new TimedUnit
            {
                Text = text, Original = given.Romanised.Original, StartTime = start, EndTime = end, SyllableBoundaries = boundaries, SyllableSplits = cuts,
            }), language ?? LyricOriginals.DetectLanguage(new[] { given.Romanised.Source }));

            if (unit.SyllableBoundaries.Count == 0)
                return;

            ImportSyllables.Write(word, text, start, end, unit.SyllableBoundaries, unit.SyllableSplits);

            if (unit.OriginalSplits.Count > 0)
                word["original_splits"] = SynthesizedTimingJson.OriginalSplits(unit.OriginalSplits);
        }

        /// <summary>Where the aligner's syllables, which hold the letters of <paramref name="text"/> alone, meet in it. Null when they spell something else (a number).</summary>
        private static List<int>? cutsBetween(string text, IReadOnlyList<string> syllables)
        {
            int[] letters = Enumerable.Range(0, text.Length).Where(i => char.IsAsciiLetter(text[i]) || text[i] == '\'').ToArray();

            if (!string.Concat(letters.Select(i => text[i])).Equals(string.Concat(syllables), StringComparison.OrdinalIgnoreCase))
                return null;

            var cuts = new List<int>();
            int at = 0;

            foreach (string syllable in syllables.SkipLast(1))
                cuts.Add(letters[at += syllable.Length]);

            return cuts;
        }

        /// <summary>
        /// THE IMPORT-SIDE BACKING-VOCAL BOUNDARY (backlog 255, backlog 445). The bracketed spans of an
        /// ALIGNER-produced timing.json leave the line texts exactly as backlog 255 stripped them, so the
        /// .osu an import writes never stores a bracket in its typed lyric, but what was in them is kept as
        /// each line's backing vocals (a <c>"backing"</c> array) instead of being thrown away. See
        /// <see cref="BackingVocalImport.FromTimingJson"/>, the one implementation, which the in-editor
        /// re-align reads through as well (<see cref="TimingJsonLoader.TryParse"/>).
        /// </summary>
        public static string ExtractBackingVocalLines(string timingJson) => BackingVocalImport.FromTimingJson(timingJson);
    }
}

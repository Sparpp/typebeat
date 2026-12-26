// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using osu.Framework.Logging;

namespace typebeat.Game.Rulesets.TypeBeat.Beatmaps
{
    /// <summary>
    /// THE IMPORT BOUNDARY for backing vocals (backlog 445, replacing backlog 255's strip): the brackets
    /// of an ingested lyrics document leave the TYPED lyric exactly as they always have, but what was in
    /// them is kept as the line's backing vocals instead of being thrown away.
    ///
    /// <para>This pass works on an aligner-shaped timing.json, the one document every import path ends
    /// in before the .osu is written, and on the in-editor re-align, which reads the same document:</para>
    /// <list type="bullet">
    /// <item>A line whose text carries bracketed spans keeps the unbracketed text (the same text
    /// <see cref="Typeability.StripBackingVocals"/> gives, so the typed lyric is unchanged) and gains a
    /// <c>"backing"</c> array of its ROUND bracketed words (a square bracket is an annotation, dropped
    /// as before: see <see cref="BackingVocals.Extract"/>).</item>
    /// <item>When the line's <c>words[]</c> pairs one to one with its whitespace tokens (an unromanised word,
    /// which has no token, set aside) and no token mixes
    /// typed and bracketed text, each bracketed token becomes a backing word at ITS OWN aligner times,
    /// and is taken out of <c>words[]</c>, so the typed words keep their aligner timing (before this,
    /// any bracket sent the whole line to the decoder's interpolation fallback).</item>
    /// <item>Otherwise <c>words[]</c> is left alone (the line falls back to interpolation exactly as it
    /// did before) and each span is timed by where it sat in the line
    /// (<see cref="BackingVocals.Place"/>).</item>
    /// <item>A line with NOTHING left to type (a whole-line backing vocal, "(oh oh)") is removed as
    /// before, and its words attach to the line being sung when it starts (the last surviving line that
    /// starts no later; the first line when it comes before every one).</item>
    /// <item>The last line grows as far as the backing words sung after it need and a map can store
    /// (<see cref="BackingVocals.LastLineEnd"/>); a word past that is left out.</item>
    /// </list>
    /// <para>A document whose line texts carry no bracket at all, and whose last line holds its backing words, is
    /// returned VERBATIM, so nothing that could not have been affected has a byte moved, and any parse problem also
    /// returns the input unchanged: this is a polish pass, not a gate.</para>
    /// </summary>
    public static class BackingVocalImport
    {
        // A closing bracket and the punctuation written after it, with the mark (if any) already before it.
        private static readonly Regex punctuation_after_bracket = new Regex(@"([,.!?;:])?\)([,.!?;:]+)(?=\s|$)", RegexOptions.Compiled | RegexOptions.Multiline);

        // A bracket touching a word that is not Chinese, Japanese or Korean: those write no spaces at all.
        private const string spaced_script = @"\u0021-\u0027\u002A-\u005A\u005C\u005E-\u1FFF\u2010-\u2027\uE000-\uE07F";
        private static readonly Regex bracket_after_word = new Regex($@"(?<=[{spaced_script}])\(", RegexOptions.Compiled);
        private static readonly Regex word_after_bracket = new Regex($@"\)(?=[({spaced_script}])", RegexOptions.Compiled);

        /// <summary>
        /// Makes every round bracket of a lyrics document its own words before the aligner reads it, which times
        /// whitespace-separated words: "baby(baby) come" becomes "baby (baby) come" and "(ooh), hold me" becomes
        /// "(ooh,) hold me". Otherwise one word holds both typed and backing text, and <see cref="FromTimingJson"/>
        /// can only estimate where its halves are sung. The typed lyric keeps its words either way.
        /// </summary>
        public static string SeparateBrackets(string lyrics)
        {
            if (string.IsNullOrEmpty(lyrics))
                return lyrics;

            lyrics = BackingVocals.RoundBrackets(lyrics);

            if (!lyrics.Contains('('))
                return lyrics;

            lyrics = punctuation_after_bracket.Replace(lyrics, m => (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) + ")");
            lyrics = bracket_after_word.Replace(lyrics, " (");
            return word_after_bracket.Replace(lyrics, ") ");
        }

        public static string FromTimingJson(string timingJson)
        {
            if (string.IsNullOrEmpty(timingJson))
                return timingJson;

            try
            {
                if (JsonNode.Parse(timingJson) is not JsonObject root
                    || root["lines"] is not JsonArray lines)
                {
                    return timingJson;
                }

                var kept = new List<JsonNode?>();
                var orphans = new List<(double Start, List<BackingVocal> Words)>();
                bool changed = false;

                foreach (JsonNode? node in lines)
                {
                    // A non-object element, or one whose "text" is missing or not a string, is carried
                    // through untouched: the decode rejects it on its own terms.
                    if (node is not JsonObject line
                        || line["text"] is not JsonValue textValue
                        || !textValue.TryGetValue(out string? text)
                        || text == null)
                    {
                        kept.Add(node?.DeepClone());
                        continue;
                    }

                    text = BackingVocals.RoundBrackets(text);
                    var extraction = BackingVocals.Extract(text);

                    if (extraction.Main == text)
                    {
                        kept.Add(line.DeepClone());
                        continue;
                    }

                    changed = true;

                    double start = readDouble(line, "start_ms") ?? 0;
                    double end = Math.Max(start, readDouble(line, "end_ms") ?? start);

                    // The same emptiness rule the decode applies, so an import cannot store a line the
                    // decode would then drop (or drop one it would have kept). A line the romaniser could not
                    // spell has no text yet but is kept for its original, unless that has no letter outside the
                    // brackets either (an emoji there is not a word).
                    bool freestyle = line["freestyle"] is JsonValue flag && flag.TryGetValue(out bool on) && on;
                    string normalized = Typeability.Normalize(extraction.Main, keepFreestyleMarkers: freestyle, keepSplitMarkers: true);
                    bool wholeLine = TimingJsonLoader.YieldsNoCells(normalized)
                                     && !(line["original"] is JsonValue source && source.TryGetValue(out string? original)
                                          && BackingVocals.Extract(BackingVocals.RoundBrackets(original)).Main.EnumerateRunes().Any(r => !r.IsAscii && Rune.IsLetter(r)));

                    var (words, typedWords) = timeLine(line, text, extraction, start, end, wholeLine);

                    if (wholeLine)
                    {
                        if (words.Count > 0)
                            orphans.Add((start, words));

                        continue;
                    }

                    // The UNBRACKETED RAW text, not the normalized form: the rest of the normalization
                    // still happens on decode, exactly where it always did.
                    var copy = (JsonObject)line.DeepClone();
                    copy["text"] = extraction.Main;

                    if (typedWords != null)
                        copy["words"] = typedWords;

                    setBacking(copy, readBacking(copy).Concat(words));
                    kept.Add(copy);
                }

                if (changed)
                {
                    attach(kept, orphans);

                    var array = new JsonArray();

                    foreach (var node in kept)
                        array.Add(node);

                    root["lines"] = lines = array;
                }

                return reachLateWords(root, lines) || changed ? root.ToJsonString() : timingJson;
            }
            catch (JsonException)
            {
                return timingJson;
            }
            catch (Exception e)
            {
                Logger.Error(e, "Reading backing vocals out of the timing failed; the lines keep their raw text");
                return timingJson;
            }
        }

        /// <summary>
        /// The backing words of one line, and the line's <c>words[]</c> with the bracketed tokens taken
        /// out when it pairs with the tokens cleanly (null when it has to be left as it is).
        /// </summary>
        private static (List<BackingVocal> Words, JsonArray? TypedWords) timeLine(JsonObject line, string text, BackingVocals.Extraction extraction,
                                                                                 double start, double end, bool wholeLine)
        {
            var tokens = classifyTokens(text);

            if (line["words"] is JsonArray wordsArray && wordsArray.Count(w => !isUnromanised(w)) == tokens.Count && tokens.Count > 0
                && tokens.All(t => t.Kind != TokenKind.Mixed)
                && wordsArray.All(w => isUnromanised(w) || (w is JsonObject o && o["text"] is JsonValue v && v.TryGetValue(out string? wt) && !string.IsNullOrEmpty(wt))))
            {
                var backing = new List<BackingVocal>();
                var typed = new JsonArray();
                int i = -1;

                foreach (JsonNode? node in wordsArray)
                {
                    var word = (JsonObject)node!;

                    // It has no token: it keeps its place between the typed words.
                    if (isUnromanised(word))
                    {
                        typed.Add(word.DeepClone());
                        continue;
                    }

                    i++;

                    if (tokens[i].Kind == TokenKind.Typed)
                    {
                        typed.Add(word.DeepClone());
                        continue;
                    }

                    string bvText = BackingVocals.CleanText(tokens[i].Unbracketed);

                    if (bvText.Length == 0)
                        continue;

                    double ws = readDouble(word, "start_ms") ?? start;
                    double we = Math.Max(ws, readDouble(word, "end_ms") ?? ws);
                    backing.Add(new BackingVocal(bvText, ws, we));
                }

                // A whole-line backing vocal keeps nothing typed, so it has no words[] to hand back.
                return (backing, wholeLine ? null : typed);
            }

            if (wholeLine)
            {
                // Untimed words across the line's own span, at least the minimum per word.
                var all = extraction.Spans.SelectMany(s => BackingVocals.Words(s.Text)).ToArray();
                return (BackingVocals.Spread(all, start, Math.Max(end, start + BackingVocals.MIN_SPAN_MS * all.Length)), null);
            }

            return (BackingVocals.Place(extraction.Spans, extraction.Main.Length, start, end, double.PositiveInfinity), null);
        }

        /// <summary>A words[] entry the romaniser could not spell: no text beside its original (<see cref="TimingJsonLoader.IsUnromanisedWord"/>).</summary>
        private static bool isUnromanised(JsonNode? node)
            => node is JsonObject word && word["original"] is JsonValue original && original.TryGetValue(out string? _)
               && word["text"] is JsonValue value && value.TryGetValue(out string? text) && text?.Length == 0;

        private enum TokenKind { Typed, Backing, Mixed }

        private readonly record struct Token(TokenKind Kind, string Unbracketed);

        /// <summary>
        /// The line's whitespace tokens, each classified by the bracket rule
        /// (<see cref="BackingVocals.Extract"/>): wholly outside brackets, wholly inside them (bracket
        /// characters count as inside), or a mix of the two. A token inside a SQUARE bracket is out of
        /// the typed line all the same, but carries no backing text: it is an annotation.
        /// </summary>
        private static List<Token> classifyTokens(string text)
        {
            var tokens = new List<Token>();
            int depth = 0;
            bool sung = false;
            int i = 0;

            while (i < text.Length)
            {
                if (char.IsWhiteSpace(text[i]))
                {
                    i++;
                    continue;
                }

                bool anyTyped = false, anyBacking = false;
                var inner = new System.Text.StringBuilder();

                while (i < text.Length && !char.IsWhiteSpace(text[i]))
                {
                    char c = text[i];

                    if (c == '(' || c == '[')
                    {
                        if (depth == 0)
                            sung = BackingVocals.IsSungBracket(c);

                        depth++;
                        anyBacking = true;
                    }
                    else if (c == ')' || c == ']')
                    {
                        if (depth > 0)
                            depth--;

                        anyBacking = true;
                    }
                    else if (depth > 0)
                    {
                        anyBacking = true;

                        if (sung)
                            inner.Append(c);
                    }
                    else
                        anyTyped = true;

                    i++;
                }

                tokens.Add(new Token(anyTyped && anyBacking ? TokenKind.Mixed : anyBacking ? TokenKind.Backing : TokenKind.Typed, inner.ToString()));
            }

            return tokens;
        }

        /// <summary>
        /// Hands every whole-line backing vocal to the surviving line being sung when it starts: the last
        /// line starting no later than it, else the first line.
        /// </summary>
        private static void attach(List<JsonNode?> kept, List<(double Start, List<BackingVocal> Words)> orphans)
        {
            if (orphans.Count == 0)
                return;

            var lines = kept.OfType<JsonObject>().Where(l => readDouble(l, "start_ms") != null).ToList();

            if (lines.Count == 0)
                return;

            foreach (var (start, words) in orphans)
            {
                JsonObject target = lines[0];

                foreach (var line in lines)
                {
                    if (readDouble(line, "start_ms") <= start)
                        target = line;
                }

                setBacking(target, readBacking(target).Concat(words));
            }
        }

        /// <summary>
        /// Gives the last line the room its late backing words need by moving the end of the song, and takes out the ones no map
        /// can store. False when it holds them all as it is.
        /// </summary>
        private static bool reachLateWords(JsonObject root, JsonArray lines)
        {
            foreach (var line in lines.OfType<JsonObject>().Reverse())
            {
                using var doc = JsonDocument.Parse(line.ToJsonString());

                // The loader drops a line with nothing to type, so the last one is the last it keeps.
                if (!TimingJsonLoader.TryParseRawLine(doc.RootElement, out var raw, stripBackingVocals: true))
                    continue;

                if (raw.BackingVocals == null)
                    return false;

                double? songEnd = readDouble(root, "song_end_ms");
                double end = BackingVocals.LastLineEnd(raw.BackingVocals, Math.Max(raw.StartMs, raw.EndMs), songEnd ?? double.PositiveInfinity);
                var words = BackingVocals.UpTo(raw.BackingVocals, end);

                if (end > songEnd)
                    root["song_end_ms"] = end;
                else if (words.Count == raw.BackingVocals.Count)
                    return false;

                setBacking(line, words);
                return true;
            }

            return false;
        }

        /// <summary>The line's existing <c>"backing"</c> words (a document can arrive carrying some).</summary>
        private static IEnumerable<BackingVocal> readBacking(JsonObject line)
        {
            if (line[BackingVocals.WRITE_KEY] is not JsonArray)
                return Enumerable.Empty<BackingVocal>();

            using var doc = JsonDocument.Parse(line.ToJsonString());
            return BackingVocals.Read(doc.RootElement) ?? new List<BackingVocal>();
        }

        /// <summary>
        /// Puts <paramref name="words"/> on the line as its <c>"backing"</c> array, LAST in the object
        /// and in time order; removes the key for none.
        /// </summary>
        private static void setBacking(JsonObject line, IEnumerable<BackingVocal> words)
        {
            var all = words.OrderBy(w => w.StartTime).ToList();
            line.Remove(BackingVocals.WRITE_KEY);

            if (BackingVocals.ToJson(all) is JsonArray array)
                line[BackingVocals.WRITE_KEY] = array;
        }

        private static double? readDouble(JsonObject obj, string key)
            => obj[key] is JsonValue value && value.TryGetValue(out double d) && double.IsFinite(d) ? d : null;
    }
}

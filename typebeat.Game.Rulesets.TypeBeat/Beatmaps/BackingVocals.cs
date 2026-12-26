// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace typebeat.Game.Rulesets.TypeBeat.Beatmaps
{
    /// <summary>
    /// One BACKING VOCAL word (backlog 445): a word sung over or around the main line, shown above it
    /// in gameplay and never typed.
    /// </summary>
    /// <param name="Text">The word as it is shown. Never empty.</param>
    /// <param name="StartTime">When it is sung (absolute ms), which is when it pops up in gameplay.</param>
    /// <param name="EndTime">When it stops being sung (absolute ms), never before <paramref name="StartTime"/>.</param>
    /// <param name="Anchor">Where it pops up, as a fraction of the stage's width (0 its left edge, 1 its
    /// right edge), or null for the default place over the line
    /// (<see cref="BackingVocals.StageAnchorOf"/>). Only a mapper's own placement is stored.</param>
    /// <param name="Joined">Whether this is the next PIECE of the word before it rather than a word of its
    /// own (backlog 452, see <see cref="BackingVocals"/>): it starts where that one ends, and there is no
    /// space between them.</param>
    public readonly record struct BackingVocal(string Text, double StartTime, double EndTime, double? Anchor = null, bool Joined = false);

    /// <summary>
    /// BACKING VOCALS (backlog 445): a purely visual lyric track a line can carry beside the one the
    /// player types. Backing words overlap the main singing freely, so they are timed on their own,
    /// but they belong to a LINE: a word is always inside its line's [StartTime, EndTime] window, so
    /// the two tracks share one set of line divisions.
    ///
    /// <para>NOTHING THAT PLAYS OR RATES A MAP READS THEM. They are not cells, they are not in the
    /// replay, the score, the difficulty or the pace figures, and the server and the browser player
    /// ignore the key. Persisted as the optional <c>"backing"</c> array that ends a <c>[Lyrics]</c>
    /// line object, one flat object per word (<see cref="WRITE_KEY"/>); a line without backing vocals
    /// writes no key at all, so every map written before the feature encodes byte for byte as it did.
    /// The ranked-status comparison and the server's gameplay fingerprint both strip the key
    /// (<see cref="LyricOsuFormat.StripBacking"/>), so adding them to a ranked map never demotes it.</para>
    ///
    /// <para>A SUBDIVIDED word (backlog 452) is stored as its pieces, consecutive entries in this same
    /// flat list, every piece after the first marked <see cref="BackingVocal.Joined"/>: "h|a" is
    /// {"h", 1000..1200} then {"a", 1200..1400, joined}. Gameplay therefore needs no notion of a piece:
    /// each entry pops up at its own time over its own anchor. The editor alone reads the flag, to draw
    /// a run as one word with a divider in it. Flat on purpose: a nested array inside a word would
    /// break the strip regex above (and the server's copy of it), which demotes the map, and this way
    /// a client or browser player that has never heard of the flag still shows the pieces correctly.</para>
    /// </summary>
    public static class BackingVocals
    {
        /// <summary>The line-object key the words are stored under.</summary>
        public const string WRITE_KEY = "backing";

        /// <summary>The word-object key that marks a piece of the word before it (<see cref="BackingVocal.Joined"/>).</summary>
        public const string JOINED_KEY = "joined";

        /// <summary>Shortest backing word the editor and the importers produce.</summary>
        public const double MIN_SPAN_MS = 30;

        /// <summary>Anchors are stored to this many decimals, so a dragged anchor writes a tidy number.</summary>
        private const int anchor_decimals = 4;

        /// <summary>The mark between a word's pieces wherever it is written as text: "h|a".</summary>
        public const char PIECE_MARK = '|';

        /// <summary>How far apart a piece and the one before it may be and still be one word, which only absorbs float dust from moving them.</summary>
        private const double joined_tolerance_ms = 0.001;

        /// <summary>
        /// The default place of word <paramref name="index"/> of <paramref name="count"/>: evenly spaced
        /// across the line, each in the centre of its own share of the width, so a single word sits in
        /// the middle and four sit at an eighth, three eighths, five eighths and seven eighths.
        /// </summary>
        public static double DefaultAnchor(int index, int count) => count <= 0 ? 0.5 : (Math.Clamp(index, 0, count - 1) + 0.5) / count;

        /// <summary>Where word <paramref name="index"/> pops up: its own anchor, else its default place.</summary>
        public static double AnchorOf(IReadOnlyList<BackingVocal> words, int index)
            => words[index].Anchor is double anchor ? Math.Clamp(anchor, 0, 1) : DefaultAnchor(index, words.Count);

        /// <summary>
        /// Where word <paramref name="index"/> pops up as a fraction of the STAGE, for a line that renders
        /// <paramref name="lineShare"/> of the stage's width, centred. A mapper's own anchor is already a
        /// stage fraction (PR 49) and is returned as stored; an unplaced word is spread across the LINE'S
        /// width instead (backlog 509), so default backing vocals sit over the lyric rather than out at
        /// the stage's edges beside a short line.
        /// </summary>
        public static double StageAnchorOf(IReadOnlyList<BackingVocal> words, int index, double lineShare)
        {
            if (words[index].Anchor is double anchor)
                return Math.Clamp(anchor, 0, 1);

            double share = double.IsFinite(lineShare) ? Math.Clamp(lineShare, 0, 1) : 1;
            return 0.5 - share / 2 + DefaultAnchor(index, words.Count) * share;
        }

        /// <summary>The first piece of the word entry <paramref name="index"/> belongs to.</summary>
        public static int RunStart(IReadOnlyList<BackingVocal> words, int index)
        {
            while (index > 0 && words[index].Joined)
                index--;

            return index;
        }

        /// <summary>The last piece of the word entry <paramref name="index"/> belongs to.</summary>
        public static int RunEnd(IReadOnlyList<BackingVocal> words, int index)
        {
            while (index + 1 < words.Count && words[index + 1].Joined)
                index++;

            return index;
        }

        /// <summary>Every piece of every word the entries at <paramref name="indices"/> belong to, ascending.</summary>
        public static int[] ExpandRuns(IReadOnlyList<BackingVocal> words, IEnumerable<int> indices)
        {
            var expanded = new SortedSet<int>();

            foreach (int index in indices)
            {
                if (index < 0 || index >= words.Count)
                    continue;

                for (int i = RunStart(words, index); i <= RunEnd(words, index); i++)
                    expanded.Add(i);
            }

            return expanded.ToArray();
        }

        /// <summary>The pieces a written word spells, as plain text: "h|a" is "h" and "a", and a word without the mark is itself.</summary>
        public static string[] PiecesOf(string token) => token.Split(PIECE_MARK, StringSplitOptions.RemoveEmptyEntries).Select(Typeability.ToPlain).ToArray();

        /// <summary>
        /// The words as text, single spaces between words and <see cref="PIECE_MARK"/> between the pieces of one. What a word
        /// holds that would not read back as a letter of it ('|', '\' and a round bracket without a partner) is a stand-in.
        /// </summary>
        public static string SpellOut(IReadOnlyList<BackingVocal> words)
        {
            var sb = new StringBuilder();

            for (int i = 0; i < words.Count; i++)
            {
                if (i > 0)
                    sb.Append(words[i].Joined ? PIECE_MARK : ' ');

                foreach (char c in words[i].Text)
                    sb.Append(c is PIECE_MARK or '\\' ? Typeability.ToStandIn(c) : c);
            }

            var unpaired = new Stack<int>();

            for (int i = 0; i < sb.Length; i++)
            {
                if (sb[i] == '(')
                    unpaired.Push(i);
                else if (sb[i] == ')' && !unpaired.TryPop(out _))
                    sb[i] = Typeability.ToStandIn(')');
            }

            foreach (int i in unpaired)
                sb[i] = Typeability.ToStandIn('(');

            return sb.ToString();
        }

        /// <summary>An anchor as it is stored: clamped into the line and rounded.</summary>
        public static double RoundAnchor(double anchor) => Math.Round(Math.Clamp(anchor, 0, 1), anchor_decimals);

        /// <summary>
        /// The words fitted into a line window: each start clamped into [<paramref name="start"/>,
        /// <paramref name="end"/>], each end into [its start, <paramref name="end"/>], empty texts
        /// dropped, and the list ordered by when each WORD starts (stably, so words sung together keep
        /// their order). A subdivided word's pieces stay together behind its first one, so a word sung
        /// over a subdivided one (backlog 460: the backing words may overlap, on tracks of their own in
        /// the editor) comes after all of its pieces. A piece stays <see cref="BackingVocal.Joined"/>
        /// only while the entry before it in the given list ends where it starts: anything that came
        /// between them leaves two words, sung exactly as they were. The same list comes back untouched
        /// when it already fits, so an idle edit allocates nothing.
        /// </summary>
        public static IReadOnlyList<BackingVocal> Fit(IReadOnlyList<BackingVocal>? words, double start, double end) => Fit(words, start, end, out _);

        /// <summary>
        /// <see cref="Fit(IReadOnlyList{BackingVocal}?, double, double)"/>, also saying where each given
        /// entry went: <paramref name="positions"/>[i] is entry i's index in the result, or -1 when it was
        /// dropped. This is how an edit that reorders the words finds the one it moved.
        /// </summary>
        public static IReadOnlyList<BackingVocal> Fit(IReadOnlyList<BackingVocal>? words, double start, double end, out int[] positions)
        {
            if (words == null || words.Count == 0)
            {
                positions = Array.Empty<int>();
                return Array.Empty<BackingVocal>();
            }

            if (end < start)
                end = start;

            bool fits = true;
            double lastWordStart = double.NegativeInfinity;

            for (int i = 0; i < words.Count && fits; i++)
            {
                var word = words[i];
                fits = word.Text.Length > 0 && word.StartTime >= start && word.EndTime <= end && word.EndTime >= word.StartTime
                       && (word.Joined ? i > 0 && words[i - 1].EndTime == word.StartTime : lastWordStart <= word.StartTime);

                if (!word.Joined)
                    lastWordStart = word.StartTime;
            }

            if (fits)
            {
                positions = Enumerable.Range(0, words.Count).ToArray();
                return words;
            }

            // The words as given: a joined entry continues the word before it while that word's last
            // piece ends where it starts (float dust from a rigid move closes up); anything else heads
            // a word of its own.
            var runs = new List<List<(BackingVocal Word, int From)>>();

            for (int i = 0; i < words.Count; i++)
            {
                var w = words[i];

                if (w.Text.Length == 0)
                    continue;

                double s = Math.Clamp(w.StartTime, start, end);
                w = w with { StartTime = s, EndTime = Math.Clamp(w.EndTime, s, end) };

                if (w.Joined && runs.Count > 0 && Math.Abs(runs[^1][^1].Word.EndTime - w.StartTime) <= joined_tolerance_ms)
                {
                    var last = runs[^1][^1];
                    runs[^1][^1] = (last.Word with { EndTime = w.StartTime }, last.From);
                    runs[^1].Add((w, i));
                }
                else
                    runs.Add(new List<(BackingVocal, int)> { (w with { Joined = false }, i) });
            }

            positions = Enumerable.Repeat(-1, words.Count).ToArray();
            var fitted = new List<BackingVocal>(words.Count);

            foreach (var run in runs.OrderBy(r => r[0].Word.StartTime))
            {
                foreach (var (word, from) in run)
                {
                    positions[from] = fitted.Count;
                    fitted.Add(word);
                }
            }

            return fitted;
        }

        /// <summary>
        /// The editor's TRACK of each entry (backlog 460): words that overlap in time cannot share one,
        /// so each word (all of its pieces together) goes on the lowest track whose words have all ended
        /// by the time it starts, 0 being the one next to the typed words. Words that only touch share a
        /// track. Display only: nothing is stored, and gameplay never reads it.
        /// </summary>
        public static int[] Tracks(IReadOnlyList<BackingVocal> words)
        {
            int[] tracks = new int[words.Count];
            var trackEnds = new List<double>();

            for (int head = 0; head < words.Count;)
            {
                int tail = RunEnd(words, head);
                int track = 0;

                while (track < trackEnds.Count && trackEnds[track] > words[head].StartTime)
                    track++;

                if (track == trackEnds.Count)
                    trackEnds.Add(words[tail].EndTime);
                else
                    trackEnds[track] = words[tail].EndTime;

                for (int i = head; i <= tail; i++)
                    tracks[i] = track;

                head = tail + 1;
            }

            return tracks;
        }

        /// <summary>
        /// <paramref name="line"/> with its backing vocals replaced by <paramref name="words"/>, fitted
        /// into its window; every other property is carried over unchanged (keep this in step with
        /// <see cref="LyricLine"/>'s properties). An <paramref name="endTime"/> moves the end of the window first.
        /// </summary>
        public static LyricLine With(LyricLine line, IReadOnlyList<BackingVocal>? words, double? endTime = null) => new LyricLine
        {
            RawText = line.RawText,
            StartTime = line.StartTime,
            EndTime = endTime ?? line.EndTime,
            SingEndTime = line.SingEndTime,
            Units = line.Units,
            SealGraceMs = line.SealGraceMs,
            Estimated = line.Estimated,
            Original = line.Original,
            UnromanisedWords = line.UnromanisedWords,
            BackingVocals = Fit(words, line.StartTime, endTime ?? line.EndTime),
        };

        /// <summary>
        /// <see cref="With"/> for the LAST line of a song being imported, which no next line ends: it grows as far as the words
        /// sung after its typed ones need and a map can store (<see cref="LastLineEnd"/>), and a word past that is left out.
        /// </summary>
        public static LyricLine WithOnLastLine(LyricLine line, IReadOnlyList<BackingVocal> words)
        {
            double stored = LastLineEnd(words, line.SingEndTime, line.EndTime);
            return With(line, UpTo(words, stored), Math.Max(line.EndTime, stored));
        }

        /// <summary>
        /// Where a stored map can end its last line: at <paramref name="end"/>, or later where <paramref name="words"/> need it, but
        /// no further than <see cref="TimingJsonLoader.LAST_LINE_TAIL_MS"/> after the typed words (<paramref name="singEnd"/>).
        /// </summary>
        public static double LastLineEnd(IReadOnlyList<BackingVocal> words, double singEnd, double end)
        {
            double latest = singEnd + TimingJsonLoader.LAST_LINE_TAIL_MS;
            return Math.Min(latest, UpTo(words, latest).Aggregate(end, (needed, w) => Math.Max(needed, w.EndTime)));
        }

        /// <summary>The words that are over by <paramref name="end"/>, or have at least <see cref="MIN_SPAN_MS"/> left before it.</summary>
        public static IReadOnlyList<BackingVocal> UpTo(IReadOnlyList<BackingVocal> words, double end)
            => words.Where(w => w.EndTime <= end || end - w.StartTime >= MIN_SPAN_MS).ToArray();

        /// <summary>The words shifted by <paramref name="deltaMs"/> (positive = later); anchors are fractions and do not move.</summary>
        public static IReadOnlyList<BackingVocal> Shift(IReadOnlyList<BackingVocal> words, double deltaMs)
            => words.Count == 0 ? words : words.Select(w => w with { StartTime = w.StartTime + deltaMs, EndTime = w.EndTime + deltaMs }).ToArray();

        #region Persistence

        /// <summary>
        /// Writes the <c>"backing"</c> array, or nothing for a line without backing vocals. Called last
        /// for a line object, so the key always ends it (which is what <see cref="LyricOsuFormat.StripBacking"/>
        /// and the server's fingerprint rely on).
        /// </summary>
        public static void Write(Utf8JsonWriter json, IReadOnlyList<BackingVocal> words)
        {
            if (words.Count == 0)
                return;

            json.WriteStartArray(WRITE_KEY);

            foreach (var word in words)
            {
                json.WriteStartObject();
                json.WriteString("text", word.Text);
                json.WriteNumber("start_ms", word.StartTime);
                json.WriteNumber("end_ms", word.EndTime);

                if (word.Anchor is double anchor)
                    json.WriteNumber("anchor", RoundAnchor(anchor));

                if (word.Joined)
                    json.WriteBoolean(JOINED_KEY, true);

                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        /// <summary>The same array as a <see cref="JsonArray"/>, for writers that build nodes; null for none.</summary>
        public static JsonArray? ToJson(IReadOnlyList<BackingVocal> words)
        {
            if (words.Count == 0)
                return null;

            var array = new JsonArray();

            foreach (var word in words)
            {
                var item = new JsonObject
                {
                    ["text"] = word.Text,
                    ["start_ms"] = word.StartTime,
                    ["end_ms"] = word.EndTime,
                };

                if (word.Anchor is double anchor)
                    item["anchor"] = RoundAnchor(anchor);

                if (word.Joined)
                    item[JOINED_KEY] = true;

                array.Add(item);
            }

            return array;
        }

        /// <summary>
        /// Reads a line object's <c>"backing"</c> array: every object with a non-empty text and a start
        /// becomes a word (a missing end is the start, a missing or malformed anchor is the default).
        /// Anything else in the array is skipped, and a line without the key reads as none.
        /// </summary>
        public static List<BackingVocal>? Read(JsonElement lineElement)
        {
            if (lineElement.ValueKind != JsonValueKind.Object
                || !lineElement.TryGetProperty(WRITE_KEY, out JsonElement array)
                || array.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var words = new List<BackingVocal>();

            foreach (JsonElement item in array.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("text", out JsonElement textElement) || textElement.ValueKind != JsonValueKind.String
                    || number(item, "start_ms") is not double start)
                {
                    continue;
                }

                string text = CleanText(textElement.GetString());

                if (text.Length == 0)
                    continue;

                double end = number(item, "end_ms") is double e ? Math.Max(start, e) : start;
                double? anchor = number(item, "anchor") is double a ? Math.Clamp(a, 0, 1) : null;
                bool joined = item.TryGetProperty(JOINED_KEY, out JsonElement joinedElement) && joinedElement.ValueKind == JsonValueKind.True;

                words.Add(new BackingVocal(text, start, end, anchor, joined));
            }

            return words.Count > 0 ? words : null;
        }

        /// <summary>
        /// A finite number under <paramref name="key"/>, or null for anything else. The kind is checked
        /// first: <see cref="JsonElement.TryGetDouble"/> throws, rather than failing, on a string.
        /// </summary>
        private static double? number(JsonElement item, string key)
            => item.TryGetProperty(key, out JsonElement element) && element.ValueKind == JsonValueKind.Number
                                                                  && element.TryGetDouble(out double value) && double.IsFinite(value)
                ? value
                : null;

        /// <summary>A word's display text as stored: plain, trimmed, inner whitespace collapsed to single spaces, controls dropped.</summary>
        public static string CleanText(string? text) => Typeability.ToPlain(clean(text));

        private static string clean(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            var sb = new StringBuilder(text.Length);
            bool space = false;

            foreach (char c in text.Trim())
            {
                if (char.IsWhiteSpace(c))
                {
                    space = true;
                    continue;
                }

                if (char.IsControl(c))
                    continue;

                if (space && sb.Length > 0)
                    sb.Append(' ');

                space = false;
                sb.Append(c);
            }

            return sb.ToString();
        }

        /// <summary>The words of a backing text: whitespace-separated, each cleaned but for its stand-ins (see <see cref="PiecesOf"/>); empty for nothing.</summary>
        public static string[] Words(string? text)
            => string.IsNullOrWhiteSpace(text) ? Array.Empty<string>() : clean(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        #endregion

        #region Import: brackets in a lyrics file

        /// <summary>
        /// One bracketed span of an imported lyric line: the words inside it and where it sat in the line
        /// the player types (<paramref name="MainOffset"/> characters into <see cref="Extraction.Main"/>),
        /// which is what times it when the file gives it no stamp of its own.
        /// </summary>
        public readonly record struct Span(string Text, int MainOffset);

        /// <summary>
        /// An imported line split into the part the player types and its backing vocals. <see cref="Main"/>
        /// is exactly what <see cref="Typeability.StripBackingVocals"/> gives (backlog 255's strip, unchanged).
        /// </summary>
        public readonly record struct Extraction(string Main, IReadOnlyList<Span> Spans);

        /// <summary>
        /// A text with its WIDE round brackets, which Chinese and Japanese lyrics are written with, as the plain ones they
        /// mean. One character for one. Every reader of a lyrics document does this before <see cref="Extract"/>.
        /// </summary>
        public static string RoundBrackets(string text) => text.Replace('\uFF08', '(').Replace('\uFF09', ')');

        /// <summary>
        /// Splits an imported line into its typed part and its bracketed backing vocals. The TYPED part
        /// loses "(...)" and "[...]" alike, nested or not, an unclosed bracket running to the end of the
        /// line and a stray closer simply dropped: the rule <see cref="Typeability.StripBackingVocals"/>
        /// has always applied. Only a ROUND bracket is a backing vocal, though: lyric sources write what
        /// is sung behind the lead in "(...)" and annotate in "[...]" ("[Chorus]", "[x2]", "[Spoken]"),
        /// so a span whose outermost bracket is square is dropped as it always was. Each run of round
        /// bracketed text is one span, brackets inside it dropped, and a span with nothing but
        /// whitespace in it is no span.
        /// </summary>
        public static Extraction Extract(string? raw)
        {
            if (string.IsNullOrEmpty(raw))
                return new Extraction(string.Empty, Array.Empty<Span>());

            var main = new StringBuilder(raw.Length);
            var spans = new List<Span>();
            var current = new StringBuilder();
            int depth = 0;
            int spanOffset = 0;
            bool sung = false;

            void close()
            {
                string text = CleanText(current.ToString());

                if (sung && text.Length > 0)
                    spans.Add(new Span(text, spanOffset));

                current.Clear();
            }

            foreach (char c in raw)
            {
                if (c == '(' || c == '[')
                {
                    if (depth == 0)
                    {
                        spanOffset = main.Length;
                        sung = IsSungBracket(c);
                    }
                    else
                        current.Append(' ');

                    depth++;
                    continue;
                }

                if (c == ')' || c == ']')
                {
                    if (depth > 0)
                    {
                        depth--;

                        if (depth == 0)
                            close();
                        else
                            current.Append(' ');
                    }

                    continue;
                }

                if (depth == 0)
                    main.Append(c);
                else
                    current.Append(c);
            }

            if (depth > 0)
                close();

            return new Extraction(main.ToString(), spans);
        }

        /// <summary>
        /// Whether an OPENING bracket starts a backing vocal: a round one does, a square one starts an
        /// annotation (see <see cref="Extract"/>). Only the outermost bracket of a run decides.
        /// </summary>
        public static bool IsSungBracket(char opening) => opening == '(';

        /// <summary>
        /// Times words spread across [<paramref name="start"/>, <paramref name="end"/>] by their
        /// letters, the way an untimed lyric line is spread: each word takes a share proportional to its
        /// length. An empty or zero-length span gives every word the minimum span at its start.
        /// </summary>
        public static List<BackingVocal> Spread(IReadOnlyList<string> words, double start, double end)
        {
            var result = new List<BackingVocal>(words.Count);
            int total = words.Sum(w => Math.Max(1, w.Length));

            if (words.Count == 0)
                return result;

            double span = Math.Max(0, end - start);
            double at = start;

            foreach (string word in words)
            {
                double length = total > 0 ? span * Math.Max(1, word.Length) / total : 0;
                result.Add(new BackingVocal(word, at, at + Math.Max(length, 0)));
                at += length;
            }

            return result;
        }

        /// <summary>
        /// Times an imported line's untimed spans by where they sat in it AS IT WAS WRITTEN: every
        /// character of the line, typed or bracketed, takes an equal share of the sung span
        /// [<paramref name="sungStart"/>, <paramref name="sungEnd"/>], so a span is sung where it stood
        /// and for as long as its own letters take (at least <see cref="MIN_SPAN_MS"/>, never past
        /// <paramref name="windowEnd"/>), and a trailing "(down)" lands at the end of the line rather than
        /// after it. The spans come in text order, as <see cref="Extract"/> gives them.
        /// </summary>
        public static List<BackingVocal> Place(IReadOnlyList<Span> spans, int mainLength, double sungStart, double sungEnd, double windowEnd)
        {
            var result = new List<BackingVocal>();

            if (spans.Count == 0)
                return result;

            double sung = Math.Max(0, sungEnd - sungStart);
            int rawLength = Math.Max(0, mainLength) + spans.Sum(s => s.Text.Length);
            int before = 0;

            foreach (var span in spans)
            {
                double at = sungStart + (rawLength > 0 ? sung * (Math.Clamp(span.MainOffset, 0, Math.Max(0, mainLength)) + before) / rawLength : 0);
                double length = Math.Max(MIN_SPAN_MS, rawLength > 0 ? sung * span.Text.Length / rawLength : 0);
                double until = Math.Max(at, Math.Min(windowEnd, at + length));
                result.AddRange(Spread(Words(span.Text), at, until));
                before += span.Text.Length;
            }

            return result;
        }

        #endregion

        /// <summary>A short, stable description for logs and test messages.</summary>
        public static string Describe(IReadOnlyList<BackingVocal> words)
            => string.Join(", ", words.Select(w => FormattableString.Invariant($"{w.Text}@{w.StartTime.ToString("0.#", CultureInfo.InvariantCulture)}")));
    }
}

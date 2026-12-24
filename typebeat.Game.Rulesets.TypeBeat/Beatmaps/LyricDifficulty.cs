// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.Beatmaps
{
    /// <summary>
    /// Star rating for a lyric map: how fast the map asks you to type, measured against how fast
    /// the fastest humans can type over many window durations, then adjusted for how hard the
    /// lyrics themselves are to type and for how much the map forces the player to change pace.
    ///
    /// <para>THE TIMELINE. Every typeable word is a block running from its onset to the end of its
    /// sung span, in REAL seconds (beatmap time divided by the clock <c>rate</c>, span floored at
    /// the axis's <c>span_ms</c>), and the block's cells are spread uniformly across that span into
    /// the axis's <c>bin_ms</c> bins. A word's cells are its fixed-key characters plus
    /// <c>freestyle_cost_weight</c> per freestyle slot, plus ONE TRAILING SPACE when the next word
    /// belongs to the same line: the spacebar is a real keypress and the pace figures have always
    /// counted it, so the rating counts it too.</para>
    ///
    /// <para>THE CAPABILITY CURVE. <c>S(t) = capability_base_wpm + capability_burst_wpm *
    /// (capability_ref_seconds / t) ^ capability_exponent</c> is the WPM the fastest humans sustain
    /// for t seconds (<see cref="ChunkedEndurance.Capability"/>, at the axis's own dials). A window
    /// of t seconds holding <c>c</c> cells therefore has ratio <c>(c / 5) / (t / 60) / S(t)</c>, its
    /// pace as a fraction of the record pace FOR ITS OWN DURATION, which is what makes a 1.5 second
    /// burst and a 60 second verse comparable numbers.</para>
    ///
    /// <para>THE RATING IS THE CHUNKED ENDURANCE AXIS (<see cref="ChunkedEndurance"/>): the map's own
    /// windows are scored against that curve, each with its typability, its judgement-window premium
    /// and its local rhythm boost, and the stars are their decay-weighted mean with the hardest
    /// weighted most, lifted by a length bonus. This class builds what the axis reads (the words, the
    /// cell timeline, the press stream and the character boundaries) and reports what it found.</para>
    ///
    /// <para>THE TARGET WPM (<see cref="TargetWpm"/>) is read off the same timeline and the same window
    /// family by raw speed alone, with every difficulty adjustment left out. It is display only.</para>
    ///
    /// <para>Kept in step with the Star Rating Sandbox, which is where this model is tuned:
    /// <c>tools/star-rating-sandbox/model.mjs</c> is the same arithmetic with every constant lifted
    /// into a dial, and <see cref="ChunkedEndurance.Settings"/> mirrors its active settings.</para>
    ///
    /// <para>The sandbox's other reading, the ENVELOPE model (a floor from the hardest window and a
    /// range filled by the rest), used to live here beside the chunked axis. Nothing rated through
    /// it, and once Target WPM moved onto the chunked axis nothing read it either, so it is gone.</para>
    /// </summary>
    public static class LyricDifficulty
    {
        /// <summary>
        /// The Target WPM window must carry at least this many weighted characters (see
        /// <see cref="TargetWpm"/>), so a map whose whole timeline is one short burst reports no
        /// target rather than one read off a window the player never has to hold. The rating itself
        /// has no such cutoff: the chunked axis scores sparse windows directly.
        /// </summary>
        public const double MinimumWindowChars = 16;

        /// <summary>
        /// The duration every map's fastest window is re-expressed at for the Target WPM readout (see
        /// <see cref="TargetWpm"/>). Display only: nothing in the rating reads it.
        /// </summary>
        public const double TargetWindowSeconds = 30;

        /// <summary>
        /// What one FREESTYLE slot is worth, as a fraction of an ordinary cell: a real keypress with
        /// a real deadline, which merely has no letter to find.
        /// </summary>
        private const double freestyle_cost_weight = 0.25;

        /// <summary>The beat a hold reads when the caller gives no timing: the 120 BPM row LyricOsuFormat writes for a map without authored timing.</summary>
        private const double default_beat_length_ms = 500;

        private const double density_epsilon = 1e-9;

        /// <summary>Maps longer than this (at the selected rate) are refused rather than rated.</summary>
        private const double max_map_seconds = 1800;

        /// <summary>A hold span on a word, in real playback milliseconds.</summary>
        internal readonly record struct HoldSpan(double StartMs, double EndMs, int RawChar);

        /// <summary>
        /// One word reduced to what the timeline and the complexity scan need: when it is sung, for
        /// how long, how many cells it costs, the lyric line it belongs to, its own text (the
        /// complexity scan reads the authored token), its authored syllable boundaries in real
        /// time, and the typability of the line it sits on.
        /// </summary>
        internal readonly struct Word
        {
            public readonly double Start;
            public readonly double Span;
            public readonly double Cells;
            public readonly double DemandCells;
            public readonly double FreestyleDemandCells;
            public readonly double NoveltyRank;

            /// <summary>How many times the word's text already appeared earlier in the map, on average over its 8-character shingles.</summary>
            public readonly double PriorRepeats;
            public readonly bool IsJapaneseKana;
            public readonly int LineIndex;
            public readonly string Token;

            /// <summary>Start time of each authored syllable group, or null when the word carries none.</summary>
            public readonly double[]? Groups;

            /// <summary>
            /// End time of each group in <see cref="Groups"/>, when the groups are STRETCHES rather
            /// than contiguous syllables: a word cut by rests is sung in pieces whose spans do not
            /// meet, and a rest between two of them belongs to no stretch of typing. Null for every
            /// ordinary word, whose group g ends exactly where group g + 1 begins.
            /// </summary>
            public readonly double[]? GroupEnds;

            public readonly double Z;
            public readonly bool Scored;
            public readonly double ExtraInputs;

            /// <summary>Legacy hold repeats in real time, ascending, or null when it has none.</summary>
            public readonly double[]? Repeats;

            /// <summary>Rated holds on this word in real playback milliseconds, or null when it has none.</summary>
            public readonly HoldSpan[]? Holds;

            public double End => Start + Span;

            public Word(double start, double span, double cells, int lineIndex, string token, double[]? groups, double z, bool scored, double[]? groupEnds = null, double extraInputs = 0,
                        double[]? repeats = null, double demandCells = -1, double noveltyRank = 1, HoldSpan[]? holds = null, double freestyleDemandCells = 0,
                        double priorRepeats = 0, bool isJapaneseKana = false)
            {
                Start = start;
                Span = span;
                Cells = cells;
                DemandCells = demandCells >= 0 ? demandCells : cells;
                FreestyleDemandCells = Math.Max(0, freestyleDemandCells);
                NoveltyRank = noveltyRank;
                PriorRepeats = priorRepeats;
                IsJapaneseKana = isJapaneseKana;
                LineIndex = lineIndex;
                Token = token;
                Groups = groups;
                GroupEnds = groupEnds;
                Z = z;
                Scored = scored;
                ExtraInputs = extraInputs;
                Repeats = repeats;
                Holds = holds;
            }

            /// <summary>The same word with another typability reading or extra ordinary cells.</summary>
            public Word With(double? z = null, bool? scored = null, double extraCells = 0)
                => new Word(Start, Span, Cells + extraCells, LineIndex, Token, Groups, z ?? Z, scored ?? Scored, GroupEnds, ExtraInputs, Repeats,
                    DemandCells + extraCells, NoveltyRank, Holds, FreestyleDemandCells, PriorRepeats, IsJapaneseKana);
        }

        private readonly struct Interval
        {
            public readonly double Lo;
            public readonly double Hi;

            public Interval(double lo, double hi)
            {
                Lo = lo;
                Hi = hi;
            }
        }

        /// <summary>
        /// Everything the rating computed, for the surfaces that read more than a single star
        /// number: the difficult-character count the miss penalty is measured against, the Target
        /// WPM readout, and what each adjustment did.
        /// </summary>
        public readonly struct ModelResult
        {
            /// <summary>Final star rating: the chunked axis's figure, its rhythm boost and length bonus included.</summary>
            public required double Stars { get; init; }

            /// <summary>
            /// THE DIFFICULT CHARACTERS a miss is priced against: every weighted character, weighted
            /// again by how hard its section is for the map (see
            /// <see cref="ChunkedEndurance.Report.DifficultCharacters"/>).
            /// </summary>
            public required double DifficultCharacters { get; init; }

            /// <summary>How much of the axis's <c>chars</c> dial those characters fill, in [0, 1). A readout only.</summary>
            public required double Fill { get; init; }

            /// <summary>Total weighted cells on the timeline.</summary>
            public required double Cells { get; init; }

            /// <summary>Map length in seconds at the selected rate.</summary>
            public required double DurationSeconds { get; init; }

            /// <summary>
            /// The map's fastest window re-expressed as the WPM an equally demanding
            /// <see cref="TargetWindowSeconds"/> window would need: <see cref="LyricDifficulty.TargetWpm"/>
            /// for the same lines, rate and stream, so neither the judgement arm nor any difficulty
            /// adjustment moves it.
            ///
            /// <para>Display only. The pace figure the game publishes floors it at the whole-map
            /// average (<see cref="LyricPaceStatistics.TargetWpm"/>).</para>
            /// </summary>
            public required double TargetWpm { get; init; }

            /// <summary>What the rhythm boost multiplied the rating by, against the same axis with every window's boost neutralised.</summary>
            public required double ComplexityMultiplier { get; init; }

            /// <summary>The map's whole rolling load, the same prefix every window boost is read from. A diagnostic.</summary>
            public required double ComplexityLoad { get; init; }

            /// <summary>Share of the map's weighted cells that carried a typability score.</summary>
            public required double TypabilityScoredFraction { get; init; }

            /// <summary>Character-weighted mean z of the map, 0 when typability is off.</summary>
            public required double TypabilityMeanZ { get; init; }

            /// <summary>Whether the map cleared the scored-fraction gate, so typability moved its rating.</summary>
            public required bool TypabilityApplied { get; init; }

            /// <summary>Unique memorizable non-freestyle characters (from distinct 8-char shingles), used to scale FL/RE memory bonuses.</summary>
            public double UniqueMemorizableCharacters { get; init; }
        }

        /// <summary>
        /// Which reading of a map the rating is taken from: the sandbox's own <c>enduranceAxis</c>
        /// setting. One reading remains, the CHUNKED one (see <see cref="Live"/>), since the
        /// envelope model it replaced was retired; the switch stays so every caller names the axis
        /// it rates on.
        /// </summary>
        public enum EnduranceAxis
        {
            /// <summary>The sandbox's chunked endurance axis, read off the map's own windows (see <see cref="ChunkedEndurance"/>).</summary>
            Chunked,
        }

        /// <summary>
        /// WHICH JUDGEMENT ARM a play is rated in: the mods that change the engine's own windows.
        /// The sandbox reads them through its <c>complexityMod</c> dial, and they move a rating
        /// because the rhythm arm prices the intervals a press may land in: Easy doubles every
        /// window and shelters the whole WORD, Hard Rock keeps normal windows but puts every cell on
        /// its own point target. Neither changes the map, only the windows it is judged in - which
        /// is why the star rating has to be told which one is in play.
        /// </summary>
        public enum JudgementArm
        {
            /// <summary>The live span rule: a cell is dead on anywhere inside its own syllable.</summary>
            None,

            /// <summary>TypeBeatModEasy: doubled windows, sheltered by the word rather than the syllable.</summary>
            Easy,

            /// <summary>TypeBeatModHardRock: normal windows, every cell on its own point target.</summary>
            HardRock,
        }

        /// <summary>Which span a cell's judgement interval is drawn around (see <see cref="PressIntervals"/>).</summary>
        internal enum Shelter
        {
            Syllable,
            Word,
            Point,
        }

        /// <summary>The window scale and span rule one judgement arm reads the engine through.</summary>
        internal static (double Scale, Shelter Shelter) Arm(JudgementArm arm) => arm switch
        {
            JudgementArm.Easy => (2.0, Shelter.Word),
            JudgementArm.HardRock => (1.0, Shelter.Point),
            _ => (1.0, Shelter.Syllable),
        };

        /// <summary>
        /// The axis the GAME rates maps on: the Star Rating Sandbox's own live <c>enduranceAxis</c>
        /// setting, which is the chunked one. It is the default every caller gets, so the difficulty
        /// calculator, the pp formula and the pace figures all read one rating.
        /// </summary>
        public const EnduranceAxis Live = EnduranceAxis.Chunked;

        /// <summary>
        /// A per-line score source: the typability z a line's TYPED text is worth, or false when the
        /// map's data carries no score for that line. Typability is measured per line and carried by
        /// every word on it, so this is read once per lyric line rather than per word.
        /// </summary>
        internal delegate bool LyricScoreSource(string typedText, out double z);

        /// <summary>
        /// The shipped index, which is what every caller but the chunked-axis fixture reads: the
        /// index's own <see cref="TypabilityIndex.Strength"/> gates it here, and the axis applies
        /// its own scored-fraction gate on the map.
        /// </summary>
        internal static bool ShippedScores(string typedText, out double z)
        {
            z = 0;

            if (TypabilityIndex.Strength <= 0 || !TypabilityIndex.TryScore(typedText, out TypabilityIndex.Score score))
                return false;

            z = TypabilityIndex.ClampZ(score.Z);
            return true;
        }

        /// <summary>
        /// A snapshot with no per-line scores at all, which is the state the chunked axis's fixture
        /// was emitted in (<c>songs.json</c> carries no typability block, so the sandbox's
        /// <c>typabilityFor</c> returns null and every line reads z = 0).
        /// </summary>
        internal static bool NoScores(string typedText, out double z)
        {
            z = 0;
            return false;
        }

        /// <summary>
        /// Stars for the given lyric lines, under a clock <paramref name="rate"/> (1 = no mod) and
        /// the cell stream <paramref name="literate"/> selects (false = the default stripped,
        /// lower-case stream; true = the authored chars, marks included, i.e. the Literate mod).
        /// <paramref name="beatLengthAt"/> is the map's beat length at a beatmap time, which paces its holds.
        /// </summary>
        public static double Compute(IEnumerable<LyricLine> lines, double rate = 1, bool literate = false, EnduranceAxis enduranceAxis = Live, JudgementArm judgementArm = JudgementArm.None,
                                     Func<double, double>? beatLengthAt = null)
            => ComputeDetail(lines, rate, literate, enduranceAxis, judgementArm, beatLengthAt).Stars;

        /// <summary>
        /// The full rating: the stars plus the difficult-character count, the Target WPM readout and
        /// the adjustment readings the pp formula and the panels read.
        ///
        /// <para><paramref name="enduranceAxis"/> names the reading, and the chunked endurance axis
        /// is the only one there is (see <see cref="EnduranceAxis"/>).</para>
        /// </summary>
        public static ModelResult ComputeDetail(IEnumerable<LyricLine> lines, double rate = 1, bool literate = false, EnduranceAxis enduranceAxis = Live, JudgementArm judgementArm = JudgementArm.None,
                                                Func<double, double>? beatLengthAt = null)
            => ComputeDetail(lines, rate, literate, enduranceAxis, judgementArm, ShippedScores, beatLengthAt);

        /// <summary>
        /// As above, with the per-line SCORE SOURCE chosen by the caller. The shipped source is
        /// <see cref="ShippedScores"/>; a fixture that has to agree with a reference reading taken
        /// before typability existed passes <see cref="NoScores"/>, exactly as the chunked axis's
        /// own fixture does through <see cref="RateChunked"/>.
        /// </summary>
        internal static ModelResult ComputeDetail(IEnumerable<LyricLine> lines, double rate, bool literate, EnduranceAxis enduranceAxis, JudgementArm judgementArm, LyricScoreSource scores,
                                                  Func<double, double>? beatLengthAt = null)
        {
            var lineList = lines as IReadOnlyList<LyricLine> ?? lines.ToList();

            // The arm is a DIAL OF THE RHYTHM AXIS rather than a filter over the finished rating,
            // exactly as it is in the sandbox where it rides in the complexity settings.
            ChunkedEndurance.Settings armSettings = ChunkedEndurance.Live with
            {
                complexity_mod = judgementArm switch
                {
                    JudgementArm.Easy => ChunkedEndurance.mod_easy,
                    JudgementArm.HardRock => ChunkedEndurance.mod_hardrock,
                    _ => ChunkedEndurance.mod_none,
                },
            };

            return ComputeChunked(lineList, rate, literate, scores, armSettings, beatLengthAt);
        }

        /// <summary>
        /// THE TARGET WPM: the map's fastest window BY RAW SPEED, re-expressed as the WPM an equally
        /// demanding <see cref="TargetWindowSeconds"/> window would need, under a clock
        /// <paramref name="rate"/> and on the cell stream <paramref name="literate"/> selects.
        ///
        /// <para>The windows are the chunked axis's own family (see
        /// <see cref="ChunkedEndurance.TargetWpm"/>) on the rating's own timeline, and a window's raw
        /// speed is its WPM over the axis's capability curve at its own length. Typability, the
        /// judgement-window premium, the rhythm boost and the Shift surcharge are left out of both the
        /// window choice and the conversion, so the figure is a speed and no difficulty dial moves it.
        /// A window holding fewer than <see cref="MinimumWindowChars"/> weighted characters never
        /// qualifies, so a map that is one short burst reports 0.</para>
        ///
        /// <para>Read AT THE RATE rather than scaled from rate 1: the timeline is binned in real
        /// milliseconds and the window lengths are real durations, so a faster clock can name a
        /// different window. Display only: nothing in the rating reads it.</para>
        /// </summary>
        public static double TargetWpm(IEnumerable<LyricLine> lines, double rate = 1, bool literate = false, Func<double, double>? beatLengthAt = null)
        {
            var lineList = lines as IReadOnlyList<LyricLine> ?? lines.ToList();
            ChunkedEndurance.Settings settings = ChunkedEndurance.Live;

            // No typability reaches the figure, so no line is scored for it.
            List<Word>? words = SortedWords(lineList, rate, literate, NoScores, settings, beatLengthAt, out double t0, out double t1, out _);

            if (words == null)
                return 0;

            int nb = Math.Max(1, (int)Math.Ceiling((t1 - t0) / settings.bin_ms) + 1);
            BuildTimeline(words, t0, nb, literate, rate, settings, out double[] pre, out _, out _, out _, out _, out _);

            return ChunkedEndurance.TargetWpm(new ChunkedEndurance.Timeline(words, t0, nb, settings.bin_ms, pre), settings, TargetWindowSeconds, MinimumWindowChars);
        }

        /// <summary>
        /// A prefix table read at a fractional position, clamped to the table's own ends. Every mass
        /// the chunked axis reads (its cells, its typability and its load) and every window the
        /// Target WPM scan measures is read through this one interpolation, so none of them can
        /// disagree with another about where a span's edges sit.
        /// </summary>
        internal static double At(double[] table, double value, int binCount)
        {
            double x = Math.Min(binCount, Math.Max(0, value));
            int lo = (int)Math.Floor(x);

            return lo >= binCount ? table[binCount] : table[lo] + (table[lo + 1] - table[lo]) * (x - lo);
        }

        private readonly record struct WordPress(double TimeMs, bool IsFs, bool IsPoint, bool IsHeld, double HoldEndMs);

        /// <summary>
        /// Extracts point targets, freestyle flags, and hold bounds for one word's typed characters.
        /// Shared by smart freestyle demand weighting, hold-gap timing, and the unified rhythmic event stream.
        /// </summary>
        private static List<WordPress> ExtractWordPresses(Word word, bool literate)
        {
            var typedChars = new List<(char Ch, int RawIdx)>(word.Token.Length);

            for (int ci = 0; ci < word.Token.Length; ci++)
            {
                char c = word.Token[ci];

                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')
                    || (literate && Typeability.IsPunctuation(c)) || Typeability.IsFreestyle(c))
                    typedChars.Add((c, ci));
            }

            int count = typedChars.Count;
            var presses = new List<WordPress>(count);

            if (count == 0)
                return presses;

            Dictionary<int, HoldSpan>? holdByRawChar = null;

            if (word.Holds is { Length: > 0 })
            {
                holdByRawChar = new Dictionary<int, HoldSpan>(word.Holds.Length);

                foreach (HoldSpan h in word.Holds)
                    holdByRawChar[h.RawChar] = h;
            }

            bool authored = word.Groups != null && word.Groups.Length >= 2;
            int segments = authored ? word.Groups!.Length : NaturalSyllables(word.Token);
            double start = word.Start;
            double end = word.End;

            for (int j = 0; j < count; j++)
            {
                int g = segments > 0 ? Math.Min(segments - 1, j * segments / count) : 0;
                double lo = authored
                    ? (g == 0 ? start : word.Groups![g])
                    : start + (end - start) * g / Math.Max(1, segments);
                double hi = word.GroupEnds != null
                    ? word.GroupEnds[g]
                    : authored
                        ? (g == segments - 1 ? end : word.Groups![g + 1])
                        : start + (end - start) * (g + 1) / Math.Max(1, segments);

                double idxLo = segments > 0 ? (double)g * count / segments : 0;
                double idxHi = segments > 0 ? (double)(g + 1) * count / segments : count;
                double pt = segments == 0
                    ? start + j * (end - start) / count
                    : (idxHi <= idxLo ? lo : lo + (j - idxLo) / (idxHi - idxLo) * (hi - lo));

                bool isFs = Typeability.IsFreestyle(typedChars[j].Ch);
                bool firstOfGroup = j == 0 || (segments > 0 && g != Math.Min(segments - 1, (j - 1) * segments / count));
                bool isPoint = segments == 0 || isFs || firstOfGroup;

                bool isHeld = false;
                double holdEnd = 0;

                if (holdByRawChar != null && holdByRawChar.TryGetValue(typedChars[j].RawIdx, out HoldSpan h))
                {
                    isHeld = true;
                    pt = h.StartMs;
                    holdEnd = h.EndMs;
                    isPoint = true;
                }

                presses.Add(new WordPress(pt, isFs, isPoint, isHeld, holdEnd));
            }

            return presses;
        }

        /// <summary>
        /// Builds the unified rhythmic event stream (word/syllable onsets, point-timed freestyle &amp;
        /// stretch cells, hold starts, and explicit hold releases) for <see cref="RhythmicComplexity.ScanEvents"/>.
        /// </summary>
        internal static List<RhythmicComplexity.EventPoint> BuildEvents(IReadOnlyList<Word> words, bool literate)
        {
            var events = new List<RhythmicComplexity.EventPoint>(words.Count * 2);

            foreach (Word word in words)
            {
                List<WordPress> presses = ExtractWordPresses(word, literate);

                for (int pi = 0; pi < presses.Count; pi++)
                {
                    WordPress p = presses[pi];

                    if (p.IsPoint)
                    {
                        int spanChars = 1;

                        if (!p.IsFs && !p.IsHeld)
                        {
                            int nextPi = pi + 1;

                            while (nextPi < presses.Count && !presses[nextPi].IsPoint)
                                nextPi++;

                            spanChars = Math.Max(1, nextPi - pi);
                        }

                        events.Add(new RhythmicComplexity.EventPoint(
                            p.TimeMs,
                            p.IsHeld,
                            false,
                            p.IsFs,
                            p.IsHeld ? Math.Max(0, p.HoldEndMs - p.TimeMs) : 0,
                            spanChars));
                    }

                    if (p.IsHeld)
                    {
                        double durMs = Math.Max(1.0, p.HoldEndMs - p.TimeMs);
                        events.Add(new RhythmicComplexity.EventPoint(
                            p.HoldEndMs,
                            false,
                            true,
                            p.IsFs,
                            durMs,
                            1));
                    }
                }
            }

            return events;
        }

        private static void AddMassToPrefix(double[] arr, double startMs, double endMs, double mass, double t0, int nb, double binMs)
        {
            if (mass == 0)
                return;

            double a = (startMs - t0) / binMs;
            double z = (endMs - t0) / binMs;
            double per = mass / Math.Max(density_epsilon, z - a);
            int iLo = Math.Max(0, (int)Math.Floor(a));
            int iHi = Math.Min(nb - 1, (int)Math.Floor(z));

            for (int i = iLo; i <= iHi; i++)
            {
                double lo = Math.Max(a, i);
                double hi = Math.Min(z, i + 1);

                if (hi > lo)
                    arr[i + 1] += per * (hi - lo);
            }
        }

        /// <summary>
        /// The map's cells on the timeline: base cell prefix, demand cell prefix (with smart freestyle
        /// weighting and explicit hold-release demand blocks), novelty-weighted length prefix, and
        /// character-weighted typability prefixes. Built in one place so the rating and Target WPM
        /// scan share one timeline geometry.
        /// </summary>
        private static void BuildTimeline(
            IReadOnlyList<Word> words,
            double t0,
            int nb,
            bool literate,
            double rate,
            ChunkedEndurance.Settings settings,
            out double[] pre,
            out double[] preDemand,
            out double[] preNov,
            out double[] preTypWeight,
            out double[] preZ,
            out double[] preScored)
        {
            double binMs = settings.bin_ms;
            double minSpanMs = settings.span_ms / rate;

            // Accumulate bin i at i + 1 so the prefix sum can overwrite each bin in place.
            pre = new double[nb + 1];
            preDemand = new double[nb + 1];
            preNov = new double[nb + 1];
            preTypWeight = new double[nb + 1];
            preZ = new double[nb + 1];
            preScored = new double[nb + 1];

            bool anyHolds = false;

            foreach (Word w in words)
            {
                if (w.Holds is { Length: > 0 })
                {
                    anyHolds = true;
                    break;
                }
            }

            List<double>? allOnsetTimes = null;

            if (anyHolds)
            {
                allOnsetTimes = new List<double>(words.Count * 4);

                foreach (Word w in words)
                {
                    foreach (WordPress p in ExtractWordPresses(w, literate))
                        allOnsetTimes.Add(p.TimeMs);
                }

                allOnsetTimes.Sort();
            }

            double NextOnsetAfter(double timeMs)
            {
                if (allOnsetTimes == null || allOnsetTimes.Count == 0)
                    return 5000.0;

                int idx = allOnsetTimes.BinarySearch(timeMs + 1.0);
                if (idx < 0)
                    idx = ~idx;

                return idx < allOnsetTimes.Count ? allOnsetTimes[idx] - timeMs : 5000.0;
            }

            foreach (Word w in words)
            {
                int pressCount = (int)Math.Round(TypeableCellCount(w.Token, literate));
                double fsDemand = Math.Min(w.DemandCells, w.FreestyleDemandCells);
                double fixedDemand = Math.Max(0, w.DemandCells - fsDemand);

                // Freestyle demand is excluded from both repetition discounting and typability scoring.
                if (w.Groups != null && w.Groups.Length >= 2 && pressCount >= 2)
                {
                    int nSeg = w.Groups.Length;

                    for (int g = 0; g < nSeg; g++)
                    {
                        double sLo = g == 0 ? w.Start : w.Groups[g];
                        double sHi = w.GroupEnds != null
                            ? w.GroupEnds[g]
                            : (g == nSeg - 1 ? w.End : w.Groups[g + 1]);

                        if (sHi - sLo < minSpanMs)
                            sHi = sLo + minSpanMs;

                        int segCount = 0;

                        for (int j = 0; j < pressCount; j++)
                        {
                            if (Math.Min(nSeg - 1, j * nSeg / pressCount) == g)
                                segCount++;
                        }

                        if (segCount == 0)
                            continue;

                        double frac = (double)segCount / pressCount;
                        double segBase = w.Cells * frac;
                        double segDemand = w.DemandCells * frac;
                        double segFixed = fixedDemand * frac;
                        double segFs = fsDemand * frac;

                        AddMassToPrefix(pre, sLo, sHi, segBase, t0, nb, binMs);
                        AddMassToPrefix(preDemand, sLo, sHi, segDemand, t0, nb, binMs);
                        AddMassToPrefix(preNov, sLo, sHi, segFixed * w.NoveltyRank + segFs, t0, nb, binMs);

                        if (segFixed > 0)
                        {
                            AddMassToPrefix(preTypWeight, sLo, sHi, segFixed, t0, nb, binMs);
                            AddMassToPrefix(preZ, sLo, sHi, segFixed * w.Z, t0, nb, binMs);

                            if (w.Scored)
                                AddMassToPrefix(preScored, sLo, sHi, segFixed, t0, nb, binMs);
                        }
                    }
                }
                else
                {
                    AddMassToPrefix(pre, w.Start, w.End, w.Cells, t0, nb, binMs);
                    AddMassToPrefix(preDemand, w.Start, w.End, w.DemandCells, t0, nb, binMs);
                    AddMassToPrefix(preNov, w.Start, w.End, fixedDemand * w.NoveltyRank + fsDemand, t0, nb, binMs);

                    if (fixedDemand > 0)
                    {
                        AddMassToPrefix(preTypWeight, w.Start, w.End, fixedDemand, t0, nb, binMs);
                        AddMassToPrefix(preZ, w.Start, w.End, fixedDemand * w.Z, t0, nb, binMs);

                        if (w.Scored)
                            AddMassToPrefix(preScored, w.Start, w.End, fixedDemand, t0, nb, binMs);
                    }
                }

                // Explicit hold release/coordination demand placed around each hold's release window.
                if (w.Holds is { Length: > 0 })
                {
                    foreach (HoldSpan h in w.Holds)
                    {
                        double durMs = Math.Max(1.0, h.EndMs - h.StartMs);
                        double gapNext = Math.Max(0, NextOnsetAfter(h.EndMs));
                        double holdCost = settings.hold_base_cost
                            + settings.hold_short_bonus * Math.Exp(-durMs / settings.hold_short_tau_ms)
                            + settings.hold_tight_bonus * Math.Exp(-gapNext / settings.hold_gap_tau_ms);

                        double bEnd = h.EndMs;
                        double bStart = Math.Max(h.StartMs, bEnd - Math.Min(durMs, settings.hold_release_spread_ms));

                        if (bEnd - bStart < minSpanMs)
                            bStart = bEnd - minSpanMs;

                        bool isFreestyleHold = h.RawChar >= 0 && h.RawChar < w.Token.Length && Typeability.IsFreestyle(w.Token[h.RawChar]);

                        AddMassToPrefix(preDemand, bStart, bEnd, holdCost, t0, nb, binMs);
                        AddMassToPrefix(preNov, bStart, bEnd, holdCost, t0, nb, binMs);

                        if (!isFreestyleHold)
                        {
                            AddMassToPrefix(preTypWeight, bStart, bEnd, holdCost, t0, nb, binMs);
                            AddMassToPrefix(preZ, bStart, bEnd, holdCost * w.Z, t0, nb, binMs);

                            if (w.Scored)
                                AddMassToPrefix(preScored, bStart, bEnd, holdCost, t0, nb, binMs);
                        }
                    }
                }
            }

            for (int i = 0; i < nb; i++)
            {
                pre[i + 1] = pre[i] + pre[i + 1];
                preDemand[i + 1] = preDemand[i] + preDemand[i + 1];
                preNov[i + 1] = preNov[i] + preNov[i + 1];
                preTypWeight[i + 1] = preTypWeight[i] + preTypWeight[i + 1];
                preZ[i + 1] = preZ[i] + preZ[i + 1];
                preScored[i + 1] = preScored[i] + preScored[i + 1];
            }
        }

        /// <summary>
        /// The typeable cells of one token: every character a fixed key has to produce, plus the
        /// freestyle slots, which are keypresses with no spelling to be slow at. Deliberately NOT
        /// <see cref="Word.Cells"/>: a trailing space is a cell on the timeline but belongs to no
        /// word's own subdivision, and a freestyle slot counts one whole cell here rather than the
        /// discounted cost it carries as typed work.
        /// </summary>
        internal static double TypeableCellCount(string token, bool literate)
        {
            double cells = 0;

            foreach (char c in token)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')
                    || c == ' ' || c == Typeability.FREESTYLE_MARKER)
                    cells++;
                else if (literate && Typeability.IsPunctuation(c))
                    cells++;
            }

            return cells;
        }

        /// <summary>
        /// The holds the rating credits: on a character of the word, ending after they start, and clear of
        /// every rest the word has (a hold never spans or overlaps one). Submission refuses any hold a play
        /// would not honour, so for a submitted map these are exactly the played holds.
        /// </summary>
        internal static IEnumerable<WordHold> RatedHolds(TimedUnit unit, string token)
        {
            var rests = HeldWord.RestsOf(unit);

            return unit.Objects.Holds.Where(h => h.Char >= 0 && h.Char < token.Length && h.EndTime > h.StartTime
                                                 && rests.All(rest => HeldWord.ClearOfRest(h, rest)));
        }

        /// <summary>
        /// A hold read as the stylised spelling it replaces: its key pressed again every half beat after its start,
        /// at the beat in effect there, until it ends. Beatmap time.
        /// </summary>
        internal static IEnumerable<double> HoldRepeats(WordHold hold, Func<double, double>? beatLengthAt)
        {
            double step = (beatLengthAt?.Invoke(hold.StartTime) ?? default_beat_length_ms) / 2;

            if (!(step > 0))
                yield break;

            for (int k = 1; hold.StartTime + k * step < hold.EndTime; k++)
                yield return hold.StartTime + k * step;
        }

        /// <summary>
        /// The keypresses a word asks for: <see cref="TypeableCellCount"/> plus one per hold repeat.
        /// </summary>
        internal static double PressCount(Word word, bool literate)
            => TypeableCellCount(word.Token, literate) + (word.Repeats?.Length ?? 0);

        /// <summary>
        /// The CHARACTER boundaries a map's timing actually has: every keypress's own point target on
        /// the engine's per-character ramp (syllable-aware, the same targets
        /// <see cref="PressIntervals"/> returns for the point arm), plus every word start and end.
        /// These are the edges the chunked axis is allowed to cut on, because a chunk is a run of
        /// typed cells and both of its ends belong on a character.
        /// </summary>
        internal static double[] CharacterBoundaries(IReadOnlyList<Word> words, bool literate)
        {
            var times = new List<double>();
            var seen = new HashSet<double>();
            var intervals = new List<Interval>();

            foreach (Word word in words)
            {
                if (seen.Add(word.Start))
                    times.Add(word.Start);

                if (seen.Add(word.End))
                    times.Add(word.End);

                intervals.Clear();
                PressIntervals(word, 0, 0, literate, intervals, Shelter.Point);

                foreach (Interval interval in intervals)
                {
                    if (double.IsFinite(interval.Lo) && seen.Add(interval.Lo))
                        times.Add(interval.Lo);
                }
            }

            times.Sort();
            return times.ToArray();
        }

        /// <summary>
        /// The typability scale the chunked axis puts on a window: the smooth exponential curve
        /// at the axis's own hard/easy strengths and CV.
        /// </summary>
        private static double ChunkedTypabilityMultiplier(double z, ChunkedEndurance.Settings settings)
            => TypabilityIndex.Multiplier(z, settings.typability_strength, settings.typability_cv, settings.typability_easy_strength);

        /// <summary>The chunked axis's report, plus the map-level readings the panel shows beside it.</summary>
        internal readonly record struct ChunkedRating(
            ChunkedEndurance.Report Report,
            double Cells,
            double DurationSeconds,
            double TypabilityMeanZ,
            double TypabilityScoredFraction,
            bool TypabilityApplied,
            double TargetWpm,
            double UniqueMemorizableCharacters = 0);

        /// <summary>One percent of final SR per negative whole-map typability z-score.</summary>
        internal static double WholeMapTypabilityMultiplier(double meanZ)
            => double.IsFinite(meanZ) ? 1 + Math.Max(0, -meanZ) / 100 : 1;

        /// <summary>
        /// Chronological ordering key for a lyric line that depends on its words rather than its
        /// display boundary, so dragging a line boundary does not move the star rating.
        /// </summary>
        private static double LineOrderTime(LyricLine line)
            => line.Units.Count > 0 ? line.Units[0].StartTime : line.StartTime;

        /// <summary>
        /// Chronological local text novelty per (line, token) using sliding k-character shingles on
        /// the normalized default non-freestyle text stream. Also computes the map's unique
        /// memorizable character count for FL/RE scaling.
        /// </summary>
        private static (List<double[]> Repeats, List<double[]> Rank, double UniqueMemorizableCharacters) ComputeLocalNovelty(
            IReadOnlyList<LyricLine> orderedLines,
            ChunkedEndurance.Settings settings)
        {
            var wordRepeats = new List<double[]>(orderedLines.Count);
            var wordRank = new List<double[]>(orderedLines.Count);
            var sb = new StringBuilder();
            var owners = new List<(int LineIdx, int TokenIdx)>();

            for (int li = 0; li < orderedLines.Count; li++)
            {
                string[] tokens = orderedLines[li].RawText.Split(' ');
                var rep = new double[tokens.Length];
                var rnk = new double[tokens.Length];
                Array.Fill(rnk, 1.0);
                wordRepeats.Add(rep);
                wordRank.Add(rnk);

                for (int ti = 0; ti < tokens.Length; ti++)
                {
                    string norm = TypabilityIndex.Normalise(Typeability.ToDefaultStream(tokens[ti]).Replace("&", string.Empty));

                    if (norm.Length == 0)
                        continue;

                    if (sb.Length > 0)
                    {
                        sb.Append(' ');
                        owners.Add((-1, -1));
                    }

                    foreach (char c in norm)
                    {
                        sb.Append(c);
                        owners.Add((li, ti));
                    }
                }
            }

            string full = sb.ToString();
            int k = Math.Max(1, settings.rep_shingle_len);

            if (full.Length == 0)
                return (wordRepeats, wordRank, 0);

            if (full.Length < k)
                return (wordRepeats, wordRank, full.Length);

            var seenCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var charPriorSum = new double[full.Length];
            var charShingleN = new int[full.Length];

            for (int i = 0; i <= full.Length - k; i++)
            {
                string shingle = full.Substring(i, k);
                int prior = seenCounts.GetValueOrDefault(shingle);
                seenCounts[shingle] = prior + 1;

                for (int p = i; p < i + k; p++)
                {
                    charPriorSum[p] += prior;
                    charShingleN[p]++;
                }
            }

            var tokSum = new Dictionary<(int, int), (double PriorSum, int N)>();

            for (int p = 0; p < full.Length; p++)
            {
                var own = owners[p];

                if (own.LineIdx < 0 || charShingleN[p] == 0)
                    continue;

                double avgPrior = charPriorSum[p] / charShingleN[p];
                var cur = tokSum.GetValueOrDefault(own);
                tokSum[own] = (cur.PriorSum + avgPrior, cur.N + 1);
            }

            double tau = Math.Max(1e-6, settings.rep_decay_tau);

            foreach (var (key, val) in tokSum)
            {
                double avgPrior = val.PriorSum / Math.Max(1, val.N);
                double excess = Math.Max(0.0, avgPrior - settings.rep_grace);
                double decay = Math.Exp(-excess / tau);

                wordRepeats[key.Item1][key.Item2] = avgPrior;
                wordRank[key.Item1][key.Item2] = settings.rep_rank_floor + (1.0 - settings.rep_rank_floor) * decay;
            }

            double uniqueChars = Math.Min(full.Length, seenCounts.Count + k - 1);
            return (wordRepeats, wordRank, uniqueChars);
        }

        /// <summary>
        /// The map's words in timeline order, plus the first onset and the last sung end, or null
        /// when there is nothing to rate (no typeable word, or a rate that is not a clock). Shared by
        /// the rating and the Target WPM scan so the two lay out one timeline.
        /// </summary>
        private static List<Word>? SortedWords(IReadOnlyList<LyricLine> lines, double rate, bool literate, LyricScoreSource scores, ChunkedEndurance.Settings settings, Func<double, double>? beatLengthAt,
                                               out double t0, out double t1, out double uniqueMemorizableCharacters)
        {
            t0 = 0;
            t1 = 0;
            uniqueMemorizableCharacters = 0;

            if (rate <= 0)
                return null;

            var words = BuildWords(lines, rate, literate, scores, settings, beatLengthAt, out uniqueMemorizableCharacters);

            if (words.Count == 0)
                return null;

            words.Sort((a, b) => a.Start.CompareTo(b.Start));

            t0 = words[0].Start;
            t1 = double.NegativeInfinity;

            foreach (var w in words)
            {
                t0 = Math.Min(t0, w.Start);
                t1 = Math.Max(t1, w.End);

                if (w.Holds is { Length: > 0 })
                {
                    foreach (HoldSpan h in w.Holds)
                    {
                        t0 = Math.Min(t0, h.StartMs);
                        t1 = Math.Max(t1, h.EndMs);
                    }
                }
            }

            if ((t1 - t0) / 1000.0 > max_map_seconds)
                throw new InvalidOperationException("Maps must fit within 30 minutes at the selected rate.");

            return words;
        }

        /// <summary>
        /// Rates a map on the chunked endurance axis. Read through <c>ComputeDetail</c>; the
        /// fixture pin calls it directly so it can hand the axis the same score snapshot the fixture
        /// was emitted with (see <see cref="NoScores"/>).
        ///
        /// <para>The pieces the axis shares with the rest of this class (the word builder, the press
        /// stream, the density interpolation and the rolling scan) live here, so the rating, the
        /// Target WPM scan and the panels cannot drift from one another.</para>
        /// </summary>
        internal static ChunkedRating RateChunked(
            IReadOnlyList<LyricLine> lines,
            double rate,
            bool literate,
            LyricScoreSource scores,
            ChunkedEndurance.Settings settings,
            bool decideRuns = true,
            Func<double, double>? beatLengthAt = null)
        {
            List<Word>? words = SortedWords(lines, rate, literate, scores, settings, beatLengthAt, out double t0, out double t1, out double uniqueMemChars);

            if (words == null)
                return new ChunkedRating(ChunkedEndurance.EmptyReport(settings), 0, 0, 0, 0, false, 0, uniqueMemChars);

            double durationSeconds = (t1 - t0) / 1000.0;

            int nb = Math.Max(1, (int)Math.Ceiling((t1 - t0) / settings.bin_ms) + 1);

            // The pace readout counts what is typed, so it is read before line breaks are charged. Same
            // timeline as TargetWpm, so the two cannot disagree about where a word's cells sit.
            BuildTimeline(words, t0, nb, literate, rate, settings, out double[] typed, out _, out _, out _, out _, out _);
            double targetWpm = ChunkedEndurance.TargetWpm(new ChunkedEndurance.Timeline(words, t0, nb, settings.bin_ms, typed), settings, TargetWindowSeconds, MinimumWindowChars);

            if (TypabilityIndex.Strength > 0 && scores == ShippedScores && !lines.Any(l => PolyglotDifficulty.TypabilityFor(l) != null))
                readTypability(words, literate, settings);

            easeRepeats(words, settings);
            chargeLineBreaks(words, settings);

            BuildTimeline(words, t0, nb, literate, rate, settings, out double[] pre, out double[] preDemand, out double[] preNov, out double[] preTypWeight, out double[] preZ, out double[] preScored);

            // Typability applies strictly to non-freestyle text (freestyle never enters numerator or denominator).
            double totalTypWeight = preTypWeight[nb];
            double scoredFraction = totalTypWeight > 0 ? preScored[nb] / totalTypWeight : 0;
            bool applies = settings.typability_strength > 0 && scoredFraction > 0 && scoredFraction >= settings.typability_min_scored_fraction;
            double meanZ = totalTypWeight > 0 ? preZ[nb] / totalTypWeight : 0;

            double LineMultiplier(Word word)
                => applies && word.Scored ? ChunkedTypabilityMultiplier(word.Z, settings) : 1;

            ChunkedEndurance.LoadField load = ChunkedEndurance.BuildLoadPrefix(words, t0, nb, literate, LineMultiplier, settings);

            // Effective window typability multiplier: applies only to the non-freestyle portion of demand,
            // leaving freestyle cells completely untouched by spelling typability (1.0x).
            double Window(double aMs, double bMs)
            {
                if (!applies)
                    return 1;

                double aBin = (aMs - t0) / settings.bin_ms;
                double bBin = (bMs - t0) / settings.bin_ms;
                double typWeight = At(preTypWeight, bBin, nb) - At(preTypWeight, aBin, nb);

                if (typWeight <= 1e-9)
                    return 1;

                double z = (At(preZ, bBin, nb) - At(preZ, aBin, nb)) / typWeight;
                double fixedMult = ChunkedTypabilityMultiplier(z, settings);
                double totalDemand = At(preDemand, bBin, nb) - At(preDemand, aBin, nb);
                double fsDemand = Math.Max(0, totalDemand - typWeight);

                if (fsDemand <= 1e-9)
                    return fixedMult;

                return totalDemand / (typWeight / fixedMult + fsDemand);
            }

            var timeline = new ChunkedEndurance.Timeline(words, t0, nb, settings.bin_ms, pre,
                ChunkedEndurance.BuildShiftPrefix(words, t0, nb, literate, settings),
                preDemand, preNov);

            IReadOnlyList<ChunkedEndurance.RunSpan>? baseRuns = null;

            bool modShapedPlay = literate || settings.complexity_mod != ChunkedEndurance.mod_none;

            if (decideRuns && modShapedPlay && settings.chunk_merge_mode is ChunkedEndurance.merge_runs or ChunkedEndurance.merge_runs_gated)
            {
                ChunkedEndurance.Settings baseSettings = settings with { complexity_mod = ChunkedEndurance.mod_none };
                ChunkedRating baseRating = RateChunked(lines, rate, literate: false, scores, baseSettings, decideRuns: false, beatLengthAt);

                baseRuns = baseRating.Report.RunSpans;
            }

            ChunkedEndurance.Report report = ChunkedEndurance.Compute(timeline, load, Window, settings, literate, baseRuns);

            // Apply once, after window weighting and length credit. Use the same character-weighted
            // mean and coverage gate as local typability; Literate scores its authored input stream.
            double wholeMapMultiplier = applies ? WholeMapTypabilityMultiplier(meanZ) : 1;
            report = report with
            {
                Stars = report.Stars * wholeMapMultiplier,
                WholeMapTypabilityMultiplier = wholeMapMultiplier,
            };

            return new ChunkedRating(report, typed[nb], durationSeconds, meanZ, scoredFraction, applies, targetWpm, uniqueMemChars);
        }

        private static string typedStream(string text, bool literate)
            => (literate ? text : Typeability.ToDefaultStream(text)).Replace("&", string.Empty);

        /// <summary>
        /// The raw z of a text from its default and authored spellings, either of which may be missing. Under Literate
        /// the Shift surcharge already charges capitals and the marks are cells of their own, so only 35% of the
        /// authored spelling's extra difficulty is added on top.
        /// </summary>
        private static double blendLiterate(double? defaultZ, double? authoredZ)
            => defaultZ is double plain
                ? plain + 0.35 * Math.Min(0.0, (authoredZ ?? plain) - plain)
                : authoredZ ?? 0;

        /// <summary>
        /// Gives every word the typability of the <see cref="ChunkedEndurance.Settings.typability_context_words"/> words
        /// around it. A line break does not end the context, only a real pause does, so where a mapper splits the lyrics
        /// does not change how hard the text reads.
        /// </summary>
        private static void readTypability(List<Word> words, bool literate, ChunkedEndurance.Settings settings)
        {
            int size = Math.Max(1, settings.typability_context_words);
            string[] plain = words.Select(w => typedStream(w.Token, false)).ToArray();
            string[]? authored = literate ? words.Select(w => typedStream(w.Token, true)).ToArray() : null;
            var known = new Dictionary<string, double?>(StringComparer.Ordinal);

            double? score(string[] texts, int from, int to)
            {
                string text = TypabilityIndex.Normalise(string.Join(' ', texts, from, to - from));

                if (!known.TryGetValue(text, out double? z))
                    known[text] = z = TypabilityIndex.TryScore(text, out TypabilityIndex.Score read) ? read.Z : null;

                return z;
            }

            for (int start = 0, end; start < words.Count; start = end)
            {
                end = start + 1;

                while (end < words.Count && words[end].Start - words[end - 1].End <= settings.continuity_break_ms)
                    end++;

                for (int i = start; i < end; i++)
                {
                    if (string.IsNullOrWhiteSpace(plain[i]) && (authored == null || string.IsNullOrWhiteSpace(authored[i])))
                        continue;

                    int from = Math.Clamp(i - size / 2, start, Math.Max(start, end - size));
                    int to = Math.Min(end, from + size);
                    double? plainZ = score(plain, from, to), authoredZ = authored == null ? null : score(authored, from, to);
                    bool scored = plainZ.HasValue || authoredZ.HasValue;

                    words[i] = words[i].With(z: scored ? TypabilityIndex.SoftClampZ(blendLiterate(plainZ, authoredZ)) : 0, scored: scored);
                }
            }
        }

        /// <summary>
        /// Makes heavily repeated text a little easier to type: nothing for the first few repeats, then smoothly more
        /// (see <see cref="ChunkedEndurance.Settings.rep_typ_strength"/>).
        /// </summary>
        private static void easeRepeats(List<Word> words, ChunkedEndurance.Settings settings)
        {
            if (!(settings.rep_typ_base_boost > 0) || !(settings.rep_typ_tau > 0))
                return;

            double ease(Word w) => 1 - Math.Exp(-Math.Max(0, w.PriorRepeats - settings.rep_typ_grace) / settings.rep_typ_tau);

            double typed = 0, repeated = 0;

            foreach (Word w in words)
            {
                double cells = Math.Max(0, w.Cells - w.FreestyleDemandCells);
                typed += cells;
                repeated += cells * ease(w);
            }

            if (!(repeated > 0))
                return;

            double looped = Math.Clamp((repeated / typed - settings.rep_typ_loop_from) / Math.Max(1e-9, settings.rep_typ_loop_to - settings.rep_typ_loop_from), 0, 1);
            double strength = settings.rep_typ_strength + (settings.rep_typ_loop_strength - settings.rep_typ_strength) * looped * looped * (3 - 2 * looped);

            for (int i = 0; i < words.Count; i++)
            {
                Word w = words[i];
                double relief = ease(w);

                if (!w.Scored || relief <= 0)
                    continue;

                double lift = strength * (settings.rep_typ_base_boost + settings.rep_typ_hard_relief * Math.Max(0.0, -w.Z)) * relief;
                words[i] = w.With(z: TypabilityIndex.SoftClampZ(w.Z + lift), scored: true);
            }
        }

        /// <summary>Charges the last word of a line for moving to the next one, unless a real pause separates them.</summary>
        private static void chargeLineBreaks(List<Word> words, ChunkedEndurance.Settings settings)
        {
            for (int i = 0; i + 1 < words.Count; i++)
            {
                if (words[i].LineIndex != words[i + 1].LineIndex && words[i + 1].Start - words[i].End <= settings.continuity_break_ms)
                    words[i] = words[i].With(extraCells: settings.line_break_cells);
            }
        }

        /// <summary>
        /// The chunked endurance axis's <see cref="ModelResult"/>: the stars, the difficult
        /// characters pp prices a miss against, the Target WPM readout and the map-level readings
        /// the panel and the pp figure share.
        /// </summary>
        private static ModelResult ComputeChunked(
            IReadOnlyList<LyricLine> lines,
            double rate,
            bool literate,
            LyricScoreSource scores,
            ChunkedEndurance.Settings settings,
            Func<double, double>? beatLengthAt)
        {
            ChunkedRating rating = RateChunked(lines, rate, literate, scores, settings, beatLengthAt: beatLengthAt);

            return new ModelResult
            {
                Stars = Math.Max(rating.Report.Stars, 0),
                DifficultCharacters = rating.Report.DifficultCharacters,
                Fill = 1 - Math.Exp(-rating.Report.LengthCharacters / settings.chars),
                Cells = rating.Cells,
                DurationSeconds = rating.DurationSeconds,
                TargetWpm = rating.TargetWpm,
                ComplexityMultiplier = rating.Report.RhythmMultiplier,
                ComplexityLoad = rating.Report.Load,
                TypabilityScoredFraction = rating.TypabilityScoredFraction,
                TypabilityMeanZ = rating.TypabilityMeanZ,
                TypabilityApplied = rating.TypabilityApplied,
                UniqueMemorizableCharacters = rating.UniqueMemorizableCharacters,
            };
        }

        /// <summary>
        /// The map's typeable units, in playback milliseconds: one entry per word, with the weighted
        /// cell mass it carries. A word followed by another word on the same line also carries one
        /// space cell. The timeline, the press stream and the complexity scan all read this same
        /// structure, so none of them can weight a word differently from the others. Built at the
        /// chunked axis's own span floor.
        /// </summary>
        internal static List<Word> BuildWords(IReadOnlyList<LyricLine> lines, double rate, bool literate)
            => BuildWords(lines, rate, literate, ShippedScores, ChunkedEndurance.Live, null, out _);

        /// <summary>
        /// As above, with the two things a caller moves: the per-line score source (the chunked
        /// axis's fixture was emitted with no scores at all) and the floor on a word's sung span,
        /// which is a dial of the axis that reads it rather than a property of the map.
        /// </summary>
        internal static List<Word> BuildWords(IReadOnlyList<LyricLine> lines, double rate, bool literate, LyricScoreSource scores, double spanFloorMs, Func<double, double>? beatLengthAt = null)
            => BuildWords(lines, rate, literate, scores, ChunkedEndurance.Live with { span_ms = spanFloorMs }, beatLengthAt, out _);

        private static List<Word> BuildWords(IReadOnlyList<LyricLine> lines, double rate, bool literate, LyricScoreSource scores, ChunkedEndurance.Settings settings,
                                             Func<double, double>? beatLengthAt, out double uniqueMemorizableCharacters)
        {
            _ = beatLengthAt;
            double spanFloorMs = settings.span_ms;
            bool isShippedScores = scores == ShippedScores;
            // Shipped scores are read word by word in context afterwards (see readTypability), except on a map Polyglot projected.
            bool scoresByLine = !isShippedScores || lines.Any(l => PolyglotDifficulty.TypabilityFor(l) != null);

            // Order lines chronologically by their words (never by line display boundary) so local
            // repetition novelty is strictly chronological regardless of storage order.
            var orderedLines = lines.OrderBy(LineOrderTime).ToList();
            var (wordRepeats, wordNovRank, uniqueChars) = ComputeLocalNovelty(orderedLines, settings);
            uniqueMemorizableCharacters = uniqueChars;

            var words = new List<Word>();
            var inputSegments = new Dictionary<int, IReadOnlyList<PolyglotDifficulty.InputSegment>>();

            for (int li = 0; li < orderedLines.Count; li++)
            {
                LyricLine line = orderedLines[li];
                string[] tokens = line.RawText.Split(' ');
                var wordIndices = new int[tokens.Length];
                Array.Fill(wordIndices, -1);
                bool hasScoreResult = false;
                bool scored = false;
                double lineZ = 0;

                for (int j = 0; j < tokens.Length; j++)
                {
                    string token = tokens[j];
                    int chars = 0, freestyle = 0;

                    foreach (char c in token)
                    {
                        if (Typeability.IsTypeable(c) && c != ' ')
                            chars++;
                        else if (literate && Typeability.IsPunctuation(c))
                            chars++;
                        else if (Typeability.IsFreestyle(c))
                            freestyle++;
                    }

                    if (chars == 0 && freestyle == 0)
                        continue;

                    double unitStart, unitEnd;

                    if (j < line.Units.Count)
                    {
                        unitStart = line.Units[j].StartTime;
                        unitEnd = line.Units[j].EndTime;
                    }
                    else
                    {
                        double span = Math.Max(line.EndTime - line.StartTime, spanFloorMs) / tokens.Length;
                        unitStart = line.StartTime + span * j;
                        unitEnd = unitStart + span;
                    }

                    double[]? groups = null;
                    double[]? groupEnds = null;

                    if (j < line.Units.Count && PausedWord.Of(token, unitStart, unitEnd, line.Units[j]) is PausedWord.Cut paused)
                    {
                        groups = new double[paused.Pieces.Count];
                        groupEnds = new double[paused.Pieces.Count];

                        for (int g = 0; g < paused.Pieces.Count; g++)
                        {
                            groups[g] = paused.Pieces[g].StartTime / rate;
                            groupEnds[g] = paused.Pieces[g].EndTime / rate;
                        }
                    }
                    else if (j < line.Units.Count && line.Units[j].SyllableBoundaries.Count > 0)
                    {
                        IReadOnlyList<double> boundaries = line.Units[j].SyllableBoundaries;
                        groups = new double[boundaries.Count + 1];
                        groups[0] = unitStart / rate;

                        for (int g = 0; g < boundaries.Count; g++)
                            groups[g + 1] = boundaries[g] / rate;
                    }

                    if (scoresByLine && !hasScoreResult)
                    {
                        if (isShippedScores)
                        {
                            PolyglotDifficulty.LineTypability polyTyp = PolyglotDifficulty.TypabilityFor(line)
                                ?? new PolyglotDifficulty.LineTypability(typedStream(line.RawText, false), typedStream(line.RawText, true), PolyglotDifficulty.TypabilityMode.Standard);

                            if (TypabilityIndex.Strength > 0)
                            {
                                bool hasDef, hasLit;
                                double defZ = 0, litZ = 0;

                                if (polyTyp.Mode == PolyglotDifficulty.TypabilityMode.Cyrillic)
                                {
                                    hasDef = TypabilityModel.TryScoreCyrillic(polyTyp.DefaultText, polyTyp.DefaultOriginals ?? polyTyp.DefaultText, out TypabilityModel.Reading dRead);
                                    if (hasDef) defZ = dRead.Z;

                                    if (literate)
                                    {
                                        hasLit = TypabilityModel.TryScoreCyrillic(polyTyp.LiterateText, polyTyp.LiterateOriginals ?? polyTyp.LiterateText, out TypabilityModel.Reading lRead);
                                        if (hasLit) litZ = lRead.Z;
                                    }
                                    else
                                    {
                                        hasLit = false;
                                    }
                                }
                                else if (polyTyp.Mode == PolyglotDifficulty.TypabilityMode.JapaneseContinuous)
                                {
                                    hasDef = TypabilityModel.TryScoreContinuous(polyTyp.DefaultText, polyTyp.DefaultOriginals ?? polyTyp.DefaultText, out TypabilityModel.Reading dRead);
                                    if (hasDef) defZ = dRead.Z;

                                    if (literate)
                                    {
                                        hasLit = TypabilityModel.TryScoreContinuous(polyTyp.LiterateText, polyTyp.LiterateOriginals ?? polyTyp.LiterateText, out TypabilityModel.Reading lRead);
                                        if (hasLit) litZ = lRead.Z;
                                    }
                                    else
                                    {
                                        hasLit = false;
                                    }
                                }
                                else
                                {
                                    hasDef = TypabilityIndex.TryScore(polyTyp.DefaultText, out TypabilityIndex.Score dScore);
                                    if (hasDef) defZ = dScore.Z;

                                    if (literate)
                                    {
                                        hasLit = TypabilityIndex.TryScore(polyTyp.LiterateText, out TypabilityIndex.Score lScore);
                                        if (hasLit) litZ = lScore.Z;
                                    }
                                    else
                                    {
                                        hasLit = false;
                                    }
                                }

                                scored = hasLit || hasDef;
                                lineZ = scored ? TypabilityIndex.SoftClampZ(blendLiterate(hasDef ? defZ : null, hasLit ? litZ : null)) : 0;
                            }
                        }
                        else
                        {
                            scored = scores(typedStream(line.RawText, literate), out lineZ);
                        }

                        hasScoreResult = true;
                    }

                    // Pure freestyle tokens are rhythmic patterns rather than text, so they never repeat.
                    bool pureFreestyle = chars == 0 && freestyle > 0;
                    double repeats = (!pureFreestyle && li < wordRepeats.Count && j < wordRepeats[li].Length) ? wordRepeats[li][j] : 0;
                    double novRank = (!pureFreestyle && li < wordNovRank.Count && j < wordNovRank[li].Length) ? wordNovRank[li][j] : 1.0;

                    wordIndices[j] = words.Count;

                    if (j < line.Units.Count && PolyglotDifficulty.SegmentsFor(line.Units[j]) is { Count: > 0 } segments)
                        inputSegments[words.Count] = segments;

                    // WORD OBJECTS: explicit hold spans in real playback milliseconds (replaces half-beat fake repeats).
                    TimedUnit? objectsUnit = j < line.Units.Count && !line.Units[j].Objects.IsEmpty ? line.Units[j] : null;
                    HoldSpan[]? holds = objectsUnit == null
                        ? null
                        : RatedHolds(objectsUnit, token).Select(h => new HoldSpan(h.StartTime / rate, h.EndTime / rate, h.Char)).ToArray();

                    if (holds is { Length: 0 })
                        holds = null;

                    double fsBaseMass = settings.freestyle * freestyle;
                    double cellMass = chars + fsBaseMass;
                    double wordSpanMs = Math.Max(unitEnd - unitStart, spanFloorMs) / rate;
                    double doubleTapDemand = 0;

                    if (settings.double_tap_cost > 0 && chars >= 2)
                    {
                        int doubleTaps = 0;
                        char prevTyped = '\0';

                        foreach (char c in token)
                        {
                            if ((Typeability.IsTypeable(c) && c != ' ') || (literate && Typeability.IsPunctuation(c)))
                            {
                                char lc = char.ToLowerInvariant(c);

                                if (prevTyped != '\0' && lc == prevTyped)
                                    doubleTaps++;

                                prevTyped = lc;
                            }
                            else if (Typeability.IsFreestyle(c))
                            {
                                prevTyped = '\0';
                            }
                        }

                        if (doubleTaps > 0)
                        {
                            double sungSpanMs = wordSpanMs;

                            if (groups != null && groupEnds != null && groups.Length == groupEnds.Length)
                            {
                                sungSpanMs = 0;

                                for (int g = 0; g < groups.Length; g++)
                                    sungSpanMs += Math.Max(0, groupEnds[g] - groups[g]);

                                sungSpanMs = Math.Max(spanFloorMs / rate, sungSpanMs);
                            }

                            double charIoiMs = sungSpanMs / Math.Max(1, chars + freestyle);
                            double fastFactor = 1.0 / (1.0 + Math.Exp((charIoiMs - settings.double_tap_center_ms) / settings.double_tap_width_ms));
                            doubleTapDemand = doubleTaps * settings.double_tap_cost * fastFactor;
                        }
                    }

                    words.Add(new Word(
                        unitStart / rate,
                        wordSpanMs,
                        cellMass,
                        li,
                        token,
                        groups,
                        pureFreestyle ? 0 : lineZ,
                        !pureFreestyle && scored,
                        groupEnds,
                        j < line.Units.Count ? PolyglotDifficulty.ExtraInputs(line.Units[j]) : 0,
                        repeats: null,
                        demandCells: cellMass + doubleTapDemand,
                        noveltyRank: novRank,
                        holds: holds,
                        freestyleDemandCells: fsBaseMass,
                        priorRepeats: repeats));
                }

                if (!literate)
                    addDefaultSpaces(line.RawText, wordIndices, words);
            }

            // Literate keeps authored punctuation, so its gaps follow the authored words.
            for (int i = 0; i < words.Count; i++)
            {
                if (literate && i + 1 < words.Count && words[i + 1].LineIndex == words[i].LineIndex)
                    words[i] = words[i].With(extraCells: 1);
            }

            // Smart freestyle demand weighting: uniform freestyle spam stays at settings.freestyle (0.25),
            // while switches next to regular text, short counted bursts on mixed lines, and syncopated
            // IOI patterns earn extra demand credit without inflating base cell counts.
            if (words.Count > 0)
            {
                bool anyFreestyle = false;

                foreach (Word w in words)
                {
                    if (w.Token.IndexOf(Typeability.FREESTYLE_MARKER) >= 0)
                    {
                        anyFreestyle = true;
                        break;
                    }
                }

                if (anyFreestyle)
                {
                    var lineHasRegular = new bool[orderedLines.Count];
                    var wordHasRegular = new bool[words.Count];

                    for (int i = 0; i < words.Count; i++)
                    {
                        foreach (char c in words[i].Token)
                        {
                            if ((Typeability.IsTypeable(c) && c != ' ') || (literate && Typeability.IsPunctuation(c)))
                            {
                                wordHasRegular[i] = true;
                                lineHasRegular[words[i].LineIndex] = true;
                                break;
                            }
                        }
                    }

                    for (int i = 0; i < words.Count; i++)
                    {
                        Word w = words[i];

                        if (w.Token.IndexOf(Typeability.FREESTYLE_MARKER) < 0)
                            continue;

                        List<WordPress> presses = ExtractWordPresses(w, literate);
                        int fsCount = 0;

                        foreach (WordPress p in presses)
                        {
                            if (p.IsFs)
                                fsCount++;
                        }

                        if (fsCount == 0)
                            continue;

                        bool prevIsRegular = i > 0 && words[i - 1].LineIndex == w.LineIndex && wordHasRegular[i - 1];
                        bool nextIsRegular = i + 1 < words.Count && words[i + 1].LineIndex == w.LineIndex && wordHasRegular[i + 1];
                        bool mixedInWord = wordHasRegular[i];
                        bool mixedLine = lineHasRegular[w.LineIndex];

                        double interleaveBonus = mixedLine
                            ? settings.freestyle_interleave_bonus * Math.Exp(-Math.Max(0, fsCount - 1) / 8.0)
                            : 0.0;

                        double fsMass = 0;

                        for (int k = 0; k < presses.Count; k++)
                        {
                            if (!presses[k].IsFs)
                                continue;

                            double cost = settings.freestyle + interleaveBonus;

                            bool switchEdge = mixedInWord
                                || (k == 0 && prevIsRegular)
                                || (k == presses.Count - 1 && nextIsRegular);

                            if (switchEdge)
                                cost += settings.freestyle_switch_bonus;

                            double prevIoi = k > 0 ? presses[k].TimeMs - presses[k - 1].TimeMs : 0;
                            double nextIoi = k + 1 < presses.Count ? presses[k + 1].TimeMs - presses[k].TimeMs : 0;

                            if (prevIoi > 20 && nextIoi > 20)
                            {
                                double ratioDiff = Math.Abs(Math.Log(nextIoi / prevIoi));
                                double pat = Math.Clamp((ratioDiff - 0.12) / 0.65, 0.0, 1.0);
                                cost += settings.freestyle_pattern_bonus * pat;
                            }

                            fsMass += cost;
                        }

                        double extraDemand = fsMass - settings.freestyle * fsCount;

                        if (extraDemand > 0)
                        {
                            words[i] = new Word(w.Start, w.Span, w.Cells, w.LineIndex, w.Token, w.Groups, w.Z, w.Scored,
                                w.GroupEnds, w.ExtraInputs, w.Repeats, w.DemandCells + extraDemand, w.NoveltyRank, w.Holds, fsMass, w.PriorRepeats, w.IsJapaneseKana);
                        }
                    }
                }
            }

            // Japanese character windows have different input lengths. Spread each character's
            // shortest spelling over its own sung window, retaining only the real trailing spaces
            // already counted above. These windows are subdivisions, not extra word breaks.
            if (inputSegments.Count > 0)
            {
                var expanded = new List<Word>();

                for (int i = 0; i < words.Count; i++)
                {
                    Word word = words[i];

                    if (!inputSegments.TryGetValue(i, out var segments))
                    {
                        expanded.Add(word);
                        continue;
                    }

                    double trailing = word.Cells - segments.Sum(s => s.Text.Length);
                    double extraDemand = Math.Max(0, word.DemandCells - word.Cells);
                    double segTotalLen = Math.Max(1.0, segments.Sum(s => s.Text.Length));

                    for (int j = 0; j < segments.Count; j++)
                    {
                        var segment = segments[j];
                        double segCells = segment.Text.Length + (j == segments.Count - 1 ? trailing : 0);
                        double segDemand = segCells + extraDemand * (segment.Text.Length / segTotalLen);
                        // Each Japanese kana is one timing window in gameplay (first key anchored,
                        // subsequent keys free in the kana span), and coalesced non-Japanese words
                        // are single words. Leaving groups null avoids turning every individual
                        // romaji keystroke into a separate timing window and rhythmic event.
                        expanded.Add(new Word(segment.Start / rate, Math.Max(segment.End - segment.Start, spanFloorMs) / rate,
                            segCells, word.LineIndex, segment.Text,
                            null, word.Z, word.Scored,
                            demandCells: segDemand, noveltyRank: word.NoveltyRank,
                            priorRepeats: word.PriorRepeats, isJapaneseKana: segment.IsJapaneseKana));
                    }
                }

                return expanded;
            }

            return words;
        }

        // Charge each surviving space to its authored unit without splitting or retiming it.
        // Project the entire line so adjacent hyphens/spaces collapse exactly as they do in play.
        private static void addDefaultSpaces(string raw, int[] wordIndices, List<Word> words)
        {
            int firstWord = Array.FindIndex(wordIndices, w => w >= 0);

            if (firstWord < 0)
                return;

            var text = new StringBuilder(raw.Length);
            var sources = new List<int>(raw.Length);
            Typeability.ProjectDefault(raw, text, sources);
            int rawPosition = 0, tokenIndex = 0;

            for (int i = 0; i < sources.Count; i++)
            {
                while (rawPosition < sources[i])
                {
                    if (raw[rawPosition++] == ' ')
                        tokenIndex++;
                }

                if (text[i] != ' ')
                    continue;

                // A punctuation-only token has no demand block. Its surviving gap belongs to the
                // previous played word, or the first played word for a leading authored space.
                int owner = tokenIndex;

                while (owner >= 0 && wordIndices[owner] < 0)
                    owner--;

                int index = wordIndices[owner >= 0 ? owner : firstWord];

                words[index] = words[index].With(extraCells: 1);
            }
        }

        /// <summary>
        /// The scan's press stream: every keypress of every word, with its Great interval, its own
        /// target time, the idle time accumulated before it inside its line, and the demand weight
        /// that prices it.
        ///
        /// <para>A pause BETWEEN two lyric lines is deleted rather than priced: the next line cues
        /// its own first word, so the player is told exactly when to resume and the silence is
        /// neither a rest the pace recovers inside nor a rhythm it has to cover. `pause` is the
        /// running total of those deleted gaps and every later press is shifted back by it, which
        /// leaves the scan reading the two lines as the continuous typed stream they are cued to
        /// be. A pause INSIDE a line is sung time and stays in as idle recovery.</para>
        ///
        /// <para>The Great window the intervals are read in and the weight each keypress carries are
        /// the caller's: the chunked endurance axis's load prefix prices a press against a fixed
        /// reference demand, at the judgement arm's own window. Everything else - the deleted line
        /// pauses, the point targets, the idle accumulation - is built here, so no caller can
        /// disagree with another about what a press IS.</para>
        /// </summary>
        internal static List<RhythmicComplexity.Press> BuildPresses(IReadOnlyList<Word> words, bool literate, double toleranceMs, Shelter shelter, Func<Word, double> weightOf)
        {
            var presses = new List<RhythmicComplexity.Press>(words.Count * 4);
            var intervals = new List<Interval>();
            var targets = new List<Interval>();
            double idle = 0, pause = 0, previousEnd = double.NegativeInfinity;
            bool hasPrevious = false;

            for (int k = 0; k < words.Count; k++)
            {
                Word word = words[k];

                if (hasPrevious)
                {
                    double gap = Math.Max(0, word.Start - previousEnd);

                    if (words[k - 1].LineIndex == word.LineIndex)
                        idle += gap;
                    else
                        pause += gap;
                }

                previousEnd = Math.Max(previousEnd, word.End);
                hasPrevious = true;

                Word timed = pause != 0
                    ? new Word(word.Start - pause, word.Span, word.Cells, word.LineIndex, word.Token,
                        word.Groups?.Select(g => g - pause).ToArray(), word.Z, word.Scored,
                        word.GroupEnds?.Select(g => g - pause).ToArray(), word.ExtraInputs,
                        word.Repeats?.Select(r => r - pause).ToArray())
                    : word;

                // Each keypress carries its OWN weight, fixed BEFORE the search: an easy keypress
                // gives up its own timing cheaply, and no single hardest word can price a whole
                // passage.
                double weight = weightOf(word);

                intervals.Clear();
                PressIntervals(timed, toleranceMs, toleranceMs, literate, intervals, shelter);

                targets.Clear();
                PressIntervals(timed, 0, 0, literate, targets, Shelter.Point);

                for (int j = 0; j < intervals.Count; j++)
                    presses.Add(new RhythmicComplexity.Press(intervals[j].Lo, intervals[j].Hi, targets[j].Lo, idle, weight, k));
            }

            return presses;
        }

        /// <summary>
        /// One judgement interval per keypress of a word, where the press may land and still be
        /// judged Great.
        ///
        /// <para>Live play judges each character inside its SYLLABLE's sung span
        /// (<c>TypingEngine.SyllableTiming</c>), except that a syllable's FIRST character is
        /// anchored to the syllable's start so the group's opening sits on the clock, and except for
        /// STRETCH cells (a freestyle slot, or a run of three or more identical characters inside
        /// one group), which keep their own point target. A word the mapper did not subdivide is ONE
        /// group spanning its unit in the engine (backlog 363: only the mapper subdivides), so it is
        /// one segment here too, and a word the syllabifier REFUSES outright keeps point targets
        /// throughout.</para>
        ///
        /// <para>The syllables are cut by INDEX, not by the syllables' text lengths, because that is
        /// how the engine spreads a word's cells (see <c>TypingLine.syllableCharTarget</c>), and a
        /// space is untimed, so it appears in no interval.</para>
        /// </summary>
        private static void PressIntervals(Word word, double early, double late, bool literate, List<Interval> into, Shelter shelter)
        {
            if (word.Repeats == null)
            {
                typedIntervals(word, early, late, literate, into, shelter);
                return;
            }

            var all = new List<Interval>();
            typedIntervals(word, early, late, literate, all, shelter);

            // THE STREAM STAYS IN TIME ORDER: the complexity scan reads presses by index, so a repeat
            // goes right after the last press whose POINT target is at or before it (ties after
            // the press). Placement reads the point targets, never the arm's widened intervals, so every
            // reading of the same word puts its repeats at the same indices.
            var points = new List<Interval>();
            typedIntervals(word, 0, 0, literate, points, Shelter.Point);

            double[] repeats = word.Repeats;
            int[] after = new int[repeats.Length];

            for (int r = 0; r < repeats.Length; r++)
            {
                after[r] = -1;

                for (int j = 0; j < all.Count; j++)
                {
                    if (points[j].Lo <= repeats[r])
                        after[r] = j;
                }
            }

            // A repeat is point-judged under every arm: no shelter moves it.
            void addRepeatsAfter(int j)
            {
                for (int r = 0; r < repeats.Length; r++)
                {
                    if (after[r] == j)
                        into.Add(new Interval(repeats[r] - early, repeats[r] + late));
                }
            }

            addRepeatsAfter(-1);

            for (int j = 0; j < all.Count; j++)
            {
                into.Add(all[j]);
                addRepeatsAfter(j);
            }
        }

        /// <summary>Every typed character's interval.</summary>
        private static void typedIntervals(Word word, double early, double late, bool literate, List<Interval> into, Shelter shelter)
        {
            var typed = new List<char>(word.Token.Length);

            foreach (char c in word.Token)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                    typed.Add(c);
                else if (literate && Typeability.IsPunctuation(c))
                    typed.Add(c);
                else if (Typeability.IsFreestyle(c))
                    typed.Add(c);
            }

            int count = typed.Count;

            if (count == 0)
                return;

            double start = word.Start, end = word.End;
            bool authored = word.Groups != null && word.Groups.Length >= 2;
            int segments = authored ? word.Groups!.Length : NaturalSyllables(word.Token);
            int[] groupOf = new int[count];

            for (int j = 0; j < count; j++)
                groupOf[j] = segments > 0 ? Math.Min(segments - 1, j * segments / count) : 0;

            double edge(int g) => start + (end - start) * g / Math.Max(1, segments);
            double spanLo(int g) => authored ? (g == 0 ? start : word.Groups![g]) : edge(g);

            // A STRETCH word says where each group ends itself: its pieces are separated by rests that
            // belong to no group, so "the next group's start" is not this group's end. Every other
            // word's groups tile its span, and the last of them ends at the word's own end.
            double spanHi(int g) => word.GroupEnds != null
                ? word.GroupEnds[g]
                : authored ? (g == segments - 1 ? end : word.Groups![g + 1]) : edge(g + 1);

            bool[] firstOf = new bool[count];

            for (int j = count - 1; j >= 0; j--)
                firstOf[j] = j == 0 || groupOf[j] != groupOf[j - 1];

            bool[] stretch = new bool[count];

            for (int at = 0; at < count;)
            {
                int groupEnd = at;

                while (groupEnd < count && groupOf[groupEnd] == groupOf[at])
                    groupEnd++;

                for (int run = at; run < groupEnd;)
                {
                    int runEnd = run + 1;

                    while (runEnd < groupEnd && typed[runEnd] == typed[run])
                        runEnd++;

                    if (typed[run] == Typeability.FREESTYLE_MARKER || runEnd - run >= 3)
                    {
                        for (int m = run; m < runEnd; m++)
                            stretch[m] = true;
                    }

                    run = runEnd;
                }

                at = groupEnd;
            }

            double pointTarget(int j)
            {
                if (segments == 0)
                    return start + j * (end - start) / count;

                int group = groupOf[j];
                double lo = spanLo(group), hi = spanHi(group);
                double indexLo = (double)group * count / segments;
                double indexHi = (double)(group + 1) * count / segments;

                return indexHi <= indexLo ? lo : lo + (j - indexLo) / (indexHi - indexLo) * (hi - lo);
            }

            if (segments == 0 || shelter == Shelter.Point)
            {
                for (int j = 0; j < count; j++)
                {
                    double target = pointTarget(j);
                    into.Add(new Interval(target - early, target + late));
                }

                return;
            }

            // EASY SHELTERS THE WHOLE WORD: every cell but the first may land anywhere from the
            // word's start to its end, and only the first still opens on the clock.
            if (shelter == Shelter.Word)
            {
                for (int j = 0; j < count; j++)
                {
                    into.Add(j == 0 ? new Interval(start - early, start + late) : new Interval(start - early, end + late));
                }

                return;
            }

            for (int j = 0; j < count; j++)
            {
                // A stretch cell is point-judged under every arm: the mod buttons do not move it.
                if (stretch[j])
                {
                    double target = pointTarget(j);
                    into.Add(new Interval(target - early, target + late));
                    continue;
                }

                double lo = spanLo(groupOf[j]), hi = spanHi(groupOf[j]);
                into.Add(firstOf[j] ? new Interval(lo - early, lo + late) : new Interval(lo - early, hi + late));
            }
        }

        /// <summary>
        /// How many syllables the engine plays a word the mapper did not subdivide as: ONE, the
        /// word's whole unit (backlog 363, the engine no longer syllabifies at gameplay), and 0 for a
        /// token the syllabifier REFUSES (three identical characters in a row), which is the one case
        /// that stays point-timed. Before 363 this counted vowel runs, a reduced stand-in for the
        /// engine's automatic split.
        /// </summary>
        internal static int NaturalSyllables(string token)
        {
            string lower = token.ToLowerInvariant();

            // A STYLISED SPELLING ("woooords", "ohhh", and a token carrying an ellipsis, whose
            // three dots are three identical characters) is refused outright, so the engine judges
            // every cell of it on its own point target. Tested on the WHOLE token, marks included,
            // because that is what the syllabifier refuses on.
            for (int i = 2; i < lower.Length; i++)
            {
                if (lower[i] == lower[i - 1] && lower[i] == lower[i - 2])
                    return 0;
            }

            // Only the mapper subdivides (backlog 363): a word with no authored boundary is ONE
            // judgement window spanning its unit.
            return 1;
        }
    }
}

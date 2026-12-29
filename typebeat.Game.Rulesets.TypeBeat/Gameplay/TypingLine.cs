// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

// Ported verbatim from type!beat TypeBeat.Game/Gameplay/TypingLine.cs (regression-anchored).
// Pure C#: no osu.Framework dependencies. All times are double milliseconds.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay
{
    public enum CellState
    {
        Untyped,
        Correct,
        Wrong,
        Missed,
        AutoSkipped,

        /// <summary>
        /// A typeable cell the player ABANDONED with a word skip (backlog 167, see
        /// <see cref="TypingEngine.SpaceSkipsWord"/>): given up, but not yet lost. Nothing has been
        /// typed into it and nothing has been resolved for it, exactly as for
        /// <see cref="Untyped"/>; what the state adds is that a BACKSPACE steps transparently back
        /// over it and resets it to Untyped, so ONE press re-enters the word and the characters can
        /// then be earned for real.
        ///
        /// <para>It is the same shape <see cref="Wrong"/> has, which is why it is a state and not a
        /// resolution: a cell whose one osu result is DEFERRED because the play is not finished with
        /// it. A cell leaves this state in exactly two ways, that backspace or the line seal (where
        /// it resolves as the miss an untyped cell resolves as), which is what lets the skip's cost
        /// be charged on entry and given back on exit, and therefore paid exactly once.</para>
        /// </summary>
        Abandoned
    }

    public sealed class TypingCell
    {
        /// <summary>Display char as authored (normalized, an escaped mark plain). For a freestyle cell this is the
        /// authoring marker (<see cref="Typeability.FREESTYLE_MARKER"/>), never a glyph the player
        /// has to produce; the display substitutes it (see <see cref="IsFreestyle"/>).</summary>
        public char Expected { get; }

        public bool IsTypeable { get; }

        /// <summary>
        /// FREESTYLE cell: any pressed character except space satisfies it and is preserved
        /// in <see cref="TypedChar"/>. It uses twice the ordinary judgement windows and the same
        /// points, combo and completion rules as other typeable cells.
        /// </summary>
        public bool IsFreestyle { get; }

        /// <summary>
        /// A COUNTABLE character: typeable and not a space. The unit of character DISTANCE in this
        /// game, shared by the Flashlight mod's visible window and the Fletcher mod's rush cap:
        /// spaces and punctuation ride along inside a run without spending its budget. A freestyle
        /// slot is countable like any other letter (the player presses a key for it).
        /// </summary>
        public bool IsCountable => IsTypeable && Expected != ' ';

        /// <summary>A character completed for the player (Shorthand, and every space under Spaceless): built non-typeable, drawn darker.</summary>
        public bool IsAutoCompleted { get; }

        /// <summary>A letter the player types in an onsets-only word, drawn a step brighter.</summary>
        public bool IsOnset { get; internal set; }

        /// <summary>
        /// A held cell's span, which its release is graded on. Under <see cref="TypingEngine.HoldLeadIn"/>
        /// (backlog 494, every live run) the cell's own <see cref="TargetTime"/> is this start, and the letters
        /// leading into it are re-spread to meet it; without that era the hold does not move it. Null on other
        /// cells, and under Polyglot on a hold the mapper did not mark in the original (<see cref="OriginalHolds"/>).
        /// </summary>
        public double? HoldStart { get; internal set; }

        /// <inheritdoc cref="HoldStart"/>
        public double? HoldEnd { get; internal set; }

        /// <summary>On a held cell of several keys (Japanese), when the last one, the key that is held, is due. Null on other cells.</summary>
        internal double? HoldKeyTime { get; set; }

        /// <summary>
        /// The held cell this one follows (the next typeable cell of its word). Its target is never before the
        /// hold's end, and a press in the hold's release slack is judged on time. No era bit: it only moves cells
        /// on maps with holds, which never had replays under another rule.
        /// </summary>
        public int? HandsOffFrom { get; internal set; }

        /// <summary>A held cell's usable tick times; null on cells without a hold.</summary>
        public IReadOnlyList<double>? HoldTickTimes { get; internal set; }

        public double TargetTime { get; internal set; }
        public double? EndTargetTime { get; internal set; }
        public int MinimumRomajiInputs { get; internal set; }
        public IReadOnlyList<JapaneseInputJudgement>? InputJudgements { get; internal set; }
        public JudgementType? EndJudgedTier { get; internal set; }
        internal double? FirstEndDelta { get; set; }

        public CellState State { get; internal set; }

        public char? TypedChar { get; internal set; }

        /// <summary>Delta of the awarded correct keypress, or the wrong keypress.</summary>
        public double? JudgedDelta { get; internal set; }

        /// <summary>The best awarded tier, including correction and rush-cap limits. Rebuilt from replay input.</summary>
        public JudgementType? JudgedTier { get; internal set; }

        /// <summary>
        /// Delta of the awarded correct judgement, retained through backspace and replaced only
        /// when a retype improves its tier. Its presence prevents duplicate combo and scoring cells.
        /// </summary>
        internal double? FirstCorrectDelta { get; set; }
        internal int SyncSampleStart { get; set; } = -1;
        internal int SyncSampleCount { get; set; }
        internal int EndSyncSampleIndex { get; set; } = -1;

        /// <summary>
        /// Whether a wrong character has been typed into this cell at a time when it had not yet
        /// been judged, i.e. whether this cell's ONE awarded judgement is (or will be) a CORRECTION
        /// rather than a clean first attempt. Backlog 210 reads it to cap that judgement at
        /// <see cref="JudgementType.Ok"/> (see
        /// <see cref="EraRules.AwardedTier"/>).
        ///
        /// <para>HISTORY, unlike <see cref="State"/>: set once, never cleared, and it survives the
        /// backspace that erases the wrong character, which is the whole of what it is for. It is
        /// therefore NOT the same question <see cref="TypingEngine.CellLeftWrong"/> asks, and both
        /// have to exist: that one is state (is the cell wrong RIGHT NOW, which is what the seal
        /// needs to tell an unfixed typo from a cell nobody typed), this one is history (was it
        /// EVER wrong before it was judged, which is what pricing the correction needs).</para>
        ///
        /// <para>Set only before the first correct award. A later retype keeps this correction
        /// cap when its timing improves; a cell first judged clean does not acquire the cap from
        /// a wrong character typed into it after erasure.</para>
        ///
        /// <para>Era-independent, deliberately: it records what HAPPENED, and
        /// <see cref="CorrectionCreditRule"/> decides what that is worth, so re-deriving a
        /// stored score under either arm reads the same flag.</para>
        /// </summary>
        internal bool HeldWrongBeforeJudged { get; set; }

        /// <summary>
        /// Whether this cell's ONE awarded judgement was made with the caret out past the rush cap
        /// under <see cref="TypingEngine.RushCapCostsAccuracy"/> (backlog 347), which awarded it
        /// <see cref="EraRules.RushCapTier"/> whatever its delta said.
        ///
        /// <para>Retained through erasure. An improved retype replaces this flag along with its
        /// award; older replay rules keep the first award and flag. The display needs it because
        /// the timing delta alone cannot say why the cell was graded Meh.</para>
        /// </summary>
        public bool JudgedPastRushCap { get; internal set; }

        internal TypingCell(char expected, bool isTypeable, double targetTime)
        {
            Expected = Typeability.ToPlain(expected);
            IsTypeable = isTypeable;
            IsFreestyle = isTypeable && Typeability.IsFreestyle(expected); // read before the '&' of an escape turns plain
            TargetTime = targetTime;
            State = CellState.Untyped;
        }

        private TypingCell(char expected, double targetTime, bool autoCompleted)
            : this(expected, false, targetTime)
        {
            IsAutoCompleted = autoCompleted;
        }

        /// <summary>The same character and target, completed by the Shorthand or Spaceless mod instead of typed.</summary>
        internal static TypingCell AutoCompleted(TypingCell typed) => new TypingCell(typed.Expected, typed.TargetTime, autoCompleted: true);
    }

    /// <summary>
    /// One sung syllable of a <see cref="TypingLine"/> (backlog 174): the half-open cell range
    /// [<see cref="StartCell"/>, <see cref="EndCellExclusive"/>) it owns and the time span
    /// [<see cref="StartTime"/>, <see cref="EndTime"/>] it is sung over. Under
    /// <see cref="TypingEngine.SyllableTiming"/> a keypress on one of its cells is judged against
    /// that span: delta 0 anywhere inside it, distance to the nearer edge outside it.
    ///
    /// <para>Groups are also what the lyric stack LIGHTS on screen: the group being sung has its
    /// untyped cells painted white, under every sung playhead style since backlog 177. That is a
    /// SEPARATE concern from the judgement flag above, and both readings work off this same
    /// always-built list.</para>
    /// </summary>
    public readonly record struct SyllableGroup(int StartCell, int EndCellExclusive, double StartTime, double EndTime);

    /// <summary>
    /// One sung WORD of a <see cref="TypingLine"/>: the half-open cell range
    /// [<see cref="StartCell"/>, <see cref="EndCellExclusive"/>) it owns and the time span
    /// [<see cref="StartTime"/>, <see cref="EndTime"/>] the word is sung over. The unit the EASY
    /// mod's shelter is drawn around (see <see cref="TypingEngine.WordShelter"/>): a cell inside
    /// the word is judged dead-on ANYWHERE in that span, the same bargain a
    /// <see cref="SyllableGroup"/> offers over one syllable, and therefore a strictly wider one
    /// wherever the word carries subdivisions.
    ///
    /// <para>A word is a whitespace token and its span is that token's <see cref="TimedUnit"/>, so
    /// this is coarser than <see cref="Syllables"/> and coarser than the per-char targets in ONE
    /// direction only: the span is the word's own authored bounds, never an interpolation. The
    /// inter-word SPACE cell belongs to no word (it sits between them), exactly as it belongs to no
    /// syllable, and a token the default stream deleted entirely leaves no word.</para>
    ///
    /// <para>Built ALWAYS, cheap and pure, like <see cref="Syllables"/>: nothing here moves a
    /// target, a span or a group, so a play that never asks for the word shelter flattens
    /// byte-identically.</para>
    /// </summary>
    public readonly record struct WordGroup(int StartCell, int EndCellExclusive, double StartTime, double EndTime);

    /// <summary>
    /// One of a <see cref="TypingLine"/>'s two SYLLABLE GROUPINGS (backlog 363): the groups, each
    /// cell's group, the display's mid-word marks and the stretch flags derived from them, as one
    /// unit, so a consumer that picks a grouping cannot read the groups of one and the marks of the
    /// other.
    ///
    /// <para><see cref="TypingLine.AuthoredGrouping"/> is the live one: only the mapper subdivides,
    /// so a word with no authored boundary and no usable pause is ONE group over its unit.
    /// <see cref="TypingLine.NaturalGrouping"/> is the stored-era one every replay recorded before
    /// <see cref="TypingEngine.AuthoredSyllablesOnly"/> was played against: the automatic
    /// <see cref="Syllabifier"/> cuts such a word at gameplay. They differ ONLY on those words; a
    /// line with none shares one instance between both readings.</para>
    /// </summary>
    public sealed class SyllableGrouping
    {
        private readonly int[] cellSyllable;
        private readonly int[] markerCells;
        private readonly bool[] charTimedStretch;

        internal SyllableGrouping(SyllableGroup[] groups, int[] cellSyllable, int[] markerCells, bool[] charTimedStretch)
        {
            Groups = groups;
            this.cellSyllable = cellSyllable;
            this.markerCells = markerCells;
            this.charTimedStretch = charTimedStretch;
        }

        /// <summary>The groups, in cell order (see <see cref="TypingLine.Syllables"/>).</summary>
        public IReadOnlyList<SyllableGroup> Groups { get; }

        /// <summary>The display's mid-word boundary marks (see <see cref="TypingLine.SyllableMarkerCells"/>).</summary>
        public IReadOnlyList<int> MarkerCells => markerCells;

        /// <summary>Index into <see cref="Groups"/> of the group that owns cell <paramref name="cellIndex"/>, or -1.</summary>
        public int IndexOf(int cellIndex)
            => cellIndex >= 0 && cellIndex < cellSyllable.Length ? cellSyllable[cellIndex] : -1;

        /// <summary>Whether cell <paramref name="cellIndex"/> is a STRETCH cell under this grouping (see <see cref="TypingLine.IsCharTimedStretch"/>).</summary>
        public bool IsCharTimedStretch(int cellIndex)
            => cellIndex >= 0 && cellIndex < charTimedStretch.Length && charTimedStretch[cellIndex];

        internal bool SameAs(SyllableGrouping other)
            => Groups.SequenceEqual(other.Groups)
               && cellSyllable.AsSpan().SequenceEqual(other.cellSyllable)
               && markerCells.AsSpan().SequenceEqual(other.markerCells)
               && charTimedStretch.AsSpan().SequenceEqual(other.charTimedStretch);
    }

    public sealed class TypingLine
    {
        public LyricLine Source { get; private set; }

        /// <summary>
        /// The line exactly as it is shown and exactly as it must be typed: the concatenated cell
        /// chars. Equal to <c>Source.RawText</c> under the Literate mod (its escaped marks plain) and to
        /// <see cref="Typeability.ToDefaultStream"/> of it otherwise. Never re-derived anywhere
        /// else: the stage renders the same cells this is built from.
        /// </summary>
        public string DisplayText { get; }

        private bool japanese;
        private LyricLine? japaneseAuthoredLine;

        /// <summary>The line as the map writes it. Under Polyglot, <see cref="Source"/> is the original already cut into words.</summary>
        internal LyricLine Authored => japaneseAuthoredLine ?? Source;

        private JapaneseInputPlan? japaneseInput;
        private bool japaneseInputEra3 = true;
        private bool japaneseAuthoredReadings = true;
        private bool legacyJapaneseAlignment;
        private bool legacyJapaneseSyllables;
        internal JapaneseInputPlan? JapaneseInput => japanese ? japaneseInput ??= JapaneseInputPlan.Create(DisplayText, japaneseAuthoredLine, japaneseWordTiming, era3: japaneseInputEra3, characterTiming: japaneseCharacterTiming,
                                                                    authoredReadings: japaneseAuthoredReadings, legacyAlignment: legacyJapaneseAlignment, legacySyllables: legacyJapaneseSyllables, literate: rawCellIndices == null).SplitAtHolds(i => Cells[i].HoldEnd != null) : null;

        /// <summary>Select the romaji input plan's era (see <see cref="TypingEngine.JapaneseInputEra3"/>) on the same cells.</summary>
        internal void SetJapaneseInputEra3(bool enabled)
        {
            if (japaneseInputEra3 == enabled)
                return;

            japaneseInputEra3 = enabled;
            japaneseInput = null;
        }

        /// <summary>
        /// Select the authored reading era (see <see cref="TypingEngine.JapaneseAuthoredReadings"/>) on the same
        /// cells. The plan's readings set each character's minimum romaji inputs and end target, so those are laid
        /// again from the new plan, starting from the blank state a build starts them in.
        /// </summary>
        internal void SetJapaneseAuthoredReadings(bool enabled)
        {
            if (japaneseAuthoredReadings == enabled)
                return;

            japaneseAuthoredReadings = enabled;
            japaneseInput = null;
            if (!japanese || !japaneseCharacterTiming)
                return;

            foreach (var cell in Cells)
            {
                cell.EndTargetTime = null;
                cell.MinimumRomajiInputs = 0;
            }

            configureJapaneseEndpoints();
        }

        public IReadOnlyList<TypingCell> Cells { get; }

        public double StartTime { get; }

        public double EndTime { get; }

        public double SingEndTime { get; }

        /// <summary>
        /// Where the caret's SWEEP closes: the LAST WORD's own end (the last token's unit
        /// <see cref="TimedUnit.EndTime"/>), never earlier than the line's last typeable target.
        ///
        /// <para>Deliberately NOT <see cref="SingEndTime"/> (backlog 245). Every INTERIOR word is
        /// closed by its own inter-word space cell, whose target is that word's unit end, so its
        /// sweep is bounded by its own word block on both sides. The last word has no space cell
        /// after it, so before 245 the tail anchor here was the line's sung-end flag, and a mapper
        /// dragging that flag in the editor stretched or squeezed the caret's crawl across the last
        /// word's final CHARACTER while the word block itself had not moved. The flag is a
        /// vocal-end estimate (persisted as end_ms) and a hard seal deadline lives on
        /// <see cref="EndTime"/>; neither is a statement about how fast the last word is sung.</para>
        ///
        /// <para>Freshly parsed data has the last unit's end EQUAL to <see cref="SingEndTime"/>
        /// (pinned by LrcParserTest), so this only diverges once an editor drag breaks that
        /// equality. <see cref="SingEndTime"/> remains the fallback for a line carrying no units at
        /// all, which no decoder produces. The lower bound is the same monotonicity guard the
        /// polyline needs everywhere else: inverted authored data must not hand the tail a
        /// backwards segment.</para>
        ///
        /// <para>Display only: no judged quantity reads it. Per-character targets and syllable sung
        /// spans take each token's own unit bounds in <see cref="FromLyricLine"/>, so a stored
        /// replay re-derives byte-identically across this change.</para>
        /// </summary>
        public double SweepEndTime { get; private set; }

        /// <summary>
        /// When this line becomes typeable: a constant cue lead before its first typeable cell's
        /// target (<see cref="TypingEngine.CUE_LEAD_MS"/>), never earlier than <see cref="StartTime"/>
        /// (the shared boundary; the previous line cannot seal before it). Independent of the
        /// boundary otherwise: a line whose vocals start late in its window activates late, and
        /// the gap in between is a dead zone where no line is active.
        /// </summary>
        public double ActivationTime { get; private set; }

        /// <summary>
        /// When this line's vocals actually begin: the first typeable cell's target time, falling
        /// back to <see cref="StartTime"/> for a line with no typeable cells. Together with the
        /// previous line's <see cref="SingEndTime"/> this measures the *perceived* instrumental
        /// stretch between two lines (what a player hears as "no lyrics").
        /// </summary>
        public double FirstVocalTime { get; private set; }

        /// <summary>
        /// Extra typeable time past <see cref="EndTime"/> before the engine may force-seal an
        /// incomplete line. Positive when source vocals overrun the boundary (overlapping lines)
        /// or when the last cell's target sits on the boundary itself.
        /// </summary>
        public double SealGraceMs { get; private set; }

        public int TypeableCount { get; }

        public bool HasFreestyleCells { get; }

        /// <summary>Whether this line was flattened under the Shorthand mod.</summary>
        public bool Shorthand { get; private set; }

        /// <summary>Whether this line was flattened under the Spaceless mod (every inter-word space completed).</summary>
        public bool Spaceless { get; private set; }

        /// <summary>
        /// The line's SYLLABLE groups (backlog 174): ordered, non-overlapping cell ranges, one per
        /// syllable of each whitespace token, with the time span each syllable is sung over. Built
        /// ALWAYS (cheap, pure) regardless of engine mode, so rendering and tests can read them even
        /// when <see cref="TypingEngine.SyllableTiming"/> is off. That is load-bearing, not merely
        /// tidy: the sung-group highlight renders off these groups whatever the engine is judging
        /// on, which is what lets a Release build show it at all.
        ///
        /// <para>Coverage is PARTIAL, and every consumer must tolerate a gap (backlog 178 weakened
        /// this from "every typeable non-space cell belongs to exactly one group"). Three kinds of
        /// cell belong to no group: a SPACE cell (the inter-word gap, or a hyphen turned into a
        /// typed space), a cell the default stream produced from punctuation a forced split
        /// isolated, and every cell of a token that is not a syllabifiable English word
        /// (<see cref="Syllabifier.IsSyllabifiable"/>: "wooooooords", "heyyyyy", "ohhh"). Membership
        /// must therefore be read through <see cref="SyllableIndexOf"/> rather than by range: a
        /// mid-token hyphen-space, and now a whole stylised word, can sit positionally inside a
        /// group's cell range while being in no group. Groups themselves never straddle a token, so
        /// an ungrouped token leaves a gap BETWEEN groups rather than a hole inside one.</para>
        ///
        /// <para>These are the AUTHORED groups (backlog 363, <see cref="AuthoredGrouping"/>): a word
        /// the mapper did not subdivide is one group over its unit, so nothing here is invented at
        /// gameplay. The automatic syllabifier's natural cut survives only as
        /// <see cref="NaturalGrouping"/>, the grouping a replay stored before
        /// <see cref="TypingEngine.AuthoredSyllablesOnly"/> re-derives on; a consumer that has an
        /// engine reads <see cref="GroupingFor"/> rather than this.</para>
        /// </summary>
        public IReadOnlyList<SyllableGroup> Syllables => AuthoredGrouping.Groups;

        /// <summary>
        /// The live grouping (backlog 363): only the mapper's own subdivisions and pauses split a
        /// word, and a syllabifiable word with neither is ONE group spanning [unit start, unit end].
        /// A stylised spelling (<see cref="Syllabifier.IsSyllabifiable"/> false) stays ungrouped.
        /// What <see cref="Syllables"/>, <see cref="SyllableIndexOf"/>,
        /// <see cref="SyllableMarkerCells"/> and <see cref="IsCharTimedStretch"/> read.
        /// </summary>
        public SyllableGrouping AuthoredGrouping { get; private set; }

        /// <summary>
        /// The STORED-ERA grouping (backlog 363): as <see cref="AuthoredGrouping"/>, except that a
        /// syllabifiable word with no authored boundary and no usable pause is cut at
        /// <see cref="Syllabifier.SplitPoints"/> into natural groups whose spans are read off the
        /// flat-ramp targets, which is what every replay recorded before
        /// <see cref="TypingEngine.AuthoredSyllablesOnly"/> was judged, lit and paced on. The same
        /// instance as <see cref="AuthoredGrouping"/> on a line where the two agree.
        /// </summary>
        public SyllableGrouping NaturalGrouping { get; private set; }

        /// <summary>
        /// <see cref="AuthoredGrouping"/> when <paramref name="authoredSyllablesOnly"/> (every live
        /// run), <see cref="NaturalGrouping"/> otherwise (a stored replay without the era bit).
        /// </summary>
        public SyllableGrouping GroupingFor(bool authoredSyllablesOnly)
            => authoredSyllablesOnly ? AuthoredGrouping : NaturalGrouping;

        /// <summary>
        /// Ascending display-cell indices at which a MID-WORD syllable boundary should be marked
        /// (backlog 225). Marker <c>i</c> means "the boundary sits in the inter-character gap
        /// immediately LEFT of cell i", which is that cell's own left edge, so a renderer needs no
        /// arithmetic of its own and cannot land the mark half a character away from the cut.
        ///
        /// <para>An entry exists for every surviving syllable group after the first within a word.
        /// Since backlog 363 every such split is AUTHORED (a mapper's subdivision, or the cut an
        /// authored pause makes): a word the mapper did not subdivide is one group and has nothing
        /// to mark, and the automatic split's marks survive only on <see cref="NaturalGrouping"/>,
        /// which a display shows while it plays back a replay stored before that change. A word the
        /// syllabifier leaves ungrouped has no boundaries to mark.</para>
        ///
        /// <para>Read STRAIGHT OFF the compacted groups, so the mark and the judgement cannot
        /// disagree: the cell recorded here is <see cref="SyllableGroup.StartCell"/> of the group the
        /// boundary opens. Authored and automatic markers therefore follow the same groups as
        /// judgement. A group compaction dropped (it owned no cell) leaves
        /// no mark, and neither does the FIRST surviving group of a word, since with nothing of that
        /// word rendered to its left there is no interior gap to mark. The count can therefore be
        /// smaller than <c>SyllableBoundaries.Count</c> on an over-forced short word. Every entry
        /// is strictly inside the line.</para>
        ///
        /// <para>Derived WRITE-ONLY at construction, in the style of <see cref="buildCharTimedStretch"/>:
        /// nothing here feeds a target, a span, a group or the replay CONFIG frame, so a line built
        /// before this existed flattens byte-identically.</para>
        /// </summary>
        public IReadOnlyList<int> SyllableMarkerCells => AuthoredGrouping.MarkerCells;

        /// <summary>
        /// The line's WORDS (one per whitespace token that owns at least one cell), in token order,
        /// with the sung span of each. Read only by the Easy mod's shelter rule
        /// (<see cref="TypingEngine.WordShelter"/>); every other consumer of the timing uses
        /// <see cref="Syllables"/> and the per-cell targets. See <see cref="WordGroup"/>.
        /// </summary>
        public IReadOnlyList<WordGroup> Words { get; private set; }

        /// <summary>Per display cell, the index into <see cref="Words"/> or -1 (space cells, and cells of a token the default stream deleted).</summary>
        private readonly int[] cellWord;

        /// <summary>
        /// Index into <see cref="Words"/> of the word that owns cell <paramref name="cellIndex"/>, or
        /// -1 when the cell is in no word (space cells, and any out-of-range index). The word-level
        /// twin of <see cref="SyllableIndexOf"/>, and read through a method for the same reason: a
        /// hyphen-turned-space is one unit but two cell runs, so word membership cannot be recomputed
        /// downstream by counting.
        /// </summary>
        public int WordIndexOf(int cellIndex)
            => cellIndex >= 0 && cellIndex < cellWord.Length ? cellWord[cellIndex] : -1;

        /// <summary>
        /// Index into <see cref="Syllables"/> of the group that judges cell
        /// <paramref name="cellIndex"/>, or -1 when the cell is in no group (space cells, and any
        /// out-of-range index).
        /// </summary>
        public int SyllableIndexOf(int cellIndex) => AuthoredGrouping.IndexOf(cellIndex);

        /// <summary>
        /// Whether cell <paramref name="cellIndex"/> is a STRETCH cell (backlog 209): one whose
        /// identity does not say WHEN inside its syllable it was meant to be pressed, so the span
        /// rule would hand it a delta of 0 for a press anywhere in the syllable. Two kinds qualify:
        ///
        /// <list type="bullet">
        /// <item>a FREESTYLE cell (<see cref="TypingCell.IsFreestyle"/>), which accepts any key at
        /// all, so a mashed section of them is indistinguishable from a played one; and</item>
        /// <item>a cell inside a run of THREE OR MORE consecutive cells of the same syllable whose
        /// characters fold equal (<see cref="Typeability.Fold"/>): the "000" of "1000", the "yyyy"
        /// of a subtimed "hey|yyyy". The keys are interchangeable, so the run can be typed out in
        /// one burst.</item>
        /// </list>
        ///
        /// <para>THREE is the threshold, and it is <see cref="Syllabifier.IsSyllabifiable"/>'s own:
        /// that gate calls a word stylised at three identical letters, so an ordinary doubled letter
        /// ("goo", "all") is a normal spelling and keeps the syllable span it is sung across. Runs
        /// are cut at the syllable boundary, because a span is what the rule hands out: two 'y's in
        /// one syllable and two in the next are two runs of two, each judged on its own span.</para>
        ///
        /// <para>Derived at construction and purely structural, so it says nothing about which rule
        /// is in force: <see cref="TypingEngine.CharTimedStretch"/> decides whether the judgement
        /// seam reads it (see <c>TypingEngine.judgedDeltaFor</c>). Deliberately NOT a grouping
        /// change: these cells stay in their syllable, because the lyric stack lights GROUPS and an
        /// ungrouped stretch would stop being highlighted while it is sung.</para>
        /// </summary>
        public bool IsCharTimedStretch(int cellIndex) => AuthoredGrouping.IsCharTimedStretch(cellIndex);

        /// <summary>
        /// Piecewise-linear anchor points for <see cref="SungPositionAt"/>:
        /// (StartTime, 0), each typeable cell's (TargetTime, displayIndex), (SweepEndTime, Cells.Count).
        /// A held cell anchors at (HoldStart, displayIndex) and (HoldEnd, displayIndex + 1) instead.
        /// Times are clamped monotonic non-decreasing at construction.
        /// </summary>
        private readonly List<(double time, double index)> sungPoints;
        private readonly double lastUnitEnd;
        private Func<TypingLine>? alignedTimingFactory;
        private double[]? alignedTargets;
        private double alignedSealGrace;
        private double[]? legacyTargets;
        private double legacySealGrace;
        private bool alignedSubdivisionTargets;

        /// <summary>
        /// The targets under <see cref="TypingEngine.HoldLeadIn"/> (backlog 494), one array per subdivision era,
        /// hand-offs included; null on a line with no usable hold, where the era moves nothing. The legacy
        /// array comes from this line's own build, the aligned one from the aligned build
        /// (<see cref="alignedTimingFactory"/>) when that is first needed.
        /// </summary>
        private double[]? legacyLeadInTargets;

        /// <inheritdoc cref="legacyLeadInTargets"/>
        private double[]? alignedLeadInTargets;

        private bool holdLeadIn;
        private bool japaneseWordTiming = true;
        private bool japaneseCharacterTiming;
        private int[]? rawCellIndices;
        private Func<bool, bool, TypingLine>? japaneseTimingFactory;
        private TypingLine? legacyJapaneseTiming;
        private TypingLine? wordJapaneseTiming;

        /// <summary>Select Japanese word timing without replacing cells held by the renderer.</summary>
        internal void SetJapaneseWordTiming(bool enabled)
        {
            if (japaneseCharacterTiming)
            {
                japaneseWordTiming = enabled;
                return;
            }
            if (!japanese || japaneseWordTiming == enabled)
                return;

            var timing = enabled ? wordJapaneseTiming ??= japaneseTimingFactory!(true, false)
                                 : legacyJapaneseTiming ??= japaneseTimingFactory!(false, false);
            timing.SetAlignedSubdivisionTargets(alignedSubdivisionTargets);
            timing.SetHoldLeadIn(holdLeadIn);
            if (timing.DisplayText != DisplayText)
                throw new InvalidOperationException("Japanese timing eras must have the same display cells.");

            japaneseWordTiming = enabled;
            japaneseInput = null;
            Source = timing.Source;
            rawCellIndices = timing.rawCellIndices;
            AuthoredGrouping = timing.AuthoredGrouping;
            NaturalGrouping = timing.NaturalGrouping;
            Words = timing.Words;
            Array.Copy(timing.cellWord, cellWord, cellWord.Length);
            for (int i = 0; i < Cells.Count; i++)
                Cells[i].TargetTime = timing.Cells[i].TargetTime;
            takeHoldsFrom(timing);
            SealGraceMs = timing.SealGraceMs;
            alignedTimingFactory = timing.alignedTimingFactory;
            alignedTargets = timing.alignedTargets;
            alignedSealGrace = timing.alignedSealGrace;
            legacyTargets = timing.legacyTargets;
            legacySealGrace = timing.legacySealGrace;
            rebuildSungPoints();
        }

        internal void SetJapaneseCharacterTiming(bool enabled)
        {
            if (!japanese || japaneseCharacterTiming == enabled)
                return;
            var timing = japaneseTimingFactory!(japaneseWordTiming, enabled);
            timing.SetAlignedSubdivisionTargets(alignedSubdivisionTargets);
            timing.SetHoldLeadIn(holdLeadIn);
            japaneseCharacterTiming = enabled;
            japaneseInput = null;
            Source = timing.Source;
            rawCellIndices = timing.rawCellIndices;
            AuthoredGrouping = timing.AuthoredGrouping;
            NaturalGrouping = timing.NaturalGrouping;
            Words = timing.Words;
            Array.Copy(timing.cellWord, cellWord, cellWord.Length);
            alignedTimingFactory = timing.alignedTimingFactory;
            alignedTargets = timing.alignedTargets;
            legacyTargets = timing.legacyTargets;
            SealGraceMs = timing.SealGraceMs;
            alignedSealGrace = timing.alignedSealGrace;
            legacySealGrace = timing.legacySealGrace;
            alignedSubdivisionTargets = timing.alignedSubdivisionTargets;
            for (int i = 0; i < Cells.Count; i++)
            {
                Cells[i].TargetTime = timing.Cells[i].TargetTime;
                Cells[i].EndTargetTime = timing.Cells[i].EndTargetTime;
                Cells[i].MinimumRomajiInputs = timing.Cells[i].MinimumRomajiInputs;
            }
            takeHoldsFrom(timing);
            rebuildSungPoints();
        }

        /// <summary>The holds of the same cells in another Japanese timing era, with the targets that lead into them.</summary>
        private void takeHoldsFrom(TypingLine timing)
        {
            legacyLeadInTargets = timing.legacyLeadInTargets;
            alignedLeadInTargets = timing.alignedLeadInTargets;

            for (int i = 0; i < Cells.Count; i++)
            {
                Cells[i].HoldStart = timing.Cells[i].HoldStart;
                Cells[i].HoldEnd = timing.Cells[i].HoldEnd;
                Cells[i].HoldKeyTime = timing.Cells[i].HoldKeyTime;
                Cells[i].HoldTickTimes = timing.Cells[i].HoldTickTimes;
                Cells[i].HandsOffFrom = timing.Cells[i].HandsOffFrom;
            }
        }

        private void configureJapaneseEndpoints()
        {
            if (!japaneseCharacterTiming || JapaneseInput == null)
                return;
            for (int i = 0; i < Cells.Count; i++)
            {
                string? reading = JapaneseInput.CharacterReadingAt(i);
                if (reading == null)
                    continue;
                Cells[i].MinimumRomajiInputs = JapaneseRomaji.MinimumInputs(reading, i + 1 < Cells.Count ? JapaneseInput.CharacterReadingAt(i + 1) ?? "" : "");
                if (Cells[i].MinimumRomajiInputs > 2)
                    Cells[i].EndTargetTime = JapaneseCharacterEnd(i);
            }
            for (int i = 0; i < Cells.Count; i++)
            {
                var group = JapaneseInput.At(i);
                if (group == null || group.StartCell != i)
                    continue;
                string? input = JapaneseRomaji.ShortestInput(group.Reading, JapaneseInput.Following(group));
                int[]? ends = input == null ? null : JapaneseRomaji.InputEnds(group.Reading, input, JapaneseInput.Following(group));
                if (ends == null)
                    continue;
                int kana = 0, previous = 0;
                for (int c = group.StartCell; c < group.EndCellExclusive; c++)
                {
                    kana += (JapaneseInput.CharacterReadingAt(c) ?? "").Length;
                    int end = kana > 0 && kana <= ends.Length ? ends[kana - 1] : previous;
                    Cells[c].MinimumRomajiInputs = Math.Max(1, end - previous);
                    previous = end;
                }
            }
        }

        /// <summary>
        /// The end of a Japanese character's sung span, including authored rests. On a held character it is when the key
        /// that is held is due: the ones before it lead there.
        /// </summary>
        internal double JapaneseCharacterEnd(int cell)
        {
            if (Cells[cell].HoldEnd is double held)
                return Math.Max(Cells[cell].TargetTime, Cells[cell].HoldKeyTime ?? held);

            return JapaneseSungEnd(cell);
        }

        /// <summary><see cref="JapaneseCharacterEnd"/>, whether or not the character is held.</summary>
        internal double JapaneseSungEnd(int cell)
        {
            double end = Source.Units.LastOrDefault()?.EndTime ?? Source.SingEndTime;
            int raw = rawCellIndices?[cell] ?? cell;
            int offset = 0;
            foreach (var unit in Source.Units)
            {
                if (raw >= offset && raw < offset + unit.Text.Length)
                {
                    int local = raw - offset;
                    int ordinal = unit.Text.Take(local).Count(Typeability.IsPolyglotTypeCell);
                    double[] targets = CellTargetsFor(unit, unit.Text.Count(Typeability.IsPolyglotTypeCell), Typeability.IsPolyglotTypeCell);
                    end = ordinal + 1 < targets.Length ? targets[ordinal + 1] : unit.EndTime;
                    // A hold moves the letters round it, so the next one's own target is asked.
                    if (!unit.Objects.IsEmpty && nextLetterIn(unit, offset, cell) is int next)
                        end = Cells[next].TargetTime;
                    foreach (var pause in unit.Pauses)
                        if (pause.SplitChar > local && unit.Text.Take(pause.SplitChar).Count(Typeability.IsPolyglotTypeCell) == ordinal + 1)
                            end = pause.StartTime;
                    break;
                }
                offset += unit.Text.Length + 1;
            }
            return Math.Max(Cells[cell].TargetTime, end);
        }

        /// <summary>The first cell after <paramref name="cell"/> that is a letter of the same word, which starts at <paramref name="offset"/> in the raw text.</summary>
        private int? nextLetterIn(TimedUnit unit, int offset, int cell)
        {
            for (int i = cell + 1; i < Cells.Count; i++)
            {
                int local = (rawCellIndices?[i] ?? i) - offset;

                if (local >= unit.Text.Length)
                    return null;

                if (local >= 0 && Typeability.IsPolyglotTypeCell(unit.Text[local]))
                    return i;
            }

            return null;
        }

        /// <summary>Switch timing eras without replacing cells referenced by the renderer or engine.</summary>
        internal void SetAlignedSubdivisionTargets(bool aligned)
        {
            if (alignedSubdivisionTargets == aligned)
                return;

            if (alignedTargets == null)
            {
                captureLegacyTargets();

                var alignedTiming = alignedTimingFactory!();
                alignedTargets = alignedTiming.Cells.Select(c => c.TargetTime).ToArray();
                alignedSealGrace = alignedTiming.SealGraceMs;
                // The aligned build keeps ITS lead-in targets in the field this build keeps the legacy ones in.
                alignedLeadInTargets = alignedTiming.legacyLeadInTargets;
                alignedTimingFactory = null;
            }

            alignedSubdivisionTargets = aligned;
            applyTargetEra();
        }

        /// <summary>
        /// Switch the hold lead-in era (<see cref="TypingEngine.HoldLeadIn"/>, backlog 494) without replacing
        /// cells referenced by the renderer or engine. A line with no usable hold has nothing to switch.
        /// </summary>
        internal void SetHoldLeadIn(bool leadIn)
        {
            if (holdLeadIn == leadIn)
                return;

            holdLeadIn = leadIn;

            if (legacyLeadInTargets == null)
                return;

            // Before the cells change, and so before any aligned swap could need them (see SetAlignedSubdivisionTargets).
            captureLegacyTargets();
            applyTargetEra();
        }

        /// <summary>
        /// Keep this build's own hold-free targets before the first era switch overwrites them. Only ever
        /// called while the cells still hold them: neither era has been switched on yet.
        /// </summary>
        private void captureLegacyTargets()
        {
            if (legacyTargets != null)
                return;

            legacyTargets = Cells.Select(c => c.TargetTime).ToArray();
            legacySealGrace = SealGraceMs;
        }

        /// <summary>
        /// Put the targets of the selected subdivision era and hold lead-in era on the cells. The lead-in
        /// moves targets only: the seal grace stays the subdivision era's own, measured before any hold moved
        /// a letter (as the hand-off's later targets are not measured either).
        /// </summary>
        private void applyTargetEra()
        {
            double[] targets = alignedSubdivisionTargets
                ? (holdLeadIn ? alignedLeadInTargets : null) ?? alignedTargets!
                : (holdLeadIn ? legacyLeadInTargets : null) ?? legacyTargets!;

            for (int i = 0; i < Cells.Count; i++)
                Cells[i].TargetTime = targets[i];
            SealGraceMs = alignedSubdivisionTargets ? alignedSealGrace : legacySealGrace;
            configureJapaneseEndpoints();
            rebuildSungPoints();
        }

        private TypingLine(LyricLine source, IReadOnlyList<TypingCell> cells, double sealGraceMs, SyllableGrouping authored, SyllableGrouping natural, WordGroup[] words, int[] cellWord, double lastUnitEnd,
                           int[]? jamoHead = null)
        {
            Source = source;
            this.lastUnitEnd = lastUnitEnd;
            this.jamoHead = jamoHead;
            AuthoredGrouping = authored;
            NaturalGrouping = natural.SameAs(authored) ? authored : natural;
            Words = words;
            this.cellWord = cellWord;

            var display = new System.Text.StringBuilder(cells.Count);

            foreach (var cell in cells)
                display.Append(cell.Expected);

            DisplayText = display.ToString();
            Cells = cells;
            StartTime = source.StartTime;
            EndTime = source.EndTime;
            SingEndTime = source.SingEndTime;
            SealGraceMs = sealGraceMs;

            int typeable = 0;

            foreach (var c in cells)
            {
                if (c.IsTypeable)
                    typeable++;
                if (c.IsFreestyle)
                    HasFreestyleCells = true;
            }

            TypeableCount = typeable;

            sungPoints = new List<(double, double)>(typeable + 2);
            rebuildSungPoints();
        }

        private void rebuildSungPoints()
        {
            sungPoints.Clear();
            sungPoints.Add((StartTime, 0));
            double? firstTypeableTarget = null;

            foreach (var c in Cells)
            {
                if (c.IsTypeable)
                {
                    firstTypeableTarget = c.TargetTime;
                    break;
                }
            }

            ActivationTime = firstTypeableTarget is double first
                ? Math.Max(StartTime, first - TypingEngine.CUE_LEAD_MS)
                : StartTime;

            FirstVocalTime = firstTypeableTarget ?? StartTime;

            // Pre-build the sung-position polyline, clamping times monotonic.
            double lastTime = StartTime;

            for (int i = 0; i < Cells.Count; i++)
            {
                // An auto-completed cell is still sung, so it keeps its point.
                if (!Cells[i].IsTypeable && !Cells[i].IsAutoCompleted)
                    continue;

                // A held cell's sweep spans its letter and track from the hold's start to its end (display only).
                double t = Math.Max(Cells[i].HoldStart ?? Cells[i].TargetTime, lastTime);
                sungPoints.Add((t, i));
                lastTime = t;

                if (Cells[i].HoldEnd is double holdEnd)
                {
                    t = Math.Max(holdEnd, lastTime);
                    sungPoints.Add((t, i + 1));
                    lastTime = t;
                }
            }

            // The tail anchor is the LAST WORD's own end, not the line's sung-end flag: see
            // SweepEndTime. Math.Max keeps the polyline monotonic against inverted authored data,
            // exactly as the per-cell clamp above does (SungPositionAt's walk, its clamped ends and
            // UnderlinePace's spans all assume non-decreasing times).
            SweepEndTime = Math.Max(lastUnitEnd, lastTime);
            sungPoints.Add((SweepEndTime, Cells.Count));
        }

        /// <summary>
        /// Fractional display-cell index in [0, Cells.Count]: piecewise-linear through
        /// (StartTime, 0) .. (TargetTime_j, displayIndex_j) .. (SweepEndTime, Cells.Count),
        /// clamped outside, zero-length time segments skipped (position jumps).
        /// </summary>
        public double SungPositionAt(double time)
        {
            if (time <= sungPoints[0].time)
                return sungPoints[0].index;

            if (time >= sungPoints[^1].time)
                return sungPoints[^1].index;

            // Left anchor: the LAST point with point.time <= time (this skips zero-length segments;
            // among points sharing one time we anchor at the greatest index).
            int left = 0;

            for (int i = 1; i < sungPoints.Count; i++)
            {
                if (sungPoints[i].time <= time)
                    left = i;
                else
                    break;
            }

            var (t0, v0) = sungPoints[left];
            var (t1, v1) = sungPoints[left + 1];

            if (t1 <= t0)
                return v1; // degenerate tail segment

            return v0 + (v1 - v0) * (time - t0) / (t1 - t0);
        }

        /// <summary>
        /// Flattens an authored line into the cell list gameplay judges and the stage renders.
        ///
        /// <para><paramref name="literate"/> selects WHICH STREAM the cells carry. Off (default):
        /// the cells are <see cref="Typeability.ToDefaultStream"/> of the authored text, so
        /// capitals fold to lower case, a hyphen becomes a typed space and every other supported
        /// mark is gone; that is what the player types AND what the display shows, because both
        /// read these same cells. On: one cell per authored char, punctuation and capitals
        /// included, every one of them typeable.</para>
        ///
        /// <para>Letter timings are IDENTICAL in both modes: the per-word char spread below counts
        /// only <see cref="Typeability.IsCell"/> chars (never punctuation), so turning the mod on
        /// adds cells without moving any of the existing ones.</para>
        ///
        /// <para><paramref name="alignSubdivisionTargets"/> selects the TARGET ERA, exactly as
        /// <see cref="TypingEngine.AlignSubdivisionTargets"/> does for an engine's lines: off (the
        /// default, and every stored replay without the extended bit), the legacy targets; on, the
        /// editor's effective character cuts every live run is judged on. It goes through the same
        /// lazy aligned build the engine's setter uses, so the result is cell for cell what a live
        /// engine holds.</para>
        ///
        /// <para>Word objects (holds) apply here; a line without them flattens as before.
        /// <paramref name="holdLeadIn"/> selects the HOLD LEAD-IN era the same way
        /// <paramref name="alignSubdivisionTargets"/> selects the target era (see
        /// <see cref="TypingEngine.HoldLeadIn"/>): off (the default, and every stored replay without the
        /// extended bit), a held letter keeps its even-spread target; on, it is due at its hold's start.</para>
        ///
        /// <para><paramref name="spaceless"/> (the Spaceless mod) completes every space cell for the
        /// player (see <see cref="completeSpaces"/>); nothing else moves.</para>
        /// </summary>
        public static TypingLine FromLyricLine(LyricLine line, bool literate = false, bool alignSubdivisionTargets = false, bool shorthand = false, bool spaceless = false,
                                               bool holdLeadIn = false)
            => withTargetEra(build(line, literate, CellRules.Default, null, null, shorthand: shorthand, spaceless: spaceless, wordObjects: true), alignSubdivisionTargets, holdLeadIn);

        private static TypingLine withTargetEra(TypingLine line, bool alignSubdivisionTargets, bool holdLeadIn = false)
        {
            if (alignSubdivisionTargets)
                line.SetAlignedSubdivisionTargets(true);

            if (holdLeadIn)
                line.SetHoldLeadIn(true);

            return line;
        }

        /// <summary>
        /// Flattens <paramref name="line"/> for a play that may carry the POLYGLOT mod (backlog 331).
        /// Off, this is exactly <see cref="FromLyricLine"/>. On, every word that
        /// records an original is played in it instead of its romanised text (see
        /// <see cref="PolyglotLine"/>, which derives the line the cells are cut from and joins
        /// Japanese words regardless of authored original-script spaces), under the Polyglot character
        /// rules: any script's letters, marks and digits
        /// are cells (<see cref="Typeability.IsPolyglotCell"/>), any script's punctuation is a
        /// Literate cell, and the default stream drops every other character. On a line with no
        /// original anywhere the cells are the romanised ones, byte for byte.
        /// A hold is played only where the mapper marked it in the original (<see cref="OriginalHolds"/>); any
        /// other is a plain press.
        /// </summary>
        /// <param name="line">The authored line.</param>
        /// <param name="literate">The Literate mod: case and punctuation of whichever text is played.</param>
        /// <param name="polyglot">The Polyglot mod.</param>
        /// <param name="language">The language the map's originals are romanised under (see
        /// <see cref="LyricOriginals.RomanisationLanguage"/>), which is what lets the romanised
        /// syllable cuts be carried back onto the original.</param>
        /// <param name="alignSubdivisionTargets">The target era (see <see cref="FromLyricLine"/>).</param>
        /// <param name="japaneseWordTiming">Ignore romanised subdivisions within Japanese words.</param>
        /// <param name="japaneseCharacterTiming">Use subdivisions aligned to the original characters.</param>
        /// <param name="legacyJapaneseSpaces">The Japanese SPACE era of a replay recorded without
        /// extended bit 8 (see <see cref="PolyglotLine.Derive"/>). Unlike the timing eras it changes
        /// the CELL LIST, so it is fixed here, at construction, and every era swap keeps it.</param>
        /// <param name="shorthand">The Shorthand mod; incompatible with Polyglot.</param>
        /// <param name="spaceless">The Spaceless mod; incompatible with Polyglot, and ignored under it
        /// exactly as <paramref name="shorthand"/> is (the engine does the same, see
        /// <see cref="TypingEngine.Spaceless"/>), so a stack claiming both still cuts one cell list.</param>
        /// <param name="holdLeadIn">The hold lead-in era (see <see cref="FromLyricLine"/>).</param>
        /// <param name="japaneseAuthoredReadings">The Japanese authored reading era (see
        /// <see cref="TypingEngine.JapaneseAuthoredReadings"/>), which every Japanese timing era swap keeps.</param>
        /// <param name="legacyJapaneseAlignment">Preserve the caption gaps and duplicate cuts of older recordings.</param>
        /// <param name="legacyJapaneseSyllables">Cut a reading inside a syllable, for older recordings (see
        /// <see cref="JapaneseCharacterReadings.Split"/>). Every recording with the older alignment is one of them.</param>
        public static TypingLine ForMods(LyricLine line, bool literate, bool polyglot, string? language, bool alignSubdivisionTargets = false, bool japaneseWordTiming = true, bool japaneseCharacterTiming = false,
                                         bool legacyJapaneseSpaces = false, bool shorthand = false, bool spaceless = false, bool holdLeadIn = false, bool japaneseAuthoredReadings = true,
                                         bool legacyJapaneseAlignment = false, bool legacyJapaneseSyllables = false)
        {
            if (!polyglot)
                return FromLyricLine(line, literate, alignSubdivisionTargets, shorthand, spaceless, holdLeadIn);

            legacyJapaneseSyllables |= legacyJapaneseAlignment;
            var derived = PolyglotLine.Derive(line, language, japaneseWordTiming, japaneseCharacterTiming, legacyJapaneseSpaces, legacyJapaneseAlignment, legacyJapaneseSyllables);
            var result = withTargetEra(build(derived.Line, literate, CellRules.Polyglot, derived.NaturalSplits, derived.RawCluster, wordObjects: true), alignSubdivisionTargets, holdLeadIn);
            result.japanese = JapaneseReading.IsJapanese(language);
            result.japaneseAuthoredLine = derived.InputLine;
            result.japaneseWordTiming = japaneseWordTiming;
            result.japaneseCharacterTiming = japaneseCharacterTiming;
            result.japaneseAuthoredReadings = japaneseAuthoredReadings;
            result.legacyJapaneseAlignment = legacyJapaneseAlignment;
            result.legacyJapaneseSyllables = legacyJapaneseSyllables;
            if (result.japanese)
                result.japaneseTimingFactory = (wordTiming, characterTiming) => ForMods(line, literate, true, language, japaneseWordTiming: wordTiming, japaneseCharacterTiming: characterTiming,
                    legacyJapaneseSpaces: legacyJapaneseSpaces, japaneseAuthoredReadings: result.japaneseAuthoredReadings, legacyJapaneseAlignment: legacyJapaneseAlignment, legacyJapaneseSyllables: legacyJapaneseSyllables);
            result.configureJapaneseEndpoints();
            return result;
        }

        /// <summary>
        /// The per-character rules a flattening runs under: which chars are cells, which marks the
        /// Literate mod types, and what the default stream makes of each char. The default rules are
        /// the ones every play without the Polyglot mod has always used.
        /// </summary>
        internal sealed class CellRules
        {
            public static readonly CellRules Default = new CellRules(Typeability.IsCell, Typeability.IsPunctuation, Typeability.DefaultChar);

            public static readonly CellRules Polyglot = new CellRules(Typeability.IsPolyglotTypeCell, Typeability.IsPolyglotPunctuation, Typeability.PolyglotDefaultChar);

            public readonly Func<char, bool> IsCell;
            public readonly Func<char, bool> IsLiteratePunctuation;
            public readonly Func<char, char?> DefaultChar;

            private CellRules(Func<char, bool> isCell, Func<char, bool> isLiteratePunctuation, Func<char, char?> defaultChar)
            {
                IsCell = isCell;
                IsLiteratePunctuation = isLiteratePunctuation;
                DefaultChar = defaultChar;
            }
        }

        /// <summary>
        /// Per display cell, the first cell of the HANGUL BLOCK it was cut from (a Polyglot play cuts a
        /// block into the keys that type it, see <see cref="PolyglotText"/>), or null on every line
        /// that has none. The display draws a block as one glyph over its keys.
        /// </summary>
        private readonly int[]? jamoHead;

        /// <summary>
        /// The first cell of the hangul block cell <paramref name="cellIndex"/> is a key of, or -1 for a
        /// cell that is its own glyph (every cell of every line without the Polyglot mod).
        /// </summary>
        public int JamoBlockHead(int cellIndex)
            => jamoHead != null && cellIndex >= 0 && cellIndex < jamoHead.Length ? jamoHead[cellIndex] : -1;

        private static TypingLine build(LyricLine line, bool literate, CellRules rules, PolyglotLine.NaturalSplit?[]? naturalSplits, int[]? rawCluster, bool alignSubdivisions = false,
                                        bool shorthand = false, bool spaceless = false, bool wordObjects = false)
        {
            string text = line.RawText;
            var units = line.Units;

            int n = text.Length;
            char[] expected = new char[n];
            bool[] isTypeable = new bool[n];
            double?[] targets = new double?[n];

            // The same targets under the HOLD LEAD-IN era (backlog 494, see leadIntoHolds), walked beside the
            // ones above through the same passes; only on a line whose words carry a hold, and only for word
            // objects.
            double?[]? leadInTargets = wordObjects && units.Any(u => u.Objects.Holds.Count > 0) ? new double?[n] : null;

            // First pass: walk the raw text token by token (spaces delimit tokens; token m maps to Units[m]).
            string[] tokens = text.Split(' ');
            int pos = 0;

            // The end of the LAST token's unit, which closes the sweep (see SweepEndTime). Taken
            // from the walk rather than from units[^1] so it is the same unit the last token's own
            // chars were spread across even when the two counts disagree, and so the unit-less
            // fallback to the line's sung end is written in exactly one place.
            double lastUnitEnd = line.SingEndTime;

            for (int m = 0; m < tokens.Length; m++)
            {
                string token = tokens[m];

                // Guard against malformed data where token count != unit count.
                TimedUnit? unit = units.Count > 0 ? units[Math.Min(m, units.Count - 1)] : null;

                double unitStart = unit?.StartTime ?? line.StartTime;
                double unitEnd = unit?.EndTime ?? line.SingEndTime;

                lastUnitEnd = unitEnd;

                // k = number of typeable cells in this token (freestyle slots included: the player
                // presses a key for them, so they take a share of the word's time like any letter).
                int k = 0;

                foreach (char ch in token)
                {
                    if (rules.IsCell(ch))
                        k++;
                }

                // Per-typeable-cell targets for this token, which is where syllable subdivisions AND
                // an authored pause warp the char-to-time mapping (see tokenCellTargets).
                double[] ramp = tokenCellTargets(token, unitStart, unitEnd, unit, k, rules.IsCell, alignSubdivisions);

                // The lead-in era's ramp: the same one with each usable hold's letter due at the hold's start.
                // Read off the unit the hold half (heldCellsOf) reads, which a malformed count does not reach.
                double[] leadInRamp = leadInTargets != null && m < units.Count && units[m].Objects.Holds.Count > 0
                    ? leadIntoHolds(ramp, tokenCellSegments(token, unitStart, unitEnd, unit, k, rules.IsCell, alignSubdivisions), token,
                        HeldWord.UsableHolds(units[m], rules.IsCell), rules.IsCell)
                    : ramp;

                int j = 0;

                foreach (char ch in token)
                {
                    expected[pos] = ch;

                    if (rules.IsCell(ch))
                    {
                        isTypeable[pos] = true;
                        targets[pos] = ramp[j];

                        if (leadInTargets != null)
                            leadInTargets[pos] = leadInRamp[j];

                        j++;
                    }
                    // else: punctuation, resolved in the second pass.

                    pos++;
                }

                // Punctuation must interpolate within the stretch on its authored side of a
                // pause. Interpolating across the whole token would put marks inside the silence.
                // Keep the letter targets above, and use each stretch's edges for missing anchors.
                if (k < token.Length && unit != null && PausedWord.Of(token, unitStart, unitEnd, unit, rules.IsCell) is PausedWord.Cut paused)
                {
                    int tokenStart = pos - token.Length;
                    foreach (var piece in paused.Pieces)
                    {
                        interpolateUntimedTargets(targets, tokenStart + piece.FirstChar, piece.CharCount, piece.StartTime, piece.StartTime, piece.EndTime);

                        if (leadInTargets != null)
                            interpolateUntimedTargets(leadInTargets, tokenStart + piece.FirstChar, piece.CharCount, piece.StartTime, piece.StartTime, piece.EndTime);
                    }
                }

                if (m < tokens.Length - 1)
                {
                    // Inter-word space cell: preceding unit's EndTime.
                    expected[pos] = ' ';
                    isTypeable[pos] = true;
                    targets[pos] = unitEnd;

                    if (leadInTargets != null)
                        leadInTargets[pos] = unitEnd;

                    pos++;
                }
            }

            // Second pass: time the chars pass one left untimed. After Typeability.Normalize the
            // only such chars are supported PUNCTUATION (letters, digits, spaces and freestyle
            // slots were all timed above, punctuation is excluded from the per-word char spread on
            // purpose so adding a mark never moves a letter).
            //
            // A run of marks between two timed chars is spread EVENLY across the gap: mark m of a
            // run of len takes prev + (m+1)*(next-prev)/(len+1). Under the Literate mod that gives
            // every mark its own slot in the sweep instead of colliding with the letter beside it,
            // and it is the same "distribute evenly across the span you have" rule the per-word
            // char spread itself uses. A run with nothing after it (trailing punctuation, the '.'
            // of "sat.") attaches to the PRECEDING char's target; one with nothing before it (a
            // line opening on a quote) attaches to the FOLLOWING char's.
            // Paused stretches have already resolved their marks without crossing a rest.
            interpolateUntimedTargets(targets, 0, n, line.StartTime);

            // Guard: targets non-decreasing (clamp to previous if data is inverted).
            for (int i = 1; i < n; i++)
            {
                if (targets[i]!.Value < targets[i - 1]!.Value)
                    targets[i] = targets[i - 1];
            }

            // The lead-in era's targets through the same two steps, so its marks fall between its own letters
            // and a hold starting before the letter ahead of it (data the editor refuses) cannot invert them.
            if (leadInTargets != null)
            {
                interpolateUntimedTargets(leadInTargets, 0, n, line.StartTime);

                for (int i = 1; i < n; i++)
                {
                    if (leadInTargets[i]!.Value < leadInTargets[i - 1]!.Value)
                        leadInTargets[i] = leadInTargets[i - 1];
                }
            }

            TypingCell[] cells;
            List<int>? defaultSources = null;

            if (literate)
            {
                // One cell per authored char, all of them typed. A supported mark is a first-class
                // typeable cell here (and therefore COUNTABLE too: it costs a real keypress, so it
                // spends the Flashlight/Fletcher character budget like any other non-space char).
                cells = new TypingCell[n];

                for (int i = 0; i < n; i++)

                    cells[i] = new TypingCell(expected[i], isTypeable[i] || rules.IsLiteratePunctuation(expected[i]), targets[i]!.Value);

            }
            else
            {
                // The default stream. Each surviving char keeps the timing and judge tier of the
                // authored char it came from, so a hyphen-turned-space lands on the interpolated
                // slot the hyphen held between the two letters it separated.
                var sb = new System.Text.StringBuilder(n);
                var sources = new List<int>(n);
                Typeability.ProjectDefault(text, sb, sources, rules.DefaultChar);
                defaultSources = sources;

                cells = new TypingCell[sources.Count];

                for (int i = 0; i < sources.Count; i++)
                {
                    int src = sources[i];
                    cells[i] = new TypingCell(sb[i], rules.IsCell(sb[i]), targets[src]!.Value);
                }
            }

            // A last typeable cell whose target sits on the seal boundary loses the target-vs-seal
            // race every frame; grant a minimum finish window on top of any data-driven grace.
            double sealGrace = line.SealGraceMs;

            for (int i = cells.Length - 1; i >= 0; i--)
            {
                if (!cells[i].IsTypeable)
                    continue;

                if (cells[i].TargetTime >= line.EndTime - boundary_epsilon_ms)
                    sealGrace = Math.Max(sealGrace, min_boundary_grace_ms);

                break;
            }

            // BOTH groupings (backlog 363): the authored one every live run plays on, and the natural
            // one a stored replay without the era bit re-derives on. Built here, at construction,
            // because a replay's header frames arrive after the engine (and these lines) exist.
            var authored = grouping(buildSyllables(line, tokens, cells, defaultSources, naturalSplits, rules.IsCell, authoredOnly: true), cells);
            var natural = grouping(buildSyllables(line, tokens, cells, defaultSources, naturalSplits, rules.IsCell, authoredOnly: false), cells);
            var (words, cellWord) = buildWords(line, tokens, cells, defaultSources);

            // Word objects. A hold adds no cut, so the groupings above are unchanged by them.
            Dictionary<int, WordHold>? heldCells = null;
            HashSet<int>? restsAfter = null;

            if (wordObjects && units.Any(u => !u.Objects.IsEmpty))
                heldCells = heldCellsOf(units, cellPositions(tokens, n, cells.Length, defaultSources), cells, rules.IsCell, out restsAfter);

            // Last, so the groupings were cut from the full cell list: this only decides which cells are pressed.
            if (shorthand)
                cells = applyOnsetsOnly(cells, authored, heldCells);

            // Spaceless, at the same point and for the same reason: the groupings and the word
            // ranges were cut from the full cell list, so no syllable, word or hold moves.
            if (spaceless)
                cells = completeSpaces(cells);

            // The lead-in era's cell targets (backlog 494), projected exactly as the cells' own were. Like the
            // hand-off below it moves no group and no seal grace: both were cut from the hold-free targets above.
            double[]? leadInCellTargets = null;

            if (heldCells != null)
            {
                foreach (var (i, hold) in heldCells)
                {
                    cells[i].HoldStart = hold.StartTime;
                    cells[i].HoldEnd = hold.EndTime;
                    cells[i].HoldKeyTime = hold.KeyTime;
                    cells[i].HoldTickTimes = HoldTicks.UsableTicks(hold);
                }

                double[] cellTargets = cells.Select(c => c.TargetTime).ToArray();
                assignHandoffs(cells, cellWord, restsAfter, cellTargets);

                for (int i = 0; i < cells.Length; i++)
                    cells[i].TargetTime = cellTargets[i];

                if (leadInTargets != null)
                {
                    leadInCellTargets = new double[cells.Length];

                    for (int i = 0; i < cells.Length; i++)
                        leadInCellTargets[i] = leadInTargets[defaultSources?[i] ?? i]!.Value;

                    assignHandoffs(cells, cellWord, restsAfter, leadInCellTargets);
                }
            }

            var result = new TypingLine(line, cells, Math.Min(sealGrace, max_seal_grace_ms), authored, natural, words, cellWord, lastUnitEnd,
                buildJamoHeads(cells, defaultSources, rawCluster));
            // This build's own lead-in targets, whichever subdivision era it was built in (see legacyLeadInTargets).
            result.legacyLeadInTargets = leadInCellTargets;
            result.rawCellIndices = defaultSources?.ToArray();
            result.Shorthand = shorthand;
            result.Spaceless = spaceless;
            if (!alignSubdivisions)
                result.alignedTimingFactory = () => build(line, literate, rules, naturalSplits, rawCluster, alignSubdivisions: true, shorthand: shorthand, spaceless: spaceless, wordObjects: wordObjects);
            return result;
        }

        /// <summary>
        /// SHORTHAND, onsets only: only the first letter of each word and of each <paramref name="authored"/>
        /// syllable stays typed ("This is a li|ne" is typed "tialn"); the rest, every space included, is
        /// completed. Freestyle slots and held cells stay typed. Targets do not move, so no era bit is needed.
        /// </summary>
        private static TypingCell[] applyOnsetsOnly(TypingCell[] cells, SyllableGrouping authored, IReadOnlyDictionary<int, WordHold>? heldCells)
        {
            var result = new TypingCell[cells.Length];

            // The group of the last letter in the current word; null at a word start.
            int? lastGroup = null;

            for (int i = 0; i < cells.Length; i++)
            {
                var cell = cells[i];

                if (cell.Expected == ' ')
                {
                    lastGroup = null;
                    result[i] = cell.IsTypeable ? TypingCell.AutoCompleted(cell) : cell;
                    continue;
                }

                if (!cell.IsTypeable)
                {
                    result[i] = cell;
                    continue;
                }

                if (!cell.IsFreestyle && !char.IsLetterOrDigit(cell.Expected))
                {
                    result[i] = TypingCell.AutoCompleted(cell);
                    continue;
                }

                int group = authored.IndexOf(i);
                bool onset = lastGroup == null || (group >= 0 && group != lastGroup);

                lastGroup = group;

                if (onset || cell.IsFreestyle || heldCells?.ContainsKey(i) == true)
                {
                    cell.IsOnset = true;
                    result[i] = cell;
                }
                else
                    result[i] = TypingCell.AutoCompleted(cell);
            }

            return result;
        }

        /// <summary>
        /// SPACELESS: every typeable SPACE cell is completed for the player
        /// (<see cref="TypingCell.AutoCompleted"/>, the cell Shorthand completes its spaces with), so
        /// it is never typed, never judged and never counted: no nested scoring object is built for it
        /// (<c>TypeBeatHitObject.CreateNestedHitObjects</c> skips non-typeable cells), the caret hops it
        /// like any other auto-skipped cell, and it stays out of the accuracy denominator, the combo
        /// and <see cref="TypeableCount"/> alike. Every other cell is returned as it is, and no target
        /// moves, so no era bit is needed.
        /// </summary>
        private static TypingCell[] completeSpaces(TypingCell[] cells)
        {
            var result = new TypingCell[cells.Length];

            for (int i = 0; i < cells.Length; i++)
                result[i] = cells[i].IsTypeable && cells[i].Expected == ' ' ? TypingCell.AutoCompleted(cells[i]) : cells[i];

            return result;
        }

        /// <summary>
        /// The hand-off: the next typeable cell of each held cell's word follows the hold
        /// (<see cref="TypingCell.HandsOffFrom"/>), due no earlier than its end, and later cells of the word
        /// no earlier than it. Only targets move. Never run on a line without holds.
        ///
        /// <para>A held letter that ends its stretch (<paramref name="restsAfter"/>: a rest of the word cuts
        /// straight after it) hands off to nothing: the next letter opens the stretch after the rest, timed from
        /// the rest's end, which a usable hold is let go before (<see cref="HeldWord.ClearOfRest"/>).</para>
        ///
        /// <para>The targets moved are <paramref name="targets"/> (one per cell), so the one rule serves both
        /// hold lead-in eras (see <see cref="leadIntoHolds"/>); the hand-off itself is the same in both.</para>
        /// </summary>
        private static void assignHandoffs(TypingCell[] cells, int[] cellWord, IReadOnlySet<int>? restsAfter, double[] targets)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i].HoldEnd is not double end || cellWord[i] < 0 || restsAfter?.Contains(i) == true)
                    continue;

                double? floor = null;

                for (int j = i + 1; j < cells.Length && cellWord[j] == cellWord[i] && cells[j].Expected != ' '; j++)
                {
                    if (!cells[j].IsTypeable)
                        continue;

                    if (floor == null)
                    {
                        cells[j].HandsOffFrom = i;
                        floor = Math.Max(targets[j], end);
                    }

                    targets[j] = Math.Max(targets[j], floor.Value);
                }
            }
        }

        /// <summary>
        /// THE HOLD LEAD-IN (backlog 494, <see cref="TypingEngine.HoldLeadIn"/>): one token's ramp with each
        /// usable hold's letter due at the hold's start. The even spread put a held letter wherever its index
        /// fell, so a hold starting before that (Blockbuster's 'r', held from 51 ms after the 't' of "ter")
        /// opened late on every press made on time, and the letters before it were cued to instants the singer
        /// had already passed. Returns a new ramp; <paramref name="ramp"/> is left as it was.
        ///
        /// <para>For each hold, in character order: its LEAD-IN is the run of the ramp's cells from the first
        /// cell of the held cell's syllable segment (<paramref name="segments"/>, the span its ramp was spread
        /// over: a subdivision, or a paused stretch's) up to the held cell, cut short after an earlier held cell
        /// of the same segment. The held cell is due at the hold's start; the cells before it are re-spread
        /// evenly, by ramp index, between the lead-in's first target and that start. A held cell that opens its
        /// lead-in is simply due at the hold's start.</para>
        ///
        /// <para>The lead-in's first target is never before the end of an earlier hold of the token, which is
        /// where that hold's hand-off puts it anyway (<see cref="assignHandoffs"/>, run after this on the cells),
        /// so the spread is not undone by it. A hold starting at or before that first target, which the editor's
        /// cut rules refuse on a lead-in longer than one letter (<see cref="HeldWord.UsableHolds"/>), collapses its
        /// lead-in onto that target rather than running it backwards; a first-letter hold starting before the
        /// letter ahead of it is left to the build's non-decreasing guard. The letters after a hold are the
        /// hand-off's, as they always were; no group, cut or seal grace moves.</para>
        /// </summary>
        private static double[] leadIntoHolds(double[] ramp, int[] segments, string token, IReadOnlyList<WordHold> holds, Func<char, bool> isCell)
        {
            var result = (double[])ramp.Clone();
            int previousHeld = -1;
            double previousEnd = double.NegativeInfinity;

            foreach (var hold in holds)
            {
                // The held character's index among the token's ramp cells.
                int held = 0;

                for (int c = 0; c < hold.Char && c < token.Length; c++)
                {
                    if (isCell(token[c]))
                        held++;
                }

                if (held >= result.Length)
                    continue;

                int first = held;

                while (first > 0 && first - 1 > previousHeld && segments[first - 1] == segments[held])
                    first--;

                if (first == held)
                    result[held] = hold.StartTime;
                else
                {
                    double from = Math.Max(result[first], previousEnd);
                    double to = Math.Max(hold.StartTime, from);

                    for (int j = first; j <= held; j++)
                        result[j] = from + (to - from) * (j - first) / (held - first);
                }

                previousHeld = held;
                previousEnd = hold.EndTime;
            }

            return result;
        }

        /// <summary>
        /// Per cell, the usable hold on the first typeable cell of its character; null when there are none.
        /// <paramref name="restsAfter"/> collects the held cells a rest of their word follows (<see cref="HeldWord.RestFollows"/>).
        /// </summary>
        private static Dictionary<int, WordHold>? heldCellsOf(IReadOnlyList<TimedUnit> units, (int Token, int Offset)[] positions, TypingCell[] cells, Func<char, bool> isCell,
                                                             out HashSet<int>? restsAfter)
        {
            restsAfter = null;
            Dictionary<int, WordHold>? result = null;
            var usable = new IReadOnlyList<WordHold>?[units.Count];
            var claimed = new HashSet<(int, int)>();

            for (int i = 0; i < cells.Length; i++)
            {
                var (m, offset) = positions[i];

                if (!cells[i].IsTypeable || m < 0 || m >= units.Count || units[m].Objects.Holds.Count == 0)
                    continue;

                foreach (var hold in usable[m] ??= HeldWord.UsableHolds(units[m], isCell))
                {
                    if (hold.Char == offset && claimed.Add((m, offset)))
                    {
                        (result ??= new Dictionary<int, WordHold>())[i] = hold;

                        if (HeldWord.RestFollows(units[m], hold.Char, isCell))
                            (restsAfter ??= new HashSet<int>()).Add(i);
                    }
                }
            }

            return result;
        }

        /// <summary>Per cell, its whitespace token (an index into the line's units) and offset in it; (-1, -1) for an inter-word space.</summary>
        private static (int Token, int Offset)[] cellPositions(string[] tokens, int rawLength, int cellCount, List<int>? defaultSources)
        {
            var raw = new (int Token, int Offset)[rawLength];
            Array.Fill(raw, (-1, -1));

            int pos = 0;

            for (int m = 0; m < tokens.Length; m++)
            {
                for (int t = 0; t < tokens[m].Length && pos + t < rawLength; t++)
                    raw[pos + t] = (m, t);

                pos += tokens[m].Length + 1;
            }

            var result = new (int Token, int Offset)[cellCount];

            for (int i = 0; i < cellCount; i++)
            {
                int src = defaultSources?[i] ?? i;
                result[i] = src >= 0 && src < rawLength ? raw[src] : (-1, -1);
            }

            return result;
        }

        /// <summary>Interpolate untimed marks using only anchors inside one permitted span.</summary>
        private static void interpolateUntimedTargets(double?[] targets, int start, int count, double fallback,
                                                       double? leading = null, double? trailing = null)
        {
            int limit = start + count;
            for (int i = start; i < limit; i++)
            {
                if (targets[i].HasValue)
                    continue;

                int end = i;
                while (end + 1 < limit && !targets[end + 1].HasValue)
                    end++;

                double? before = i > start ? targets[i - 1] : leading;
                double? after = end + 1 < limit ? targets[end + 1] : trailing;
                int length = end - i + 1;
                for (int m = 0; m < length; m++)
                {
                    targets[i + m] = before is double p
                        ? (after is double q ? p + (m + 1) * (q - p) / (length + 1) : p)
                        : after ?? fallback;
                }
                i = end;
            }
        }

        private static SyllableGrouping grouping((SyllableGroup[] groups, int[] cellSyllable, int[] markerCells) built, TypingCell[] cells)
            => new SyllableGrouping(built.groups, built.cellSyllable, built.markerCells, buildCharTimedStretch(cells, built.cellSyllable));

        /// <summary>
        /// Per cell, the first cell of its hangul block (see <see cref="JamoBlockHead"/>), read off the
        /// derivation's per-raw-char block ids through the same projection that assigned the targets.
        /// Null when the line carries no block at all.
        /// </summary>
        private static int[]? buildJamoHeads(TypingCell[] cells, List<int>? defaultSources, int[]? rawCluster)
        {
            if (rawCluster == null || Array.TrueForAll(rawCluster, c => c < 0))
                return null;

            int[] heads = new int[cells.Length];
            var firstOfBlock = new Dictionary<int, int>();

            for (int i = 0; i < cells.Length; i++)
            {
                int src = defaultSources?[i] ?? i;
                int block = src >= 0 && src < rawCluster.Length ? rawCluster[src] : -1;

                if (block < 0 || !cells[i].IsTypeable)
                {
                    heads[i] = -1;
                    continue;
                }

                if (!firstOfBlock.TryGetValue(block, out int head))
                    firstOfBlock[block] = head = i;

                heads[i] = head;
            }

            return heads;
        }

        /// <summary>
        /// Groups the line's cells into WORDS: one entry per whitespace token that owns at least
        /// one cell, carrying the token's unit span. Pure derivation, exactly like
        /// <see cref="buildSyllables"/> and feeding nothing: the Easy mod's shelter reads it
        /// (<see cref="WordGroup"/>), and a play that does not ask for that shelter reads the
        /// syllable groups and the per-char targets instead, byte-identically.
        ///
        /// <para>The span is the token's OWN <see cref="TimedUnit"/> bounds, taken through the same
        /// malformed-data clamp the target walk uses (a line with fewer units than tokens repeats
        /// its last, and a line with none falls back to the line's own start and sung end), so the
        /// word a cell is sheltered by is the same unit its targets were spread across. Spans are
        /// clamped monotonic non-decreasing across the line like the syllable spans, so the rule
        /// can never hand a later word an earlier span. A SPACE cell is in no word, and a token
        /// whose every character the default stream deleted leaves no entry.</para>
        /// </summary>
        private static (WordGroup[] words, int[] cellWord) buildWords(LyricLine line, string[] tokens, TypingCell[] cells, List<int>? defaultSources)
        {
            var units = line.Units;
            int[] rawWord = new int[line.RawText.Length];
            Array.Fill(rawWord, -1);

            var starts = new List<double>();
            var ends = new List<double>();
            int tokStart = 0;

            for (int m = 0; m < tokens.Length; m++)
            {
                string token = tokens[m];

                TimedUnit? unit = units.Count > 0 ? units[Math.Min(m, units.Count - 1)] : null;

                starts.Add(unit?.StartTime ?? line.StartTime);
                ends.Add(unit?.EndTime ?? line.SingEndTime);

                for (int t = 0; t < token.Length; t++)
                    rawWord[tokStart + t] = m;

                tokStart += token.Length + 1; // the inter-word space raw char stays in no word
            }

            // Map raw-index words onto cells through the same projection that assigned the targets.
            // A SPACE cell is in no word whatever raw char produced it (hyphens too).
            int[] cellWord = new int[cells.Length];
            Array.Fill(cellWord, -1);

            for (int i = 0; i < cells.Length; i++)
            {
                if (!cells[i].IsTypeable || cells[i].Expected == ' ')
                    continue;

                int src = defaultSources?[i] ?? i;
                cellWord[i] = rawWord[src];
            }

            int[] firstCell = new int[starts.Count];
            int[] lastCell = new int[starts.Count];
            Array.Fill(firstCell, -1);

            for (int i = 0; i < cellWord.Length; i++)
            {
                int w = cellWord[i];

                if (w < 0)
                    continue;

                if (firstCell[w] < 0)
                    firstCell[w] = i;

                lastCell[w] = i;
            }

            // Compact to the words that own at least one cell, clamping spans monotonic.
            var words = new List<WordGroup>(starts.Count);
            int[] remap = new int[starts.Count];
            Array.Fill(remap, -1);
            double clock = double.NegativeInfinity;

            for (int w = 0; w < starts.Count; w++)
            {
                if (firstCell[w] < 0)
                    continue;

                double start = Math.Max(starts[w], clock);
                double end = Math.Max(ends[w], start);
                clock = end;
                remap[w] = words.Count;
                words.Add(new WordGroup(firstCell[w], lastCell[w] + 1, start, end));
            }

            for (int i = 0; i < cellWord.Length; i++)
            {
                if (cellWord[i] >= 0)
                    cellWord[i] = remap[cellWord[i]];
            }

            return (words.ToArray(), cellWord);
        }

        /// <summary>
        /// Groups the line's cells into SYLLABLES (backlog 174): per whitespace token, the map's
        /// authored subdivisions (or, on the stored-era natural grouping only, the
        /// <see cref="Syllabifier"/>) decide WHICH characters form each syllable and the timing
        /// data decides WHEN it is sung. Pure derivation: no <see cref="TypingCell.TargetTime"/>
        /// moves, the classic sweep and every readout built on it stay byte-identical. Called twice
        /// per line (backlog 363), once per grouping.
        ///
        /// <para>A token whose unit carries mapper subtimings
        /// (<see cref="TimedUnit.SyllableBoundaries"/>, N boundaries = N + 1 syllables) is split
        /// with the count FORCED to N + 1: the mapper's boundary times are the window edges, so
        /// syllable i spans [edge_i, edge_i+1] with edge_0 the unit's StartTime, the interior edges
        /// the boundary times themselves, and the last edge the unit's EndTime. When the
        /// syllabifier degrades to G &lt; N + 1 groups (an over-forced short word) the first G - 1
        /// boundary times are the interior edges and the last group runs to the unit's EndTime.</para>
        ///
        /// <para>A token WITHOUT subtimings (and without a usable pause) is, under
        /// <paramref name="authoredOnly"/> (backlog 363, the live grouping), ONE group spanning the
        /// unit's [StartTime, EndTime], the subtimed arm's own edge convention: only the mapper
        /// subdivides, so the play judges, lights and marks exactly the word the editor shows.
        /// Without it (the natural grouping a stored replay re-derives on) the token is split
        /// naturally and each group's span is read off the EXISTING flat-ramp char targets: it
        /// starts at its first cell's TargetTime and ends where the next group starts (last group
        /// of the token: the unit's EndTime), so that case is exactly "group the chars you already
        /// timed". Nothing moves a target under either.</para>
        ///
        /// <para>Both unsubdivided arms are GATED on <see cref="Syllabifier.IsSyllabifiable"/> (backlog
        /// 178, kept by backlog 363's CHOICE A). A token that fails it, a stylised spelling like "wooooooords" or "ohhh", gets NO
        /// groups at all and its cells stay at <see cref="SyllableIndexOf"/> -1, because the
        /// rule-based syllabifier was built for real English and on those words invents boundaries
        /// it cannot defend. The consequences are both the ones wanted: an ungrouped cell keeps the
        /// classic per-character point-delta judgement even under
        /// <see cref="TypingEngine.SyllableTiming"/> (see <c>TypingEngine.judgedDeltaFor</c>, which
        /// already falls back for a cell in no group), and it never wears the sung-group highlight,
        /// because the stage lights GROUPS. The playhead still sweeps across it, so a stylised word
        /// simply presents the way every word did before 174.</para>
        ///
        /// <para>The gate does NOT apply to a subtimed token: whatever it looks like, the mapper
        /// hand-authored its syllable count and boundary times, and that is authoritative (174's
        /// rule). A mapper who subtimes "heyyyyy" into three held syllables gets three groups.</para>
        ///
        /// <para>WHICH characters a subtimed token's groups take is <see cref="SyllableSegments"/>'s
        /// answer, not the syllabifier's directly: an AUTHORED split (backlog 181) wins over the
        /// forced analysis, and the SAME split feeds the per-char targets above. On an authored word
        /// that makes every cell's target fall inside its own group's span by construction, because
        /// both sides read the same cut of the same edges.</para>
        ///
        /// <para>Split indices index the TOKEN string and are mapped to cells through the same
        /// projection that assigned the targets, so punctuation (and, under Literate, its extra
        /// cells) lands inside the syllable of the letter it attaches to. A SPACE cell (the
        /// inter-word gap, or a hyphen turned into a typed space) belongs to NO group. A group
        /// whose every character the default stream deleted (forced splits can isolate punctuation)
        /// is dropped. Kept spans are clamped monotonic non-decreasing across the line, the same
        /// guard the targets themselves get against inverted data.</para>
        ///
        /// <para>Also emits <see cref="SyllableMarkerCells"/> (backlog 225), the display's mid-word
        /// boundary marks. That is a pure BY-PRODUCT: it is written from the groups this already
        /// builds and is read by nothing here, so no target, span or group index moves because of
        /// it. It is derived here rather than in the renderer because this is the only place that
        /// still knows each group's source token: downstream the word index cannot be recovered by
        /// counting spaces (the default stream turns a hyphen into a typed space cell, so
        /// "well-known" is one unit but two cell runs).</para>
        /// </summary>
        private static (SyllableGroup[] groups, int[] cellSyllable, int[] markerCells) buildSyllables(LyricLine line, string[] tokens, TypingCell[] cells, List<int>? defaultSources,
                                                                                                    PolyglotLine.NaturalSplit?[]? naturalSplits = null, Func<char, bool>? isCell = null,
                                                                                                    bool authoredOnly = true)
        {
            var units = line.Units;
            int[] rawGroup = new int[line.RawText.Length];
            Array.Fill(rawGroup, -1);

            // Provisional groups in token order: span edges, and whether the span is still to be
            // resolved from cell targets (NaN start; NaN end = "the next group's start").
            var starts = new List<double>();
            var ends = new List<double>();

            // The first group of each token, used to keep display marks inside a word even
            // when the default cell stream turns a hyphen into a space.
            var groupTokenBase = new List<int>();
            int tokStart = 0;

            for (int m = 0; m < tokens.Length; m++)
            {
                string token = tokens[m];

                // Same malformed-data clamp as the target-time walk above.
                TimedUnit? unit = units.Count > 0 ? units[Math.Min(m, units.Count - 1)] : null;

                double unitStart = unit?.StartTime ?? line.StartTime;
                double unitEnd = unit?.EndTime ?? line.SingEndTime;
                var boundaries = unit?.SyllableBoundaries ?? Array.Empty<double>();

                bool subtimed = boundaries.Count > 0;

                // A word carrying an authored PAUSE is a SUBTIMED word with one more divider than the
                // syllabifier's: the rest's own pair of edges (its start closing the group before it and
                // its end opening the one after) leave a gap no group covers, which is what gives the
                // characters past the breath their own sung span to be judged against and what puts the
                // gameplay subdivision mark at the cut - the same reading a mapper-authored subdivider
                // gets. A rest that cannot cut the word changes nothing here, exactly as it changes
                // nothing in the ramp.
                var paused = unit != null ? PausedWord.Of(token, unitStart, unitEnd, unit, isCell) : null;

                // A POLYGLOT word played in its original carries its natural split with it (the
                // romanised word's own syllables carried back onto the original, see PolyglotLine):
                // the English syllabifier has nothing to say about another script. Null for every
                // token of every other play, which is the rule below untouched.
                var natural = naturalSplits != null && m < naturalSplits.Length ? naturalSplits[m] : null;
                bool naturallyGrouped = natural is PolyglotLine.NaturalSplit given ? given.Splits != null : Syllabifier.IsSyllabifiable(token);

                // A stylised spelling gets no groups at all UNLESS the mapper subtimed it, in which
                // case the hand-authored count wins over anything the rules would have guessed.
                // That gate holds under both groupings (backlog 363, CHOICE A).
                if (token.Length > 0 && (subtimed || paused != null || naturallyGrouped))
                {
                    // An unsubdivided, unpaused word: under the authored grouping it is ONE group
                    // over its unit (backlog 363), and so is a Polyglot word, whose carried split no
                    // longer holds any cut of its own (see PolyglotLine). Only the stored-era natural
                    // grouping still asks the English syllabifier.
                    bool wholeUnit = !subtimed && paused == null && (authoredOnly || natural != null);

                    IReadOnlyList<int> splits = paused != null
                        ? paused.Splits
                        : subtimed
                            ? SyllableSegments.SplitsFor(token, boundaries.Count + 1, unit?.SyllableSplits)
                            : wholeUnit
                                ? Array.Empty<int>()
                                : Syllabifier.SplitPoints(token);

                    int groupBase = starts.Count;
                    int groupCount = splits.Count + 1;

                    for (int g = 0; g < groupCount; g++)
                    {
                        groupTokenBase.Add(groupBase);

                        if (paused != null)
                        {
                            // The run's own span, rest's gap and all: no run covers a rest. (A run is what
                            // the strip draws - a stretch with its own boundaries taken out - so the groups
                            // and the text part at exactly the same places.)
                            var (lo, hi) = paused.RunSpans[Math.Min(g, paused.RunSpans.Count - 1)];
                            starts.Add(lo);
                            ends.Add(hi);
                        }
                        else if (subtimed)
                        {
                            starts.Add(g == 0 ? unitStart : boundaries[g - 1]);
                            ends.Add(g == groupCount - 1 ? unitEnd : boundaries[g]);
                        }
                        else if (wholeUnit)
                        {
                            // The one group of an unsubdivided word: the unit's own span.
                            starts.Add(unitStart);
                            ends.Add(unitEnd);
                        }
                        else
                        {
                            starts.Add(double.NaN);
                            ends.Add(g == groupCount - 1 ? unitEnd : double.NaN);
                        }
                    }

                    // Token char t belongs to the group of the last split at or before it, so
                    // punctuation (transparent to the syllabifier) attaches to the syllable that
                    // surrounds it.
                    int inGroup = 0;

                    for (int t = 0; t < token.Length; t++)
                    {
                        if (inGroup < splits.Count && t == splits[inGroup])
                            inGroup++;

                        rawGroup[tokStart + t] = groupBase + inGroup;
                    }
                }

                tokStart += token.Length + 1; // the inter-word space raw char stays in no group
            }

            // Map raw-index groups onto cells through the same projection that assigned the
            // targets. A SPACE cell is in no group whatever raw char produced it (hyphens too).
            int[] cellSyllable = new int[cells.Length];
            Array.Fill(cellSyllable, -1);

            for (int i = 0; i < cells.Length; i++)
            {
                if (!cells[i].IsTypeable || cells[i].Expected == ' ')
                    continue;

                int src = defaultSources?[i] ?? i;
                cellSyllable[i] = rawGroup[src];
            }

            int provisional = starts.Count;
            int[] firstCell = new int[provisional];
            int[] lastCell = new int[provisional];
            Array.Fill(firstCell, -1);

            for (int i = 0; i < cellSyllable.Length; i++)
            {
                int g = cellSyllable[i];

                if (g < 0)
                    continue;

                if (firstCell[g] < 0)
                    firstCell[g] = i;

                lastCell[g] = i;
            }

            // Resolve the target-derived spans. Starts first (a group starts at its first cell's
            // target), then the NaN ends: only a non-last group of an un-subtimed token has one,
            // and its successor sits in the same token and always owns a letter or digit cell
            // (natural splits land on letters/digits, which every projection keeps), so its start
            // is known; the fallback degenerate span is defensive only.
            for (int g = 0; g < provisional; g++)
            {
                if (double.IsNaN(starts[g]) && firstCell[g] >= 0)
                    starts[g] = cells[firstCell[g]].TargetTime;
            }

            for (int g = 0; g < provisional; g++)
            {
                if (!double.IsNaN(ends[g]))
                    continue;

                double next = g + 1 < provisional ? starts[g + 1] : double.NaN;
                ends[g] = double.IsNaN(next) ? starts[g] : next;
            }

            // Compact to the groups that own at least one cell, clamping spans monotonic.
            var groups = new List<SyllableGroup>(provisional);
            int[] remap = new int[provisional];
            Array.Fill(remap, -1);
            double clock = double.NegativeInfinity;

            for (int g = 0; g < provisional; g++)
            {
                if (firstCell[g] < 0 || double.IsNaN(starts[g]))
                    continue;

                double start = Math.Max(starts[g], clock);
                double end = Math.Max(double.IsNaN(ends[g]) ? start : ends[g], start);
                clock = end;

                remap[g] = groups.Count;
                groups.Add(new SyllableGroup(firstCell[g], lastCell[g] + 1, start, end));
            }

            for (int i = 0; i < cellSyllable.Length; i++)
                cellSyllable[i] = cellSyllable[i] >= 0 ? remap[cellSyllable[i]] : -1;

            // The display marks (backlog 225), read off the groups that survived: each group's
            // StartCell IS the gap its boundary falls in. A mark also needs something rendered to
            // its LEFT inside the same word, or it would sit on the word's leading edge and read as
            // a mark on the space before it; that is why a surviving earlier group of the same
            // token is required rather than merely the immediately preceding one, which compaction
            // can have dropped for owning no cell at all (a forced split isolating punctuation).
            var markerCells = new List<int>();
            int tokenBase = -1;
            int lastSurvivor = -1;

            for (int g = 0; g < provisional; g++)
            {
                if (groupTokenBase[g] != tokenBase)
                {
                    tokenBase = groupTokenBase[g];
                    lastSurvivor = -1;
                }

                if (remap[g] >= 0 && lastSurvivor >= 0)
                {
                    int startCell = groups[remap[g]].StartCell;

                    // A mark names a cut between CHARACTERS, so a cut that lands on a WORD GAP is
                    // not one: with Literate off a dash (or any other special character) becomes a
                    // SPACE cell, and a subdivision opening on one - or immediately after one - would
                    // hang its triangle over a space the player already reads as a break. Suppressed
                    // rather than moved, and only ever on such a converted cell: the preceding cell
                    // is inside the same token here (a mark needs a surviving earlier group of it),
                    // so a genuine word-separating space can never reach this test, and under
                    // Literate the same dash IS a cell and keeps its mark. See SyllableMarkerCells.
                    if (!isWordGapCell(cells, startCell) && !isWordGapCell(cells, startCell - 1))
                        markerCells.Add(startCell);
                }

                if (remap[g] >= 0)
                    lastSurvivor = g;
            }

            return (groups.ToArray(), cellSyllable, markerCells.ToArray());
        }

        /// <summary>
        /// Whether the display cell at <paramref name="index"/> is a SPACE the player types (false
        /// for an index off either end of the line). Used by the syllable-marker derivation above to
        /// keep a mark off a word gap: a space cell reached from a dash is where the default stream
        /// already breaks the word, so a subdivision mark there says nothing the space does not.
        /// </summary>
        private static bool isWordGapCell(TypingCell[] cells, int index)
            => index >= 0 && index < cells.Length && cells[index].Expected == ' ';

        /// <summary>
        /// The <see cref="IsCharTimedStretch"/> flags, derived once from the cells and their group
        /// membership (backlog 209). ADDITIVE: it reads <paramref name="cellSyllable"/> and never
        /// writes it, so no cell's group, target or span moves and every construction pin on this
        /// line (the parity fixtures included) sees exactly what it saw before.
        ///
        /// <para>One left-to-right pass. A run extends while the next cell sits in the SAME group
        /// (a cell in no group can never extend one, so spaces, punctuation the default stream
        /// isolated and whole stylised tokens all break runs) and its character folds equal to the
        /// run's. A closed run of three or more marks all of its cells; a freestyle cell is marked
        /// whatever its neighbours are.</para>
        /// </summary>
        private static bool[] buildCharTimedStretch(IReadOnlyList<TypingCell> cells, int[] cellSyllable)
        {
            bool[] flags = new bool[cells.Count];

            for (int i = 0; i < cells.Count; i++)
                flags[i] = cells[i].IsFreestyle;

            int runStart = 0;

            for (int i = 1; i <= cells.Count; i++)
            {
                bool extends = i < cells.Count
                               && cellSyllable[i] >= 0
                               && cellSyllable[i] == cellSyllable[runStart]
                               && sameChar(cells[i], cells[runStart]);

                if (extends)
                    continue;

                if (cellSyllable[runStart] >= 0 && i - runStart >= STRETCH_RUN_LENGTH && !subdividedRun(cells, cellSyllable, runStart, i))
                {
                    for (int j = runStart; j < i; j++)
                        flags[j] = true;
                }

                runStart = i;
            }

            return flags;
        }

        /// <summary>
        /// Whether the identical run at <c>[start, end)</c> is SUBDIVIDED: a mapper's subdivider cuts
        /// through a long stretch of the same character, leaving a run of at least
        /// <see cref="STRETCH_RUN_LENGTH"/> of them on the other side of the boundary.
        ///
        /// <para>That is the shape of "yooooo|oooo|u" in Standing Next to You - nine identical 'o's
        /// split 5 | 4 - and it is the statement this exclusion exists to respect: the author has
        /// PACED one long stretch into spans, so each group's sung span is exactly the information the
        /// player needs and nothing reverts to character timing. Both of those groups hold a run the
        /// stretch rule would otherwise claim.</para>
        ///
        /// <para>WHAT IT DELIBERATELY DOES NOT COVER is a divider that merely STARTS a run: "heyyyyy"
        /// subtimed as "hey|yyyy" has one 'y' on the far side of the boundary, and a run of one is not
        /// a stretch, so the four 'y's keep the character timing the exploit argument gives them. The
        /// threshold on the far side is the whole of the difference between the two shapes, and it is
        /// what keeps the fixtures this rule was built on reading as they always did.</para>
        /// </summary>
        private static bool subdividedRun(IReadOnlyList<TypingCell> cells, int[] cellSyllable, int start, int end)
        {
            if (start > 0
                && cellSyllable[start - 1] >= 0
                && cellSyllable[start - 1] != cellSyllable[start]
                && sameChar(cells[start - 1], cells[start])
                && sameRunLength(cells, cellSyllable, start - 1, -1) >= STRETCH_RUN_LENGTH)
                return true;

            return end < cells.Count
                   && cellSyllable[end] >= 0
                   && cellSyllable[end] != cellSyllable[start]
                   && sameChar(cells[end], cells[start])
                   && sameRunLength(cells, cellSyllable, end, 1) >= STRETCH_RUN_LENGTH;
        }

        // A plain '&' and a freestyle slot expect the same char but are not the same key.
        private static bool sameChar(TypingCell a, TypingCell b) => a.IsFreestyle == b.IsFreestyle && Typeability.Fold(a.Expected) == Typeability.Fold(b.Expected);

        /// <summary>
        /// How many cells of the same folded character run from <paramref name="index"/> in
        /// <paramref name="direction"/> while staying inside that cell's OWN group. Bounded by the
        /// group, so it measures the stretch a subdivider left on one side of itself and never walks
        /// across another boundary.
        /// </summary>
        private static int sameRunLength(IReadOnlyList<TypingCell> cells, int[] cellSyllable, int index, int direction)
        {
            int group = cellSyllable[index];
            int count = 0;

            for (int i = index; i >= 0 && i < cells.Count && cellSyllable[i] == group; i += direction)
            {
                if (!sameChar(cells[i], cells[index]))
                    break;

                count++;
            }

            return count;
        }

        /// <summary>
        /// How many identical characters in a row make a STRETCH (backlog 209). Three, which is
        /// <see cref="Syllabifier.IsSyllabifiable"/>'s own threshold for calling a spelling
        /// stylised, so the two answers about "hey" versus "heyyy" cannot disagree.
        /// </summary>
        public const int STRETCH_RUN_LENGTH = 3;

        /// <summary>
        /// Target time of typeable char <paramref name="j"/> (0-based, of <paramref name="k"/> in the
        /// word) under piecewise-linear syllable timing. The word spans [unitStart, unitEnd]; each
        /// entry of <paramref name="boundaries"/> (absolute ms, strictly inside, ascending) splits it
        /// into one more segment. The k chars are distributed evenly by index across the segments, so
        /// segment s covers char-index range [s*k/S, (s+1)*k/S] mapped linearly onto its time range,
        /// where S = segment count. With no boundaries this is exactly unitStart + j*(unitEnd-unitStart)/k;
        /// char j = 0 always lands on unitStart. Monotonic non-decreasing in j because boundaries are sorted.
        ///
        /// <para><paramref name="cellCuts"/>, when given (<see cref="SyllableSegments.CellCuts"/> of
        /// an AUTHORED split, backlog 181), replaces that even distribution with the mapper's own:
        /// segment s covers cell-index range [cuts[s], cuts[s+1]) instead of [s*k/S, (s+1)*k/S], so
        /// "ap|ple" puts two chars on the first syllable and three on the second however long the
        /// word is. Null means derived, and the arithmetic below is then untouched.</para>
        /// </summary>
        internal static double syllableCharTarget(double unitStart, double unitEnd, IReadOnlyList<double> boundaries, int k, int j, IReadOnlyList<int>? cellCuts = null)
        {
            if (k <= 0)
                return unitStart;

            if (boundaries.Count == 0)
                return unitStart + (double)j * (unitEnd - unitStart) / k;

            int segments = boundaries.Count + 1;
            int s;
            double segIndexLo;
            double segIndexHi;

            if (cellCuts != null && cellCuts.Count == segments + 1)
            {
                s = SyllableSegments.SegmentOf(cellCuts, j);
                segIndexLo = cellCuts[s];
                segIndexHi = cellCuts[s + 1];
            }
            else
            {
                // Which segment holds char index j (floor of j scaled into segment-space), clamped to the last.
                s = (int)Math.Floor((double)j * segments / k);

                if (s >= segments)
                    s = segments - 1;

                segIndexLo = (double)s * k / segments;
                segIndexHi = (double)(s + 1) * k / segments;
            }

            double timeLo = s == 0 ? unitStart : boundaries[s - 1];
            double timeHi = s == segments - 1 ? unitEnd : boundaries[s];

            if (segIndexHi <= segIndexLo)
                return timeLo;

            return timeLo + (j - segIndexLo) / (segIndexHi - segIndexLo) * (timeHi - timeLo);
        }

        /// <summary>
        /// Per-TYPEABLE-CELL target times for one token (<c>ramp[j]</c> is typeable char j of k).
        ///
        /// <para>Subdivisions split the time span into segments, each with a linear character ramp.
        /// Live play and the editor use the effective character cuts from <see cref="SyllableSegments"/>,
        /// including derived cuts, so the caret and character windows meet the judgement groups at
        /// the same boundaries. Legacy replay timing uses authored cuts when valid and otherwise
        /// spreads characters evenly across the segment count. Empty boundaries give a flat ramp.</para>
        ///
        /// <para>An authored <see cref="TimedUnit.Pauses">pause</see> splits the word into the stretches
        /// it is sung in, timed independently (see <see cref="fillPausedStretches"/>); a rest the engine
        /// cannot honour - one whose edges have left the unit's span, whose split leaves every cell on one
        /// side of it, or that overlaps another - is ignored here, exactly as the loader drops it.</para>
        /// </summary>
        private static double[] tokenCellTargets(string token, double unitStart, double unitEnd, TimedUnit? unit, int k, Func<char, bool>? isCell = null, bool alignSubdivisions = false)
        {
            var ramp = new double[k];

            if (k <= 0)
                return ramp;

            var boundaries = unit?.SyllableBoundaries ?? Array.Empty<double>();

            if (unit != null && PausedWord.Of(token, unitStart, unitEnd, unit, isCell) is PausedWord.Cut cut)
            {
                fillPausedStretches(cut, ramp, token, isCell, alignSubdivisions);
                return ramp;
            }

            int[]? cellCuts;
            if (alignSubdivisions && boundaries.Count > 0)
            {
                // The editor and judgement groups use this split even when it is derived.
                // Spreading by segment count alone moves the caret into unrelated letters.
                var splits = SyllableSegments.SplitsFor(token, boundaries.Count + 1, unit?.SyllableSplits);
                cellCuts = SyllableSegments.CellCuts(token, splits, isCell);
                // A short word can yield fewer groups than requested. Its final group owns the tail.
                boundaries = boundaries.Take(splits.Count).ToArray();
            }
            else
                cellCuts = unit != null && SyllableSegments.IsAuthoredValid(token, boundaries.Count + 1, unit.SyllableSplits)
                    ? SyllableSegments.CellCuts(token, unit.SyllableSplits, isCell)
                    : null;

            for (int j = 0; j < k; j++)
                ramp[j] = syllableCharTarget(unitStart, unitEnd, boundaries, k, j, cellCuts);

            return ramp;
        }

        /// <summary>
        /// Per typeable cell of one token, the segment <see cref="tokenCellTargets"/> spread it over, as an id
        /// unique within the token: the subdivision segment, or on a paused word the stretch's own segment, a
        /// stretch numbering its segments on from the stretch before. Every branch is <see cref="tokenCellTargets"/>'
        /// and <see cref="fillPausedStretches"/>' own, taken in the same order on the same inputs; only the hold
        /// lead-in reads it (<see cref="leadIntoHolds"/>), and only on a line with holds.
        /// </summary>
        private static int[] tokenCellSegments(string token, double unitStart, double unitEnd, TimedUnit? unit, int k, Func<char, bool>? isCell, bool alignSubdivisions)
        {
            var segments = new int[k];

            if (k <= 0)
                return segments;

            var boundaries = unit?.SyllableBoundaries ?? Array.Empty<double>();

            if (unit != null && PausedWord.Of(token, unitStart, unitEnd, unit, isCell) is PausedWord.Cut cut)
            {
                int segmentBase = 0;

                foreach (var piece in cut.Pieces)
                {
                    var pieceBoundaries = piece.Boundaries;
                    var pieceCuts = piece.CellCuts;
                    if (alignSubdivisions && pieceCuts == null && pieceBoundaries.Count > 0)
                    {
                        var splits = piece.Cuts.Select(c => c - piece.FirstChar).ToArray();
                        pieceCuts = SyllableSegments.CellCuts(token.Substring(piece.FirstChar, piece.CharCount), splits, isCell);
                        pieceBoundaries = pieceBoundaries.Take(splits.Length).ToArray();
                    }

                    for (int j = 0; j < piece.CellCount; j++)
                        segments[piece.FirstCell + j] = segmentBase + syllableCharSegment(pieceBoundaries, piece.CellCount, j, pieceCuts);

                    segmentBase += pieceBoundaries.Count + 1;
                }

                return segments;
            }

            int[]? cellCuts;
            if (alignSubdivisions && boundaries.Count > 0)
            {
                var splits = SyllableSegments.SplitsFor(token, boundaries.Count + 1, unit?.SyllableSplits);
                cellCuts = SyllableSegments.CellCuts(token, splits, isCell);
                boundaries = boundaries.Take(splits.Count).ToArray();
            }
            else
                cellCuts = unit != null && SyllableSegments.IsAuthoredValid(token, boundaries.Count + 1, unit.SyllableSplits)
                    ? SyllableSegments.CellCuts(token, unit.SyllableSplits, isCell)
                    : null;

            for (int j = 0; j < k; j++)
                segments[j] = syllableCharSegment(boundaries, k, j, cellCuts);

            return segments;
        }

        /// <summary>
        /// The segment <see cref="syllableCharTarget"/> spreads char <paramref name="j"/> over, chosen exactly
        /// as it chooses it: 0 with no boundaries, the cut's segment with a cell cut, otherwise the char's
        /// index scaled into segment space.
        /// </summary>
        private static int syllableCharSegment(IReadOnlyList<double> boundaries, int k, int j, IReadOnlyList<int>? cellCuts)
        {
            if (k <= 0 || boundaries.Count == 0)
                return 0;

            int segments = boundaries.Count + 1;

            if (cellCuts != null && cellCuts.Count == segments + 1)
                return SyllableSegments.SegmentOf(cellCuts, j);

            int s = (int)Math.Floor((double)j * segments / k);
            return s >= segments ? segments - 1 : s;
        }

        /// <summary>
        /// The ramp of a PAUSED word: it is as many units as it has rests plus one, each stretch timed
        /// over its own span with no rest inside it. No cell therefore has a target inside a rest, and the
        /// first cell of a stretch lands exactly on its start - which is what makes the sung caret WAIT
        /// through a breath with no special engine state: the polyline has no anchor in the gap.
        ///
        /// <para>Every stretch carries its OWN boundaries and its own char cut (see
        /// <see cref="PausedWord.Of"/>, which is shared with the editor's strip so the mapper sees the
        /// word part where the play parts the timing), and each one's ramp is computed by the same
        /// <see cref="syllableCharTarget"/> arithmetic a whole word uses.</para>
        ///
        /// <para>A rest moves TARGETS only, and the stretch boundaries it produces are what the
        /// judgement GROUPS are built from too (<see cref="buildSyllables"/> reads the same stretches),
        /// so the judges' windows part at a rest exactly as they part at a subdivider.</para>
        /// </summary>
        private static void fillPausedStretches(PausedWord.Cut cut, double[] ramp, string token, Func<char, bool>? isCell, bool alignSubdivisions)
        {
            foreach (var piece in cut.Pieces)
            {
                var boundaries = piece.Boundaries;
                var cellCuts = piece.CellCuts;
                if (alignSubdivisions && cellCuts == null && boundaries.Count > 0)
                {
                    var splits = piece.Cuts.Select(c => c - piece.FirstChar).ToArray();
                    cellCuts = SyllableSegments.CellCuts(token.Substring(piece.FirstChar, piece.CharCount), splits, isCell);
                    boundaries = boundaries.Take(splits.Length).ToArray();
                }
                for (int j = 0; j < piece.CellCount; j++)
                    ramp[piece.FirstCell + j] = syllableCharTarget(piece.StartTime, piece.EndTime, boundaries, piece.CellCount, j, cellCuts);
            }
        }

        private const double boundary_epsilon_ms = 30;
        /// <summary>
        /// The editor's view of one word's per-cell targets: the SAME spread gameplay judges on, so a
        /// gesture that snaps to a character boundary (the Map Editor's Insert Pause) lands on the
        /// moment the player will actually be typing, existing subdivisions and all.
        /// </summary>
        internal static double[] CellTargetsFor(TimedUnit unit, int typeableCount, Func<char, bool>? isCell = null)
            => tokenCellTargets(unit.Text, unit.StartTime, unit.EndTime, unit, typeableCount, isCell, alignSubdivisions: true);

        /// <summary>
        /// When a word's letters are due as typed, with the ones that lead into each of its holds spread to meet it
        /// (<see cref="leadIntoHolds"/>). One per letter, in the current, subdivision-aligned era.
        /// </summary>
        internal static double[] HeldCellTargetsFor(TimedUnit unit)
        {
            int count = unit.Text.Count(Typeability.IsCell);

            return leadIntoHolds(CellTargetsFor(unit, count, Typeability.IsCell),
                tokenCellSegments(unit.Text, unit.StartTime, unit.EndTime, unit, count, Typeability.IsCell, alignSubdivisions: true),
                unit.Text, HeldWord.UsableHolds(unit), Typeability.IsCell);
        }

        /// <summary>The target of character <paramref name="charIndex"/> as the word alone spreads it in the current, subdivision-aligned era every live play uses.</summary>
        internal static double HoldFreeCellTarget(TimedUnit unit, int charIndex, Func<char, bool> isCell)
        {
            int k = 0, j = 0;

            for (int i = 0; i < unit.Text.Length; i++)
            {
                if (!isCell(unit.Text[i]))
                    continue;

                if (i < charIndex)
                    j++;

                k++;
            }

            if (j >= k)
                return unit.EndTime;

            return tokenCellTargets(unit.Text, unit.StartTime, unit.EndTime, unit, k, isCell, alignSubdivisions: true)[j];
        }

        private const double min_boundary_grace_ms = 250;
        private const double max_seal_grace_ms = 700;
    }
}

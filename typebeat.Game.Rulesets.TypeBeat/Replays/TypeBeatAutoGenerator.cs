// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Replays;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;

namespace typebeat.Game.Rulesets.TypeBeat.Replays
{
    /// <summary>
    /// Generates a perfect play: every typeable cell's expected character pressed at the moment
    /// that cell judges delta 0 under the era the play is graded in, using the same
    /// <see cref="TypingLine.FromLyricLine"/> flattening the engine itself is built from, so the
    /// frames line up with the engine's cells by construction. The literate flag must match the
    /// play's mods, because Literate changes which cells exist at all (punctuation becomes typed)
    /// and the case they are typed in; without it case is emitted as authored anyway and simply
    /// folded away.
    ///
    /// Times are clamped into each line's typeable window (never before its activation, never past
    /// its seal deadline) and kept monotonic, then rounded to integral milliseconds like recorded
    /// input so the frames survive .osr encoding untouched. The rounding is re-clamped against the
    /// window afterwards, because rounding a fractional activation DOWN would put the press on the
    /// wrong side of a line boundary (see <see cref="GenerateFrames"/>).
    ///
    /// <para>Holds: no release frames (a hold still down at its end is Great). A held head is pressed at
    /// the earliest perfect instant from its hold's start, and a press due while autoplay's hold is down
    /// waits for its end when still perfect. Either move is capped so no later cell leaves its perfect window.</para>
    /// </summary>
    public class TypeBeatAutoGenerator : AutoGenerator<TypeBeatReplayFrame>
    {
        /// <summary>Safety margin kept before a line's force-seal deadline for clamped presses.</summary>
        private const double seal_margin_ms = 10;

        private readonly bool literate;
        private readonly bool syllableTiming;
        private readonly bool charTimedStretch;
        private readonly bool firstCharTiming;
        private readonly bool wordShelter;
        private readonly bool authoredSyllablesOnly;
        private readonly bool alignSubdivisionTargets;
        private readonly bool earlyFinish;
        private readonly bool holdLeadIn;
        private readonly bool inputEra3;
        private readonly bool typewriter;

        /// <param name="beatmap">The map to perfect.</param>
        /// <param name="literate">
        /// Whether the play is under the Literate mod, which changes the cell list itself.
        /// </param>
        /// <param name="syllableTiming">
        /// Which judgement ERA the generated presses must be perfect under, era-styled exactly like
        /// <see cref="Gameplay.TypingEngine.SyllableTiming"/> and defaulting to the same CLASSIC
        /// era, so a bare construction keeps the pre-backlog-181 frames (every press on its cell's
        /// own point target). Set it to match the engine that will grade the replay: live play is
        /// span-judged for every mod stack but Hard Rock
        /// (<c>DrawableTypeBeatRuleset.createEngine</c>), and
        /// <see cref="Mods.TypeBeatModAutoplay.CreateReplayData"/> mirrors that condition.
        /// </param>
        /// <param name="charTimedStretch">
        /// Whether the grading engine narrows that span rule for STRETCH cells (backlog 209, see
        /// <see cref="Gameplay.TypingEngine.CharTimedStretch"/>), era-styled the same way and
        /// defaulting to the same OLD era. Inert unless <paramref name="syllableTiming"/> is set,
        /// because a classic engine already presses and judges every cell on its point target.
        /// </param>
        /// <param name="firstCharTiming">
        /// Whether the grading engine narrows the span rule again for the FIRST cell of each
        /// syllable group (backlog 247, see <see cref="Gameplay.TypingEngine.FirstCharTiming"/>),
        /// era-styled the same way and defaulting to the same OLD era. Inert unless
        /// <paramref name="syllableTiming"/> is set, for the same reason
        /// <paramref name="charTimedStretch"/> is.
        /// </param>
        /// <param name="wordShelter">
        /// Whether the grading engine draws the span rule around the whole WORD rather than the
        /// syllable (the Easy mod's arm, <see cref="Gameplay.TypingEngine.WordShelter"/>),
        /// era-styled like the two narrowings and defaulting to OFF. Inert unless
        /// <paramref name="syllableTiming"/> is set, because a classic engine already presses and
        /// judges every cell on its point target.
        /// </param>
        /// <param name="authoredSyllablesOnly">
        /// Which of the line's two syllable groupings the presses are perfect under (backlog 363, see
        /// <see cref="Gameplay.TypingEngine.AuthoredSyllablesOnly"/>), era-styled like the rest and
        /// defaulting to the OLD natural grouping, so a bare construction keeps its frames byte for
        /// byte. Set, the generator also CARRIES the era: it opens the frames with a
        /// <see cref="TypeBeatReplayFrame.CONFIG_EXTENDED"/> header at the first press's time that sets
        /// the bit (again ahead of the last press, see <see cref="GenerateFrames"/>), because
        /// attaching a replay clears every second-word era on the live engine
        /// (<c>TypeBeatPlayfield</c>) and a generator pressing for one group per unsubdivided word
        /// would otherwise be judged against the natural groups. Only the extended header is
        /// written: the first-word flags are the live engine's own (autoplay is built to match
        /// them), and a CONFIG frame would clobber them with values this class does not know.
        /// </param>
        /// <param name="alignSubdivisionTargets">
        /// Use the live editor-aligned character targets and carry that era in the extended header.
        /// Defaults to legacy targets for existing direct callers.
        /// </param>
        /// <param name="earlyFinish">
        /// Carry <see cref="Gameplay.TypingEngine.EarlyFinish"/> in the extended header, so the watched
        /// run ends on autoplay's last press like a live one does instead of at the final line's end.
        /// It moves no press (a seal is judgement-neutral on a fully correct line); it only has to be
        /// carried because attaching the replay clears every second-word era on the live engine.
        /// </param>
        /// <param name="holdLeadIn">
        /// Press on the hold lead-in era's targets (backlog 494, see <see cref="Gameplay.TypingEngine.HoldLeadIn"/>:
        /// a held letter due at its hold's start, the letters before it re-spread to meet it) and carry the era
        /// in the extended header, for the same reason as <paramref name="alignSubdivisionTargets"/>. Defaults to
        /// the even-spread targets for existing direct callers.
        /// </param>
        /// <param name="inputEra3">
        /// Press a held letter that opens its group at its hold's start (see <see cref="Gameplay.TypingEngine.InputEra3"/>) and
        /// carry the era in the third header, which follows each extended one.
        /// </param>
        /// <param name="typewriter">Commit completed lines with Enter before typing the next line.</param>
        public TypeBeatAutoGenerator(IBeatmap beatmap, bool literate = false, bool syllableTiming = false, bool charTimedStretch = false, bool firstCharTiming = false, bool wordShelter = false,
                                     bool authoredSyllablesOnly = false, bool alignSubdivisionTargets = false, bool earlyFinish = false, bool holdLeadIn = false, bool inputEra3 = false,
                                     bool typewriter = false)
            : base(beatmap)
        {
            this.literate = literate;
            this.syllableTiming = syllableTiming;
            this.charTimedStretch = charTimedStretch;
            this.firstCharTiming = firstCharTiming;
            this.wordShelter = wordShelter;
            this.authoredSyllablesOnly = authoredSyllablesOnly;
            this.alignSubdivisionTargets = alignSubdivisionTargets;
            this.earlyFinish = earlyFinish;
            this.holdLeadIn = holdLeadIn;
            this.inputEra3 = inputEra3;
            this.typewriter = typewriter;
        }

        protected override void GenerateFrames()
        {
            // Mirror DrawableTypeBeatRuleset.createEngine: engine line order is LineIndex order.
            var lineObjects = Beatmap.HitObjects.OfType<TypeBeatHitObject>().OrderBy(h => h.LineIndex).ToList();

            if (lineObjects.Count == 0)
                return;

            double lastTime = double.NegativeInfinity;
            bool chinesePinyin = Beatmap.BeatmapInfo.Metadata.Language == BeatmapLanguage.Chinese
                                 && lineObjects.Any(l => !l.Polyglot && l.PolyglotLanguage != null);
            bool japanese = lineObjects.Any(l => l.Polyglot && JapaneseReading.IsJapanese(l.PolyglotLanguage));

            // The end of the hold autoplay's last held press opened, while it is still down.
            double holdUntil = double.NegativeInfinity;

            int lineIndex = -1;

            foreach (var lineObject in lineObjects)
            {
                lineIndex++;

                // A Polyglot play (backlog 331) is stamped on the line objects by the mod, so the frames
                // follow the original-script cells the engine will judge. Shorthand likewise, and
                // Spaceless, whose completed spaces are not typeable, so the loop below presses none.
                var line = TypingLine.ForMods(lineObject.Line, literate, lineObject.Polyglot, lineObject.PolyglotLanguage, japaneseCharacterTiming: japanese, shorthand: lineObject.Shorthand,
                    spaceless: lineObject.Spaceless);
                line.SetAlignedSubdivisionTargets(alignSubdivisionTargets);
                line.SetHoldLeadIn(holdLeadIn);

                var pressTimes = japanese ? line.Cells.Select(c => c.TargetTime).ToArray()
                    : GetPressTimes(line, line.GroupingFor(authoredSyllablesOnly), syllableTiming, charTimedStretch, firstCharTiming, wordShelter, inputEra3, ref lastTime, ref holdUntil);

                for (int i = 0; i < line.Cells.Count; i++)
                {
                    var cell = line.Cells[i];

                    if (!cell.IsTypeable)
                        continue;

                    if (japanese && line.JapaneseInput?.AtForInput(i) is { } group)
                    {
                        var plan = line.JapaneseInput;
                        string? input = JapaneseRomaji.ShortestInput(group.Reading, plan.Following(group));
                        int[]? ends = input == null ? null : JapaneseRomaji.InputEnds(group.Reading, input, plan.Following(group));
                        if (input != null && ends != null)
                        {
                            int readingOffset = 0, inputOffset = 0;
                            for (int c = i; c < group.EndCellExclusive; c++)
                            {
                                string reading = plan.CharacterReadingAt(c) ?? "";
                                readingOffset += reading.Length;
                                int inputEnd = c == group.EndCellExclusive - 1 ? input.Length : readingOffset > 0 && readingOffset <= ends.Length ? ends[readingOffset - 1] : inputOffset;
                                double start = line.Cells[c].TargetTime;
                                double end = line.Cells[c].EndTargetTime ?? start;
                                for (int key = inputOffset; key < inputEnd; key++)
                                {
                                    double time = start + (end - start) * (key - inputOffset) / Math.Max(1, inputEnd - inputOffset - 1);
                                    lastTime = Math.Max(Math.Max(lastTime, holdUntil), time);
                                    Frames.Add(c == i && key == 0 ? new AutoplayFrame(lastTime, input[key], lineIndex, i) : new TypeBeatReplayFrame(lastTime, input[key]));
                                }
                                if (line.Cells[c].HoldEnd is double holdEnd)
                                    holdUntil = lastTime < holdEnd ? holdEnd : double.NegativeInfinity;
                                inputOffset = inputEnd;
                            }
                            // A terminal n can be both complete and the prefix of nn. Confirm it
                            // without adding a second romaji input or a scoring judgement. A held one needs none.
                            if (line.Cells[group.EndCellExclusive - 1].HoldEnd == null && JapaneseRomaji.Matches(group.Reading, input, plan.Following(group)) == (JapaneseRomaji.Match.Complete | JapaneseRomaji.Match.Prefix))
                                Frames.Add(new TypeBeatReplayFrame(lastTime, ' '));
                            i = group.EndCellExclusive - 1;
                            continue;
                        }
                    }
                    // A freestyle cell accepts any key but space, so the perfect play presses a
                    // fixed letter rather than the authoring marker (which would be rejected, as a
                    // space would); the frame stays inside the a-z surface the .osr mapping is
                    // pinned on, and the marker never reaches the display as a "typed" char.
                    double press = pressTimes[i];
                    if (typewriter && japanese)
                    {
                        // Latin text and punctuation between Japanese reading groups share their clock.
                        press = lastTime = Math.Max(Math.Max(lastTime, holdUntil), press);
                        if (cell.HoldEnd is double endTime)
                            holdUntil = endTime;
                    }

                    Frames.Add(new AutoplayFrame(press, cell.IsFreestyle ? Typeability.FREESTYLE_AUTO_CHAR : cell.Expected, lineIndex, i));
                }

                if (typewriter && lineIndex + 1 < lineObjects.Count)
                {
                    // Keep equal-time frames in input order. A line can contain more keys than
                    // displayed characters, and its final hold must settle before Enter.
                    lastTime = Math.Max(Math.Max(lastTime, Math.Ceiling(holdUntil)), Math.Ceiling(line.ActivationTime));
                    Frames.Add(new TypeBeatReplayFrame(lastTime, TypeBeatReplayFrame.ENTER));
                }
            }

            if ((authoredSyllablesOnly || alignSubdivisionTargets || earlyFinish || holdLeadIn || inputEra3 || japanese) && Frames.Count > 0)
            {
                // The era header (see the constructor), immediately ahead of the LAST press and at its
                // time, and again ahead of the first. The first lands it before any keystroke a play
                // from the top could move. The last is for the editor's autoplay toggle, which drops
                // every frame at or before the playhead before attaching: whenever any press survives
                // that trim, so does this header, and the watch path primes from the first header it
                // finds, so the surviving presses are judged on the grouping they were made for.
                Frames.Insert(Frames.Count - 1, TypeBeatReplayFrame.CreateExtendedConfigFrame(Frames[^1].Time, authoredSyllablesOnly: authoredSyllablesOnly, alignSubdivisionTargets: alignSubdivisionTargets,
                    earlyFinish: earlyFinish, japaneseCharacterTiming: japanese, japaneseInputScoring: japanese, japaneseKanaInput: japanese, bestRetypeJudgement: true, japaneseRomajiInput: japanese, japaneseInputEra2: japanese, japaneseInputEra3: japanese, holdLeadIn: holdLeadIn,
                    japaneseAuthoredReadings: japanese));

                if (Frames.Count > 2)
                {
                    Frames.Insert(0, TypeBeatReplayFrame.CreateExtendedConfigFrame(Frames[0].Time, authoredSyllablesOnly: authoredSyllablesOnly, alignSubdivisionTargets: alignSubdivisionTargets,
                        earlyFinish: earlyFinish, japaneseCharacterTiming: japanese, japaneseInputScoring: japanese, japaneseKanaInput: japanese, bestRetypeJudgement: true, japaneseRomajiInput: japanese, japaneseInputEra2: japanese, japaneseInputEra3: japanese, holdLeadIn: holdLeadIn,
                    japaneseAuthoredReadings: japanese));
                }

                if (inputEra3)
                {
                    for (int i = Frames.Count - 1; i >= 0; i--)
                    {
                        if (Frames[i] is TypeBeatReplayFrame { IsConfigExtended: true } header)
                            Frames.Insert(i + 1, TypeBeatReplayFrame.CreateThirdConfigFrame(header.Time, inputEra3: true, chinesePinyin: chinesePinyin));
                    }
                }

                if (japanese)
                    Frames.Insert(Frames.Count - 1, TypeBeatReplayFrame.CreateJapaneseAlignmentFrame(Frames[^1].Time));
            }
        }

        /// <summary>
        /// The press autoplay types a cell with, or the first of those that type a Japanese reading, knowing which cell that is
        /// (the line in the engine's order). In memory only: stored, it is a frame like any other.
        /// </summary>
        internal sealed class AutoplayFrame : TypeBeatReplayFrame
        {
            public readonly int Line;
            public readonly int Cell;

            public AutoplayFrame(double time, char character, int line, int cell)
                : base(time, character)
            {
                Line = line;
                Cell = cell;
            }
        }

        /// <summary>
        /// Autoplay's per-cell schedule, shared with character indicators. Call in line order with
        /// the same lastTime to preserve monotonic presses across line boundaries.
        /// Non-typeable cells have no press and retain NaN. <paramref name="holdUntil"/> carries the
        /// end of the hold autoplay's last held press opened, while it is still down, across lines
        /// the same way.
        /// </summary>
        internal static double[] GetPressTimes(TypingLine line, SyllableGrouping grouping, bool syllableTiming, bool charTimedStretch,
                                               bool firstCharTiming, bool wordShelter, bool inputEra3, ref double lastTime, ref double holdUntil)
        {
            // The line is typeable in [ActivationTime, EndTime + SealGraceMs); keep a margin
            // before the deadline so a boundary-pinned target is still pressed while typeable.
            double windowStart = line.ActivationTime;
            double windowEnd = Math.Max(windowStart, line.EndTime + line.SealGraceMs - seal_margin_ms);

            // Integral millisecond at which the line is genuinely open. Real maps carry
            // fractional times, and a line's activation is routinely its exact StartTime (which
            // IS the previous line's EndTime, the decoder makes the windows contiguous). Rounding
            // such a target DOWN, even by a fraction of a millisecond, moves the press to the
            // wrong side of that boundary: the previous line has not sealed yet, so it is still
            // the active one, it is already fully typed, and TypingEngine.ProcessKey answers a
            // complete line by doing nothing at all. The press vanishes with no judgement and no
            // rejection, and every remaining press on the new line lands one cell early. On an
            // all-freestyle line the drift is invisible (any key matches) right up to the first
            // space cell, where autoplay's space hits a freestyle cell (which rejects space) and
            // its letters then hit the space cell, rejected over and over until the mash guard
            // fails the play. So round UP to the open, never past it.
            double openMs = Math.Ceiling(windowStart);

            // Built only when a hold first moves an aim.
            double[]? capAfter = null;

            var times = new double[line.Cells.Count];
            for (int i = 0; i < line.Cells.Count; i++)
            {
                times[i] = double.NaN;
                var cell = line.Cells[i];
                if (!cell.IsTypeable)
                    continue;

                // Aim at the target, a held head's hold start, or past autoplay's open hold, within the perfect window.
                var (perfectFrom, perfectTo) = perfectWindowFor(line, i, grouping, syllableTiming, charTimedStretch, firstCharTiming, wordShelter, inputEra3);
                double aim = cell.TargetTime;

                if (cell.HoldStart != null || holdUntil > cell.TargetTime)
                {
                    capAfter ??= perfectEndsAfter(line, grouping, syllableTiming, charTimedStretch, firstCharTiming, wordShelter, inputEra3);
                    aim = Math.Min(Math.Max(cell.HoldStart ?? cell.TargetTime, holdUntil), capAfter[i]);
                }

                double time = Math.Clamp(Math.Clamp(aim, perfectFrom, perfectTo), windowStart, windowEnd);
                // Monotonic, integral (matches live capture; lossless in .osr).
                time = Math.Max(Math.Round(Math.Max(time, lastTime)), openMs);
                times[i] = lastTime = time;

                if (cell.HoldEnd is double holdEnd)
                    holdUntil = time < holdEnd ? holdEnd : double.NegativeInfinity;
            }
            return times;
        }

        /// <summary>Per cell, the earliest perfect-window end of any typeable cell after it: the latest a press may be made.</summary>
        private static double[] perfectEndsAfter(TypingLine line, SyllableGrouping grouping, bool syllableTiming, bool charTimedStretch, bool firstCharTiming, bool wordShelter, bool inputEra3)
        {
            double[] caps = new double[line.Cells.Count];
            double min = double.PositiveInfinity;

            for (int i = caps.Length - 1; i >= 0; i--)
            {
                caps[i] = min;

                if (line.Cells[i].IsTypeable)
                    min = Math.Min(min, perfectWindowFor(line, i, grouping, syllableTiming, charTimedStretch, firstCharTiming, wordShelter, inputEra3).to);
            }

            return caps;
        }

        /// <summary>
        /// The instants [from, to] cell <paramref name="cellIndex"/> is judged delta 0 at, before the
        /// window, monotonic and rounding machinery in <see cref="GenerateFrames"/> gets to it.
        ///
        /// <para>Classic era: the cell's own point target, which is what
        /// <c>TypingEngine.judgedDeltaFor</c> measures against. Under
        /// <see cref="syllableTiming"/> a cell inside a syllable group is measured against that
        /// group's sung SPAN instead, so the perfect instant is the target CLAMPED into
        /// [<see cref="SyllableGroup.StartTime"/>, <see cref="SyllableGroup.EndTime"/>]: inside the
        /// span the target is already perfect and nothing moves, outside it the nearer edge is the
        /// only choice that judges 0. The clamp is not cosmetic. Under mapper subtimings a cell's
        /// flat-ramp target routinely sits OUTSIDE its own syllable's span, because the target
        /// spread walks the characters evenly BY INDEX across the mapper's segments while the
        /// groups are cut where the <see cref="Gameplay.Syllabifier"/> says the syllable breaks,
        /// and the two disagree (see <c>TypingLine.buildSyllables</c>). Backlog 179 assumed that
        /// gap was always small enough to stay Great; on a real map it reached the Ok window and
        /// autoplay scored 99.23%.</para>
        ///
        /// <para>Under <see cref="wordShelter"/> that group is the whole WORD
        /// (<see cref="WordGroup"/>, the Easy mod's arm) rather than the syllable, so the clamp is
        /// taken against the word's own span: a press anywhere inside the word judges 0, which is
        /// what makes a subtimed word's off-syllable target a legal press rather than a Meh.</para>
        ///
        /// <para>A cell in NO group keeps its point target under both eras, because that is exactly
        /// what the engine keeps judging it on: space cells, lines with no groups, and every cell
        /// of a stylised token the syllabifier refuses (backlog 178). Under
        /// <see cref="charTimedStretch"/> a STRETCH cell (a freestyle slot, or a cell of a run of
        /// three or more identical characters inside one syllable) keeps it too, for the same
        /// reason: the engine reverts exactly those to their character targets, so clamping them
        /// into their span would press the edge of a window that is no longer being measured and
        /// hand autoplay the very off-target press the narrowing exists to price.</para>
        ///
        /// <para>The integral rounding applied afterwards can still step off a FRACTIONAL span edge
        /// by up to half a millisecond, which is left alone deliberately: rounding into the span
        /// instead is not always possible (a span shorter than a millisecond, or one whose edges
        /// round to the same integer, has no integral instant inside it at all), and half a
        /// millisecond against the game's Great window (150 ms, one ladder for every cell) is not
        /// a judgement anyone can lose.</para>
        /// </summary>
        private static (double from, double to) perfectWindowFor(TypingLine line, int cellIndex, SyllableGrouping grouping, bool syllableTiming, bool charTimedStretch,
                                                                 bool firstCharTiming, bool wordShelter, bool inputEra3)
        {
            double target = line.Cells[cellIndex].TargetTime;

            if (!syllableTiming)
                return (target, target);

            // The grouping the grading engine reads (backlog 363), which is also what decides the
            // stretch runs.
            if (charTimedStretch && grouping.IsCharTimedStretch(cellIndex))
                return (target, target);

            // Same span the engine measures against: the word under Easy's shelter, the syllable
            // otherwise. Both are read the same way below.
            int startCell;
            double startTime, endTime;

            if (wordShelter)
            {
                int word = line.WordIndexOf(cellIndex);

                if (word < 0)
                    return (target, target);

                WordGroup group = line.Words[word];
                startCell = group.StartCell;
                startTime = group.StartTime;
                endTime = group.EndTime;
            }
            else
            {
                int syllable = grouping.IndexOf(cellIndex);

                if (syllable < 0)
                    return (target, target);

                SyllableGroup group = grouping.Groups[syllable];
                startCell = group.StartCell;
                startTime = group.StartTime;
                endTime = group.EndTime;
            }

            // The hybrid era (backlog 247): the group's first cell is judged on distance from the
            // span's start, so the only press that grades 0 is the start itself. The stretch arm
            // above keeps precedence, exactly as it does in the engine: a stretch cell that opens
            // a group is point-judged, and pressing the span start would hand autoplay the very
            // off-target press the narrowing prices. Span starts are monotonic across the line
            // (TypingLine clamps them so at construction) and every later cell of the group is
            // clamped to at least this same start, so the generated press times stay monotonic.
            // A held one is judged on its hold's start when that is later (TypingEngine.InputEra3).
            if (firstCharTiming && cellIndex == startCell)
            {
                double due = inputEra3 && line.Cells[cellIndex].HoldStart is double holdStart ? Math.Max(startTime, holdStart) : startTime;
                return (due, due);
            }

            return (startTime, endTime);
        }
    }
}

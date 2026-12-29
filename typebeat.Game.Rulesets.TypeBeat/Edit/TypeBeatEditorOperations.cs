// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// Editor mutations on a type!beat beatmap that respect the immutable <see cref="LyricLine"/>/
    /// <see cref="TimedUnit"/> model (every edit rebuilds instances) and go through
    /// <see cref="EditorBeatmap"/> transactions so they are undoable.
    /// </summary>
    public static partial class TypeBeatEditorOperations
    {
        /// <summary>
        /// Shifts every stored line and word time by <paramref name="deltaMs"/> (positive = later),
        /// baking a global lyric-vs-song offset into the map data. The shift is clamped so nothing
        /// moves before 0, preserving all relative timing. This is distinct from the player-side
        /// LyricOffsetMs preference, which never touches the map.
        /// </summary>
        /// <returns>How far everything moved, in ms: 0 when it could not move.</returns>
        public static double ShiftAllTimes(EditorBeatmap editorBeatmap, double deltaMs)
        {
            var objects = editorBeatmap.HitObjects.OfType<TypeBeatHitObject>().ToList();

            if (objects.Count == 0 || deltaMs == 0)
                return 0;

            double earliest = objects.Min(o => o.Line.StartTime);
            double applied = Math.Max(deltaMs, -earliest);

            if (applied == 0)
                return 0;

            editorBeatmap.BeginChange();

            foreach (var o in objects)
            {
                setLine(editorBeatmap, o, ShiftLine(o.Line, applied));
                o.StartTime = o.Line.StartTime;
            }

            ReviewEditLog.Shifted(editorBeatmap, applied);
            editorBeatmap.EndChange();
            return applied;
        }

        /// <summary>Returns a copy of <paramref name="line"/> with all times moved by <paramref name="deltaMs"/>.</summary>
        public static LyricLine ShiftLine(LyricLine line, double deltaMs) => new LyricLine
        {
            RawText = line.RawText,
            StartTime = line.StartTime + deltaMs,
            EndTime = line.EndTime + deltaMs,
            SingEndTime = line.SingEndTime + deltaMs,
            SealGraceMs = line.SealGraceMs,
            Estimated = line.Estimated,
            Original = line.Original,
            UnromanisedWords = line.UnromanisedWords.Select(w => w with { StartTime = w.StartTime + deltaMs, EndTime = w.EndTime + deltaMs }).ToArray(),
            BackingVocals = BackingVocals.Shift(line.BackingVocals, deltaMs),
            Units = line.Units.Select(u => new TimedUnit
            {
                Objects = u.Objects.Shifted(deltaMs),
                Text = u.Text,
                Original = u.Original, OriginalSplits = u.OriginalSplits,
                StartTime = u.StartTime + deltaMs,
                EndTime = u.EndTime + deltaMs,
                Source = u.Source,
                Confidence = u.Confidence,
                SyllableBoundaries = u.SyllableBoundaries.Count == 0
                    ? u.SyllableBoundaries
                    : u.SyllableBoundaries.Select(b => b + deltaMs).ToArray(),
                // Splits are CHAR indices: a time shift cannot invalidate one, so they ride
                // through every shift/offset operation untouched.
                SyllableSplits = u.SyllableSplits,
                // A rest is two absolute times, so it moves with the word it lives in. Its split is a
                // CHAR index like the others and cannot be invalidated by a shift either - so the whole
                // set of rests rides through a global offset with its shape intact.
                Pauses = u.Pauses.Select(pause => new WordPause(pause.StartTime + deltaMs, pause.EndTime + deltaMs, pause.SplitChar)).ToArray(),
            }).ToArray(),
        };

        /// <summary>
        /// Replaces every hit object with fresh ones built from <paramref name="lines"/> (e.g. the
        /// output of an in-editor re-alignment). Wrapped in one transaction so it is a single undo.
        /// A hold no longer playable at its word's new times is dropped, as every other edit drops it.
        /// </summary>
        public static void ReplaceLines(EditorBeatmap editorBeatmap, IReadOnlyList<LyricLine> lines, TimingGranularity granularity)
        {
            editorBeatmap.BeginChange();
            editorBeatmap.Clear();

            var objects = new List<Rulesets.Objects.HitObject>(lines.Count);

            for (int i = 0; i < lines.Count; i++)
            {
                objects.Add(new TypeBeatHitObject
                {
                    StartTime = lines[i].StartTime,
                    LineIndex = i,
                    Line = withoutUnplayableHolds(lines[i]),
                    Granularity = granularity,
                });
            }

            editorBeatmap.AddRange(objects);
            editorBeatmap.EndChange();
        }

        /// <summary>
        /// The finest granularity the unit data requires: Syllable when any word carries subdivision
        /// boundaries, else Word when some unit timing is Explicit (authored words[]) OR some word
        /// carries an authored pause or a hold, else Line. Line-granularity maps also carry one unit per
        /// token, but those are Interpolated, synthesized by the loader, not real word timing.
        ///
        /// <para>The pause counts as its own Word trigger rather than riding on the Explicit stamp its
        /// every setter gives it, because the two are separate facts: a REST is written inside
        /// <c>words[]</c>, so a map holding one must not be allowed to fall back to Line and drop it.
        /// That keeps the rule true even for a unit built by a caller that forgot the stamp.</para>
        /// </summary>
        public static TimingGranularity InferGranularity(IReadOnlyList<LyricLine> lines)
        {
            if (lines.Any(l => l.Units.Any(u => u.SyllableBoundaries.Count > 0)))
                return TimingGranularity.Syllable;
            // An unromanised word (backlog 330) is written only inside words[], for the pause's reason.
            if (lines.Any(l => l.UnromanisedWords.Count > 0
                               || l.Units.Any(u => u.Source == TimingSource.Explicit || u.Pauses.Count > 0 || !u.Objects.IsEmpty)))
                return TimingGranularity.Word;
            return TimingGranularity.Line;
        }

        /// <summary>Smallest line span the editor will produce, so nothing degenerates to zero width.</summary>
        public const double MIN_SPAN_MS = 30;

        /// <summary>Smallest authored word block duration, independently of the line minimum.</summary>
        public const double MIN_WORD_SPAN_MS = 5;

        /// <summary>Smallest syllable segment (and gap between subdivision boundaries) the editor will produce.</summary>
        public const double MIN_SYLLABLE_MS = 20;

        /// <summary>The last line's typeable window extends this far past its sung end (mirrors the loader).</summary>
        public const double LAST_LINE_TAIL_MS = TimingJsonLoader.LAST_LINE_TAIL_MS;

        #region Single-line rebuild helpers (model is init-only: every edit builds new instances)

        /// <summary>
        /// Replaces <paramref name="hitObject"/>'s line and queues its update. Every editor edit that
        /// replaces a line goes through here, so the beatmap always raises
        /// <see cref="EditorBeatmap.HitObjectUpdated"/> for it, which is the only change signal
        /// <see cref="EditorLineSnapshot"/> listens for. Inside a transaction the update is queued
        /// like any other and committed with it.
        /// </summary>
        private static void setLine(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, LyricLine line, bool exact = false)
        {
            if (!exact)
                line = withoutUnplayableHolds(line);

            hitObject.Line = line;
            editorBeatmap.Update(hitObject);
        }

        /// <summary>
        /// Puts a line back EXACTLY as <see cref="DragBaseline"/> captured it (backlog 466), with its start
        /// and index. Exact so a restore is the very line the map held, not a filtered copy of it.
        /// </summary>
        internal static void RestoreLine(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, LyricLine line, double startTime, int lineIndex)
        {
            hitObject.StartTime = startTime;
            hitObject.LineIndex = lineIndex;
            setLine(editorBeatmap, hitObject, line, exact: true);
        }

        /// <summary>
        /// <paramref name="line"/> without the holds no play honours: the editor shows only usable holds, so
        /// an unusable one would be a ghost the mapper cannot remove, yet submission still refuses it.
        /// </summary>
        private static LyricLine withoutUnplayableHolds(LyricLine line)
        {
            var units = line.Units.Select(u => HeldWord.UsableHolds(u) is var usable && usable.Count < u.Objects.Holds.Count
                ? u.WithObjects(u.Objects with { Holds = usable.ToArray() })
                : u).ToArray();

            return units.Where((u, i) => !ReferenceEquals(u, line.Units[i])).Any() ? rebuild(line, units: units) : line;
        }

        /// <remarks>
        /// The line's ORIGINAL TEXT (backlog 330) rides along untouched unless
        /// <paramref name="originals"/> replaces it; its unromanised words keep their places, clamped
        /// to the new word count. Its BACKING VOCALS (backlog 445) ride along too unless
        /// <paramref name="backing"/> replaces them, fitted into the new window either way; a placed
        /// anchor is a fraction of the line's width, so it stays where it was across the line.
        /// </remarks>
        private static LyricLine rebuild(LyricLine line, string? rawText = null, double? start = null, double? end = null,
                                         double? singEnd = null, IReadOnlyList<TimedUnit>? units = null, double? sealGrace = null,
                                         (string? Original, IReadOnlyList<UnromanisedWord> Pending)? originals = null,
                                         IReadOnlyList<BackingVocal>? backing = null)
        {
            var newUnits = units ?? line.Units;
            double newStart = start ?? line.StartTime;
            double newEnd = end ?? line.EndTime;

            return new LyricLine
            {
                RawText = rawText ?? line.RawText,
                StartTime = newStart,
                EndTime = newEnd,
                SingEndTime = singEnd ?? line.SingEndTime,
                Units = newUnits,
                SealGraceMs = sealGrace ?? line.SealGraceMs,
                Estimated = line.Estimated,
                Original = originals.HasValue ? originals.Value.Original : line.Original,
                UnromanisedWords = clampPending(originals.HasValue ? originals.Value.Pending : line.UnromanisedWords, newUnits.Count,
                    newStart, Math.Max(newStart, newEnd + (sealGrace ?? line.SealGraceMs))),
                BackingVocals = BackingVocals.Fit(backing ?? line.BackingVocals, newStart, newEnd),
            };
        }

        /// <summary>
        /// Unromanised words with every position clamped into 0..<paramref name="unitCount"/> (backlog 330) and every time into
        /// the line, its closing grace included: the loader closes a line later for a word that is sung past its end.
        /// </summary>
        private static IReadOnlyList<UnromanisedWord> clampPending(IReadOnlyList<UnromanisedWord> pending, int unitCount, double start, double end)
            => pending.Count == 0 || pending.All(w => w.Position <= unitCount && w.StartTime >= start && w.EndTime <= end)
                ? pending
                : pending.Select(w => w with
                {
                    Position = Math.Min(w.Position, unitCount),
                    StartTime = Math.Clamp(w.StartTime, start, end),
                    EndTime = Math.Clamp(w.EndTime, start, end),
                }).ToArray();

        /// <summary>
        /// The ORIGINALS (backlog 330) of the part of <paramref name="line"/> holding units
        /// [<paramref name="from"/>, <paramref name="to"/>), for an edit that cuts a line apart: the
        /// unromanised words sung inside [<paramref name="startTime"/>, <paramref name="endTime"/>)
        /// with their places re-based, and a line original rebuilt from that part's own words (their
        /// originals where they have one), or none when the part has no original at all.
        /// </summary>
        private static (string? Original, IReadOnlyList<UnromanisedWord> Pending) originalsOfRange(LyricLine line, int from, int to, double startTime, double endTime)
        {
            var pending = line.UnromanisedWords
                              .Where(w => w.StartTime >= startTime && w.StartTime < endTime)
                              .Select(w => w with { Position = Math.Clamp(w.Position - from, 0, to - from) })
                              .ToArray();

            var units = line.Units.Skip(from).Take(to - from).ToArray();

            if (pending.Length == 0 && units.All(u => u.Original == null))
                return (null, pending);

            return (JoinedOriginal(units, pending), pending);
        }

        /// <summary>
        /// A line original spelled from its words (backlog 330): each unromanised word and each
        /// unit's original (its text where it has none), in order, joined by spaces.
        /// </summary>
        public static string JoinedOriginal(IReadOnlyList<TimedUnit> units, IReadOnlyList<UnromanisedWord> pending)
        {
            var parts = new List<string>();

            for (int u = 0; u <= units.Count; u++)
            {
                parts.AddRange(pending.Where(w => Math.Min(w.Position, units.Count) == u).Select(w => w.Original));

                if (u < units.Count)
                    parts.Add(units[u].Original ?? units[u].Text);
            }

            return string.Join(' ', parts);
        }

        /// <summary>
        /// <paramref name="unit"/> as an edit that re-times it to [<paramref name="start"/>, <paramref name="end"/>] leaves it: a
        /// rigid move when <paramref name="translate"/> (<see cref="MoveUnit"/>, a group move), else a resize (an edge drag), each
        /// under <see cref="retime"/>'s own rules. Review conversion uses it to tell what such an edit carries along from what
        /// was changed by hand.
        /// </summary>
        internal static TimedUnit Retimed(TimedUnit unit, double start, double end, bool translate) => retime(unit, start, end, translate: translate);

        /// <summary><paramref name="line"/> with other times, everything else as it is.</summary>
        internal static LyricLine Timed(LyricLine line, double start, double end, double singEnd, IReadOnlyList<TimedUnit> units, IReadOnlyList<BackingVocal> backing)
            => rebuild(line, start: start, end: end, singEnd: singEnd, units: units, backing: backing);

        /// <summary>
        /// One word's unit rebuilt over a new span. Two regimes, split by <paramref name="translate"/>:
        ///
        /// <para>A RESIZE (the default) re-times the word AROUND its dividers: the mapper is pulling
        /// one edge to better fit the vocal, and the vocal events inside the word (a syllable onset,
        /// a breath) did not move, so boundaries, rests and holds keep their OWN times and any the new span
        /// can no longer hold are dropped (see <see cref="ClampPauses"/> for the full reasoning); a hold
        /// the new span cuts into is trimmed instead, and one whose letter the new spread moves past
        /// follows the word (<see cref="HoldPlacement.Resized"/>).</para>
        ///
        /// <para>A TRANSLATION (<paramref name="translate"/> true, and the span really is the old one
        /// shifted whole) moves the word's interior WITH it: the mapper grabbed the word body, and a
        /// word is its shape, so boundaries and rests shift by the same delta the edges did (the same
        /// offsets into the new span) and the authored split stays verbatim. No clamp can apply,
        /// because the shape is unchanged: a divider strictly inside the old span is strictly inside
        /// the new one, and a split valid against the old boundary count is valid against the same
        /// count. This is the word-move face of the rule the line-timing paste applies (a rebased
        /// pattern carries its sub-word timing at the same offsets); leaving the dividers at their
        /// absolute times here anchored them in the song while the word left, which dropped or staled
        /// them. The flag is explicit rather than inferred from an unchanged duration so the unit-run
        /// paste (whose documented rule is that a DIFFERENT target word keeps its own dividers, re-clamped) cannot
        /// drift onto this path when a pasted span happens to equal a word's width.</para>
        /// </summary>
        private static TimedUnit retime(TimedUnit unit, double start, double end, TimingSource? source = null, double? confidence = null, bool translate = false)
        {
            if (translate && Math.Abs((end - start) - (unit.EndTime - unit.StartTime)) < 1e-6)
            {
                double delta = start - unit.StartTime;

                return new TimedUnit
                {
                    Objects = unit.Objects.Shifted(delta),
                    Text = unit.Text,
                    Original = unit.Original, OriginalSplits = unit.OriginalSplits,
                    StartTime = start,
                    EndTime = end,
                    Source = source ?? unit.Source,
                    Confidence = confidence ?? unit.Confidence,
                    SyllableBoundaries = unit.SyllableBoundaries.Count == 0
                        ? unit.SyllableBoundaries
                        : unit.SyllableBoundaries.Select(b => b + delta).ToArray(),
                    SyllableSplits = unit.SyllableSplits,
                    Pauses = unit.Pauses.Count == 0
                        ? unit.Pauses
                        : unit.Pauses.Select(pause => new WordPause(pause.StartTime + delta, pause.EndTime + delta, pause.SplitChar)).ToArray(),
                };
            }

            // Syllable subdivisions ride along, clamped to the new span (any that fall outside the
            // re-timed window are dropped: the word shrank past them).
            var boundaries = clampBoundaries(unit.SyllableBoundaries, start, end);

            var resized = new TimedUnit
            {
                Text = unit.Text,
                Original = unit.Original, OriginalSplits = unit.OriginalSplits,
                StartTime = start,
                EndTime = end,
                Source = source ?? unit.Source,
                Confidence = confidence ?? unit.Confidence,
                SyllableBoundaries = boundaries,
                // An authored char split is only meaningful against the boundary count it was
                // authored for: if the clamp dropped one, every remaining split would pair with the
                // wrong segment, so the word falls back to the derived split rather than lie.
                SyllableSplits = boundaries.Count == unit.SyllableBoundaries.Count ? unit.SyllableSplits : Array.Empty<int>(),
                Pauses = ClampPauses(unit, start, end),
            };

            return unit.Objects.IsEmpty ? resized : resized.WithObjects(unit.Objects with { Holds = HoldPlacement.Resized(unit, resized) });
        }

        /// <summary>
        /// The rests a RETIMED word keeps: each one stays at ITS OWN time, exactly as a subdivision
        /// boundary does just above (<see cref="clampBoundaries"/>) - stretching or squeezing a word
        /// re-times the word around the dividers the mapper put inside it, and never drags a breath along
        /// with the edge they are pulling or squashes it into a shorter one.
        ///
        /// <para>A rest the new span can no longer hold (an edge on or past the word's own) is dropped
        /// rather than stretched onto an edge, which is the same rule the loader applies to one that no
        /// longer fits, and the reason a word pulled down to nothing comes back with no breath in it. The
        /// survivors keep their order: none of them moved, and they were in order already.</para>
        /// </summary>
        internal static IReadOnlyList<WordPause> ClampPauses(TimedUnit unit, double start, double end)
        {
            if (unit.Pauses.Count == 0)
                return Array.Empty<WordPause>();

            var kept = new List<WordPause>(unit.Pauses.Count);

            foreach (var pause in unit.Pauses)
            {
                if (pause.StartTime > start + 1e-3 && pause.EndTime < end - 1e-3)
                    kept.Add(pause);
            }

            return kept;
        }

        /// <summary>
        /// The rests a word keeps when its whole SPAN is REDISTRIBUTED - the word-count change that moves
        /// words wholesale, where the boundaries rescale (<see cref="rescaleBoundaries"/>) rather than
        /// clamp. Each rest keeps its relative position in the word, so the shape the mapper authored
        /// travels with the word it belongs to; one the new span cannot hold is dropped, exactly as a
        /// boundary that no longer fits is.
        /// </summary>
        private static IReadOnlyList<WordPause> scalePauses(TimedUnit unit, double start, double end)
        {
            if (unit.Pauses.Count == 0 || unit.EndTime <= unit.StartTime || end <= start)
                return Array.Empty<WordPause>();

            double scale = (end - start) / (unit.EndTime - unit.StartTime);
            var kept = new List<WordPause>(unit.Pauses.Count);

            foreach (var pause in unit.Pauses)
            {
                double ps = start + (pause.StartTime - unit.StartTime) * scale;
                double pe = start + (pause.EndTime - unit.StartTime) * scale;

                if (ps > start + 1e-3 && pe < end - 1e-3 && ps < pe)
                    kept.Add(new WordPause(ps, pe, pause.SplitChar));
            }

            return kept;
        }

        /// <summary>
        /// The rests a word keeps across a TEXT commit: they ride along only while the word came back
        /// spelled EXACTLY as it was. Their <see cref="WordPause.SplitChar"/> values are indices into that
        /// spelling, so a retyped word invalidates them the same way it invalidates an authored char
        /// split - there is no honest place for a rest to sit in a word that is no longer the one it was
        /// authored against.
        /// </summary>
        private static IReadOnlyList<WordPause> carryPausesAcrossText(TimedUnit unit, string token)
            => token == unit.Text ? unit.Pauses : Array.Empty<WordPause>();

        /// <summary>Keeps only boundaries strictly inside (start, end), sorted; empty stays empty.</summary>
        private static IReadOnlyList<double> clampBoundaries(IReadOnlyList<double> boundaries, double start, double end)
        {
            if (boundaries.Count == 0)
                return boundaries;

            var kept = boundaries.Where(b => b > start + 1e-3 && b < end - 1e-3).Distinct().OrderBy(b => b).ToArray();
            return kept.Length == 0 ? System.Array.Empty<double>() : kept;
        }

        #endregion

        #region Interactive edits (each wraps its own transaction => one undo step)

        private static double minimumLineWindow(TypeBeatHitObject hitObject) => minimumLineWindow(hitObject.Line, hitObject.Granularity);

        private static double minimumLineWindow(LyricLine line, TimingGranularity granularity)
        {
            if (granularity != TimingGranularity.Line)
                return Math.Max(MIN_SPAN_MS, line.Units.Count * MIN_WORD_SPAN_MS);

            // Line maps are re-interpolated on reload. Reserve enough proportional time for
            // even the shortest token, so enforcing the word minimum remains reload-stable.
            var weights = line.RawText.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                              .Select(token => Typeability.TypeableCount(token) + 1.0).ToArray();

            return weights.Length == 0 ? MIN_SPAN_MS : Math.Max(MIN_SPAN_MS, MIN_WORD_SPAN_MS * weights.Sum() / weights.Min());
        }

        /// <summary>
        /// Moves the boundary between a line and its predecessor: the line's StartTime and the
        /// previous line's EndTime move together (the format derives EndTime from the next line's
        /// start, so they are one degree of freedom). Clamped so both lines keep
        /// <see cref="MIN_SPAN_MS"/> and enough room for every 5ms word; sung ends and unit times
        /// are re-clamped into their windows.
        /// </summary>
        public static void SetLineStart(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, double newStart)
        {
            var ordered = orderedLines(editorBeatmap);
            int index = ordered.IndexOf(hitObject);

            if (index < 0)
                return;

            var previous = index > 0 ? ordered[index - 1] : null;

            double min = previous != null ? previous.Line.StartTime + minimumLineWindow(previous) : 0;
            double max = hitObject.Line.EndTime - minimumLineWindow(hitObject);

            // Degenerate window: this line and its predecessor are already so compressed that
            // there is no room to move the boundary without violating MIN_SPAN_MS. No-op rather
            // than clamp into an inverted range (which would crash Math.Clamp below).
            if (max < min)
                return;

            newStart = Math.Clamp(newStart, min, max);

            editorBeatmap.BeginChange();

            var line = hitObject.Line;
            double newSingEnd = Math.Clamp(line.SingEndTime, newStart + minimumLineWindow(hitObject), line.EndTime);
            setLine(editorBeatmap, hitObject, rebuild(line,
                start: newStart,
                singEnd: newSingEnd,
                units: unitsFor(hitObject, line.RawText, line.Units, newStart, newSingEnd, line.EndTime)));
            hitObject.StartTime = newStart;

            // The clamp above keeps the predecessor at least its minimum window, so it always has one.
            if (previous != null)
                setLine(editorBeatmap, previous, ClampedBefore(previous.Line, previous.Granularity, newStart) ?? previous.Line);

            editorBeatmap.EndChange();
        }

        /// <summary>
        /// <paramref name="line"/> as <see cref="SetLineStart"/> leaves it when the line after it now starts at
        /// <paramref name="nextStart"/>: its window ends there, and its sung end and words are clamped into that window. Null
        /// when the window would be shorter than the line may be, which <see cref="SetLineStart"/> never allows.
        /// </summary>
        internal static LyricLine? ClampedBefore(LyricLine line, TimingGranularity granularity, double nextStart)
        {
            double shortest = line.StartTime + minimumLineWindow(line, granularity);

            if (nextStart < shortest)
                return null;

            double singEnd = Math.Clamp(line.SingEndTime, shortest, nextStart);

            return rebuild(line,
                end: nextStart,
                singEnd: singEnd,
                units: unitsForGranularity(granularity, line.RawText, line.Units, line.StartTime, singEnd, nextStart));
        }

        /// <summary>
        /// Sets a line's sung end (the vocal-end estimate; persisted as end_ms). For the LAST line
        /// this also drags the derived typeable window (EndTime = singEnd + tail), mirroring reload.
        ///
        /// <para>Since backlog 246 this is NOT a lever the mapper reaches directly: the editor has no
        /// sung-end marker any more, and end_ms is auto-derived from the last word's end (see
        /// <see cref="syncSingEndToLastUnit"/>). The one gesture that still routes here is the
        /// LINE-granularity block-end drag, which needs this op's whole-line re-spread through
        /// <see cref="unitsFor"/>. See <see cref="SetUnitEnd"/>.</para>
        /// </summary>
        public static void SetSingEnd(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, double newSingEnd)
        {
            bool isLast = isLastLine(editorBeatmap, hitObject);

            var line = hitObject.Line;
            double singEndMin = line.StartTime + minimumLineWindow(hitObject);
            double singEndMax = isLast ? lastLineCap(editorBeatmap, line) : line.EndTime;

            // A non-last line shorter than MIN_SPAN_MS has no movable sung-end; no-op rather than
            // clamp into an inverted [min, max] (which would crash Math.Clamp).
            if (singEndMax < singEndMin)
                return;

            newSingEnd = Math.Clamp(newSingEnd, singEndMin, singEndMax);

            // The last line's typeable window is derived on reload as min(song_end, singEnd + tail),
            // so it must stay within [singEnd, singEnd + tail] or the reload clamps it differently
            // than the editor showed. It follows the sung end with the tail it already had
            // (backlog 336), the same derivation a word-timed last line gets.
            double newEnd = isLast ? lastLineEnd(line, newSingEnd, singEndMax, line.BackingVocals) : line.EndTime;

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, rebuild(line,
                singEnd: newSingEnd,
                end: newEnd,
                units: unitsFor(hitObject, line.RawText, line.Units, line.StartTime, newSingEnd, newEnd)));
            editorBeatmap.EndChange();
        }

        /// <summary>
        /// Resizes one word unit's edges independently. Each edge is clamped inside the line's
        /// window and against the neighbouring units (the loader forces non-decreasing order on
        /// reload; allowing overlap here would silently drift). A hand-timed unit becomes Explicit
        /// and fully trusted, the line stops being Estimated, and the beatmap is promoted to Word
        /// granularity if it was Line. The encoder only persists words[] for Word maps, so without
        /// the flip a hand-timed word would silently vanish on save.
        /// </summary>
        public static void SetUnitTiming(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, double newStart, double newEnd)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return;

            double lower = unitIndex > 0 ? line.Units[unitIndex - 1].EndTime : line.StartTime;
            double upper = unitCeiling(editorBeatmap, hitObject, unitIndex);

            // The neighbours (or the line window) leave this unit less than MIN_WORD_SPAN_MS of room;
            // there is nowhere to retime it to. No-op rather than clamp into an inverted range.
            // Imported words may already be shorter than the authoring minimum.
            if (upper - lower < MIN_WORD_SPAN_MS)
                return;

            newStart = Math.Clamp(newStart, lower, upper - MIN_WORD_SPAN_MS);
            newEnd = Math.Clamp(newEnd, newStart + MIN_WORD_SPAN_MS, upper);

            applyUnit(editorBeatmap, hitObject, unitIndex, newStart, newEnd);
        }

        /// <summary>
        /// The word-block END drag, which since backlog 246 is also the editor's only sung-end lever
        /// (the blue sung-end flag is gone).
        ///
        /// <para>On a Word or Syllable map this is a plain <see cref="SetUnitTiming"/> resize, and
        /// the line's end_ms follows the last word by itself through
        /// <see cref="syncSingEndToLastUnit"/>.</para>
        ///
        /// <para>On a LINE-granularity map, dragging the LAST word's end is instead the line-wide
        /// re-spread the flag used to perform: such a map has no authored word timing, so the line's
        /// own bounds ARE its timing and every unit re-interpolates across the new span
        /// (<see cref="SetSingEnd"/> then <see cref="unitsFor"/>). Dragging an INTERIOR block on the
        /// same map still promotes it to Word granularity, because dragging one IS authoring word
        /// timing; only the block that sits at the line's sung end carries the line-wide meaning.</para>
        /// </summary>
        public static void SetUnitEnd(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, double newStart, double newEnd)
        {
            if (hitObject.Granularity == TimingGranularity.Line && unitIndex >= 0 && unitIndex == hitObject.Line.Units.Count - 1)
            {
                SetSingEnd(editorBeatmap, hitObject, newEnd);
                return;
            }

            SetUnitTiming(editorBeatmap, hitObject, unitIndex, newStart, newEnd);
        }

        /// <summary>
        /// Moves the boundary that two TOUCHING word units share: the left word's end and the right
        /// word's start move together, the way <see cref="SetLineStart"/> moves a line boundary.
        /// This is the SHIFT gesture on a word edge; a plain edge drag keeps
        /// <see cref="SetUnitTiming"/>'s single-block semantics, where the neighbour is a hard wall.
        ///
        /// <para>No-op unless <paramref name="leftIndex"/> and the unit after it both exist and
        /// their times touch EXACTLY (left.EndTime == right.StartTime). That is the invariant a
        /// clamped plain drag produces, and exact equality is the point: a real gap between two
        /// words is legal data (an instrumental beat, a breath), so grabbing one of its two
        /// independent edges must not silently close it.</para>
        ///
        /// <para>The new boundary is clamped to
        /// [left.StartTime + <see cref="MIN_WORD_SPAN_MS"/>, right.EndTime - <see cref="MIN_WORD_SPAN_MS"/>],
        /// so neither word degenerates; a pair whose combined span cannot hold two minimum spans is
        /// left alone rather than clamped into an inverted range. Both words become Explicit hand
        /// timing and each keeps only the syllable subdivisions still inside its new span (the same
        /// rule every other resize applies). Single undo step.</para>
        /// </summary>
        public static void SetSharedUnitBoundary(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int leftIndex, double newTime)
        {
            var line = hitObject.Line;

            if (leftIndex < 0 || leftIndex + 1 >= line.Units.Count)
                return;

            var left = line.Units[leftIndex];
            var right = line.Units[leftIndex + 1];

            // Only a genuinely SHARED edge has two sides to move.
            if (left.EndTime != right.StartTime)
                return;

            double min = left.StartTime + MIN_WORD_SPAN_MS;
            double max = right.EndTime - MIN_WORD_SPAN_MS;

            // The pair is already narrower than two minimum spans: there is no boundary position
            // that leaves both words legal. No-op rather than clamp into an inverted range.
            if (max < min)
                return;

            newTime = Math.Clamp(newTime, min, max);

            // One outer transaction around both writes, so the pair moves as a single undo step
            // (applyUnit opens its own nested transaction, which the change handler ref-counts).
            editorBeatmap.BeginChange();
            applyUnit(editorBeatmap, hitObject, leftIndex, left.StartTime, newTime);
            applyUnit(editorBeatmap, hitObject, leftIndex + 1, newTime, right.EndTime);
            editorBeatmap.EndChange();
        }

        /// <summary>
        /// Moves one word unit as a RIGID block (its duration is preserved), clamped so the whole
        /// word stays between its neighbours. Dragging a word into the next one just stops it at
        /// the boundary; it never gets squashed (which independent-edge clamping would do).
        /// Its subdivision boundaries, authored split and rests move WITH it (see
        /// <see cref="retime"/>'s translation regime): the word arrives with the same shape it left.
        /// </summary>
        public static void MoveUnit(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, double newStart)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return;

            var current = line.Units[unitIndex];
            double duration = Math.Max(MIN_WORD_SPAN_MS, current.EndTime - current.StartTime);

            double lower = unitIndex > 0 ? line.Units[unitIndex - 1].EndTime : line.StartTime;
            double upper = unitCeiling(editorBeatmap, hitObject, unitIndex);

            // No room to fit the word whole between its neighbours; stop rather than resize it.
            if (upper - lower < duration)
                return;

            newStart = Math.Clamp(newStart, lower, upper - duration);
            applyUnit(editorBeatmap, hitObject, unitIndex, newStart, newStart + duration, translate: true);
        }

        /// <summary>How a group edit transforms each selected unit: rigid move, or drag one edge.</summary>
        public enum UnitGroupEdit
        {
            Move,
            ResizeStart,
            ResizeEnd,
        }

        /// <summary>
        /// Applies ONE uniform time delta to a group of selected word units at once, moving or
        /// stretching them all by the same amount (the distance the mouse travelled), never
        /// clipping each edge straight to the cursor (which would squash individuals differently).
        /// The delta is clamped once, globally, so no unit crosses a non-selected neighbour, the
        /// line window, or shrinks below <see cref="MIN_WORD_SPAN_MS"/>. Base positions are the caller's
        /// captured originals (<paramref name="origStart"/>/<paramref name="origEnd"/>), so repeated
        /// per-frame calls stay stable. Selected units become Explicit/Word-granularity, as with a
        /// single hand edit.
        /// </summary>
        public static void EditUnitGroup(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject,
            IReadOnlyList<int> indices, IReadOnlyList<double> origStart, IReadOnlyList<double> origEnd,
            double delta, UnitGroupEdit mode)
        {
            var line = hitObject.Line;
            int count = line.Units.Count;
            double previousLastEnd = lastUnitEnd(line);

            if (indices.Count == 0 || indices.Count != origStart.Count || indices.Count != origEnd.Count)
                return;

            var selected = new HashSet<int>(indices);

            foreach (int i in indices)
            {
                if (i < 0 || i >= count)
                    return;
            }

            // Widest uniform delta every selected unit can take without violating a constraint.
            double minDelta = double.NegativeInfinity;
            double maxDelta = double.PositiveInfinity;

            for (int k = 0; k < indices.Count; k++)
            {
                int i = indices[k];
                double s = origStart[k];
                double e = origEnd[k];

                if (mode == UnitGroupEdit.Move && e - s < MIN_WORD_SPAN_MS)
                    return;

                double low, high;

                switch (mode)
                {
                    case UnitGroupEdit.ResizeStart:
                        // Start edge moves, end fixed: bounded by the left neighbour's end (fixed in
                        // this mode, so reading it live is stable) and keeping MIN_SPAN width.
                        low = (i > 0 ? line.Units[i - 1].EndTime : line.StartTime) - s;
                        high = (e - MIN_WORD_SPAN_MS) - s;
                        break;

                    case UnitGroupEdit.ResizeEnd:
                        // End edge moves, start fixed: bounded by MIN_SPAN width and the right
                        // neighbour's start (fixed in this mode).
                        low = (s + MIN_WORD_SPAN_MS) - e;
                        high = unitCeiling(editorBeatmap, hitObject, i) - e;
                        break;

                    default: // Move, bounded only by the nearest NON-selected neighbours, since the
                             // selected units all translate together and keep their relative spacing.
                        low = nearestNonSelectedEnd(line, selected, i) - s;
                        high = nearestNonSelectedStart(editorBeatmap, hitObject, selected, i) - e;
                        break;
                }

                minDelta = Math.Max(minDelta, low);
                maxDelta = Math.Min(maxDelta, high);
            }

            // Imported timing may already be narrower than the authoring minimum.
            if (minDelta > maxDelta)
                return;

            double applied = Math.Clamp(delta, minDelta, maxDelta);

            var units = line.Units.ToArray();

            for (int k = 0; k < indices.Count; k++)
            {
                int i = indices[k];
                double ns = origStart[k];
                double ne = origEnd[k];

                switch (mode)
                {
                    case UnitGroupEdit.ResizeStart: ns += applied; break;
                    case UnitGroupEdit.ResizeEnd: ne += applied; break;
                    default: ns += applied; ne += applied; break;
                }

                // A group MOVE is the multi-select face of MoveUnit: every selected word translates
                // rigidly, so each carries its sub-word timing along. The two resize modes keep the
                // clamp regime, exactly as a single-word edge drag does.
                units[i] = retime(units[i], ns, ne, TimingSource.Explicit, 1, translate: mode == UnitGroupEdit.Move);
            }

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, new LyricLine
            {
                RawText = line.RawText,
                StartTime = line.StartTime,
                EndTime = line.EndTime,
                SingEndTime = line.SingEndTime,
                Units = units,
                SealGraceMs = line.SealGraceMs,
                Estimated = false,
                Original = line.Original,
                UnromanisedWords = line.UnromanisedWords,
                BackingVocals = line.BackingVocals,
            });
            promoteToWordGranularity(editorBeatmap);
            syncSingEndToLastUnit(editorBeatmap, hitObject, previousLastEnd);
            editorBeatmap.EndChange();
        }

        private static double nearestNonSelectedEnd(LyricLine line, HashSet<int> selected, int i)
        {
            for (int j = i - 1; j >= 0; j--)
            {
                if (!selected.Contains(j))
                    return line.Units[j].EndTime;
            }

            return line.StartTime;
        }

        private static double nearestNonSelectedStart(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, HashSet<int> selected, int i)
        {
            var line = hitObject.Line;

            for (int j = i + 1; j < line.Units.Count; j++)
            {
                if (!selected.Contains(j))
                    return line.Units[j].StartTime;
            }

            // Every word to the right is in the group: the wall is the last word's ceiling, which
            // for the LAST line is the song's end rather than its derived EndTime.
            return unitCeiling(editorBeatmap, hitObject, line.Units.Count - 1);
        }

        /// <summary>Writes one unit's [start, end] back (Explicit, trusted), clearing Estimated and promoting granularity.
        /// <paramref name="translate"/> marks a rigid move, whose sub-word timing rides along (see <see cref="retime"/>).</summary>
        private static void applyUnit(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, double newStart, double newEnd, bool translate = false)
        {
            var line = hitObject.Line;
            double previousLastEnd = lastUnitEnd(line);
            var units = line.Units.ToArray();
            units[unitIndex] = retime(units[unitIndex], newStart, newEnd, TimingSource.Explicit, 1, translate);

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, new LyricLine
            {
                RawText = line.RawText,
                StartTime = line.StartTime,
                EndTime = line.EndTime,
                SingEndTime = line.SingEndTime,
                Units = units,
                SealGraceMs = line.SealGraceMs,
                Estimated = false, // hand timing IS acoustic evidence; judge at full granularity again.
                Original = line.Original,
                UnromanisedWords = line.UnromanisedWords,
                BackingVocals = line.BackingVocals,
            });
            promoteToWordGranularity(editorBeatmap);
            syncSingEndToLastUnit(editorBeatmap, hitObject, previousLastEnd);
            editorBeatmap.EndChange();
        }

        /// <summary>
        /// Tap-to-time: stamps the unit's START at the given (playhead) time, keeping its end
        /// (pushed if needed); retime a whole line by ear in one playback pass. Same Explicit
        /// promotion rules as <see cref="SetUnitTiming"/>.
        /// </summary>
        public static void StampUnitStart(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, double time)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return;

            double end = Math.Max(line.Units[unitIndex].EndTime, time + MIN_WORD_SPAN_MS);
            SetUnitTiming(editorBeatmap, hitObject, unitIndex, time, end);
        }

        /// <summary>
        /// Replaces a line's typed text ("yeah" -> "yeaaaaaaaah"). The raw input is normalized
        /// through the game's typeability rules, except for two authoring seams that survive it:
        /// each '&amp;' (<see cref="Typeability.FREESTYLE_MARKER"/>) is STORED as a FREESTYLE cell,
        /// a slot the player may fill with any key but space; each '|'
        /// (<see cref="Typeability.SPLIT_MARKER"/>) is READ as a syllable split and then stripped,
        /// so it never reaches the stored lyric. When the token count is unchanged, each word
        /// keeps its timing; when it changes, the words the mapper left alone still keep theirs and
        /// only the added, removed or reworded words are placed (see
        /// <see cref="placeChangedWords"/>). Returns false (no change) when the text normalizes to
        /// empty; an empty line cannot exist in the format; delete the line instead. Single undo
        /// step.
        ///
        /// <para>The pipe matrix, per word (see <see cref="splitsFromPipes"/> for the code). The
        /// rule behind all of it: the committed line box is AUTHORITATIVE for every word whose
        /// token text came back unchanged, since the box is always pre-filled with
        /// <see cref="PipeDisplayText"/> and therefore always shows the mapper the pipes they are
        /// committing.</para>
        /// <list type="bullet">
        /// <item>a word with NO subdivisions: the pipes AUTHOR one (backlog 202). The word's own
        /// span is cut into (pipes + 1) EQUAL segments and the split is recorded where the pipes
        /// sat, so "fri|ed" on a plain word is the same gesture as adding a dotted line on the
        /// timeline and dragging its characters. The map is promoted with it, because the encoder
        /// persists syllables[] only for units that carry boundaries.</item>
        /// <item>B boundaries, ZERO pipes, same token text: the subdivision is REMOVED (backlog
        /// 204), boundaries and split both, which is how a mapper un-subdivides a word from the
        /// line box: deleting the pipe of "fri|ed" has to mean something, and the only thing it can
        /// mean is "this word is not subdivided". The word keeps its own span and becomes Explicit
        /// hand timing, like every other hand edit. No granularity demotion follows: the encoder
        /// simply writes no syllables[] for a boundary-free unit.</item>
        /// <item>B boundaries, B pipes: the pipe positions move the character cuts while keeping
        /// their authored times. A different pipe count adds/removes individual subdivisions;
        /// surviving character cuts retain their times and added cuts evenly divide the surrounding
        /// surviving timing anchors.</item>
        /// <item>a word carrying RESTS (see <see cref="InsertWordPause"/>): each rest prints its
        /// own pipe. Moving cuts at the same count edits rests positionally; adding/removing cuts
        /// preserves rests at their authored characters. A rest is removed on the timeline.</item>
        /// <item>a RETYPED word that still has pipes: every divider, subdivision or rest, stays with the piece on its
        /// right when that piece came back as it was ("for|told" to "4|told"), see <see cref="withRetypedPieces"/>.
        /// The same holds for a word placed by a word count change.</item>
        /// <item>a pipe that would leave a segment EMPTY (at the start or end of the word, or on
        /// top of another pipe): the whole word keeps its previous split, so a typo cannot silently
        /// re-cut it.</item>
        /// <item>a result equal to the DERIVED split is stored as derived (empty), so committing a
        /// line the mapper did not actually re-split writes no <c>split_chars</c> at all.</item>
        /// <item>'=' straight after a letter HOLDS it, and a run of '*' straight after the '=' is the hold's
        /// tick count (backlog 447, see <see cref="HoldTickMarkers"/>). A marked letter already held keeps
        /// its hold, a newly marked one takes <see cref="DefaultHold"/>'s, and a held letter whose '=' is
        /// gone loses its hold. A '=' that cannot make a usable hold is dropped and reported.</item>
        /// <item>a mark after a backslash is plain (see <see cref="LyricEscapes"/>).</item>
        /// </list>
        ///
        /// <para>A word count change is LOCAL (backlog 340): a word that came back spelled exactly
        /// as it was keeps its span, source, subdivision and rests verbatim, an inserted word takes
        /// the room <see cref="AddWord"/> would give it, a reworded run shares the span the old words
        /// held, and a deleted word leaves a gap. A REWORDED word re-derives its subdivision, as it
        /// always did. Only a rewrite with nothing left in common, or a change with no room for its
        /// words, redistributes the whole line (<see cref="alignSubdivisions"/>).</para>
        /// </summary>
        /// <param name="editorBeatmap">The beatmap being edited.</param>
        /// <param name="hitObject">The line whose text is committed.</param>
        /// <param name="rawUserText">The text as the mapper typed it.</param>
        /// <param name="holdMarksRefused">Called when a hold mark could not be honoured: a '=' that makes no
        /// usable hold, or a hold asked for more ticks than fit.</param>
        public static bool SetLineText(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, string rawUserText, Action? holdMarksRefused = null)
        {
            rawUserText = LyricEscapes.Parse(rawUserText);

            // THE ORIGINAL TEXT (backlog 330): text in any other script (or with any letter the typed
            // text must respell) is romanised first and kept as the line's original.
            if (LyricOriginals.CarriesOriginal(rawUserText) || Romaniser.NeedsRomanising(rawUserText))
                return setOriginalLineText(editorBeatmap, hitObject, rawUserText, holdMarksRefused);

            return setLineText(editorBeatmap, hitObject, rawUserText, null, holdMarksRefused);
        }

        /// <summary>
        /// Whether a commit of <paramref name="rawUserText"/> to <paramref name="line"/> has hold marks to read:
        /// it carries a '=', or the line has a hold its absence would remove.
        /// </summary>
        private static bool readsHoldMarks(string rawUserText, LyricLine line)
            => rawUserText.IndexOf(HoldTickMarkers.HOLD_MARKER) >= 0 || line.Units.Any(HoldTickMarkers.HasHolds);

        /// <summary>
        /// What a line box commit of text needing ROMANISATION does (backlog 330): the input becomes
        /// the line's ORIGINAL, each of its words is romanised (under the map's language, or the one
        /// its script says when the map has none) and the romanisation is committed exactly as if the
        /// mapper had typed it, through the same placement (<see cref="setLineText"/>), so an edit to
        /// a hand-timed line moves only the words it changed. Each word keeps its source as its own
        /// original. A word the romaniser cannot spell takes its place in the line all the same, and
        /// is then set aside as an <see cref="UnromanisedWord"/> with the span it was given, for the
        /// mapper to romanise in the word editor (<see cref="SetWordText"/>). The romanisation is
        /// only a PROPOSAL: the mapper overwrites any word of it by typing Latin over it in this same
        /// box, which keeps the originals (a same-count commit keeps every word's original by place),
        /// or per word in the word editor.
        ///
        /// <para>Hold marks are read and stripped from the source before romanising, and each word's held
        /// letters ride its placement token into <see cref="setLineText"/>. A word whose romanisation
        /// spells it differently cannot carry its marks over (its letters moved), so they are dropped
        /// and reported.</para>
        /// </summary>
        private static bool setOriginalLineText(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, string rawUserText, Action? holdMarksRefused)
        {
            string source = rawUserText;
            IReadOnlyList<HoldTickMarkers.MarkedWord>? sourceMarks = null;
            bool marksRefused = false;

            // Read collapses the whitespace, so its words are exactly the ones RomaniseLine splits.
            if (readsHoldMarks(source, hitObject.Line))
                (source, sourceMarks) = HoldTickMarkers.Read(source, out marksRefused);

            var (sourceText, sourcePipes) = originalMarkers(source);
            string? language = LyricOriginals.RomanisationLanguage(editorBeatmap.BeatmapInfo.Metadata.Language, new[] { source });

            // The two re-link shortcuts keep the words and only re-link the caption, so they would drop a
            // hold edit: they are taken only when no '=' was written.
            if (rawUserText.IndexOf(HoldTickMarkers.HOLD_MARKER) < 0)
            {
                if (sourceText == OriginalCaption(hitObject.Line))
                    return SetLineOriginal(editorBeatmap, hitObject, rawUserText, readHolds: false);

                if (JapaneseReading.IsJapanese(language))
                {
                    var linked = Import.OriginalLyricGenerator.MatchWords(Import.JapaneseImport.AsRead(hitObject.Line), sourceText, typebeat.Game.Beatmaps.BeatmapLanguage.Japanese);
                    if (linked.Any(o => o != null)
                        && string.Concat(linked.Select((o, i) => o ?? hitObject.Line.Units[i].Text)) == string.Concat(sourceText.Split(' ')))
                        return SetLineOriginal(editorBeatmap, hitObject, rawUserText, readHolds: false);
                }
            }

            var romanised = LyricOriginals.RomaniseLine(sourceText, language, keepMarkers: true);

            // Each romanised word's held letters: its source word's, when romanising left that word spelled
            // as it was, else none. A source word that romanises to several words carries none either.
            IReadOnlyDictionary<int, int>?[]? wordMarks = null;
            string[] sourceWords = sourceText.Split(' ');

            // sourceText has no marker-only words, so the marks may not count them either.
            sourceMarks = sourceMarks?.Where(w => w.Token.Trim(Typeability.SPLIT_MARKER).Length > 0).ToArray();

            if (sourceMarks != null && sourceMarks.Count == sourceWords.Length)
            {
                var perWord = new List<IReadOnlyDictionary<int, int>?>(romanised.Words.Count);
                var none = new Dictionary<int, int>();

                for (int t = 0; t < sourceWords.Length; t++)
                {
                    string sourceWord = sourceWords[t];
                    var words = LyricOriginals.RomaniseLine(sourceWord, language, keepMarkers: true).Words;
                    var holds = sourceMarks[t].Holds;
                    bool carried = words.Count == 1
                                   && words[0].Text.Replace(Typeability.SPLIT_MARKER.ToString(), string.Empty) == Typeability.Normalize(sourceWord, keepFreestyleMarkers: true);

                    marksRefused |= holds.Count > 0 && !carried;
                    perWord.AddRange(Enumerable.Repeat(carried ? holds : none, words.Count));
                }

                if (perWord.Count == romanised.Words.Count)
                    wordMarks = perWord.ToArray();
                else
                    marksRefused |= sourceMarks.Any(w => w.Holds.Count > 0);
            }

            // The words the placement sees: each romanised word as it will be typed, and each word the
            // romaniser could not spell as a PLACEHOLDER token no real word can match, so it is placed
            // like any new word and then taken back out.
            var sources = new List<LyricOriginals.RomanisedWord>();
            var placeholders = new Dictionary<string, LyricOriginals.RomanisedWord>();
            var tokens = new List<string>();
            var tokenMarks = new List<IReadOnlyDictionary<int, int>?>();

            for (int w = 0; w < romanised.Words.Count; w++)
            {
                var word = romanised.Words[w];

                if (word.Flagged)
                {
                    string placeholder = $"unromanised{placeholders.Count}x{hitObject.LineIndex}q";
                    placeholders[placeholder] = word;
                    tokens.Add(placeholder);
                    sources.Add(word);
                    tokenMarks.Add(null);
                }
                else if (word.Text.Length > 0)
                {
                    tokens.Add(word.Text);
                    sources.Add(word);
                    tokenMarks.Add(wordMarks?[w]);
                }
            }

            if (tokens.Count == 0)
                return false;

            return setLineText(editorBeatmap, hitObject, string.Join(' ', tokens), units =>
            {
                var kept = new List<TimedUnit>();
                var keptIndices = new List<int>();
                var pending = new List<UnromanisedWord>();
                int sourceCursor = 0;

                for (int i = 0; i < units.Count; i++)
                {
                    if (placeholders.TryGetValue(units[i].Text, out var flagged))
                    {
                        pending.Add(new UnromanisedWord(kept.Count, flagged.Original!, units[i].StartTime, units[i].EndTime));
                        continue;
                    }

                    keptIndices.Add(i);
                    string? original = i < sources.Count ? sources[i].Original : null;
                    int at = original == null ? -1 : sourceText.IndexOf(original, sourceCursor, StringComparison.Ordinal);
                    kept.Add(at < 0 || original == null ? LrcParser.WithOriginal(units[i], original)
                        : applyOriginalPipes(units[i], original, sourcePipes.Where(p => p > at && p < at + original.Length).Select(p => p - at).ToArray(), language));
                    if (at >= 0 && original != null)
                        sourceCursor = at + original.Length;
                }

                return (string.Join(' ', kept.Select(u => u.Text)), kept, (romanised.Original, pending), keptIndices);
            }, holdMarksRefused, wordMarks == null ? null : tokenMarks, marksRefused);
        }

        /// <summary>
        /// The body of <see cref="SetLineText"/>. For a commit that romanised its input
        /// (<see cref="setOriginalLineText"/>), the finishing step turns the placed units into the
        /// line's final text, units, originals and retained source indices; it is null for plain text, which keeps the line's
        /// originals as they are. Such a commit has already read its hold marks: it passes each token's
        /// held letters as <paramref name="readHoldMarks"/>, and whether any mark was refused.
        /// </summary>
        private static bool setLineText(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, string rawUserText,
                                        Func<IReadOnlyList<TimedUnit>, (string Text, IReadOnlyList<TimedUnit> Units, (string? Original, IReadOnlyList<UnromanisedWord> Pending) Originals, IReadOnlyList<int> SourceIndices)>? finish,
                                        Action? holdMarksRefused = null, IReadOnlyList<IReadOnlyDictionary<int, int>?>? readHoldMarks = null,
                                        bool marksRefused = false)
        {
            // Hold marks are read and stripped BEFORE normalising, which would drop the '=' (a romanising
            // commit already read them).
            var holdMarks = readHoldMarks;

            if (finish == null && readsHoldMarks(rawUserText, hitObject.Line))
            {
                var (unmarked, words) = HoldTickMarkers.Read(rawUserText, out marksRefused);
                rawUserText = unmarked;
                holdMarks = HoldTickMarkers.KeptWords(words, ref marksRefused);
            }

            // Both authoring seams survive Normalize here; every other untypeable char is stripped.
            // No backing-vocal strip (backlog 255): what the mapper typed is what the line stores,
            // so "hello (oh) now" commits verbatim and the brackets are ordinary lyric marks.
            string withMarkers = Typeability.Normalize(rawUserText,
                keepFreestyleMarkers: true, keepSplitMarkers: true);

            var (normalized, pipes) = SplitMarkers.Strip(withMarkers);

            // Rejected when there is nothing to TYPE, measured on the default stream: text that is
            // only punctuation ("...") normalizes non-empty but would give the player no cell, and
            // an empty line cannot exist in the format.
            if (Typeability.ToDefaultStream(normalized).Length == 0)
                return false;

            var line = hitObject.Line;

            // Measured on the STRIPPED text, so "fri|ed" over "fried" reads as unchanged text; the
            // pipes are the whole edit there, and they are picked up below rather than here.
            bool textUnchanged = normalized == line.RawText;
            bool anyPipes = pipes.Any(p => p.Count > 0);

            string[] tokens = normalized.Split(' ');
            IReadOnlyList<TimedUnit> units;
            bool authoredSubdivision = false;

            // Deleting a pipe leaves the STRIPPED text exactly as it was, so the no-op early-outs
            // below have to ask whether the pipe SET shrank against what the box was showing;
            // otherwise the one gesture that removes a subdivision is the one gesture swallowed.
            bool anyRemoval = removesSubdivision(line.Units, tokens, pipes);

            if (hitObject.Granularity == TimingGranularity.Line)
            {
                if (textUnchanged && !anyPipes && !anyRemoval && finish == null && !editsHolds(line.Units))
                    return unchanged();

                // Line-granularity maps persist no word data; units are always the loader's
                // interpolation, which is text-weight-dependent, so re-derive with the new text.
                // The pipes then subdivide those fresh units exactly as they would on a word map
                // (and a deleted pipe simply does not come back through the re-derivation). A word
                // keeps its ORIGINAL (backlog 330) by place when the count is unchanged.
                units = LrcParser.InterpolateUnits(normalized, line.StartTime, line.SingEndTime);

                if (units.Count == line.Units.Count)
                    units = units.Select((u, i) => LrcParser.WithOriginal(u, line.Units[i].Original)).ToArray();

                if (anyPipes && tokens.Length == units.Count)
                    units = applyPipes(units, tokens, pipes, out authoredSubdivision);
            }
            else if (tokens.Length == line.Units.Count)
            {
                // Same word count: keep every word's timing, swap the text, and re-read each word's
                // subdivision from where its pipes now sit (or remove it, where they no longer do).
                units = applyPipes(line.Units, tokens, pipes, out authoredSubdivision);

                // A commit that moved neither the text nor a single pipe is a no-op, so a map with
                // no authored splits does not start carrying them just because a box lost focus.
                // A pipe that moved a word's REST is a change like any other, so the comparison is
                // over every cut the box can author, not only the syllable splits.
                if (textUnchanged && !authoredSubdivision && !anyRemoval && finish == null && !editsHolds(units)
                    && !units.Where((u, i) => !sameSplits(u.SyllableSplits, line.Units[i].SyllableSplits)
                                              || !u.Pauses.SequenceEqual(line.Units[i].Pauses)).Any())
                {
                    return unchanged();
                }
            }
            else
            {
                // Word count changed: only the words that were added, removed or reworded are
                // placed, and every other word keeps its unit verbatim (backlog 340). A line
                // rewritten outright, or a change with no room for its words, redistributes every
                // span within the sung window instead, anchoring the words that came back spelled
                // exactly as they were so their subdivisions ride it. Either way the pipes are then
                // read over the result, so this commit's own cuts land too.
                units = placeChangedWords(editorBeatmap, hitObject, tokens)
                        ?? alignSubdivisions(line.Units, LrcParser.InterpolateUnits(normalized, line.StartTime, line.SingEndTime));
                units = applyPipes(units, tokens, pipes, out authoredSubdivision, line.Units);
            }

            // Reuse the object carry's existing LCS correspondence when checking surviving words.
            int?[] carriedFrom = Enumerable.Range(0, units.Count).Select(i => (int?)i).ToArray();
            if (tokens.Length != line.Units.Count || hitObject.Granularity == TimingGranularity.Line)
                units = carryWordObjects(line.Units, units, out carriedFrom);

            if (hitObject.Granularity != TimingGranularity.Line && !textUnchanged
                && units.Any(u => u.EndTime - u.StartTime < MIN_WORD_SPAN_MS))
            {
                // Reserve each minimum inside the candidate authored span. Using the entire
                // typeable line window here could silently extend a redistributed sung end.
                double windowEnd = units.Count > 0 ? units[^1].EndTime : line.SingEndTime;

                if (windowEnd - line.StartTime < units.Count * MIN_WORD_SPAN_MS)
                    return false;

                units = clampUnits(units, line.StartTime, windowEnd);
            }

            // Hold-marker deletion is intentional. Only the old holds the mapper kept can
            // veto a shape edit, including a pipe and marker changed in the same commit.
            bool preservesShape(IReadOnlyList<TimedUnit> candidate, IReadOnlyList<int>? sourceIndices = null)
            {
                for (int i = 0; i < candidate.Count; i++)
                {
                    int sourceIndex = sourceIndices?[i] ?? i;
                    if (carriedFrom[sourceIndex] is not int oldIndex)
                        continue;
                    var before = line.Units[oldIndex];
                    var after = candidate[i];
                    if (before.Text != after.Text || before.Objects.Holds.Count == 0)
                        continue;
                    var played = new WordObjects { Holds = HeldWord.UsableHolds(before) }
                        .Retimed(before.StartTime, before.EndTime, after.StartTime, after.EndTime).Holds;
                    // Word placement already carries holds, dividers and rests proportionally.
                    // Compare the old shape in that same frame, so ordinary placement is legal.
                    if (before.StartTime != after.StartTime || before.EndTime != after.EndTime)
                    {
                        before = new TimedUnit
                        {
                            Text = before.Text,
                            StartTime = after.StartTime,
                            EndTime = after.EndTime,
                            Objects = before.Objects.Retimed(before.StartTime, before.EndTime, after.StartTime, after.EndTime),
                            SyllableBoundaries = rescaleBoundaries(before.SyllableBoundaries, before.StartTime, before.EndTime, after.StartTime, after.EndTime),
                            SyllableSplits = before.SyllableSplits,
                            Pauses = scalePauses(before, after.StartTime, after.EndTime),
                        };
                    }
                    var wanted = holdMarks != null && sourceIndex < holdMarks.Count ? holdMarks[sourceIndex] : null;
                    var kept = before.Objects.Holds.Where(h => wanted == null || wanted.ContainsKey(h.Char)).ToArray();
                    before = before.WithObjects(before.Objects with { Holds = kept });
                    after = after.WithObjects(after.Objects with { Holds = kept });
                    var still = HeldWord.UsableHolds(after);
                    if (played.Any(h => (wanted == null || wanted.ContainsKey(h.Char)) && !still.Contains(h))
                        || !HoldPlacement.PreservesHolds(before, after))
                        return false;
                }
                return true;
            }

            if (!preservesShape(units))
                return false;

            // The hold marks last, on the words as they will be stored.
            units = HoldTickMarkers.Apply(units, holdMarks, markedHold, out bool holdsRefused);
            marksRefused |= holdsRefused;

            bool wordCountChanged = hitObject.Granularity != TimingGranularity.Line && tokens.Length != line.Units.Count;

            LyricLine candidate;
            if (finish != null)
            {
                var (text, finalUnits, originals, sourceIndices) = finish(units);
                if (!preservesShape(finalUnits, sourceIndices))
                    return false;
                candidate = rebuild(line, rawText: text, units: finalUnits, originals: originals);
                wordCountChanged |= originals.Pending.Count > 0 || line.UnromanisedWords.Count > 0;
            }
            else
                candidate = rebuild(line, rawText: normalized, units: units,
                    originals: tokens.Length != line.Units.Count ? (line.Original, replacedPending(line.UnromanisedWords, units, carriedFrom)) : null);

            candidate = normalizeOriginalSubdivisions(editorBeatmap, candidate);

            if (finish == null)
                candidate = keepOriginalHolds(line, candidate);

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, candidate);
            // The sung end follows the last word only when this commit moved it: a word typed on
            // at the tail, or the tail word typed away. A same-count commit, and any change that
            // leaves the last word alone, keeps the stored end_ms exactly.
            syncSingEndToLastUnit(editorBeatmap, hitObject, lastUnitEnd(line));

            // A pipe that just created a boundary needs the map to carry sub-word data at all, or
            // the encoder would drop it on the next save (see AddSyllableBoundary's note). A word
            // count change can also take a boundary AWAY (a subdivided word typed out, or halved
            // to make room), exactly as AddWord and RemoveWord can, so it re-syncs the same way.
            // An ordinary same-count commit never moves a map's granularity in either direction.
            if (authoredSubdivision || wordCountChanged || units.Any(u => !u.Objects.IsEmpty))
                syncGranularity(editorBeatmap, keepAuthoredWords: true);

            editorBeatmap.EndChange();

            if (marksRefused)
                holdMarksRefused?.Invoke();

            return true;

            // Whether the hold marks change the holds of these words.
            bool editsHolds(IReadOnlyList<TimedUnit> before)
            {
                bool edited = !ReferenceEquals(HoldTickMarkers.Apply(before, holdMarks, markedHold, out bool refused), before);
                marksRefused |= refused;
                return edited;
            }

            // A no-op commit; a refused mark is still reported.
            bool unchanged()
            {
                if (marksRefused)
                    holdMarksRefused?.Invoke();

                return true;
            }
        }

        /// <summary>The hold a line box '=' puts on letter <paramref name="c"/> of <paramref name="unit"/> (see <see cref="DefaultHold"/>).</summary>
        private static WordHold? markedHold(TimedUnit unit, int c) => DefaultHold(unit, c, double.NaN);

        /// <summary>
        /// Writes one line's units back as one undo, lifting the map to at least Word granularity
        /// so the word objects are saved.
        /// </summary>
        private static void commitUnits(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, IReadOnlyList<TimedUnit> units)
        {
            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, rebuild(hitObject.Line, units: units));
            syncGranularity(editorBeatmap, keepAuthoredWords: true);
            editorBeatmap.EndChange();
        }

        /// <summary>
        /// Unromanised words at their places among <paramref name="units"/>, a text commit's words, each naming the word it was
        /// in <paramref name="carriedFrom"/> (null for a new one): still between the kept words they stood between, and by time
        /// among the new words there.
        /// </summary>
        private static IReadOnlyList<UnromanisedWord> replacedPending(IReadOnlyList<UnromanisedWord> pending, IReadOnlyList<TimedUnit> units, int?[] carriedFrom)
            => pending.Select(word =>
            {
                int position = Array.FindLastIndex(carriedFrom, old => old < word.Position) + 1;
                int next = Array.FindIndex(carriedFrom, old => old >= word.Position);

                while (position < (next < 0 ? units.Count : next) && units[position].StartTime < word.StartTime)
                    position++;

                return word with { Position = position };
            }).ToArray();

        /// <summary>
        /// Carries word objects across a text commit that rebuilt the units: words are matched by the
        /// longest common subsequence of their spellings, and a matched word's holds follow its new span.
        /// </summary>
        private static IReadOnlyList<TimedUnit> carryWordObjects(IReadOnlyList<TimedUnit> before, IReadOnlyList<TimedUnit> after, out int?[] carriedFrom)
        {
            int n = before.Count, m = after.Count;
            int[,] lcs = new int[n + 1, m + 1];

            for (int i = n - 1; i >= 0; i--)
            {
                for (int j = m - 1; j >= 0; j--)
                {
                    lcs[i, j] = before[i].Text == after[j].Text
                        ? lcs[i + 1, j + 1] + 1
                        : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
                }
            }

            var matched = new WordObjects?[m];
            carriedFrom = new int?[m];

            for (int i = 0, j = 0; i < n && j < m;)
            {
                if (before[i].Text == after[j].Text)
                {
                    matched[j] = before[i].Objects.Retimed(before[i].StartTime, before[i].EndTime, after[j].StartTime, after[j].EndTime);
                    carriedFrom[j] = i;
                    i++;
                    j++;
                }
                else if (lcs[i + 1, j] >= lcs[i, j + 1])
                    i++;
                else
                    j++;
            }

            var result = new TimedUnit[m];

            for (int j = 0; j < m; j++)
            {
                var objects = matched[j] ?? after[j].Objects;
                result[j] = ReferenceEquals(objects, after[j].Objects) ? after[j] : after[j].WithObjects(objects);
            }

            return result;
        }

        /// <summary>
        /// One line's units after a text commit: each word takes its new token text and, from its
        /// pipes, either an AUTHORED subdivision (a word that had none: see
        /// <see cref="SplitMarkers.Authored"/>), a REMOVED one (a subdivided word whose pipes are
        /// all gone: see <see cref="removesSubdivision(TimedUnit, string, IReadOnlyList{int})"/>)
        /// or a re-read of its existing split (<see cref="splitsFromPipes"/>).
        /// <paramref name="authored"/> reports whether any word gained a boundary, which is what
        /// forces the granularity promotion. A removal deliberately reports nothing: granularity
        /// never moves DOWN for it (the encoder omits syllables[] for a boundary-free unit on its
        /// own, and a demotion would risk dropping the map's words[] with it).
        /// </summary>
        private static IReadOnlyList<TimedUnit> applyPipes(IReadOnlyList<TimedUnit> source, string[] tokens,
                                                           IReadOnlyList<IReadOnlyList<int>> pipes, out bool authored, IReadOnlyList<TimedUnit>? previous = null,
                                                           bool wholeWordCuts = false)
        {
            bool any = false;

            var units = source.Select((u, i) =>
            {
                var wordPipes = i < pipes.Count ? pipes[i] : Array.Empty<int>();

                if (removesSubdivision(u, tokens[i], wordPipes))
                {
                    return new TimedUnit
                    {
                        Objects = u.Objects.ForText(u.Text, tokens[i]),
                        Text = tokens[i],
                        Original = u.Original, OriginalSplits = u.OriginalSplits,
                        StartTime = u.StartTime,
                        EndTime = u.EndTime,
                        // Un-subdividing a word IS a timing decision, exactly as subdividing it is,
                        // so the word carries the same Explicit/trusted stamp either way.
                        Source = TimingSource.Explicit,
                        Confidence = 1,
                        // The word is being un-subdivided, not retyped, so its rests stay.
                        Pauses = u.Pauses,
                    };
                }

                // Word placement can resize a kept anchor and drop its cuts. Pipes copied verbatim
                // from the old display are not a request to put those dropped cuts back inside it.
                var beforePlacement = previous?.FirstOrDefault(old => old.Text == tokens[i] && old.StartTime == u.StartTime);
                bool pipesChanged = beforePlacement == null
                                    || !wordPipes.SequenceEqual(PausedWord.Cuts(beforePlacement, beforePlacement.StartTime, beforePlacement.EndTime));

                // A RETYPED word, or one placed by a word count change (whose old words are in previous): each
                // divider times the piece on its right, so it stays with that piece.
                if (wordPipes.Count > 0 && (tokens[i] != u.Text || (previous != null && beforePlacement == null && u.SyllableBoundaries.Count == 0 && u.Pauses.Count == 0))
                                        && withRetypedPieces(u, tokens[i], wordPipes, previous == null ? new[] { u } : replacedBy(u, source, previous)) is TimedUnit retyped)
                {
                    any |= retyped.SyllableBoundaries.Count > 0 && u.SyllableBoundaries.Count == 0;
                    return retyped;
                }

                // A changed pipe count adds/removes individual cuts on the same spelling. Match
                // surviving character cuts to their authored times, then divide only the new gaps.
                if (pipesChanged && tokens[i] == u.Text && wordPipes.Count != PausedWord.Cuts(u, u.StartTime, u.EndTime).Count
                    && withChangedPipeCount(u, wordPipes, wholeWordCuts) is TimedUnit changed)
                {
                    any = true;
                    return changed;
                }

                // A word carrying authored PAUSES: the pipes are ITS cuts, not a new subdivision. A rest
                // is a divider like any other, so '|' moves where a breath falls in the word exactly as it
                // moves a syllable split - and, unlike a syllable split, a rest is never DELETED from the
                // text box: it has its own gesture and a rest with no cut has nowhere to sit, so a commit
                // that leaves one no pipe keeps the cut it had. Checked BEFORE the "author a subdivision"
                // branch below, which would otherwise read a paused word's pipe as a request to subdivide
                // it.
                if (u.Pauses.Count > 0 && tokens[i] == u.Text)
                    return withPipeAuthoredCuts(u, tokens[i], wordPipes);

                // Another word typed over a divided one with another number of dividers, none of which it can keep, is divided
                // where they were typed, as a word that had none is.
                if (wordPipes.Count > 0
                    && (u.SyllableBoundaries.Count == 0 || (tokens[i] != u.Text && u.Pauses.Count == 0 && wordPipes.Count != u.SyllableBoundaries.Count))
                    && SplitMarkers.Authored(tokens[i], u.StartTime, u.EndTime, wordPipes) is (double[] boundaries, int[] splits))
                {
                    any = true;

                    return new TimedUnit
                    {
                        Objects = u.Objects.ForText(u.Text, tokens[i]),
                        Text = tokens[i],
                        Original = u.Original, OriginalSplits = u.OriginalSplits,
                        StartTime = u.StartTime,
                        EndTime = u.EndTime,
                        // A hand-placed subdivision IS hand timing, exactly as it is when the
                        // mapper adds the dotted line on the timeline strip instead.
                        Source = TimingSource.Explicit,
                        Confidence = 1,
                        SyllableBoundaries = boundaries,
                        SyllableSplits = splits,
                        Pauses = carryPausesAcrossText(u, tokens[i]),
                    };
                }

                return new TimedUnit
                {
                    Objects = u.Objects.ForText(u.Text, tokens[i]),
                    Text = tokens[i],
                    Original = u.Original, OriginalSplits = u.OriginalSplits,
                    StartTime = u.StartTime,
                    EndTime = u.EndTime,
                    Source = u.Source,
                    Confidence = u.Confidence,
                    SyllableBoundaries = u.SyllableBoundaries,
                    SyllableSplits = splitsFromPipes(tokens[i], u.SyllableBoundaries.Count + 1, u.SyllableSplits, wordPipes),
                    Pauses = carryPausesAcrossText(u, tokens[i]),
                };
            }).Select((unit, i) => OriginalLyricSubdivisions.CarryExplicit(source[i], withKeptHolds(source[i], unit))).ToArray();

            authored = any;
            return units;
        }

        /// <summary>
        /// <paramref name="retyped"/> with the holds of <paramref name="word"/> whose letter is in the beginning or the end that both spellings
        /// share (a capital is the same letter), as long as the new word can play them. Every other hold is gone with its letter.
        /// </summary>
        private static TimedUnit withKeptHolds(TimedUnit word, TimedUnit retyped)
        {
            string old = word.Text, text = retyped.Text;

            if (word.Objects.Holds.Count == 0 || retyped.Objects.Holds.Count > 0 || old == text)
                return retyped;

            int shorter = Math.Min(old.Length, text.Length);
            int beginning = 0, end = 0;

            while (beginning < shorter && sameLetter(old[beginning], text[beginning]))
                beginning++;

            while (end < shorter - beginning && sameLetter(old[^(end + 1)], text[^(end + 1)]))
                end++;

            var holds = word.Objects.Holds.Where(h => h.Char < beginning || h.Char >= old.Length - end)
                            .Select(h => h.Char < beginning ? h : h with { Char = h.Char + text.Length - old.Length }).ToArray();

            var kept = HeldWord.UsableHolds(retyped.WithObjects(retyped.Objects with { Holds = holds }));
            return kept.Count == 0 ? retyped : retyped.WithObjects(retyped.Objects with { Holds = kept });

            static bool sameLetter(char a, char b) => char.ToLowerInvariant(a) == char.ToLowerInvariant(b);
        }

        /// <summary>
        /// What parts a word before character <paramref name="Cut"/>: a subdivision, whose one time is both
        /// <paramref name="Left"/> and <paramref name="Right"/>, or a rest from one to the other. Either way
        /// <paramref name="Right"/> is when the piece after it starts.
        /// </summary>
        private readonly record struct Divider(int Cut, double Left, double Right, bool IsRest);

        /// <summary>The dividers of a word, at the cuts the line box prints; null when they cannot be told apart by character.</summary>
        private static IReadOnlyList<Divider>? dividersOf(TimedUnit unit)
        {
            var dividers = new List<Divider>();
            int next = 0;

            foreach (int cut in PausedWord.Cuts(unit, unit.StartTime, unit.EndTime))
            {
                if (unit.Pauses.FirstOrDefault(rest => rest.SplitChar == cut) is { EndTime: > 0 } pause)
                    dividers.Add(new Divider(cut, pause.StartTime, pause.EndTime, true));
                else if (next < unit.SyllableBoundaries.Count)
                    dividers.Add(new Divider(cut, unit.SyllableBoundaries[next], unit.SyllableBoundaries[next++], false));
                else
                    return null;
            }

            return next == unit.SyllableBoundaries.Count ? dividers : null;
        }

        /// <summary>The words of <paramref name="previous"/> that <paramref name="placed"/> came in for: sung where it now stands, and not kept by the commit.</summary>
        private static IReadOnlyList<TimedUnit> replacedBy(TimedUnit placed, IReadOnlyList<TimedUnit> units, IReadOnlyList<TimedUnit> previous)
            => previous.Where(old => old.StartTime < placed.EndTime && old.EndTime > placed.StartTime
                                     && !units.Any(kept => kept.Text == old.Text && (kept.StartTime == old.StartTime || kept.EndTime == old.EndTime))).ToArray();

        /// <summary>
        /// <paramref name="unit"/> spelled <paramref name="token"/> and cut at <paramref name="pipes"/>, with the timing of the
        /// words it replaces (<paramref name="old"/>: the word itself when it was retyped in place). A divider times the piece on
        /// its right, so a piece that came back as it was keeps its divider, subdivision or rest, wherever in the word it now is:
        /// "for|told" typed over as "4|told" starts "told" when it always did.
        ///
        /// <para>A cut still standing between the same letters keeps its divider too, though a piece beside it changed. Of the
        /// others, as many cuts as there were dividers between two kept ones take those in order, and any other number are spread
        /// evenly over the time between them. Null when the pipes are no legal cuts, or no divider of the old words is left to
        /// keep: the caller's rules for a new word apply.</para>
        /// </summary>
        private static TimedUnit? withRetypedPieces(TimedUnit unit, string token, IReadOnlyList<int> pipes, IReadOnlyList<TimedUnit> old)
        {
            if (!SyllableSegments.IsAuthoredValid(token, pipes.Count + 1, pipes))
                return null;

            // The old words as one, each word's start parting it from the one before.
            string before = string.Empty;
            var dividers = new List<Divider>();

            foreach (var word in old)
            {
                if (dividersOf(word) is not { } own)
                    return null;

                if (before.Length > 0)
                    dividers.Add(new Divider(before.Length, word.StartTime, word.StartTime, false));

                foreach (var divider in own)
                    dividers.Add(divider with { Cut = divider.Cut + before.Length });

                before += word.Text;
            }

            var oldPieces = SyllableSegments.SegmentTexts(before, dividers.Select(d => d.Cut).ToArray());
            var newPieces = SyllableSegments.SegmentTexts(token, pipes);

            int prefix = 0, suffix = 0;
            int shorter = Math.Min(before.Length, token.Length);

            while (prefix < shorter && before[prefix] == token[prefix])
                prefix++;

            while (suffix < shorter - prefix && before[^(suffix + 1)] == token[^(suffix + 1)])
                suffix++;

            // How good a match the divider is for the cut: the same piece after it beats any number of cuts between the same letters.
            int match(int i, int j)
            {
                if (dividers[i].Left <= unit.StartTime + 1e-3 || dividers[i].Right >= unit.EndTime - 1e-3)
                    return 0;

                if (oldPieces[i + 1] == newPieces[j + 1])
                    return pipes.Count + 1;

                int cut = dividers[i].Cut;
                return cut <= prefix && cut == pipes[j] || cut >= before.Length - suffix && before.Length - cut == token.Length - pipes[j] ? 1 : 0;
            }

            int n = dividers.Count, m = pipes.Count;
            int[,] best = new int[n + 1, m + 1];

            for (int i = n - 1; i >= 0; i--)
            {
                for (int j = m - 1; j >= 0; j--)
                {
                    int here = match(i, j);
                    best[i, j] = Math.Max(here > 0 ? here + best[i + 1, j + 1] : 0, Math.Max(best[i + 1, j], best[i, j + 1]));
                }
            }

            var placed = new Divider[m];
            int from = 0, to = 0;
            double left = unit.StartTime;

            for (int i = 0, j = 0; ;)
            {
                if (i < n && j < m && match(i, j) is > 0 and var here && best[i, j] == here + best[i + 1, j + 1])
                {
                    fill(i, j, dividers[i].Left);
                    placed[j] = dividers[i];
                    left = dividers[i].Right;
                    from = ++i;
                    to = ++j;
                }
                else if (i < n && (j >= m || best[i + 1, j] >= best[i, j + 1]))
                    i++;
                else if (j < m)
                    j++;
                else
                    break;
            }

            fill(n, m, unit.EndTime);

            // The cuts to..until-1, between two kept dividers (or the word's ends), from the old dividers from..oldUntil-1 there.
            void fill(int oldUntil, int until, double right)
            {
                int cuts = until - to;
                var there = dividers.Skip(from).Take(oldUntil - from).Where(d => d.Left > left && d.Right < right).ToArray();

                for (int k = 0; k < cuts; k++)
                {
                    double time = left + (right - left) * (k + 1) / (cuts + 1);
                    placed[to + k] = there.Length == cuts ? there[k] : new Divider(0, time, time, false);
                }
            }

            if (!placed.Any(p => p.Cut > 0))
                return null;

            for (int j = 0; j < m; j++)
            {
                if (placed[j].Left <= (j > 0 ? placed[j - 1].Right : unit.StartTime) || placed[j].Right >= unit.EndTime)
                    return null;
            }

            var pauses = placed.Select((p, j) => (p, j)).Where(x => x.p.IsRest).Select(x => new WordPause(x.p.Left, x.p.Right, pipes[x.j])).ToArray();

            // A rest the new spelling has no place for still starts its piece on time.
            if (PausedWord.UsableRests(token, unit.StartTime, unit.EndTime, pauses).Count != pauses.Length)
            {
                pauses = Array.Empty<WordPause>();
                placed = placed.Select(p => p with { Left = p.Right, IsRest = false }).ToArray();
            }

            int[] splits = pipes.Where((_, j) => !placed[j].IsRest).ToArray();
            bool derived = !carriesSplit(token, splits.Length + 1, unit.SyllableSplits) && sameSplits(splits, SyllableSegments.Derived(token, splits.Length + 1));
            bool timed = placed.All(p => p.Cut > 0);

            return new TimedUnit
            {
                Objects = unit.Objects.ForText(unit.Text, token),
                Text = token,
                Original = unit.Original, OriginalSplits = unit.OriginalSplits,
                StartTime = unit.StartTime,
                EndTime = unit.EndTime,
                // A cut with no time of its own was put there by hand.
                Source = timed ? unit.Source : TimingSource.Explicit,
                Confidence = timed ? unit.Confidence : 1,
                SyllableBoundaries = placed.Where(p => !p.IsRest).Select(p => p.Right).ToArray(),
                SyllableSplits = derived ? Array.Empty<int>() : splits,
                Pauses = pauses,
            };
        }

        /// <summary>
        /// Changes the cut count while keeping surviving cuts and authored breaths in place. <paramref name="wholeWordCuts"/>
        /// is for pipes that come from the original text, whose cuts are those of the whole word, rests or not.
        /// </summary>
        private static TimedUnit? withChangedPipeCount(TimedUnit unit, IReadOnlyList<int> pipes, bool wholeWordCuts = false)
        {
            if (pipes.Count > 0 && !SyllableSegments.IsAuthoredValid(unit.Text, pipes.Count + 1, pipes))
                return null;

            var currentSplits = wholeWordCuts ? SyllableSegments.SplitsFor(unit) : ShownSplits(unit);
            var timesBySplit = new Dictionary<int, double>();

            for (int i = 0; i < currentSplits.Count && i < unit.SyllableBoundaries.Count; i++)
                timesBySplit[currentSplits[i]] = unit.SyllableBoundaries[i];

            // A rest's cut is edited positionally when the count stays the same. When cuts are
            // added/removed, it remains a breath at its authored character, even if its pipe was removed.
            var splits = pipes.Where(p => !unit.Pauses.Any(rest => rest.SplitChar == p)).ToArray();
            var boundaries = new double[splits.Length];
            var anchors = new List<(int Split, double LeftTime, double RightTime)>
            {
                (0, unit.StartTime, unit.StartTime),
            };

            foreach (int split in splits)
            {
                if (timesBySplit.TryGetValue(split, out double time))
                    anchors.Add((split, time, time));
            }

            foreach (var rest in unit.Pauses)
                anchors.Add((rest.SplitChar, rest.StartTime, rest.EndTime));

            anchors.Add((unit.Text.Length, unit.EndTime, unit.EndTime));
            anchors = anchors.OrderBy(a => a.Split).ToList();

            for (int i = 0; i < splits.Length; i++)
            {
                if (timesBySplit.TryGetValue(splits[i], out double kept))
                {
                    boundaries[i] = kept;
                    continue;
                }

                var left = anchors.Last(a => a.Split < splits[i]);
                var right = anchors.First(a => a.Split > splits[i]);
                var added = splits.Where(s => s > left.Split && s < right.Split).ToArray();
                int position = Array.IndexOf(added, splits[i]) + 1;
                boundaries[i] = left.RightTime + (right.LeftTime - left.RightTime) * position / (added.Length + 1);
            }

            if (boundaries.Any(t => t <= unit.StartTime || t >= unit.EndTime)
                || boundaries.Where((t, i) => i > 0 && t <= boundaries[i - 1]).Any())
                return null;

            return new TimedUnit
            {
                Objects = unit.Objects,
                Text = unit.Text,
                Original = unit.Original, OriginalSplits = unit.OriginalSplits,
                StartTime = unit.StartTime,
                EndTime = unit.EndTime,
                Source = TimingSource.Explicit,
                Confidence = 1,
                SyllableBoundaries = boundaries,
                SyllableSplits = splits,
                Pauses = unit.Pauses,
            };
        }

        /// <summary>
        /// Whether one word's committed token DELETES its subdivision: it carries boundaries, it
        /// came back spelled EXACTLY as it was, and not one pipe is left in it. All three matter.
        /// The pipes are only an instruction about a word the mapper could actually see (the box is
        /// pre-filled with <see cref="PipeDisplayText"/>), and a RETYPED word is a different word,
        /// which is why "ape" over a subdivided "apple" keeps its boundary times and merely drops
        /// the char split that no longer fits (the older, forgiving rule).
        /// </summary>
        private static bool removesSubdivision(TimedUnit unit, string token, IReadOnlyList<int> wordPipes)
            => unit.SyllableBoundaries.Count > 0 && wordPipes.Count == 0 && token == unit.Text;

        /// <summary>Whether any word of the line is being un-subdivided by this commit.</summary>
        private static bool removesSubdivision(IReadOnlyList<TimedUnit> units, string[] tokens, IReadOnlyList<IReadOnlyList<int>> pipes)
        {
            if (tokens.Length != units.Count)
                return false;

            for (int i = 0; i < units.Count; i++)
            {
                if (removesSubdivision(units[i], tokens[i], i < pipes.Count ? pipes[i] : Array.Empty<int>()))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// A WORD COUNT change from the line box, applied LOCALLY (backlog 340): the words the mapper
        /// did not touch keep their units exactly, and only the added, removed or reworded ones are
        /// placed, so typing one word into a hand-timed line no longer re-times the other eleven.
        ///
        /// <para>The old units and the new tokens are aligned by LONGEST COMMON SUBSEQUENCE on token
        /// text, which recognises as many unchanged words as the edit allows: "oh na na" retyped as
        /// "na oh na na" keeps all three (a leftmost walk would pair the new first "na" with the old
        /// second one and lose "oh"). Among equally long alignments the old word is matched as early
        /// as possible, so a repeated word typed once more ("na na na" to "na na na na") is read as
        /// appended after the ones it repeats: the text alone cannot say which copy is new, and that
        /// reading moves nothing. Between two kept words lies one RUN of changes:</para>
        /// <list type="bullet">
        /// <item>a kept word keeps its unit VERBATIM: span, source, subdivision, split and rests
        /// (the one exception is a neighbour halved to make room, below);</item>
        /// <item>a pure INSERTION is placed by <see cref="carveAfter"/> after the word before it
        /// (the tail wall is <see cref="unitCeiling"/>, so the last line may grow, backlog 336),
        /// falling back to <see cref="carveBefore"/> on the word after it, which is also the rule
        /// at the HEAD of the line where there is no word before;</item>
        /// <item>a REWORDED run (old words out, new words in) spreads the new words char-weighted
        /// over exactly the span the old ones held, first start to last end;</item>
        /// <item>a pure DELETION leaves the deleted span as a gap, as <see cref="RemoveWord"/> does:
        /// no neighbour is stretched over it;</item>
        /// <item>every placed word is Explicit hand timing.</item>
        /// </list>
        /// <para>Returns null when nothing can be kept (the line was rewritten) or when a run has no
        /// room for its words at <see cref="MIN_WORD_SPAN_MS"/> each; the caller then redistributes the
        /// whole line as it always did (<see cref="alignSubdivisions"/>).</para>
        /// </summary>
        private static IReadOnlyList<TimedUnit>? placeChangedWords(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, string[] tokens)
        {
            var line = hitObject.Line;
            var old = line.Units;
            int n = old.Count, m = tokens.Length;

            if (n == 0)
                return null;

            if (alignWords(old.Select(u => u.Text).ToArray(), tokens) is not { } steps)
                return null;

            var result = new List<TimedUnit>(m);
            // The next kept word as a head insertion left it (its first half given up), if it did.
            TimedUnit? halvedFollower = null;

            // The run: old words oi..oe-1 go, new words ni..ne-1 arrive.
            foreach (var (oi, oe, ni, ne, kept) in steps)
            {
                if (kept)
                {
                    result.Add(halvedFollower ?? old[oi]);
                    halvedFollower = null;
                    continue;
                }

                int arriving = ne - ni;

                if (arriving > 0)
                {
                    double start, end;

                    if (oe > oi)
                    {
                        start = old[oi].StartTime;
                        end = old[oe - 1].EndTime;

                        if (end - start < MIN_WORD_SPAN_MS * arriving)
                            return null;
                    }
                    else
                    {
                        // Runs are separated by kept words, so the word before a pure insertion is
                        // a kept one (or there is none, at the head).
                        TimedUnit? before = result.Count > 0 ? result[^1] : null;
                        TimedUnit? after = oe < n ? old[oe] : null;
                        double wall = after?.StartTime ?? unitCeiling(editorBeatmap, hitObject, n - 1);

                        if (before != null && carveAfter(before, wall, arriving) is { } carved)
                        {
                            result[^1] = carved.Neighbour;
                            (start, end) = (carved.Start, carved.End);
                        }
                        else if (after != null && carveBefore(after, before?.EndTime ?? line.StartTime, arriving) is { } yielded)
                        {
                            halvedFollower = yielded.Neighbour;
                            (start, end) = (yielded.Start, yielded.End);
                        }
                        else
                            return null;
                    }

                    foreach (var u in LrcParser.InterpolateUnits(string.Join(' ', tokens[ni..ne]), start, end))
                        result.Add(placedWord(u.Text, u.StartTime, u.EndTime));
                }
            }

            return result.Count == m ? result : null;
        }

        /// <summary>One step from a line's old words to its new ones: a single kept word, or a run of changes between two kept ones.</summary>
        private readonly record struct WordStep(int OldStart, int OldEnd, int NewStart, int NewEnd, bool Kept);

        /// <summary>The steps from <paramref name="old"/> to <paramref name="tokens"/> by their longest common subsequence, or null when no word is kept.</summary>
        private static List<WordStep>? alignWords(string[] old, string[] tokens)
        {
            int n = old.Length, m = tokens.Length;

            // lcs[i, j]: the longest common subsequence of old[i..] and tokens[j..].
            int[,] lcs = new int[n + 1, m + 1];

            for (int i = n - 1; i >= 0; i--)
            {
                for (int j = m - 1; j >= 0; j--)
                    lcs[i, j] = old[i] == tokens[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }

            if (lcs[0, 0] == 0)
                return null;

            // Equal text on the diagonal is always an optimal step of the recurrence above.
            bool keeps(int i, int j) => i < n && j < m && old[i] == tokens[j];

            var steps = new List<WordStep>();
            int oi = 0, ni = 0;

            while (oi < n || ni < m)
            {
                bool kept = keeps(oi, ni);
                int oe = kept ? oi + 1 : oi, ne = kept ? ni + 1 : ni;

                while (!kept && (oe < n || ne < m) && !keeps(oe, ne))
                {
                    if (oe < n && (ne >= m || lcs[oe + 1, ne] >= lcs[oe, ne + 1]))
                        oe++;
                    else
                        ne++;
                }

                steps.Add(new WordStep(oi, oe, ni, ne, kept));
                oi = oe;
                ni = ne;
            }

            return steps;
        }

        /// <summary>
        /// Carries subdivisions across a WHOLE-LINE redistribution, the FALLBACK of a word count
        /// change: since backlog 340 an ordinary insertion, deletion or rewording is placed locally
        /// by <see cref="placeChangedWords"/>, which keeps unchanged words verbatim and never reaches
        /// here. This runs only when that placement gives up (no word in common, or no room).
        /// <paramref name="redistributed"/> is the char-weighted re-interpolation of the new text
        /// (the span every new word takes, unchanged by this method); this pairs those words with
        /// <paramref name="previous"/> by a two-pointer walk over IDENTICAL token text, in order, and
        /// gives every paired word its old boundaries RESCALED proportionally into its new span, with
        /// the authored split carried verbatim (the text and the boundary count are identical, so it
        /// still describes the word).
        ///
        /// <para>The walk is deliberately dumb and forward-only (the local placement uses a longest
        /// common subsequence instead, because there the pairing decides which words keep their
        /// hand timing): for each new word it takes the FIRST still-unclaimed old word with the same
        /// text, and ambiguity ("na na na") resolves leftmost. A REWORDED word matches nothing and
        /// re-derives (there is no honest place to put the syllables of a word that no longer
        /// exists), and REORDERING keeps only the words the forward walk still meets in order.</para>
        /// </summary>
        private static IReadOnlyList<TimedUnit> alignSubdivisions(IReadOnlyList<TimedUnit> previous, IReadOnlyList<TimedUnit> redistributed)
        {
            var units = redistributed.ToArray();
            int from = 0;

            for (int i = 0; i < units.Length; i++)
            {
                int match = -1;

                for (int j = from; j < previous.Count; j++)
                {
                    if (previous[j].Text == units[i].Text)
                    {
                        match = j;
                        break;
                    }
                }

                if (match < 0)
                    continue;

                from = match + 1;
                var old = previous[match];

                if (old.SyllableBoundaries.Count == 0)
                    continue;

                var moved = rescaleBoundaries(old.SyllableBoundaries, old.StartTime, old.EndTime, units[i].StartTime, units[i].EndTime);

                // A degenerate span on either side: the word comes through unsubdivided rather than
                // carrying a split that describes a boundary count it no longer has.
                if (moved.Count == 0)
                    continue;

                units[i] = new TimedUnit
                {
                    Objects = old.Objects.Retimed(old.StartTime, old.EndTime, units[i].StartTime, units[i].EndTime),
                    Text = units[i].Text,
                    Original = old.Original, OriginalSplits = old.OriginalSplits,
                    // Only the SUBDIVISION travels: the span is the redistribution's, and so is the
                    // Source, because nobody hand-timed where this word now sits.
                    StartTime = units[i].StartTime,
                    EndTime = units[i].EndTime,
                    Source = units[i].Source,
                    Confidence = units[i].Confidence,
                    SyllableBoundaries = moved,
                    SyllableSplits = old.SyllableSplits,
                    // A rest is a position INSIDE the word, so it travels the same way the boundaries
                    // do - rescaled into the span the redistribution gave this word.
                    Pauses = scalePauses(old, units[i].StartTime, units[i].EndTime),
                };
            }

            return units;
        }

        /// <summary>
        /// Boundaries moved from [<paramref name="oldStart"/>, <paramref name="oldEnd"/>] onto
        /// [<paramref name="start"/>, <paramref name="end"/>], each keeping its relative position
        /// in the word (so a boundary strictly inside the old span stays strictly inside the new
        /// one). A degenerate span on either side has no proportion to preserve, so it authors
        /// nothing rather than piling boundaries onto an edge.
        /// </summary>
        private static IReadOnlyList<double> rescaleBoundaries(IReadOnlyList<double> boundaries, double oldStart, double oldEnd, double start, double end)
        {
            if (oldEnd <= oldStart || end <= start || boundaries.Count == 0)
                return Array.Empty<double>();

            double scale = (end - start) / (oldEnd - oldStart);
            var moved = new double[boundaries.Count];

            for (int i = 0; i < boundaries.Count; i++)
                moved[i] = start + (boundaries[i] - oldStart) * scale;

            return moved;
        }

        #region Syllable splits on the line text ("ap|ple")

        /// <summary>
        /// A line's text as the editor's line box SHOWS it: the stored text with a
        /// <see cref="Typeability.SPLIT_MARKER"/> at every word's EFFECTIVE cuts, the authored ones
        /// where there are any and the derived ones otherwise. Showing the derived split is deliberate:
        /// it is the split gameplay's judgement groups already use, so the mapper edits what the game
        /// does rather than an empty field.
        ///
        /// <para>A word carrying authored PAUSES prints their cuts too - every rest's own cut among its
        /// syllable cuts - so the mapper moves where a breath falls in the word with '|' exactly as they
        /// move a syllable split, and can see all of them at once on a word that has both. Identical to
        /// the stored text for a line with no subdivisions and no rests at all, and for a line whose
        /// tokens and units have drifted apart (nothing there can be paired safely).</para>
        ///
        /// <para>An escaped mark is always shown as its escape (see <see cref="LyricEscapes"/>).</para>
        ///
        /// <para>With <paramref name="withHolds"/>, a held letter is followed by a '=' and a '*' per tick
        /// (see <see cref="HoldTickMarkers"/>).</para>
        /// </summary>
        public static string PipeDisplayText(LyricLine line, string? language = null, bool withHolds = true)
        {
            string[] tokens = line.RawText.Split(' ');
            bool pipesShown = line.Units.Any(u => u.SyllableBoundaries.Count > 0 || u.Pauses.Count > 0);
            bool holdsShown = withHolds && line.Units.Any(HoldTickMarkers.HasHolds);

            if (tokens.Length != line.Units.Count || (!pipesShown && !holdsShown))
                return LyricEscapes.Escape(line.RawText);

            var pieces = new string[tokens.Length];

            for (int i = 0; i < tokens.Length; i++)
            {
                var unit = line.Units[i];
                var cuts = pipesShown ? Gameplay.PausedWord.Cuts(unit, unit.StartTime, unit.EndTime) : Array.Empty<int>();

                string piece = cuts.Count == 0
                    ? tokens[i]
                    : string.Join(Typeability.SPLIT_MARKER, SyllableSegments.SegmentTexts(tokens[i], cuts));

                pieces[i] = holdsShown ? HoldTickMarkers.WithMarks(piece, unit) : piece;
            }

            return LyricEscapes.Escape(string.Join(' ', pieces));
        }

        /// <summary>
        /// One word that already carries authored PAUSES, after a text commit: its pipes fill the word's
        /// cuts in TEXT order - its syllable cuts with every rest's own cut among them - and each rest
        /// keeps whatever cut ends up in its slot.
        ///
        /// <para>A rest behaves like a subdivision divider here and nothing more: the pipes are read
        /// positionally (as they are for a subdivided word), surplus pipes are dropped because a text
        /// commit never changes how many dividers a word has, and a divider left without a pipe keeps the
        /// value it already showed. A rest is NEVER removed by deleting its pipe: it has its own gesture,
        /// and a rest with no cut has nowhere to sit - so a commit that empties the box of pipes still
        /// leaves the word with the cuts it had, on the same terms
        /// <see cref="removesSubdivision(TimedUnit, string, IReadOnlyList{int})"/> sets for a subdivision
        /// it is allowed to remove.</para>
        ///
        /// <para>A set of pipes that would not describe legal cuts - not strictly ascending, a segment
        /// left EMPTY at either end of the word, or a cut a rest could not sit at - returns the word
        /// exactly as it was, so a typo costs the mapper nothing. The syllable cuts are stored as DERIVED
        /// when they say exactly what the syllabifier would, like every other split commit.</para>
        /// </summary>
        private static TimedUnit withPipeAuthoredCuts(TimedUnit unit, string token, IReadOnlyList<int> pipes)
        {
            var current = Gameplay.PausedWord.Cuts(unit, unit.StartTime, unit.EndTime);

            if (current.Count == 0)
                return unit;

            // Which of the word's cuts belong to a REST: the slot a rest's own character stands at, which
            // is exactly where its divider sits in the printed text. The word's rests share no character
            // (see PausedWord.UsableRests), so each slot names at most one of them.
            var restSlots = new HashSet<int>();

            for (int i = 0; i < current.Count; i++)
            {
                if (unit.Pauses.Any(pause => pause.SplitChar == current[i]))
                    restSlots.Add(i);
            }

            var target = current.ToList();

            for (int i = 0; i < target.Count && i < pipes.Count; i++)
                target[i] = pipes[i];

            for (int i = 1; i < target.Count; i++)
            {
                if (target[i] <= target[i - 1])
                    return unit;
            }

            if (target[0] <= 0 || target[^1] >= token.Length)
                return unit;

            var splits = new List<int>(target.Count);

            for (int i = 0; i < target.Count; i++)
            {
                if (!restSlots.Contains(i))
                    splits.Add(target[i]);
            }

            int segments = unit.SyllableBoundaries.Count + 1;

            // A word carrying RESTS never stores its cuts as "derived". The spread a paused word is
            // derived from is its STRETCHES' own - the syllabifier's answer for each sung run of text - not
            // its answer for the whole word, so a cut that happens to equal the whole-word answer (the
            // mapper moved a divider to exactly where the syllabifier would have put it: "mul|ti|plying"
            // out of "mul|tiply|ing") is NOT the same cut, and treating it as such would throw the edit
            // away and snap the characters back to the syllabifier's own division.
            // A word that already CARRIES a split keeps it explicit too (backlog 363, CHOICE C).
            var stored = splits.Count == 0 || !SyllableSegments.IsAuthoredValid(token, segments, splits)
                         || (unit.Pauses.Count == 0 && !carriesSplit(unit) && sameSplits(splits, SyllableSegments.Derived(token, segments)))
                ? Array.Empty<int>()
                : splits.ToArray();

            var pauses = new List<WordPause>(unit.Pauses.Count);

            foreach (int slot in restSlots.OrderBy(slot => slot))
            {
                var rest = unit.Pauses.First(pause => pause.SplitChar == current[slot]);
                pauses.Add(new WordPause(rest.StartTime, rest.EndTime, target[slot]));
            }

            // Nothing moved: keep the instance, so a box losing focus with the same pipes in it is not an
            // undo step.
            if (sameSplits(stored, unit.SyllableSplits) && pauses.SequenceEqual(unit.Pauses))
                return unit;

            return new TimedUnit
            {
                Objects = unit.Objects,
                Text = unit.Text,
                Original = unit.Original, OriginalSplits = unit.OriginalSplits,
                StartTime = unit.StartTime,
                EndTime = unit.EndTime,
                Source = unit.Source,
                Confidence = unit.Confidence,
                SyllableBoundaries = unit.SyllableBoundaries,
                SyllableSplits = stored,
                Pauses = pauses,
            };
        }

        /// <summary>
        /// One word's authored split after a text commit, for a word that ALREADY has boundaries:
        /// see the matrix on <see cref="SetLineText"/> (a word with none takes
        /// <see cref="SplitMarkers.Authored"/> instead). Returns <paramref name="current"/>
        /// unchanged when the pipes do not describe a valid split, so a typo costs the mapper
        /// nothing.
        /// </summary>
        private static IReadOnlyList<int> splitsFromPipes(string token, int segments, IReadOnlyList<int> current, IReadOnlyList<int> pipes)
        {
            if (segments < 2)
                return Array.Empty<int>();

            int wanted = segments - 1;

            // Start from what the word currently SHOWS, so moving one pipe of a three-way split
            // leaves the other two where the mapper saw them.
            var target = SyllableSegments.SplitsFor(token, segments, current).ToList();

            // The derived split degrades to fewer than `wanted` on an over-forced short word; pad
            // with an impossible index so the validity check below rejects it rather than guessing.
            while (target.Count < wanted)
                target.Add(-1);

            if (target.Count > wanted)
                target.RemoveRange(wanted, target.Count - wanted);

            for (int i = 0; i < wanted && i < pipes.Count; i++)
                target[i] = pipes[i];

            if (!SyllableSegments.IsAuthoredValid(token, segments, target))
                return current;

            // Landing exactly on the derived split stays DERIVED, but only for a word that carried no
            // split of its own (backlog 363, CHOICE C): the import pass writes its natural split
            // explicitly, and that split is what puts the word's characters on its own syllables, so
            // the commit that runs for every subdivided word of a line must not fold it away and
            // retime the word to the even spread. A newly typed split on a word that had none is
            // canonicalised as before.
            return !carriesSplit(token, segments, current) && sameSplits(target, SyllableSegments.Derived(token, segments)) ? Array.Empty<int>() : target;
        }

        /// <summary>
        /// Whether <paramref name="splits"/> is a split the word already CARRIES: a non-empty, valid
        /// authored split of <paramref name="token"/> into <paramref name="segments"/> (backlog 363).
        /// Such a split is kept by every editor canonicaliser even when it equals the derived one,
        /// because the import pass writes exactly that and the play reads it.
        /// </summary>
        private static bool carriesSplit(string token, int segments, IReadOnlyList<int> splits)
            => splits.Count > 0 && SyllableSegments.IsAuthoredValid(token, segments, splits);

        /// <summary>Whether <paramref name="unit"/> carries a split of its own (see <see cref="carriesSplit(string, int, IReadOnlyList{int})"/>).</summary>
        private static bool carriesSplit(TimedUnit unit)
            => carriesSplit(unit.Text, unit.SyllableBoundaries.Count + 1, unit.SyllableSplits);

        private static bool sameSplits(IReadOnlyList<int> a, IReadOnlyList<int> b)
        {
            if (a.Count != b.Count)
                return false;

            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i])
                    return false;
            }

            return true;
        }

        #endregion

        /// <summary>Placeholder text a freshly inserted word carries until the mapper types over it.</summary>
        public const string NEW_WORD_TEXT = "word";

        /// <summary>
        /// Inserts one word into a line, immediately AFTER <paramref name="afterUnitIndex"/>
        /// (a negative or out-of-range index appends at the line's end). The word is a single
        /// token: the mapper renames it by retyping the line text, which keeps every word's timing
        /// while the token count is unchanged (see <see cref="SetLineText"/>).
        ///
        /// Timing is carved so no existing word moves where possible (<see cref="carveAfter"/>, the
        /// same rule the line box applies to a word typed into it): the new word takes the free
        /// gap after its anchor (the word it was inserted after), capped at the anchor's own
        /// duration so an append at the end of a line does not swallow the whole tail. When the
        /// words are packed edge to edge the anchor is BISECTED and the new word takes its second
        /// half (the same "split the space you have" idiom as <see cref="AddSyllableBoundary"/>);
        /// any of the anchor's syllable subdivisions that fall outside its shortened span go with
        /// the halved segment. Returns false when there is no room at all, or when the text
        /// normalizes to something other than a single token.
        ///
        /// Line-granularity maps persist no word data (the loader re-interpolates units from the
        /// text on every load), so there the edit IS the text edit and the units are re-derived.
        /// Single undo step.
        /// </summary>
        public static bool AddWord(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int afterUnitIndex, string text = NEW_WORD_TEXT)
        {
            // Same authoring seam as SetLineText: '&' survives as a FREESTYLE cell, everything
            // else untypeable is stripped, and brackets are literal marks (backlog 255).
            string normalized = Typeability.Normalize(LyricEscapes.Parse(text), keepFreestyleMarkers: true);

            if (Typeability.ToDefaultStream(normalized).Length == 0 || normalized.Contains(' '))
                return false;

            var line = hitObject.Line;
            string[] tokens = line.RawText.Split(' ');
            int n = line.Units.Count;
            int insertAt;
            IReadOnlyList<TimedUnit> units;

            if (hitObject.Granularity == TimingGranularity.Line)
            {
                // No persisted word timing: the words ARE the tokens, and unitsFor re-interpolates
                // the whole line below, so nothing has to be carved here.
                insertAt = afterUnitIndex >= 0 ? Math.Min(afterUnitIndex + 1, tokens.Length) : tokens.Length;
                units = line.Units;
            }
            else
            {
                // Word/Syllable maps persist units verbatim, so the token/unit pairing is the
                // invariant every word op rests on. A line that has drifted out of it is left
                // alone rather than corrupted further.
                if (n == 0 || tokens.Length != n)
                    return false;

                insertAt = afterUnitIndex >= 0 && afterUnitIndex < n ? afterUnitIndex + 1 : n;

                // An append at the tail of the LAST line is walled by the song, not by the line's
                // derived EndTime, which then grows to take the new word (backlog 336).
                double wall = insertAt < n ? line.Units[insertAt].StartTime : unitCeiling(editorBeatmap, hitObject, n - 1);

                // Neither a gap nor an anchor wide enough to halve: nowhere to put a word.
                if (carveAfter(line.Units[insertAt - 1], wall, 1) is not { } carve)
                    return false;

                var rebuilt = line.Units.ToList();
                rebuilt[insertAt - 1] = carve.Neighbour;
                rebuilt.Insert(insertAt, placedWord(normalized, carve.Start, carve.End));

                units = rebuilt;
            }

            var newTokens = tokens.ToList();
            newTokens.Insert(insertAt, normalized);
            string rawText = string.Join(' ', newTokens);

            // The clamp window for the carved units: the line's own for an interior line, but the
            // appended word of the LAST line may sit past its current EndTime (the sync below then
            // moves EndTime out to it), so it must not be clamped back in first.
            double unitWindowEnd = Math.Max(line.EndTime, units.Count > 0 ? units[^1].EndTime : line.EndTime);

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, rebuild(line,
                rawText: rawText,
                units: unitsFor(hitObject, rawText, units, line.StartTime, line.SingEndTime, unitWindowEnd),
                // An unromanised word (backlog 330) behind the new one keeps its place after it.
                originals: (line.Original, line.UnromanisedWords.Select(w => w.Position >= insertAt ? w with { Position = w.Position + 1 } : w).ToArray())));
            // Bisecting the anchor can strip subdivisions that no longer fit inside its half.
            syncGranularity(editorBeatmap, keepAuthoredWords: true);
            // An append at the tail gives the line a new last word, so its sung end follows.
            syncSingEndToLastUnit(editorBeatmap, hitObject, lastUnitEnd(line));
            editorBeatmap.EndChange();
            return true;
        }

        /// <summary>
        /// Room carved for new words: the span they share, and what the neighbour that made the
        /// room becomes (itself unchanged when the room was a free gap, its kept half when it was
        /// bisected).
        /// </summary>
        private readonly record struct Carve(double Start, double End, TimedUnit Neighbour);

        /// <summary>
        /// THE word placement rule, shared by <see cref="AddWord"/> and a word typed into the line
        /// box (<see cref="SetLineText"/>), for <paramref name="count"/> new words going in right
        /// AFTER <paramref name="anchor"/>, with <paramref name="wall"/> the latest they may end (the
        /// next word's start, or <see cref="unitCeiling"/> at the tail).
        ///
        /// <list type="number">
        /// <item>A free gap of at least <see cref="MIN_WORD_SPAN_MS"/> per word: the words take it from
        /// the anchor's end, capped at the anchor's own duration per word, so an append at the end
        /// of a line does not swallow the whole tail. Nothing moves.</item>
        /// <item>Packed edge to edge: the anchor is BISECTED and the words take its second half. The
        /// anchor is RESIZED (<see cref="retime"/>), so a syllable boundary or rest of its own that
        /// falls in the half it gives up goes with that half.</item>
        /// <item>Neither (no gap and an anchor too short to halve into
        /// <see cref="MIN_WORD_SPAN_MS"/> pieces): null.</item>
        /// </list>
        /// </summary>
        private static Carve? carveAfter(TimedUnit anchor, double wall, int count, double least = MIN_WORD_SPAN_MS)
        {
            double span = anchor.EndTime - anchor.StartTime;
            double gap = wall - anchor.EndTime;

            if (gap >= least * count)
                return new Carve(anchor.EndTime, anchor.EndTime + Math.Min(gap, Math.Max(least, span) * count), anchor);

            // The half given up must hold every new word at the minimum, and the half kept is the
            // same width, so both sides stay at or above it.
            if (span >= 2 * least * count)
            {
                double mid = (anchor.StartTime + anchor.EndTime) / 2;
                return new Carve(mid, anchor.EndTime, retime(anchor, anchor.StartTime, mid));
            }

            return null;
        }

        /// <summary>
        /// The mirror of <see cref="carveAfter"/> for words going in right BEFORE
        /// <paramref name="follower"/>, with <paramref name="floor"/> the earliest they may start:
        /// the one case with no word before them (a word typed at the head of the line), and the
        /// last resort mid-line when the word before is too short to halve. A free gap is taken from
        /// its END, against the follower and capped at the follower's duration per word; otherwise
        /// the follower gives up its FIRST half.
        /// </summary>
        private static Carve? carveBefore(TimedUnit follower, double floor, int count, double least = MIN_WORD_SPAN_MS)
        {
            double span = follower.EndTime - follower.StartTime;
            double gap = follower.StartTime - floor;

            if (gap >= least * count)
                return new Carve(follower.StartTime - Math.Min(gap, Math.Max(least, span) * count), follower.StartTime, follower);

            if (span >= 2 * least * count)
            {
                double mid = (follower.StartTime + follower.EndTime) / 2;
                return new Carve(follower.StartTime, mid, retime(follower, mid, follower.EndTime));
            }

            return null;
        }

        /// <summary>A word the editor placed: hand timing, so it persists in words[] verbatim.</summary>
        private static TimedUnit placedWord(string text, double start, double end) => new TimedUnit
        {
            Text = text,
            StartTime = start,
            EndTime = end,
            Source = TimingSource.Explicit,
            Confidence = 1,
        };

        /// <summary>
        /// Removes one word from a line: its token, its unit and its syllable subdivisions all go,
        /// and the span it held is left as a gap (no neighbour is stretched over it, so nothing the
        /// mapper already timed shifts under them). The LAST remaining word is never removed: an
        /// empty line cannot exist in the format (the decoder drops a line whose text normalizes to
        /// nothing), so delete the line instead. Returns false when nothing was removed.
        /// Single undo step.
        /// </summary>
        public static bool RemoveWord(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex)
        {
            var line = hitObject.Line;
            string[] tokens = line.RawText.Split(' ');
            int n = line.Units.Count;

            if (unitIndex < 0)
                return false;

            IReadOnlyList<TimedUnit> units;

            if (hitObject.Granularity == TimingGranularity.Line)
            {
                // Words are the tokens here (units are re-interpolated on every load).
                if (unitIndex >= tokens.Length || tokens.Length <= 1)
                    return false;

                units = line.Units;
            }
            else
            {
                if (unitIndex >= n || tokens.Length != n || n <= 1)
                    return false;

                units = line.Units.Where((_, i) => i != unitIndex).ToArray();
            }

            string rawText = string.Join(' ', tokens.Where((_, i) => i != unitIndex));

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, rebuild(line,
                rawText: rawText,
                units: unitsFor(hitObject, rawText, units, line.StartTime, line.SingEndTime, line.EndTime),
                // An unromanised word (backlog 330) behind the removed one moves up a place.
                originals: (line.Original, line.UnromanisedWords.Select(w => w.Position > unitIndex ? w with { Position = w.Position - 1 } : w).ToArray())));
            // The removed word may have carried the map's last syllable subdivisions.
            syncGranularity(editorBeatmap, keepAuthoredWords: true);
            // Removing the TAIL word leaves an earlier word last, so the line's sung end follows it.
            syncSingEndToLastUnit(editorBeatmap, hitObject, lastUnitEnd(line));
            editorBeatmap.EndChange();
            return true;
        }

        /// <summary>
        /// Words in a line: one per whitespace token (the unit list mirrors them). A line of nothing
        /// but unromanised words (backlog 330) has an empty text and NO typed word, not one empty one.
        /// </summary>
        public static int WordCount(LyricLine line) => line.RawText.Length == 0 ? 0 : line.RawText.Split(' ').Length;

        /// <summary>
        /// Whether <paramref name="line"/> without the words at <paramref name="removed"/> would hold no letter to type, only
        /// a lone dash say. The map's reader drops such a line, as it does a wordless one, unless it still waits for a romanisation.
        /// </summary>
        public static bool LeavesNothingToType(LyricLine line, IReadOnlyList<int> removed)
            => nothingToType(line, line.RawText.Split(' ').Where((_, i) => !removed.Contains(i)));

        private static bool nothingToType(LyricLine line, IEnumerable<string> tokens)
            => line.UnromanisedWords.Count == 0 && TimingJsonLoader.YieldsNoCells(string.Join(' ', tokens));

        /// <summary>
        /// Removes several words of one line as a SINGLE undo step: <see cref="RemoveWord"/> per
        /// index, highest first so the pending ones stay addressable as the word list shrinks.
        /// Indices that <see cref="RemoveWord"/> refuses (out of range, or the line's last surviving
        /// word) are skipped, so a caller may pass a whole selection without pre-filtering it.
        /// Returns how many words actually went.
        /// </summary>
        public static int RemoveWords(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, IReadOnlyList<int> unitIndices)
        {
            if (unitIndices.Count == 0)
                return 0;

            int removed = 0;

            editorBeatmap.BeginChange();

            foreach (int i in unitIndices.OrderByDescending(i => i))
            {
                if (RemoveWord(editorBeatmap, hitObject, i))
                    removed++;
            }

            editorBeatmap.EndChange();
            return removed;
        }

        /// <summary>
        /// Splits the word at <paramref name="unitIndex"/> into TWO words at the syllable subdivision
        /// <paramref name="boundaryIndex"/>: the characters left of that cut become one word and the
        /// characters right of it the next, their spans being the old word's own either side of the
        /// boundary. The subdivision is CONSUMED - it becomes the gap between the two words, which is
        /// the point of the operation - and any OTHER subdivision of the word rides into whichever of
        /// the two now owns it, with the second word's char indices measured from its own start.
        ///
        /// <para>The line's stored text gains a space at the cut, which is what makes the two tokens;
        /// everything else about the line is untouched. No-op when the cut cannot be expressed: an
        /// index that is not a subdivision of that word, a word whose subdivisions cannot all be named
        /// in characters (an over-forced short word, where the syllabifier answered with fewer cuts
        /// than segments), or a cut that would leave either word shorter than
        /// <see cref="MIN_WORD_SPAN_MS"/>.</para>
        /// </summary>
        public static bool SplitWord(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int boundaryIndex)
        {
            var line = hitObject.Line;
            string[] tokens = line.RawText.Split(' ');

            if (unitIndex < 0 || unitIndex >= line.Units.Count || tokens.Length != line.Units.Count)
                return false;

            var unit = line.Units[unitIndex];

            if (boundaryIndex < 0 || boundaryIndex >= unit.SyllableBoundaries.Count)
                return false;

            // The split as shown. It has to name every boundary for the cut to have a character to live
            // between, which is exactly the case this operation needs.
            var splits = ShownSplits(unit);

            if (splits.Count != unit.SyllableBoundaries.Count)
                return false;

            int cut = splits[boundaryIndex];
            double boundary = unit.SyllableBoundaries[boundaryIndex];

            if (cut <= 0 || cut >= unit.Text.Length)
                return false;

            if (boundary - unit.StartTime < MIN_WORD_SPAN_MS || unit.EndTime - boundary < MIN_WORD_SPAN_MS)
                return false;

            string? linkedOriginal = unit.Original;
            if (linkedOriginal == null && line.Original != null)
                linkedOriginal = Import.OriginalLyricGenerator.MatchWords(line, line.Original, editorBeatmap.Metadata.Language)[unitIndex];
            string? language = LyricOriginals.RomanisationLanguage(editorBeatmap.Metadata.Language, new[] { linkedOriginal });
            int? originalCut = linkedOriginal == null ? null : OriginalLyricSubdivisions.SourceCut(LrcParser.WithOriginal(unit, linkedOriginal), cut, language);
            string firstText = unit.Text.Substring(0, cut);
            string secondText = unit.Text.Substring(cut);

            // The word's own rest follows the half its split character lands in, rebased onto that
            // half's spelling. A rest sitting exactly ON the cut is dropped: the gap between the two
            // new words already IS a break there, so keeping it would only author a silence inside a
            // word with nothing left to separate. A rest one of the halves has no room for goes too,
            // exactly as the loader would drop it on the way back in.
            // The word's rests follow the half their character lands in, rebased onto that half's spelling.
            // One sitting exactly ON the cut is dropped: the gap between the two new words already IS a
            // break there, so keeping it would only author a silence inside a word with nothing left to
            // separate. A rest a half has no room for goes too, exactly as the loader would drop it on the
            // way back in.
            var firstPauses = new List<WordPause>();
            var secondPauses = new List<WordPause>();

            foreach (var pause in unit.Pauses)
            {
                if (pause.SplitChar < cut
                    && pause.StartTime > unit.StartTime && pause.EndTime < boundary
                    && pause.SplitChar > 0 && pause.SplitChar < firstText.Length)
                {
                    firstPauses.Add(pause);
                }
                else if (pause.SplitChar > cut
                         && pause.StartTime > boundary && pause.EndTime < unit.EndTime
                         && pause.SplitChar - cut > 0 && pause.SplitChar - cut < secondText.Length)
                {
                    secondPauses.Add(new WordPause(pause.StartTime, pause.EndTime, pause.SplitChar - cut));
                }
            }

            // Holds follow the half their character lands in; a hold straddling the boundary is dropped. The
            // second word's first letter is held from the word's start, wherever its hold started before.
            // A mark in the original follows when its character went to the same half.
            int? markCut = linkedOriginal == null || linkedOriginal == unit.Text ? cut : linkedOriginal == unit.Original ? originalCut : null;
            var firstHolds = unit.Objects.Holds.Where(h => h.Char < cut && h.EndTime <= boundary)
                                 .Select(h => h with { OriginalChar = h.OriginalChar < markCut ? h.OriginalChar : null }).ToArray();
            var secondHolds = unit.Objects.Holds.Where(h => h.Char >= cut && h.StartTime >= boundary)
                                  .Select(h => (h.Char == cut ? HoldPlacement.Respanned(h, boundary, h.EndTime) : h) with
                                  {
                                      Char = h.Char - cut, OriginalChar = h.OriginalChar >= markCut ? h.OriginalChar - markCut : null,
                                  }).ToArray();

            var units = line.Units.ToList();

            units[unitIndex] = new TimedUnit
            {
                Objects = unit.Objects with { Holds = firstHolds },
                Text = firstText,
                Original = originalCut is int firstCut ? linkedOriginal![..firstCut] : null,
                OriginalSplits = originalCut is int firstSource ? unit.OriginalSplits
                    .Where(link => link.TextIndex < cut && link.OriginalIndex < firstSource).ToArray() : Array.Empty<OriginalLyricSplit>(),
                StartTime = unit.StartTime,
                EndTime = boundary,
                Source = unit.Source,
                Confidence = unit.Confidence,
                // Both of these are left of the cut, so neither index moves.
                SyllableBoundaries = unit.SyllableBoundaries.Take(boundaryIndex).ToArray(),
                SyllableSplits = carriedSplits(firstText, splits, 0, boundaryIndex, 0, firstPauses.Count > 0 || carriesSplit(unit)),
                Pauses = Gameplay.PausedWord.UsableRests(firstText, unit.StartTime, boundary, firstPauses),
            };

            units.Insert(unitIndex + 1, new TimedUnit
            {
                Objects = unit.Objects with { Holds = secondHolds },
                Text = secondText,
                Original = originalCut is int secondCut ? linkedOriginal![secondCut..] : null,
                OriginalSplits = originalCut is int secondSource ? unit.OriginalSplits
                    .Where(link => link.TextIndex > cut && link.OriginalIndex > secondSource)
                    .Select(link => new OriginalLyricSplit(link.TextIndex - cut, link.OriginalIndex - secondSource)).ToArray() : Array.Empty<OriginalLyricSplit>(),
                StartTime = boundary,
                EndTime = unit.EndTime,
                Source = unit.Source,
                Confidence = unit.Confidence,
                SyllableBoundaries = unit.SyllableBoundaries.Skip(boundaryIndex + 1).ToArray(),
                // This word's cuts are indices into ITS OWN token, so each shifts down by the
                // characters the first word took.
                SyllableSplits = carriedSplits(secondText, splits, boundaryIndex + 1, splits.Count, cut, secondPauses.Count > 0 || carriesSplit(unit)),
                Pauses = Gameplay.PausedWord.UsableRests(secondText, boundary, unit.EndTime, secondPauses),
            });

            tokens[unitIndex] = firstText + " " + secondText;

            editorBeatmap.BeginChange();

            // Matching script cuts follow the split. Otherwise retain the line caption without
            // guessing a character boundary. Pending originals after the split move back a place.
            setLine(editorBeatmap, hitObject, rebuild(line, rawText: string.Join(' ', tokens), units: units.ToArray(),
                originals: (line.Original ?? (unit.Original != null ? JoinedOriginal(line.Units, line.UnromanisedWords) : null),
                    line.UnromanisedWords.Select(w => w.Position > unitIndex ? w with { Position = w.Position + 1 } : w).ToArray())));

            // A word whose only subdivision this was leaves none behind, so the line's granularity has
            // to follow it down (the units stay Explicit, so that lands on Word, never on Line).
            syncGranularity(editorBeatmap, keepAuthoredWords: true);

            editorBeatmap.EndChange();
            return true;
        }

        /// <summary>
        /// The character cut of each subdivision of <paramref name="unit"/> as the strip and the line box show it. A word
        /// with rests is cut stretch by stretch (<see cref="Gameplay.PausedWord"/>), which can part it at other letters
        /// than its whole text would be.
        /// </summary>
        internal static IReadOnlyList<int> ShownSplits(TimedUnit unit)
        {
            if (unit.SyllableBoundaries.Count > 0 && Gameplay.PausedWord.Of(unit.Text, unit.StartTime, unit.EndTime, unit) is Gameplay.PausedWord.Cut paused)
            {
                int[] cuts = paused.Pieces.SelectMany(p => p.Cuts).ToArray();

                if (cuts.Length == unit.SyllableBoundaries.Count)
                    return cuts;
            }

            return SyllableSegments.SplitsFor(unit);
        }

        /// <summary>
        /// The subdivision cuts a <see cref="SplitWord"/> side keeps: <c>splits[from..to]</c> rebased
        /// by <paramref name="shift"/> and kept only when that is a VALID authored split of
        /// <paramref name="token"/> that the syllabifier would not have answered anyway. A subset that
        /// is simply the derived split stays derived, exactly as
        /// <see cref="SetSyllableSplit"/>'s own rule keeps a pipe moved back onto the derived cut from
        /// pinning it; anything else falls back to derived rather than carrying an index that could
        /// re-cut the word.
        /// </summary>
        private static IReadOnlyList<int> carriedSplits(string token, IReadOnlyList<int> splits, int from, int to, int shift, bool keepDerived = false)
        {
            if (to <= from)
                return Array.Empty<int>();

            var kept = new int[to - from];

            for (int i = 0; i < kept.Length; i++)
                kept[i] = splits[from + i] - shift;

            int segments = kept.Length + 1;

            // As in the pipe commit, a half that carries a rest keeps its cuts rather than folding them
            // into "derived": its spread is derived per stretch, not from the syllabifier's whole-word answer.
            // So does a half of a word that CARRIED its split (backlog 363, CHOICE C), which is what
            // the import pass writes and what puts its characters on their own syllables.
            bool derived = !keepDerived && sameSplits(kept, SyllableSegments.Derived(token, segments));

            return SyllableSegments.IsAuthoredValid(token, segments, kept) && !derived
                ? kept
                : Array.Empty<int>();
        }

        /// <summary>
        /// Whether <see cref="SplitLine"/> would split the line before <paramref name="firstUnitOfSecondLine"/>:
        /// an inner word of a line whose tokens and words are in step, with both halves at least
        /// <see cref="MIN_SPAN_MS"/> long and something to type in each.
        /// </summary>
        public static bool CanSplitLine(TypeBeatHitObject hitObject, int firstUnitOfSecondLine)
        {
            var line = hitObject.Line;

            if (firstUnitOfSecondLine <= 0 || firstUnitOfSecondLine >= line.Units.Count)
                return false;

            string[] tokens = line.RawText.Split(' ');

            if (tokens.Length != line.Units.Count)
                return false;

            double boundary = line.Units[firstUnitOfSecondLine].StartTime;

            return boundary - line.StartTime >= MIN_SPAN_MS && line.EndTime - boundary >= MIN_SPAN_MS
                                                            && !nothingToType(line, tokens.Take(firstUnitOfSecondLine))
                                                            && !nothingToType(line, tokens.Skip(firstUnitOfSecondLine));
        }

        /// <summary>
        /// Splits a line before the given unit index: words [0, index) stay, words [index, n)
        /// become a new line starting at that word's start time. No-op where <see cref="CanSplitLine"/> says no.
        /// </summary>
        public static void SplitLine(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int firstUnitOfSecondLine)
        {
            if (!CanSplitLine(hitObject, firstUnitOfSecondLine))
                return;

            var line = hitObject.Line;
            string[] tokens = line.RawText.Split(' ');
            double boundary = line.Units[firstUnitOfSecondLine].StartTime;

            var firstUnits = line.Units.Take(firstUnitOfSecondLine).ToArray();
            var secondUnits = line.Units.Skip(firstUnitOfSecondLine).ToArray();

            string firstText = string.Join(' ', tokens.Take(firstUnitOfSecondLine));
            string secondText = string.Join(' ', tokens.Skip(firstUnitOfSecondLine));
            double firstSingEnd = Math.Clamp(firstUnits[^1].EndTime, line.StartTime, boundary);
            double secondSingEnd = Math.Max(line.SingEndTime, boundary + MIN_SPAN_MS);

            // Each half's caption is spelled from its words. One that no word is linked to is divided where it
            // can be matched to them, and stays whole on the first half otherwise.
            var captioned = line;
            bool captionWhole = false;

            if (line.Original != null && line.UnromanisedWords.Count == 0 && line.Units.All(u => u.Original == null))
            {
                var matched = Import.OriginalLyricGenerator.MatchWords(line, line.Original, editorBeatmap.Metadata.Language);
                captioned = rebuild(line, units: line.Units.Select((u, i) => LrcParser.WithOriginal(u, matched[i])).ToArray());
                captionWhole = matched.All(o => o == null);
            }

            editorBeatmap.BeginChange();

            setLine(editorBeatmap, hitObject, rebuild(line,
                rawText: firstText,
                end: boundary,
                singEnd: firstSingEnd,
                units: unitsFor(hitObject, firstText, firstUnits, line.StartTime, firstSingEnd, boundary),
                sealGrace: 0,
                originals: captionWhole ? (line.Original, line.UnromanisedWords) : originalsOfRange(captioned, 0, firstUnitOfSecondLine, double.NegativeInfinity, boundary),
                // The backing vocals (backlog 445) sung before the cut stay; the rest go with the new line.
                backing: line.BackingVocals.Where(w => w.StartTime < boundary).ToArray()));

            editorBeatmap.Add(new TypeBeatHitObject
            {
                StartTime = boundary,
                Line = rebuild(line,
                    rawText: secondText,
                    start: boundary,
                    singEnd: secondSingEnd,
                    units: unitsFor(hitObject, secondText, secondUnits, boundary, secondSingEnd, line.EndTime),
                    originals: originalsOfRange(captioned, firstUnitOfSecondLine, line.Units.Count, boundary, double.PositiveInfinity),
                    backing: line.BackingVocals.Where(w => w.StartTime >= boundary).ToArray()),
                Granularity = hitObject.Granularity,
            });

            renumber(editorBeatmap);
            editorBeatmap.EndChange();
        }

        /// <summary>Whether <see cref="MergeWithNext"/> would merge: the line is in the map and is not its last.</summary>
        public static bool CanMergeWithNext(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject) => nextLineOf(editorBeatmap, hitObject) != null;

        /// <summary>The line after <paramref name="hitObject"/>'s, or null when it is the last or not in the map.</summary>
        private static TypeBeatHitObject? nextLineOf(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject)
        {
            var ordered = orderedLines(editorBeatmap);
            int index = ordered.IndexOf(hitObject);

            return index >= 0 && index < ordered.Count - 1 ? ordered[index + 1] : null;
        }

        /// <summary>Merges a line with its successor (text joined, timing spans both). No-op on the last line.</summary>
        public static void MergeWithNext(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject)
        {
            if (nextLineOf(editorBeatmap, hitObject) is not TypeBeatHitObject next)
                return;

            var a = hitObject.Line;
            var b = next.Line;

            editorBeatmap.BeginChange();

            // A line of nothing but unromanised words has no text, and brings no space.
            string mergedText = joined(a.RawText, b.RawText);

            setLine(editorBeatmap, hitObject, new LyricLine
            {
                RawText = mergedText,
                StartTime = a.StartTime,
                EndTime = b.EndTime,
                SingEndTime = b.SingEndTime,
                Units = unitsFor(hitObject, mergedText, a.Units.Concat(b.Units).ToArray(), a.StartTime, b.SingEndTime, b.EndTime),
                SealGraceMs = b.SealGraceMs,
                Estimated = a.Estimated || b.Estimated,
                // The originals (backlog 330) join as the texts do; the second line's unromanised
                // words move behind the first line's words.
                Original = a.Original == null && b.Original == null ? null : joined(a.Original ?? a.RawText, b.Original ?? b.RawText),
                UnromanisedWords = a.UnromanisedWords.Concat(b.UnromanisedWords.Select(w => w with { Position = w.Position + a.Units.Count })).ToArray(),
                // Both lines' backing vocals (backlog 445) join, a placed one where it is on the stage.
                BackingVocals = BackingVocals.Fit(a.BackingVocals.Concat(b.BackingVocals).ToArray(), a.StartTime, b.EndTime),
            });
            editorBeatmap.Remove(next);

            renumber(editorBeatmap);
            editorBeatmap.EndChange();

            static string joined(params string[] parts) => string.Join(' ', parts.Where(p => p.Length > 0));
        }

        /// <summary>The least span an APPENDED line (one with no following line) is given, see <see cref="AppendSpanFor"/>.</summary>
        public const double DEFAULT_APPEND_SPAN_MS = 2000;

        /// <summary>How much of an appended line's span each of its words claims, see <see cref="AppendSpanFor"/>.</summary>
        public const double APPEND_SPAN_PER_WORD_MS = 400;

        /// <summary>
        /// The span an appended line is given for its text: <see cref="APPEND_SPAN_PER_WORD_MS"/> per
        /// word, never less than <see cref="DEFAULT_APPEND_SPAN_MS"/>.
        /// </summary>
        public static double AppendSpanFor(string text)
            => Math.Max(DEFAULT_APPEND_SPAN_MS, APPEND_SPAN_PER_WORD_MS * text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);

        /// <summary>
        /// Inserts a new line at the given time with placeholder text. The predecessor's typeable
        /// window shrinks to end at the new line's start (the boundary invariant).
        ///
        /// <para>A line INSIDE the map runs to the following line's start, as it always did. An
        /// APPENDED line (nothing follows it) is the new last line, and the last line has no
        /// right-hand wall (backlog 336): it gets at least <see cref="AppendSpanFor"/> its text, or the
        /// window it inherits from the old last line when that reaches further, capped at the song's
        /// end. Before this, an append INSIDE the old last line's window inherited only what was left of
        /// that window (200 ms before its end gave a 200 ms line with its words squashed into it), while
        /// one a few pixels later, past the window, got a full default span: two opposite results for
        /// the same gesture.</para>
        /// </summary>
        public static TypeBeatHitObject? AddLine(EditorBeatmap editorBeatmap, double startTime, string text = "new line")
        {
            // Brackets are literal marks here too (backlog 255): no backing-vocal strip.
            string normalized = Typeability.Normalize(LyricEscapes.Parse(text));

            if (Typeability.ToDefaultStream(normalized).Length == 0)
                return null;

            // Around the song's start the strip and the band show time before it, where there is nothing to hear.
            startTime = Math.Max(0, startTime);

            var ordered = orderedLines(editorBeatmap);

            // Reject if any existing line starts within MIN_SPAN_MS of the requested time (covers
            // too-close-to-previous, too-close-to-following, and exact-collision in one guard);
            // otherwise the new line would overlap a neighbour and its saved EndTime (derived from
            // the true next line's start) would not match what the editor showed.
            if (ordered.Any(o => Math.Abs(o.Line.StartTime - startTime) < MIN_SPAN_MS))
                return null;

            var previous = ordered.LastOrDefault(o => o.Line.StartTime < startTime);
            var following = ordered.FirstOrDefault(o => o.Line.StartTime > startTime);

            double end, singEnd;

            if (following != null)
            {
                // end == the true next line's start keeps the boundary invariant EndTime_i == StartTime_(i+1).
                end = following.Line.StartTime;
                singEnd = Math.Min(end, startTime + Math.Max(MIN_SPAN_MS, (end - startTime) * 0.8));
            }
            else
            {
                // The new LAST line: a sensible span of its own, or the old last line's reach when
                // that is further, capped at the song's end (never below MIN_SPAN_MS).
                double inherited = previous?.Line.EndTime ?? double.NegativeInfinity;
                double cap = Math.Max(startTime + MIN_SPAN_MS, TrackLengthOf(editorBeatmap));

                end = Math.Min(Math.Max(startTime + AppendSpanFor(normalized), inherited), cap);
                singEnd = Math.Min(end, startTime + Math.Max(MIN_SPAN_MS, (end - startTime) * 0.8));

                // Reload derives a last line's window as min(song_end, singEnd + tail), so the tail
                // may not exceed LAST_LINE_TAIL_MS or the reopened map shows a shorter line.
                singEnd = Math.Max(singEnd, end - LAST_LINE_TAIL_MS);
            }

            editorBeatmap.BeginChange();

            IReadOnlyList<BackingVocal> backing = Array.Empty<BackingVocal>();

            if (previous != null)
            {
                var prevLine = previous.Line;
                double prevSingEnd = Math.Clamp(prevLine.SingEndTime, prevLine.StartTime, startTime);

                // The backing vocals sung from the new line's start on go with it, at their own times, as a split hands them over.
                backing = BackingVocals.Fit(prevLine.BackingVocals.Where(w => w.StartTime >= startTime).ToArray(), startTime, end);

                setLine(editorBeatmap, previous, rebuild(prevLine,
                    end: startTime,
                    singEnd: prevSingEnd,
                    units: unitsFor(previous, prevLine.RawText, prevLine.Units, prevLine.StartTime, prevSingEnd, startTime),
                    backing: prevLine.BackingVocals.Where(w => w.StartTime < startTime).ToArray()));
            }

            var added = new TypeBeatHitObject
            {
                StartTime = startTime,
                Line = new LyricLine
                {
                    RawText = normalized,
                    StartTime = startTime,
                    EndTime = end,
                    SingEndTime = singEnd,
                    Units = LrcParser.InterpolateUnits(normalized, startTime, singEnd),
                    BackingVocals = backing,
                },
                Granularity = ordered.FirstOrDefault()?.Granularity ?? TimingGranularity.Line,
            };

            editorBeatmap.Add(added);
            renumber(editorBeatmap);
            editorBeatmap.EndChange();

            return added;
        }

        /// <summary>Deletes a line; the predecessor's typeable window extends over the freed span (as reload would derive).</summary>
        public static void DeleteLine(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject)
        {
            var ordered = orderedLines(editorBeatmap);
            int index = ordered.IndexOf(hitObject);

            if (index < 0)
                return;

            editorBeatmap.BeginChange();

            if (index > 0)
            {
                var previous = ordered[index - 1];

                // The predecessor inherits the freed span. When it becomes the LAST line, the
                // reload-derived window caps at singEnd + tail; apply the same cap here.
                double inheritedEnd = index == ordered.Count - 1
                    ? Math.Clamp(hitObject.Line.EndTime, previous.Line.SingEndTime, previous.Line.SingEndTime + LAST_LINE_TAIL_MS)
                    : hitObject.Line.EndTime;

                setLine(editorBeatmap, previous, rebuild(previous.Line, end: inheritedEnd));
            }

            editorBeatmap.Remove(hitObject);
            renumber(editorBeatmap);
            editorBeatmap.EndChange();
        }

        /// <summary>
        /// Deletes several lines as a SINGLE undo step: <see cref="DeleteLine"/> per line, LAST one
        /// first (the order <see cref="RemoveWords"/> takes, and the order a mapper deleting a run by
        /// hand would). Each freed span is inherited by the line before it, so the run telescopes
        /// back onto the surviving predecessor, whose window then caps as a reload would derive it.
        /// Lines already gone from the beatmap are skipped by <see cref="DeleteLine"/> itself.
        /// </summary>
        public static void DeleteLines(EditorBeatmap editorBeatmap, IReadOnlyList<TypeBeatHitObject> hitObjects)
        {
            if (hitObjects.Count == 0)
                return;

            editorBeatmap.BeginChange();

            // Snapshotted before the loop: DeleteLine renumbers, so the sort keys move under it.
            foreach (var hitObject in hitObjects.OrderByDescending(o => o.Line.StartTime).ThenByDescending(o => o.LineIndex).ToList())
                DeleteLine(editorBeatmap, hitObject);

            editorBeatmap.EndChange();
        }

        #endregion

        #region Syllable subdivisions (per-word dotted-line boundaries)

        /// <summary>
        /// Adds one syllable-subdivision boundary inside the given word unit. WHERE it lands is the
        /// mapper's call, in this order:
        ///
        /// <list type="number">
        /// <item><b>The caret wins.</b> When <paramref name="caretTime"/> (the editor's playhead, the
        /// caret of <c>snap to caret</c>) is inside this word, the boundary lands exactly on it -
        /// the mapper is pointing at the moment they want to cut, so they get that moment instead of
        /// a bisection they then have to drag. Its CHARACTERS are still cut inside the segment the
        /// caret landed in, the same "split the space you have" idiom the bisect below uses, and the
        /// word's split follows exactly as it does there (an authored split is bisected, a derived
        /// one stays derived).</item>
        /// <item><b>Otherwise the widest segment is bisected</b>, so successive presses keep
        /// splitting evenly and a mapper who never parks the caret in the word is unaffected.</item>
        /// </list>
        ///
        /// <para>A caret that sits in the word but within <see cref="MIN_SYLLABLE_MS"/> of one of
        /// its edges cannot cut two legal segments, and a caret on a boundary is not "inside" a
        /// segment at all, so both fall through to the bisect rather than refusing.</para>
        ///
        /// <para>A word carrying an authored REST is divided by it too, and its rest is taken OUT of the
        /// spans a divider can be spliced into - exactly as it belongs to no judgement group (see
        /// <see cref="PausedWord"/>) - so a caret parked in the breath falls through to the bisect (it is
        /// inside no sung span), and the bisect itself measures the sung parts of each span rather than
        /// the whole span. Without that, a new divider would land INSIDE the rest: it would separate
        /// characters the rest already separates, and the word's authored cuts would stop describing its
        /// halves at all, which is a word no further divider could move.</para>
        ///
        /// <para>A divider never costs the word a hold: when the bisected letter split would leave a held
        /// letter on the wrong side of the divider's time, the divider stays where it was put and the
        /// nearest split that keeps every hold is taken instead; with none, nothing is added.</para>
        ///
        /// <para>The word becomes Explicit hand timing and the beatmap is promoted to Syllable
        /// granularity. The encoder only persists syllables[] for units that carry boundaries, so
        /// without the promotion a subdivision would silently vanish on save. No-op when there is no
        /// room to subdivide at all. Returns the new boundary time (for the UI to focus the fresh
        /// handle), or null when nothing was added. The inverse press is
        /// <see cref="RemoveNarrowestSyllableBoundary"/>.</para>
        /// </summary>
        /// <param name="editorBeatmap">The map being edited.</param>
        /// <param name="hitObject">The line owning the word.</param>
        /// <param name="unitIndex">The word unit within that line.</param>
        /// <param name="caretTime">The editor's caret (playhead) in song time, or null when the
        /// caller has none to offer. Only used when it falls inside the word.</param>
        /// <param name="originalLyrics">The editor shows the original-script lyrics, so the cut is placed on the original.</param>
        public static double? AddSyllableBoundary(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, double? caretTime = null, bool originalLyrics = false)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return null;

            var unit = line.Units[unitIndex];

            OriginalLyricSplit? manual = null;
            bool onOriginal = originalLyrics && unit.Original != null;
            string? language = onOriginal ? OriginalSubdivisionLanguage(editorBeatmap, line) : null;
            IReadOnlyList<int>? split(int segment) => onOriginal
                ? bisectOriginalSplit(unit, segment, language, out manual)
                : bisectSplit(unit, segment);

            bool commit(IReadOnlyList<double> times, IReadOnlyList<int> cuts, int segment)
            {
                var links = manual is OriginalLyricSplit link ? unit.OriginalSplits.Append(link).ToArray() : unit.OriginalSplits;

                if (replaceUnitShape(editorBeatmap, hitObject, unitIndex, times, cuts, unit.Pauses, links))
                    return true;

                // Refused for a hold it would cost. A manual original link is tied to its own cut.
                if (manual != null)
                    return false;

                var effective = cuts.Count > 0 ? cuts : SyllableSegments.SplitsFor(unit.Text, times.Count + 1, cuts);
                if (effective.Count != times.Count)
                    return false;

                foreach (int[] moved in movedSplits(unit.Text, effective, segment, c => !onOriginal || OriginalLyricSubdivisions.SourceCut(unit, c, language).HasValue))
                {
                    if (replaceUnitShape(editorBeatmap, hitObject, unitIndex, times, moved, unit.Pauses, links))
                        return true;
                }

                return false;
            }

            // Segment edges: word start, existing boundaries, word end.
            var edges = new List<double> { unit.StartTime };
            edges.AddRange(unit.SyllableBoundaries);
            edges.Add(unit.EndTime);

            if (caretTime is double caret && segmentForCaret(unit, edges, caret) is int caretSegment)
            {
                var caretBoundaries = unit.SyllableBoundaries.Append(caret).OrderBy(b => b).ToArray();
                if (split(caretSegment) is not { } caretSplits)
                    return null;
                return commit(caretBoundaries, caretSplits, caretSegment) ? caret : null;
            }

            // No caret in the word (or none in a sung span of it): split the widest one.
            double mid = double.NaN;
            double widest = 0;
            int widestSegment = -1;

            foreach ((double lo, double hi, int segment) in spliceableSpans(unit, edges))
            {
                double width = hi - lo;

                if (width > widest)
                {
                    widest = width;
                    widestSegment = segment;
                    mid = (lo + hi) / 2;
                }
            }

            // Even the widest segment cannot hold two MIN_SYLLABLE_MS halves; no room to subdivide.
            if (double.IsNaN(mid) || widest < MIN_SYLLABLE_MS * 2)
                return null;

            var boundaries = unit.SyllableBoundaries.Append(mid).OrderBy(b => b).ToArray();
            if (split(widestSegment) is not { } midSplits)
                return null;
            return commit(boundaries, midSplits, widestSegment) ? mid : null;
        }

        /// <summary>
        /// Subdivide on one word: inside a hold's tick window it drops a hold tick (<see cref="AddHoldTickAt"/>),
        /// anywhere else a syllable boundary (on the original spelling's cuts with <paramref name="originalLyrics"/>,
        /// see <see cref="AddSyllableBoundary"/>). False when the tick or subdivision was refused.
        /// </summary>
        public static bool SubdivideWord(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, double? caretTime, bool originalLyrics = false)
        {
            if (caretTime is double caret)
            {
                switch (AddHoldTickAt(editorBeatmap, hitObject, unitIndex, caret))
                {
                    case HoldTickPlacement.Added:
                        return true;

                    case HoldTickPlacement.Refused:
                        return false;
                }
            }

            return AddSyllableBoundary(editorBeatmap, hitObject, unitIndex, caretTime, originalLyrics).HasValue;
        }

        /// <summary>
        /// The SUNG spans of a word's segments, as (lo, hi, segment index) triples: the segments
        /// <paramref name="edges"/> divides the word into, with the word's authored rest taken out of
        /// whichever one holds it - because a rest is not sung, and belongs to no syllable, so no divider
        /// may be spliced into it. A word with no rest yields exactly its segments, in order, which is
        /// what keeps this a no-op for every word that never had one.
        /// </summary>
        private static IEnumerable<(double Lo, double Hi, int Segment)> spliceableSpans(TimedUnit unit, IReadOnlyList<double> edges)
        {
            var rests = Gameplay.PausedWord.UsableRests(unit.Text, unit.StartTime, unit.EndTime, unit.Pauses);

            for (int i = 0; i < edges.Count - 1; i++)
            {
                double lo = edges[i];
                double hi = edges[i + 1];
                double cursor = lo;

                // Every rest straddling this segment takes a bite out of it: what is left either side of a
                // breath is what a divider can be spliced into.
                foreach (var rest in rests)
                {
                    if (rest.EndTime <= cursor || rest.StartTime >= hi)
                        continue;

                    if (rest.StartTime > cursor)
                        yield return (cursor, Math.Min(rest.StartTime, hi), i);

                    cursor = Math.Max(cursor, rest.EndTime);
                }

                if (cursor < hi)
                    yield return (cursor, hi, i);
            }
        }

        /// <summary>
        /// The segment of a word that <paramref name="caret"/> falls INSIDE with
        /// room to cut a legal pair of segments, or null when it is outside the word, sits exactly on
        /// a boundary (which is inside no segment), sits in the word's rest (which belongs to no segment
        /// either), or is closer than <see cref="MIN_SYLLABLE_MS"/> to one of that span's edges. A null
        /// answer is what sends <see cref="AddSyllableBoundary"/> back to its bisect.
        /// </summary>
        private static int? segmentForCaret(TimedUnit unit, IReadOnlyList<double> edges, double caret)
        {
            foreach ((double lo, double hi, int segment) in spliceableSpans(unit, edges))
            {
                if (caret <= lo || caret >= hi)
                    continue;

                return caret - lo >= MIN_SYLLABLE_MS && hi - caret >= MIN_SYLLABLE_MS ? segment : null;
            }

            return null;
        }

        /// <summary>
        /// The authored split a word keeps when <see cref="AddSyllableBoundary"/> bisects segment
        /// <paramref name="segment"/> in TIME: its characters are bisected too, so the new dotted
        /// line lands between "ap" and "ple" rather than re-cutting the whole word.
        ///
        /// <para>A word still on the DERIVED split keeps deriving (empty): the syllabifier simply
        /// re-answers for the higher count, which is exactly what happened before splits existed.
        /// A segment of fewer than two characters cannot be bisected, so the word falls back to
        /// derived rather than authoring an empty segment.</para>
        /// </summary>
        private static IReadOnlyList<int> bisectSplit(TimedUnit unit, int segment)
        {
            int segments = unit.SyllableBoundaries.Count + 1;

            if (segment < 0 || !SyllableSegments.IsAuthoredValid(unit.Text, segments, unit.SyllableSplits))
                return Array.Empty<int>();

            var splits = unit.SyllableSplits.ToList();
            int lo = segment > 0 ? splits[segment - 1] : 0;
            int hi = segment < splits.Count ? splits[segment] : unit.Text.Length;

            if (hi - lo < 2)
                return Array.Empty<int>();

            splits.Insert(segment, lo + (hi - lo) / 2);
            return splits;
        }

        /// <summary>
        /// <paramref name="splits"/> with split <paramref name="index"/> moved to each other letter between its neighbours
        /// that <paramref name="allowed"/> accepts, nearest first.
        /// </summary>
        private static IEnumerable<int[]> movedSplits(string text, IReadOnlyList<int> splits, int index, Func<int, bool> allowed)
        {
            int lo = index > 0 ? splits[index - 1] : 0;
            int hi = index + 1 < splits.Count ? splits[index + 1] : text.Length;
            int at = splits[index];

            for (int d = 1; at - d > lo || at + d < hi; d++)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    int c = at + side * d;
                    if (c <= lo || c >= hi || !allowed(c))
                        continue;

                    int[] moved = splits.ToArray();
                    moved[index] = c;
                    yield return moved;
                }
            }
        }

        /// <summary>
        /// Drags syllable boundary <paramref name="boundaryIndex"/> of a word to
        /// <paramref name="newTime"/>, clamped to stay <see cref="MIN_SYLLABLE_MS"/> inside the word
        /// and from its adjacent boundaries (order preserved). Single undo step.
        ///
        /// <para>A word carrying an authored REST is one no divider may be parked INSIDE: a divider in the
        /// breath would separate characters the rest already separates, and the word's authored cuts
        /// would stop describing its halves at all (see <c>PausedWord.AuthoredCutsUsable</c>), so the
        /// divider could never be moved again. A drag that LANDS in the rest therefore keeps the divider
        /// on the side it came from, against the rest's own edge - while a drag that sweeps clean across
        /// it (the cursor past the far edge by the next frame) is followed, so crossing a breath reads
        /// like crossing any other span.</para>
        /// </summary>
        public static void SetSyllableBoundary(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int boundaryIndex, double newTime)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return;

            var unit = line.Units[unitIndex];

            if (boundaryIndex < 0 || boundaryIndex >= unit.SyllableBoundaries.Count)
                return;

            double lower = (boundaryIndex > 0 ? unit.SyllableBoundaries[boundaryIndex - 1] : unit.StartTime) + MIN_SYLLABLE_MS;
            double upper = (boundaryIndex < unit.SyllableBoundaries.Count - 1 ? unit.SyllableBoundaries[boundaryIndex + 1] : unit.EndTime) - MIN_SYLLABLE_MS;

            // The word (or the neighbouring boundaries) leaves no valid slot; no-op rather than
            // clamp into an inverted range.
            if (upper < lower)
                return;

            // Nor may it cross a hold.
            var holdBounds = HoldPlacement.DividerBounds(unit, boundaryIndex);
            lower = Math.Max(lower, holdBounds.Lower);
            upper = Math.Min(upper, holdBounds.Upper);

            if (upper < lower)
                return;

            newTime = Math.Clamp(newTime, lower, upper);

            foreach (var pause in unit.Pauses)
            {
                if (newTime <= pause.StartTime || newTime >= pause.EndTime)
                    continue;

                bool cameFromBeforeTheRest = unit.SyllableBoundaries[boundaryIndex] <= pause.StartTime;
                double wall = cameFromBeforeTheRest ? pause.StartTime - MIN_SYLLABLE_MS : pause.EndTime + MIN_SYLLABLE_MS;

                // Clamped again against the neighbours, so a divider with no room at all simply stops
                // where it already was allowed to be.
                newTime = Math.Clamp(wall, lower, upper);
                break;
            }

            var boundaries = unit.SyllableBoundaries.ToArray();
            boundaries[boundaryIndex] = newTime;

            // The boundary COUNT is unchanged, so the authored split still describes this word - but a
            // divider that has been dragged ACROSS a rest takes its CHARACTER with it: its cut is clamped
            // into the stretch its new time sits in, so the word's dividers still read left to right in
            // both senses and the characters part where the mapper put the line. (A cut the stretch cannot
            // hold at all is simply left where it was: the derivation ignores it and derives that stretch
            // evenly, exactly as it does with any stale authored split.)
            var splits = unit.SyllableSplits;

            if (SyllableSegments.IsAuthoredValid(unit.Text, boundaries.Length + 1, unit.SyllableSplits))
            {
                var recut = unit.SyllableSplits.ToArray();
                var (lo, hi) = stretchCharRange(unit, newTime);
                recut[boundaryIndex] = Math.Clamp(recut[boundaryIndex], lo, hi);
                splits = recut;
            }

            replaceUnitBoundaries(editorBeatmap, hitObject, unitIndex, boundaries, splits);
        }

        /// <summary>
        /// The character range of the sung stretch a TIME falls in: after the cut of every rest that ends
        /// before it and before the cut of the first rest that starts after it. Returned as the range a
        /// character CUT is clamped into (so both ends leave a character either side of it).
        /// </summary>
        private static (int Lo, int Hi) stretchCharRange(TimedUnit unit, double time)
        {
            int lo = 0;
            int hi = unit.Text.Length;

            foreach (var rest in Gameplay.PausedWord.UsableRests(unit.Text, unit.StartTime, unit.EndTime, unit.Pauses))
            {
                if (time >= rest.EndTime)
                {
                    lo = Math.Max(lo, rest.SplitChar);
                    continue;
                }

                if (time <= rest.StartTime)
                {
                    hi = Math.Min(hi, rest.SplitChar);
                    break;
                }
            }

            return (lo + 1, Math.Max(lo + 1, hi - 1));
        }

        /// <summary>
        /// Moves ONE syllable split of a word: character <paramref name="charIndex"/> becomes the
        /// first character of segment <paramref name="boundaryIndex"/> + 1, so "apple" with
        /// charIndex 2 on boundary 0 reads "ap|ple". Clamped to stay strictly between its
        /// neighbouring splits and inside the word, so no segment is ever emptied; a word with no
        /// legal slot left is a no-op.
        ///
        /// <para>A word still on the DERIVED split is MATERIALISED first (the split it currently
        /// shows becomes the split it stores), so moving one dotted line leaves every other one
        /// exactly where the mapper saw it. A result that happens to equal the derived split is
        /// stored as derived, so nothing is pinned that did not need pinning.</para>
        ///
        /// <para>Only the character split moves: no time, no boundary count, so granularity is
        /// untouched. Single undo step.</para>
        /// </summary>
        public static bool SetSyllableSplit(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int boundaryIndex, int charIndex)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return false;

            var unit = line.Units[unitIndex];
            int segments = unit.SyllableBoundaries.Count + 1;

            if (boundaryIndex < 0 || boundaryIndex >= segments - 1)
                return false;

            var splits = SyllableSegments.SplitsFor(unit.Text, segments, unit.SyllableSplits).ToList();

            // The syllabifier could not even produce this many segments (an over-forced short
            // word); there is nothing coherent to author against.
            if (splits.Count != segments - 1)
                return false;

            int lower = (boundaryIndex > 0 ? splits[boundaryIndex - 1] : 0) + 1;
            int upper = (boundaryIndex < splits.Count - 1 ? splits[boundaryIndex + 1] : unit.Text.Length) - 1;

            if (upper < lower)
                return false;

            splits[boundaryIndex] = Math.Clamp(charIndex, lower, upper);

            // The same rule the pipe commit follows: a word carrying rests keeps every cut it is given,
            // because the spread its stretches derive is not the syllabifier's whole-word answer.
            // And a word that already CARRIES a split keeps it explicit (backlog 363, CHOICE C): only a
            // word whose split was derived until now folds a derived-equal result back to derived.
            var stored = unit.Pauses.Count == 0 && !carriesSplit(unit) && sameSplits(splits, SyllableSegments.Derived(unit.Text, segments))
                ? Array.Empty<int>()
                : splits.ToArray();

            if (sameSplits(stored, unit.SyllableSplits))
                return false;

            var units = line.Units.ToArray();

            units[unitIndex] = new TimedUnit
            {
                Objects = unit.Objects,
                Text = unit.Text,
                Original = unit.Original, OriginalSplits = unit.OriginalSplits,
                StartTime = unit.StartTime,
                EndTime = unit.EndTime,
                Source = unit.Source,
                Confidence = unit.Confidence,
                SyllableBoundaries = unit.SyllableBoundaries,
                SyllableSplits = stored,
                // Moving one dotted line moves a CUT, not a rest: the word's breaths are untouched.
                Pauses = unit.Pauses,
            };

            units[unitIndex] = OriginalLyricSubdivisions.CarryExplicit(unit, units[unitIndex]);

            if (!HoldPlacement.PreservesHolds(unit, units[unitIndex]))
                return false;

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, rebuild(line, units: units));
            editorBeatmap.EndChange();
            return true;
        }

        /// <summary>
        /// Removes syllable boundary <paramref name="boundaryIndex"/> from a word, merging the two
        /// segments it split. When the word's last boundary goes the beatmap reconciles back down to
        /// Word granularity. Single undo step.
        /// </summary>
        public static bool RemoveSyllableBoundary(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int boundaryIndex)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return false;

            var unit = line.Units[unitIndex];

            if (boundaryIndex < 0 || boundaryIndex >= unit.SyllableBoundaries.Count)
                return false;

            var boundaries = unit.SyllableBoundaries.Where((_, i) => i != boundaryIndex).ToArray();

            // The split that cut the two merged segments apart goes with the boundary; the rest
            // still describe the same characters. A derived word stays derived.
            var splits = SyllableSegments.IsAuthoredValid(unit.Text, unit.SyllableBoundaries.Count + 1, unit.SyllableSplits)
                ? unit.SyllableSplits.Where((_, i) => i != boundaryIndex).ToArray()
                : Array.Empty<int>();

            return replaceUnitBoundaries(editorBeatmap, hitObject, unitIndex, boundaries, splits);
        }

        /// <summary>
        /// Removes ONE syllable-subdivision boundary from a word: the inverse of
        /// <see cref="AddSyllableBoundary"/>, and the op behind the editor's "unsubdivide" button.
        ///
        /// <para>WHICH boundary is the mirror of the add rule. Add BISECTS the widest segment, so
        /// remove MERGES the narrowest adjacent PAIR: the boundary whose removal produces the
        /// shortest merged segment goes. Ties take the leftmost, so the choice is deterministic.
        /// Under the add rule's own even splitting the two are exact inverses (subdivide then
        /// unsubdivide gives the word back), and on a hand-dragged word it takes back the finest cut
        /// rather than the one that happens to sit first.</para>
        ///
        /// <para>A word with a single boundary comes back unsubdivided; a word with none is a no-op
        /// (false). Same Explicit stamp and granularity reconciliation as every other subdivision
        /// edit, since it goes through <see cref="RemoveSyllableBoundary"/>. Single undo step.</para>
        /// </summary>
        public static bool RemoveNarrowestSyllableBoundary(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return false;

            var unit = line.Units[unitIndex];

            if (unit.SyllableBoundaries.Count == 0)
                return false;

            // Segment edges: word start, existing boundaries, word end. Boundary b sits between
            // segment b and segment b + 1, so removing it merges [edges[b], edges[b + 2]].
            var edges = new List<double> { unit.StartTime };
            edges.AddRange(unit.SyllableBoundaries);
            edges.Add(unit.EndTime);

            int narrowest = 0;
            double width = double.PositiveInfinity;

            for (int b = 0; b < unit.SyllableBoundaries.Count; b++)
            {
                double merged = edges[b + 2] - edges[b];

                if (merged < width)
                {
                    width = merged;
                    narrowest = b;
                }
            }

            return RemoveSyllableBoundary(editorBeatmap, hitObject, unitIndex, narrowest);
        }

        /// <summary>
        /// Rebuilds a line with one unit's syllable boundaries replaced. The unit becomes Explicit
        /// and fully trusted (subdivision IS hand timing), the line stops being Estimated, and the
        /// beatmap's granularity is reconciled (up to Syllable while any boundary survives, back to
        /// Word when the last one is removed). Single undo step.
        /// </summary>
        private static bool replaceUnitBoundaries(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex,
                                                  IReadOnlyList<double> boundaries, IReadOnlyList<int> splits)
            => replaceUnitShape(editorBeatmap, hitObject, unitIndex, boundaries, splits, hitObject.Line.Units[unitIndex].Pauses);

        /// <summary>
        /// Rebuilds a line with one unit's subdivision AND its authored rest replaced together - the
        /// shared tail of every edit that reshapes a word's dividers (subdivide / un-subdivide, and the
        /// SHIFT+drag that promotes a divider into a rest). The unit becomes Explicit and fully trusted
        /// (both are hand timing), the line stops being Estimated, and the beatmap's granularity is
        /// reconciled (up to Syllable while a boundary survives, down to Word when the last one goes -
        /// and never below Word while a rest is there, since a rest is persisted inside <c>words[]</c>).
        /// Single undo step.
        /// </summary>
        private static bool replaceUnitShape(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex,
                                             IReadOnlyList<double> boundaries, IReadOnlyList<int> splits, IReadOnlyList<WordPause> pauses,
                                             IReadOnlyList<OriginalLyricSplit>? originalSplits = null)
        {
            var line = hitObject.Line;
            var units = line.Units.ToArray();
            var unit = units[unitIndex];

            // Last gate on the authored split: it must be a valid cut of THIS word into the new
            // segment count, or the word goes back to the derived split.
            bool keepSplits = SyllableSegments.IsAuthoredValid(unit.Text, boundaries.Count + 1, splits);

            units[unitIndex] = new TimedUnit
            {
                Objects = unit.Objects,
                Text = unit.Text,
                Original = unit.Original, OriginalSplits = unit.OriginalSplits,
                StartTime = unit.StartTime,
                EndTime = unit.EndTime,
                Source = TimingSource.Explicit,
                Confidence = 1,
                SyllableBoundaries = boundaries.Count == 0 ? Array.Empty<double>() : boundaries.ToArray(),
                SyllableSplits = keepSplits ? splits.ToArray() : Array.Empty<int>(),
                // The rests the CALLER decided on: left alone by the subdivision edits (a word's breath is
                // a decision about its own spelling and span, neither of which they touch), and authored
                // by the SHIFT+drag that promotes a divider into one.
                Pauses = pauses,
            };
            var links = originalSplits ?? unit.OriginalSplits;
            if (links.Count > 0)
                units[unitIndex] = OriginalLyricSubdivisions.WithExplicit(units[unitIndex], links);

            if (!HoldPlacement.PreservesHolds(unit, units[unitIndex]))
                return false;

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, new LyricLine
            {
                RawText = line.RawText,
                StartTime = line.StartTime,
                EndTime = line.EndTime,
                SingEndTime = line.SingEndTime,
                Units = units,
                SealGraceMs = line.SealGraceMs,
                Estimated = false,
                Original = line.Original,
                UnromanisedWords = line.UnromanisedWords,
                BackingVocals = line.BackingVocals,
            });
            syncGranularity(editorBeatmap);
            editorBeatmap.EndChange();
            return true;
        }

        #endregion

        #region The authored pause inside a word (the timeline strip's Insert Pause)

        /// <summary>
        /// Inserts the Map Editor's authored pause into one word: a rest between two of its
        /// characters, for the multisyllabic words where the singer breathes mid-word. The mapper
        /// points at the breath with the playhead, so:
        ///
        /// <list type="number">
        /// <item><b>The playhead is the rest's START.</b></item>
        /// <item><b>The SPLIT snaps to the nearest character boundary at or after it</b> - the first
        /// character of the word whose own target time is not before the playhead, read through the
        /// very spread gameplay judges on (<c>TypingLine.CellTargetsFor</c>), so "the boundary" is the
        /// moment the player will actually be typing and not a second opinion about it. The rest is
        /// placed after that character's predecessor, so the character the mapper pointed at is the
        /// first one sung AFTER the breath. A playhead past every boundary takes the last one the word
        /// can hold, since a rest still needs a character on each side of it.</item>
        /// <item><b>The rest initially runs to that same boundary's time</b> - the moment the next
        /// character was due - which is the shortest rest that leaves every character in its own stretch
        /// and the one the mapper then widens by dragging its end edge.</item>
        /// </list>
        ///
        /// <para>A word may take SEVERAL rests, one per breath, so this ADDS one rather than replacing
        /// what is there: the new rest is kept only when it fits among the others - no overlap with an
        /// existing breath, its own character position, and its character in the same order as its time,
        /// which is the invariant <see cref="Gameplay.PausedWord"/> reads the word by.</para>
        ///
        /// <para>The two edges are clamped to the same minimum the subdivision boundaries use, and the
        /// word becomes Explicit hand timing with the beatmap promoted to at least Word granularity
        /// (<see cref="promoteToWordGranularity"/>): the encoder only persists <c>words[]</c>, and the
        /// pause is written inside it, so without the promotion the rest would vanish on save - the
        /// exact trap <see cref="AddSyllableBoundary"/> documents for a subdivision.</para>
        ///
        /// <para>No-op (null) on a word with fewer than two typeable characters - nothing to breathe
        /// between - a rest that would overlap or split one of the word's holds (a hold sits inside one sung
        /// stretch, <see cref="HeldWord.ClearOfRest"/>), or a word too short to hold a rest with a character of
        /// room either side.
        /// Single undo step. Inserting over a rest the word already had replaces it, and a subdivision at the
        /// rest's own letter becomes the rest.</para>
        /// </summary>
        /// <param name="editorBeatmap">The map being edited.</param>
        /// <param name="hitObject">The line owning the word.</param>
        /// <param name="unitIndex">The word unit within that line.</param>
        /// <param name="playheadTime">The editor's playhead (caret) in song time, which becomes the
        /// rest's start.</param>
        /// <returns>The pause that was written, or null when the word cannot hold one.</returns>
        public static WordPause? InsertWordPause(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, double playheadTime)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return null;

            var unit = line.Units[unitIndex];

            if (RestPlaceAt(unit, playheadTime) is not var (split, due))
                return null;

            // The word must hold room before the rest, the rest itself, and a character after it.
            double earliestStart = unit.StartTime + MIN_SYLLABLE_MS;
            double latestStart = unit.EndTime - MIN_SYLLABLE_MS * 2;

            if (latestStart < earliestStart)
                return null;

            double pauseStart = Math.Clamp(playheadTime, earliestStart, latestStart);
            double pauseEnd = Math.Clamp(due, pauseStart + MIN_SYLLABLE_MS, unit.EndTime - MIN_SYLLABLE_MS);
            var pause = new WordPause(pauseStart, pauseEnd, split);

            var pauses = Gameplay.PausedWord.UsableRests(unit.Text, unit.StartTime, unit.EndTime, unit.Pauses.Append(pause));

            // A rest that this word cannot take (it would overlap a breath it already has, or share a
            // character with one) is refused rather than stored: the derivation would ignore it, and a
            // rest that does nothing is worse than a button that says so.
            if (pauses.Count != unit.Pauses.Count + 1)
                return null;

            // A divider at the rest's own letter becomes the rest, as in ExtendSubdivisionIntoPause: kept
            // beside it, it would cut the word a second time one letter over.
            var splits = ShownSplits(unit);
            int divider = splits.Count == unit.SyllableBoundaries.Count ? splits.ToList().IndexOf(split) : -1;

            if (divider >= 0)
            {
                var kept = SyllableSegments.IsAuthoredValid(unit.Text, unit.SyllableBoundaries.Count + 1, unit.SyllableSplits)
                    ? unit.SyllableSplits.Where((_, i) => i != divider).ToArray()
                    : Array.Empty<int>();

                return replaceUnitShape(editorBeatmap, hitObject, unitIndex, unit.SyllableBoundaries.Where((_, i) => i != divider).ToArray(), kept, pauses) ? pause : null;
            }

            // A rest that would overlap or split a hold the word plays is refused too.
            if (!keepsHolds(unit, pauses))
                return null;

            replaceUnitPauses(editorBeatmap, hitObject, unitIndex, pauses);
            return pause;
        }

        /// <summary>
        /// Where <see cref="InsertWordPause"/> puts a rest started at <paramref name="time"/>: before the first character
        /// due from then on, or the last one when none is, and when that character is due. Null for a word with nothing to
        /// breathe between.
        /// </summary>
        internal static (int Split, double Due)? RestPlaceAt(TimedUnit unit, double time)
        {
            int typeable = Typeability.TypeableCount(unit.Text);

            if (typeable < 2)
                return null;

            var targets = Gameplay.TypingLine.CellTargetsFor(unit, typeable);
            int cell = 1;

            while (cell < typeable - 1 && targets[cell] < time)
                cell++;

            int split = rawIndexOfCell(unit.Text, cell);
            return split <= 0 || split >= unit.Text.Length ? null : (split, targets[cell]);
        }

        /// <summary>
        /// PROMOTES one subdivision of a word into an authored PAUSE - the timeline strip's SHIFT+drag
        /// on a dotted line. The mapper drags the divider as usual, and the span it was dragged ACROSS
        /// becomes the rest: <paramref name="fromTime"/> is where the divider stood when the drag began
        /// (what the characters before it ran out at) and <paramref name="toTime"/> is the moment they
        /// let go, which is where the characters after it now begin. Its cut is the consumed divider's
        /// own character split, so the characters either side of the breath are exactly the ones that
        /// divider separated.
        ///
        /// <para>The divider is CONSUMED, exactly as <see cref="SplitWord"/> consumes one when it turns
        /// it into the gap between two words: the rest it becomes is a divider in its own right - it
        /// prints its own pipe, parts the word's text either side of itself, ticks the sub-tick and parts
        /// the judgement groups (see <see cref="WordPause"/>) - so the word's divider count does not change
        /// and its line box reads the same before and after: "re|member" dragged open is still
        /// "re|member", with the pipe now standing on a breath. A word may take several rests (one per
        /// breath), and this ADDS one.</para>
        ///
        /// <para>Both edges are clamped <see cref="MIN_SYLLABLE_MS"/> inside the word, exactly as the
        /// rest's own edge drags clamp them. No-op for a divider with no character cut to sit after (a
        /// syllabifier that degraded on an over-forced word), a rest that would not fit among the ones the
        /// word already has (see <see cref="InsertWordPause"/>), a rest the ENGINE could not honour (its
        /// split leaving every typeable cell on one side, which is the same derivation that would ignore
        /// it at play time, asked here so a mapper is never handed a rest that does nothing), and a sweep
        /// shorter than <see cref="MIN_SYLLABLE_MS"/> - a SHIFT+press that never really moved, which
        /// leaves the divider at the new position the drag gave it, exactly as a plain drag would.</para>
        ///
        /// <para>Single undo step, and it is the step the drag that owns it already opened: the strip
        /// latches where the divider started, re-times it exactly as a plain drag does while the mapper
        /// moves, and promotes the swept span on release. The word becomes Explicit hand timing and the
        /// beatmap is reconciled to carry it, as every divider edit is.</para>
        /// </summary>
        /// <returns>Whether a rest was authored.</returns>
        public static bool ExtendSubdivisionIntoPause(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex,
                                                      int boundaryIndex, double fromTime, double toTime)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return false;

            var unit = line.Units[unitIndex];

            if (boundaryIndex < 0 || boundaryIndex >= unit.SyllableBoundaries.Count)
                return false;

            return WithPromotedRest(unit, boundaryIndex, fromTime, toTime) is { } promoted
                   && replaceUnitShape(editorBeatmap, hitObject, unitIndex, promoted.SyllableBoundaries, promoted.SyllableSplits, promoted.Pauses);
        }

        /// <summary>
        /// <paramref name="unit"/> with divider <paramref name="boundaryIndex"/> swept into a rest, or null when it cannot be
        /// one. The SHIFT+drag's preview and its release both ask this, so they always agree.
        /// </summary>
        internal static TimedUnit? WithPromotedRest(TimedUnit unit, int boundaryIndex, double fromTime, double toTime)
        {
            // The consumed divider's own cut, which is what the rest will sit after. Only the cuts drawn: where a divider is
            // drawn at no letter, ShownSplits answers with the whole word's cuts, and the others would move to those.
            int[] splits = HeldWord.CutsOf(unit, unit.Pauses.Count > 0, Typeability.IsCell).Select(cut => cut.Char).ToArray();

            if (splits.Length != unit.SyllableBoundaries.Count)
                return null;

            // The rest stops short of the divider it is swept towards: one inside a rest would play at another time.
            if (toTime > fromTime && boundaryIndex + 1 < unit.SyllableBoundaries.Count)
                toTime = Math.Min(toTime, unit.SyllableBoundaries[boundaryIndex + 1] - MIN_SYLLABLE_MS);
            else if (toTime < fromTime && boundaryIndex > 0)
                toTime = Math.Max(toTime, unit.SyllableBoundaries[boundaryIndex - 1] + MIN_SYLLABLE_MS);

            // A sweep too short to be a drag is not one, however the clamping below would round it.
            if (Math.Abs(toTime - fromTime) < MIN_SYLLABLE_MS)
                return null;

            // Room for a character, the rest and a character, then the rest's own edges clamped into it.
            if (unit.EndTime - unit.StartTime < MIN_SYLLABLE_MS * 3)
                return null;

            double start = Math.Clamp(Math.Min(fromTime, toTime), unit.StartTime + MIN_SYLLABLE_MS, unit.EndTime - MIN_SYLLABLE_MS * 2);
            double end = Math.Clamp(Math.Max(fromTime, toTime), start + MIN_SYLLABLE_MS, unit.EndTime - MIN_SYLLABLE_MS);

            // The rest must fit among the ones this word already has, on the same terms every other rest
            // is held to.
            var added = Gameplay.PausedWord.UsableRests(unit.Text, unit.StartTime, unit.EndTime,
                unit.Pauses.Append(new WordPause(start, end, splits[boundaryIndex])));

            if (added.Count != unit.Pauses.Count + 1)
                return null;

            // The divider goes. The others are stored as shown: derived again without it, they could move to other letters.
            var promoted = withShape(unit, unit.SyllableBoundaries.Where((_, i) => i != boundaryIndex).ToArray(),
                splits.Where((_, i) => i != boundaryIndex).ToArray(), added);

            // A rest that would overlap or split a hold the word plays is refused.
            return HoldPlacement.PreservesHolds(unit, promoted) ? promoted : null;
        }

        /// <summary>
        /// Whether every hold <paramref name="unit"/> plays is still played with <paramref name="pauses"/> as its rests: a rest
        /// edit may not overlap or split a hold (<see cref="HeldWord.ClearOfRest"/>), nor leave one ending before
        /// its letter is now due (<see cref="HoldPlacement.PreservesHolds"/>).
        /// </summary>
        private static bool keepsHolds(TimedUnit unit, IReadOnlyList<WordPause> pauses)
            => HoldPlacement.PreservesHolds(unit, withShape(unit, unit.SyllableBoundaries, unit.SyllableSplits, pauses));

        /// <summary><paramref name="unit"/> with other subdivisions and rests, for asking what a play would make of it.</summary>
        private static TimedUnit withShape(TimedUnit unit, IReadOnlyList<double> boundaries, IReadOnlyList<int> splits, IReadOnlyList<WordPause> pauses)
            => new TimedUnit
            {
                Objects = unit.Objects,
                Text = unit.Text,
                StartTime = unit.StartTime,
                EndTime = unit.EndTime,
                SyllableBoundaries = boundaries.ToArray(),
                SyllableSplits = splits.ToArray(),
                Pauses = pauses.ToArray(),
            };

        /// <summary>
        /// Drags the START edge of rest <paramref name="pauseIndex"/> of a word (its
        /// <paramref name="newStart"/> following the cursor), clamped to stay
        /// <see cref="MIN_SYLLABLE_MS"/> inside the word and from that rest's other edge and its
        /// neighbours' breaths, exactly as a dotted subdivision line is clamped between its neighbours.
        /// No-op on a word with no such rest, or when there is no legal slot. Single undo step.
        /// </summary>
        public static void SetWordPauseStart(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int pauseIndex, double newStart)
            => moveWordPauseEdge(editorBeatmap, hitObject, unitIndex, pauseIndex, newStart, moveStart: true);

        /// <summary>
        /// Drags the END edge of rest <paramref name="pauseIndex"/> - the other half of the same gesture,
        /// and the edge the mapper actually widens to say how long the breath lasts. Clamped as
        /// <see cref="SetWordPauseStart"/>'s is. Single undo step.
        /// </summary>
        public static void SetWordPauseEnd(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int pauseIndex, double newEnd)
            => moveWordPauseEdge(editorBeatmap, hitObject, unitIndex, pauseIndex, newEnd, moveStart: false);

        /// <summary>
        /// Takes rest <paramref name="pauseIndex"/> back out of a word (the double-click on that rest's
        /// greyed body), leaving the word's OTHER breaths exactly where they were. An index with no rest
        /// behind it is untouched, so it is safe to call unconditionally. Single undo step.
        /// </summary>
        public static void RemoveWordPause(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int pauseIndex)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return;

            var unit = line.Units[unitIndex];

            if (pauseIndex < 0 || pauseIndex >= unit.Pauses.Count)
                return;

            replaceUnitPauses(editorBeatmap, hitObject, unitIndex, unit.Pauses.Where((_, i) => i != pauseIndex).ToArray());
        }

        private static void moveWordPauseEdge(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int pauseIndex, double newTime, bool moveStart)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return;

            var unit = line.Units[unitIndex];

            if (pauseIndex < 0 || pauseIndex >= unit.Pauses.Count)
                return;

            var pause = unit.Pauses[pauseIndex];

            // The rest is clamped inside the word, and cannot grow THROUGH a neighbouring breath: the
            // nearer edge of the one before or after it is its wall, exactly as a neighbouring boundary is
            // a divider's.
            double lower = moveStart ? unit.StartTime + MIN_SYLLABLE_MS : pause.StartTime + MIN_SYLLABLE_MS;
            double upper = moveStart ? pause.EndTime - MIN_SYLLABLE_MS : unit.EndTime - MIN_SYLLABLE_MS;

            if (moveStart && pauseIndex > 0)
                lower = Math.Max(lower, unit.Pauses[pauseIndex - 1].EndTime + MIN_SYLLABLE_MS);

            if (!moveStart && pauseIndex < unit.Pauses.Count - 1)
                upper = Math.Min(upper, unit.Pauses[pauseIndex + 1].StartTime - MIN_SYLLABLE_MS);

            // Nor into a hold: a held letter before the rest's cut is let go by its start, one after it is
            // held from its end (HeldWord.ClearOfRest).
            foreach (var hold in HeldWord.UsableHolds(unit))
            {
                if (moveStart && hold.Char < pause.SplitChar)
                    lower = Math.Max(lower, hold.EndTime);
                else if (!moveStart && hold.Char >= pause.SplitChar)
                    upper = Math.Min(upper, hold.StartTime);
            }

            // Nor over a divider, which would then sit in the silence and play at another time. One already
            // closer than the spacing only keeps the edge from coming nearer.
            foreach (double boundary in unit.SyllableBoundaries)
            {
                if (moveStart && boundary <= pause.StartTime)
                    lower = Math.Max(lower, Math.Min(boundary + MIN_SYLLABLE_MS, pause.StartTime));
                else if (!moveStart && boundary >= pause.EndTime)
                    upper = Math.Min(upper, Math.Max(boundary - MIN_SYLLABLE_MS, pause.EndTime));
            }

            // The word (or the rest's other edge, or its neighbour) leaves no valid slot; no-op rather
            // than clamp into an inverted range.
            if (upper < lower)
                return;

            newTime = Math.Clamp(newTime, lower, upper);

            var pauses = unit.Pauses.ToArray();
            pauses[pauseIndex] = moveStart
                ? new WordPause(newTime, pause.EndTime, pause.SplitChar)
                : new WordPause(pause.StartTime, newTime, pause.SplitChar);

            if (!keepsHolds(unit, pauses))
                return;

            replaceUnitPauses(editorBeatmap, hitObject, unitIndex, pauses);
        }

        /// <summary>
        /// Writes one unit's authored pauses back (an EMPTY list removes them all), stamping the word
        /// Explicit and trusted exactly as <see cref="replaceUnitBoundaries"/> does - a rest IS hand
        /// timing - and reconciling the beatmap's granularity so the saved map still carries the
        /// <c>words[]</c> the rests are written inside. Single undo step.
        /// </summary>
        private static void replaceUnitPauses(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, IReadOnlyList<WordPause> pauses)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return;

            var unit = line.Units[unitIndex];

            if (unit.Pauses.SequenceEqual(pauses))
                return;

            var units = line.Units.ToArray();

            units[unitIndex] = new TimedUnit
            {
                Objects = unit.Objects,
                Text = unit.Text,
                Original = unit.Original, OriginalSplits = unit.OriginalSplits,
                StartTime = unit.StartTime,
                EndTime = unit.EndTime,
                Source = TimingSource.Explicit,
                Confidence = 1,
                SyllableBoundaries = unit.SyllableBoundaries,
                SyllableSplits = unit.SyllableSplits,
                Pauses = pauses.ToArray(),
            };

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, rebuild(line, units: units));
            promoteToWordGranularity(editorBeatmap);
            editorBeatmap.EndChange();
        }

        #region Holds

        /// <summary>
        /// Adds a hold on <paramref name="charIndex"/>, or when null on the first character due at or after
        /// <paramref name="playheadTime"/>. It spans 100 ms or more where the letter's syllable has room, less where it has not, preserving
        /// its press target and the existing holds, and never extends past the start of a rest that
        /// follows the letter. Null when the hold would be unusable. One undo step.
        /// </summary>
        public static WordHold? AddHold(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int? charIndex, double playheadTime)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return null;

            var unit = line.Units[unitIndex];

            if (DefaultHold(unit, charIndex, playheadTime) is not WordHold hold)
                return null;

            replaceUnitHolds(editorBeatmap, hitObject, unitIndex, unit.Objects.Holds.Append(hold).OrderBy(h => h.Char).ToArray());
            return hold;
        }

        /// <summary>
        /// The hold <see cref="AddHold"/> adds to <paramref name="unit"/>, or null; a line box '=' on a letter
        /// adds the same one (see <see cref="HoldTickMarkers"/>).
        /// </summary>
        public static WordHold? DefaultHold(TimedUnit unit, int? charIndex, double playheadTime)
        {
            var flat = FlattenedWithoutHolds(unit);
            var cellChars = new List<int>();

            for (int i = 0; i < unit.Text.Length; i++)
            {
                if (Typeability.IsCell(unit.Text[i]))
                    cellChars.Add(i);
            }

            // The literate flattening has one cell per character, so a char index is its cell index.
            if (cellChars.Count == 0 || flat.Cells.Count < unit.Text.Length)
                return null;

            int c;

            if (charIndex is int given)
            {
                if (!cellChars.Contains(given))
                    return null;

                c = given;
            }
            else
            {
                c = cellChars[^1];

                foreach (int k in cellChars)
                {
                    if (flat.Cells[k].TargetTime >= playheadTime)
                    {
                        c = k;
                        break;
                    }
                }
            }

            return HoldPlacement.Create(unit, c);
        }

        /// <summary>Removes hold <paramref name="holdIndex"/> from a word. One undo step.</summary>
        public static bool RemoveHold(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int holdIndex)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return false;

            var unit = line.Units[unitIndex];

            if (holdIndex < 0 || holdIndex >= unit.Objects.Holds.Count)
                return false;

            replaceUnitHolds(editorBeatmap, hitObject, unitIndex, unit.Objects.Holds.Where((_, i) => i != holdIndex).ToArray());
            return true;
        }

        /// <summary>Drags a hold's start edge, clamped inside the word and clear of its neighbours. One undo step.</summary>
        public static void SetHoldStart(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int holdIndex, double newStart)
            => moveHoldEdge(editorBeatmap, hitObject, unitIndex, holdIndex, newStart, moveStart: true);

        /// <summary>Drags a hold's end edge, clamped like <see cref="SetHoldStart"/> and to end after its letter is due.</summary>
        public static void SetHoldEnd(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int holdIndex, double newEnd)
            => moveHoldEdge(editorBeatmap, hitObject, unitIndex, holdIndex, newEnd, moveStart: false);

        /// <summary>
        /// Drops a tick at <paramref name="time"/> (whole ms) on the usable hold whose tick window holds it.
        /// Refused when another tick is closer than <see cref="HoldTicks.MIN_GAP_MS"/>. One undo step.
        /// </summary>
        public static HoldTickPlacement AddHoldTickAt(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, double time)
        {
            var units = hitObject.Line.Units;

            if (!double.IsFinite(time) || unitIndex < 0 || unitIndex >= units.Count)
                return HoldTickPlacement.NotOnHold;

            var unit = units[unitIndex];

            foreach (var hold in HeldWord.UsableHolds(unit))
            {
                if (time < HoldTicks.WindowStart(hold.StartTime) || time >= HoldTicks.WindowEnd(hold.StartTime, hold.EndTime))
                    continue;

                double minAt = Math.Ceiling(HoldTicks.WindowStart(hold.StartTime));
                double maxAt = Math.Ceiling(HoldTicks.WindowEnd(hold.StartTime, hold.EndTime)) - 1;

                // A window with no whole ms in it can hold no tick.
                if (minAt > maxAt)
                    continue;

                double at = Math.Clamp(Math.Round(time), minAt, maxAt);
                double[] ticks = HoldTicks.UsableTicks(hold);

                if (ticks.Any(t => Math.Abs(t - at) < HoldTicks.MIN_GAP_MS))
                    return HoldTickPlacement.Refused;

                var holds = unit.Objects.Holds.ToArray();
                holds[Array.IndexOf(holds, hold)] = hold with { Ticks = ticks.Append(at).OrderBy(t => t).ToArray() };
                replaceUnitHolds(editorBeatmap, hitObject, unitIndex, holds);
                return HoldTickPlacement.Added;
            }

            return HoldTickPlacement.NotOnHold;
        }

        /// <summary>Removes tick <paramref name="tickIndex"/> of a hold's usable ticks. One undo step.</summary>
        public static bool RemoveHoldTick(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int holdIndex, int tickIndex)
        {
            if (!tryUsableHold(hitObject, unitIndex, holdIndex, out var holds))
                return false;

            double[] ticks = HoldTicks.UsableTicks(holds[holdIndex]);

            if (tickIndex < 0 || tickIndex >= ticks.Length)
                return false;

            holds[holdIndex] = holds[holdIndex] with { Ticks = ticks.Where((_, i) => i != tickIndex).ToArray() };
            replaceUnitHolds(editorBeatmap, hitObject, unitIndex, holds);
            return true;
        }

        /// <summary>Drags a tick to <paramref name="time"/> (whole ms), clamped inside the tick window and clear of its neighbours.</summary>
        public static void SetHoldTickTime(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int holdIndex, int tickIndex, double time)
        {
            if (!tryUsableHold(hitObject, unitIndex, holdIndex, out var holds) || !double.IsFinite(time))
                return;

            var hold = holds[holdIndex];
            double[] ticks = HoldTicks.UsableTicks(hold);

            if (tickIndex < 0 || tickIndex >= ticks.Length)
                return;

            double lower = Math.Ceiling(HoldTicks.WindowStart(hold.StartTime));
            double upper = Math.Ceiling(HoldTicks.WindowEnd(hold.StartTime, hold.EndTime)) - 1;

            if (tickIndex > 0)
                lower = Math.Max(lower, ticks[tickIndex - 1] + HoldTicks.MIN_GAP_MS);

            if (tickIndex < ticks.Length - 1)
                upper = Math.Min(upper, ticks[tickIndex + 1] - HoldTicks.MIN_GAP_MS);

            if (upper < lower)
                return;

            ticks[tickIndex] = Math.Clamp(Math.Round(time), lower, upper);
            holds[holdIndex] = hold with { Ticks = ticks };
            replaceUnitHolds(editorBeatmap, hitObject, unitIndex, holds);
        }

        /// <summary>A writable copy of the word's holds, when <paramref name="holdIndex"/> names a usable one.</summary>
        private static bool tryUsableHold(TypeBeatHitObject hitObject, int unitIndex, int holdIndex, out WordHold[] holds)
        {
            holds = Array.Empty<WordHold>();
            var units = hitObject.Line.Units;

            if (unitIndex < 0 || unitIndex >= units.Count)
                return false;

            var unit = units[unitIndex];

            if (holdIndex < 0 || holdIndex >= unit.Objects.Holds.Count || !HeldWord.UsableHolds(unit).Contains(unit.Objects.Holds[holdIndex]))
                return false;

            holds = unit.Objects.Holds.ToArray();
            return true;
        }

        private static void moveHoldEdge(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, int holdIndex, double newTime, bool moveStart)
        {
            var line = hitObject.Line;

            if (unitIndex < 0 || unitIndex >= line.Units.Count)
                return;

            var unit = line.Units[unitIndex];
            var holds = unit.Objects.Holds.ToArray();

            if (holdIndex < 0 || holdIndex >= holds.Length)
                return;

            var hold = holds[holdIndex];

            if (moveStart && hold.Char == 0)
                return;

            if (HoldPlacement.ClampEdge(unit, holdIndex, moveStart, newTime) is not double clamped)
                return;

            newTime = clamped;
            holds[holdIndex] = HoldPlacement.Respanned(hold, moveStart ? newTime : hold.StartTime, moveStart ? hold.EndTime : newTime);

            if (!allUsable(unit, holds))
                return;

            replaceUnitHolds(editorBeatmap, hitObject, unitIndex, holds);
        }

        /// <summary>The word alone as a one-word literate line with no holds, so cell index is char index.</summary>
        internal static TypingLine FlattenedWithoutHolds(TimedUnit unit)
            => TypingLine.FromLyricLine(new LyricLine
            {
                RawText = unit.Text,
                StartTime = unit.StartTime,
                EndTime = unit.EndTime,
                SingEndTime = unit.EndTime,
                Units = new[] { unit.WithObjects(unit.Objects with { Holds = Array.Empty<WordHold>() }) },
            }, literate: true);

        private static bool allUsable(TimedUnit unit, IReadOnlyList<WordHold> holds)
            => HeldWord.UsableHolds(unit.WithObjects(unit.Objects with { Holds = holds })).Count == holds.Count;

        /// <summary>Writes one word's holds back, stamping it Explicit as <see cref="replaceUnitPauses"/> does. One undo step.</summary>
        private static void replaceUnitHolds(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex, IReadOnlyList<WordHold> holds)
        {
            var line = hitObject.Line;
            var unit = line.Units[unitIndex];

            if (unit.Objects.Holds.SequenceEqual(holds))
                return;

            var units = line.Units.ToArray();

            units[unitIndex] = new TimedUnit
            {
                Objects = unit.Objects with { Holds = holds.ToArray() },
                Text = unit.Text,
                Original = unit.Original,
                OriginalSplits = unit.OriginalSplits,
                StartTime = unit.StartTime,
                EndTime = unit.EndTime,
                Source = TimingSource.Explicit,
                Confidence = 1,
                SyllableBoundaries = unit.SyllableBoundaries,
                SyllableSplits = unit.SyllableSplits,
                Pauses = unit.Pauses,
            };

            commitUnits(editorBeatmap, hitObject, units);
        }

        #endregion

        /// <summary>
        /// The INDEX IN THE TOKEN of its <paramref name="cellIndex"/>-th typeable cell: "the third
        /// character" of "well-known" is 'l', not '-' or 'k', which is what a
        /// <see cref="WordPause.SplitChar"/> has to name. Falls back to the token's length for an index
        /// past the last cell, which every caller then rejects.
        /// </summary>
        private static int rawIndexOfCell(string token, int cellIndex)
        {
            int seen = 0;

            for (int i = 0; i < token.Length; i++)
            {
                if (!Typeability.IsCell(token[i]))
                    continue;

                if (seen == cellIndex)
                    return i;

                seen++;
            }

            return token.Length;
        }

        #endregion

        #region Timing copy/paste (see LyricTimingClipboard for the payload semantics)

        /// <summary>
        /// Snapshots the given lines' INTERNAL timing (unit spans + sung end, as offsets from each
        /// line's start) in the given order. Pair with <see cref="PasteLineTimings"/>.
        ///
        /// <para>A word's SUB-WORD timing travels with its span: its subdivision boundaries (as
        /// line-relative offsets, exactly like the span), its authored char split and its authored
        /// rests, plus the source word's character COUNT, which is what
        /// <see cref="PasteLineTimings"/> gates the two char-indexed ones on. A word carrying none of
        /// that writes none of the sub-word fields.</para>
        ///
        /// <para>Since backlog 339 the payload also carries the TEXT (each word's
        /// <see cref="TimedUnit.Text"/>, stamped <see cref="LyricTimingClipboard.TEXT_VERSION"/>) and
        /// the line facts a text paste takes from its source (seal grace, the Estimated flag, the
        /// granularity), which is what lets <see cref="PasteLine"/> put the line down as is. The
        /// timing-only paste reads none of it.</para>
        /// </summary>
        public static LyricTimingClipboard.LineTimingsPayload CopyLineTimings(IEnumerable<TypeBeatHitObject> lines)
        {
            var payload = new LyricTimingClipboard.LineTimingsPayload { Version = LyricTimingClipboard.TEXT_VERSION };

            foreach (var hitObject in lines)
            {
                var line = hitObject.Line;
                var entry = new LyricTimingClipboard.LineTimings
                {
                    SingEndOffset = line.SingEndTime - line.StartTime,
                    SealGraceMs = line.SealGraceMs,
                    Estimated = line.Estimated,
                    Granularity = hitObject.Granularity,
                    // The caption travels whole: a line with unromanised words has one even when it
                    // stored none of its own, so the pasted line still spells them out.
                    Original = OriginalCaption(line),
                    Backing = line.BackingVocals.Count == 0
                        ? null
                        : line.BackingVocals.Select(w => new LyricTimingClipboard.BackingSpan
                        {
                            Text = w.Text,
                            Start = w.StartTime - line.StartTime,
                            End = w.EndTime - line.StartTime,
                            Anchor = w.Anchor,
                            Joined = w.Joined,
                        }).ToList(),
                };

                foreach (var unit in line.Units)
                {
                    entry.Units.Add(new LyricTimingClipboard.UnitSpan
                    {
                        Start = unit.StartTime - line.StartTime,
                        End = unit.EndTime - line.StartTime,
                        Chars = unit.Text.Length,
                        Text = unit.Text,
                        Original = unit.Original, OriginalSplits = unit.OriginalSplits.Count == 0 ? null : unit.OriginalSplits,
                        Holds = LyricTimingClipboard.SpanHolds(unit, line.StartTime),
                        Boundaries = unit.SyllableBoundaries.Count == 0
                            ? null
                            : unit.SyllableBoundaries.Select(b => b - line.StartTime).ToList(),
                        Splits = unit.SyllableSplits.Count == 0 ? null : unit.SyllableSplits.ToList(),
                        Rests = unit.Pauses.Count == 0
                            ? null
                            : unit.Pauses.Select(p => new LyricTimingClipboard.RestSpan
                            {
                                Start = p.StartTime - line.StartTime,
                                End = p.EndTime - line.StartTime,
                                SplitChar = p.SplitChar,
                            }).ToList(),
                    });
                }

                payload.Lines.Add(entry);
            }

            return payload;
        }

        /// <summary>
        /// Applies copied line timings onto <paramref name="targets"/> (in order), REBASED to each
        /// target's own start; line boundaries never move, so nothing cascades through the
        /// shared-boundary chain. One copied line broadcasts to every target (chorus line repeated
        /// N times); multiple copied lines zip positionally (extra targets are left untouched).
        ///
        /// Timings are pasted regardless of whether the words match ("if the words are different,
        /// overwrite"): with equal word counts each word takes the source word's span; with more
        /// target words than source spans, the leftovers are interpolated across the remaining
        /// sung window; with fewer, surplus spans are dropped. Everything is clamped monotonically
        /// into the target's window (the LAST line's grows with its words up to the song's end, as in
        /// <see cref="PasteLine"/>), pasted words become Explicit hand timing, and the whole paste
        /// is a single undo step.
        ///
        /// <para>SUB-WORD TIMING TRAVELS, and this is the policy for the shapes that do not line up.
        /// A word's sub-word timing is three things: its subdivision BOUNDARIES (times), its authored
        /// SPLIT (char indices naming which characters those boundaries fall between) and its
        /// authored RESTS (a time span plus a char index each).</para>
        ///
        /// <list type="bullet">
        /// <item>A positionally MAPPED word takes the source word's boundaries, at the same offsets
        /// inside the pasted span that they sat at inside the source span, and then whatever
        /// <see cref="clampBoundaries"/> leaves of them once the span is clamped into the target's
        /// window. It never keeps its OWN: the span it had them under has just been overwritten, and
        /// a boundary that stayed at its old absolute time while the word moved is the defect this
        /// policy exists to fix.</item>
        /// <item>A LEFTOVER word (more target words than the pattern has spans, so its span is
        /// synthesized by interpolation) gets no sub-word timing at all. There is no source word to
        /// take any from, and a synthesized span has no rhythm to claim.</item>
        /// <item>A SURPLUS source span (more spans than target words) is dropped whole, its sub-word
        /// timing with it.</item>
        /// <item>CHAR COUNT MISMATCH: the two char-indexed halves travel only when the source word
        /// and the target word have the same character count, since the payload carries no text and
        /// an index means nothing against a different spelling. On a mismatch the split falls back to
        /// DERIVED (<see cref="SyllableSegments.SplitsFor(TimedUnit)"/> cuts the target word into as
        /// many segments as it now has boundaries, so a cut can never point past its end) and the
        /// rests are dropped, since a rest has no derived form. The boundaries still travel: they are
        /// pure times and need no agreement with a spelling.</item>
        /// </list>
        ///
        /// <para>The split and the rests are then re-validated against the target word even when the
        /// counts did match (<see cref="SyllableSegments.IsAuthoredValid"/> for the split,
        /// <see cref="PausedWord.UsableRests"/> for the rests), because the clamp into the target's
        /// window can drop a boundary and leave a matching-length split naming the wrong segment.</para>
        /// </summary>
        public static void PasteLineTimings(EditorBeatmap editorBeatmap, IReadOnlyList<TypeBeatHitObject> targets, LyricTimingClipboard.LineTimingsPayload payload)
        {
            if (targets.Count == 0 || payload.Lines.Count == 0)
                return;

            var ordered = orderedLines(editorBeatmap);
            bool broadcast = payload.Lines.Count == 1;
            int pairCount = broadcast ? targets.Count : Math.Min(targets.Count, payload.Lines.Count);

            editorBeatmap.BeginChange();

            for (int t = 0; t < pairCount; t++)
            {
                var target = targets[t];

                if (!editorBeatmap.HitObjects.Contains(target))
                    continue;

                var source = payload.Lines[broadcast ? 0 : t];

                // A line whose words all wait for their romanisation has no timing to lay down.
                if (source.Units.Count == 0)
                    continue;

                var line = target.Line;

                // Sung end rebased into the target's window, which for the LAST line reaches to the song's end.
                bool isLast = ordered.Count > 0 && ordered[^1] == target;
                double wall = isLast ? lastLineCap(editorBeatmap, line) : line.EndTime;
                double singEnd = Math.Clamp(line.StartTime + source.SingEndOffset, Math.Min(line.StartTime + MIN_SPAN_MS, wall), wall);

                int n = line.Units.Count;
                int mapped = Math.Min(n, source.Units.Count);
                var units = new TimedUnit[n];

                for (int i = 0; i < mapped; i++)
                    units[i] = pasteUnit(line.Units[i], source.Units[i], line.StartTime);

                // More words than the source pattern has spans: spread the leftovers across the
                // remaining sung window (the same surface interpolation lives on) so the line
                // stays fully timed. They are synthesized, so they stay Interpolated. Each gets
                // at least MIN_WORD_SPAN_MS where the window allows, so none degenerates to zero width.
                if (mapped < n)
                {
                    double from = mapped > 0 ? units[mapped - 1].EndTime : line.StartTime;
                    int remaining = n - mapped;
                    double to = Math.Min(wall, Math.Max(singEnd, from + MIN_WORD_SPAN_MS * remaining));

                    for (int i = 0; i < remaining; i++)
                    {
                        double s = from + (to - from) * i / remaining;
                        double e = from + (to - from) * (i + 1) / remaining;

                        // No source word, so no sub-word timing: an interpolated span carries none
                        // of its own (see the policy in the remarks). Passing a bare span keeps that
                        // deterministic rather than leaving whatever the clamp happened to spare of
                        // the word's old dividers.
                        units[mapped + i] = pasteUnit(line.Units[mapped + i],
                            new LyricTimingClipboard.UnitSpan { Start = s - line.StartTime, End = e - line.StartTime },
                            line.StartTime, TimingSource.Interpolated, 0.5);
                    }
                }

                var pasted = clampUnits(units, line.StartTime, wall);
                double end = line.EndTime;

                // The typeable window of the last line is reload-derived as min(song_end, singEnd + tail): the same
                // clamp SetSingEnd uses, or the saved map would reopen differently. It never gets shorter than that.
                if (isLast)
                {
                    singEnd = pasted.Count > 0 ? Math.Max(singEnd, pasted[^1].EndTime) : singEnd;
                    end = Math.Max(Math.Clamp(end, singEnd, singEnd + LAST_LINE_TAIL_MS), lastLineEnd(line, singEnd, wall, line.BackingVocals));
                }

                setLine(editorBeatmap, target, new LyricLine
                {
                    RawText = line.RawText,
                    StartTime = line.StartTime,
                    EndTime = end,
                    SingEndTime = singEnd,
                    Units = pasted,
                    SealGraceMs = line.SealGraceMs,
                    Estimated = false, // pasted hand timing is acoustic evidence, same as a drag.
                    Original = line.Original,
                    UnromanisedWords = line.UnromanisedWords,
                    BackingVocals = BackingVocals.Fit(line.BackingVocals, line.StartTime, end),
                });
            }

            // Not promoteToWordGranularity: a paste that brings subdivisions in has to reach
            // Syllable, and one that overwrites the map's last subdivided word with an undivided
            // pattern has to fall back to Word. keepAuthoredWords floors it there, so an authored
            // map can never be demoted to Line and have the encoder drop its words[].
            syncGranularity(editorBeatmap, keepAuthoredWords: true);
            editorBeatmap.EndChange();
        }

        /// <summary>
        /// One pasted word: the TARGET word's text and the SOURCE span's timing, sub-word timing
        /// included, per the policy in <see cref="PasteLineTimings"/>'s remarks. Offsets in
        /// <paramref name="span"/> are relative to <paramref name="lineStart"/>.
        ///
        /// <para><paramref name="spellingTravels"/> is the TEXT paste (<see cref="PasteLine"/>): the
        /// word IS the source word, so the char-count gate has nothing to protect and the source's
        /// split and rests are taken as authored (still re-validated, since the clamp can cost a
        /// boundary).</para>
        /// </summary>
        private static TimedUnit pasteUnit(TimedUnit target, LyricTimingClipboard.UnitSpan span, double lineStart,
                                           TimingSource source = TimingSource.Explicit, double confidence = 1, bool spellingTravels = false)
        {
            double start = lineStart + span.Start;
            double end = lineStart + span.End;

            // The subdivision rhythm rides with the span it was authored inside: rebased onto the
            // target line's start exactly as the span itself is, so a boundary sits the same distance
            // into the pasted word that it sat into the source word. clampBoundaries then drops any
            // the span cannot hold, which is the same rule a dragged word gets from retime.
            var boundaries = clampBoundaries(
                span.Boundaries == null ? Array.Empty<double>() : span.Boundaries.Select(b => lineStart + b).ToArray(),
                start, end);

            // The gate on the two CHAR-INDEXED halves. The payload carries no text, only a length, so
            // equal lengths is the most it can know about the cut landing on the same character.
            bool sameShape = spellingTravels || span.Chars == target.Text.Length;

            var splits = sameShape && span.Splits != null
                         && SyllableSegments.IsAuthoredValid(target.Text, boundaries.Count + 1, span.Splits)
                ? (IReadOnlyList<int>)span.Splits.ToArray()
                : Array.Empty<int>();

            // A rest has no derived form, so a mismatch drops it outright. UsableRests is the same
            // total validator every other rest writer goes through: it drops one the pasted span or
            // the target word's own spelling cannot hold, and keeps the survivors in order.
            // Holds on the same letters of the same word travel with the rests. Any other held target keeps its own holds.
            bool holdsTravel = IsSameWord(span, target) && span.Holds != null && span.Holds.Select(h => h.Char).SequenceEqual(target.Objects.Holds.Select(h => h.Char));
            var rests = sameShape && span.Rests != null
                ? (IReadOnlyList<WordPause>)PausedWord.UsableRests(target.Text, start, end,
                    span.Rests.Select(r => new WordPause(lineStart + r.Start, lineStart + r.End, r.SplitChar)))
                : Array.Empty<WordPause>();

            var pasted = withRests(rests);

            // A held word may carry rests, but its holds win: rests that would silence one are not pasted.
            if (rests.Count > 0 && target.Objects.Holds.Count > 0)
            {
                var unrested = withRests(Array.Empty<WordPause>());

                if (HeldWord.UsableHolds(unrested).Except(HeldWord.UsableHolds(pasted)).Any())
                    return unrested;
            }

            return pasted;

            TimedUnit withRests(IReadOnlyList<WordPause> pauses) => new TimedUnit
            {
                Objects = holdsTravel ? LyricTimingClipboard.ObjectsOf(span, lineStart).ForOriginal(span.Original ?? span.Text, target.Original ?? target.Text) : target.Objects.Retimed(target.StartTime, target.EndTime, start, end),
                Text = target.Text,
                Original = target.Original, OriginalSplits = target.OriginalSplits,
                StartTime = start,
                EndTime = end,
                Source = source,
                Confidence = confidence,
                SyllableBoundaries = boundaries,
                SyllableSplits = splits,
                Pauses = pauses,
            };
        }

        /// <summary>
        /// The DEFAULT line paste (backlog 339): the copied line goes down AS IS, words and timing in
        /// one step. With a payload that carries its text (<see cref="LyricTimingClipboard.LineTimingsPayload.CarriesText"/>)
        /// every target line's words are REPLACED by the copied words, each taking the copied timing
        /// exactly (span, subdivision boundaries, split, rests) rebased onto the target's own start.
        /// Any other payload (one written before the text existed) falls through to
        /// <see cref="PasteLineTimings"/> unchanged, so an old clipboard still pastes as timings.
        ///
        /// <list type="bullet">
        /// <item>The target keeps its StartTime. An interior target keeps its EndTime too: the next
        /// line's start is the wall, so the boundary invariant holds and nothing cascades. A pattern
        /// longer than the window clamps monotonically into it, exactly as the timing paste clamps.</item>
        /// <item>The LAST line has no wall on its right (backlog 336): its words may run to the song's
        /// end and its EndTime then follows them (the sung end plus the tail it already carried).</item>
        /// <item>The char-count gate and the derived-split fallback of the timing paste do not apply:
        /// the spelling travels with the indices, so they always describe the word they land on.</item>
        /// <item>Seal grace and the Estimated flag are the SOURCE line's. So is the granularity, in the
        /// only form it can take per line: a source that was hand-timed (Word or Syllable) lands as
        /// Explicit hand timing, a LINE-granularity source lands interpolated, and the map's
        /// granularity is then re-synced from its units as every paste does.</item>
        /// <item>One copied line broadcasts to every target; several zip positionally (extra targets
        /// are left untouched). The whole paste is ONE undo step.</item>
        /// </list>
        /// </summary>
        public static void PasteLine(EditorBeatmap editorBeatmap, IReadOnlyList<TypeBeatHitObject> targets, LyricTimingClipboard.LineTimingsPayload payload)
        {
            if (!payload.CarriesText)
            {
                PasteLineTimings(editorBeatmap, targets, payload);
                return;
            }

            if (targets.Count == 0)
                return;

            bool broadcast = payload.Lines.Count == 1;
            int pairCount = broadcast ? targets.Count : Math.Min(targets.Count, payload.Lines.Count);

            editorBeatmap.BeginChange();

            for (int t = 0; t < pairCount; t++)
            {
                var source = payload.Lines[broadcast ? 0 : t];

                if (source.HasText && editorBeatmap.HitObjects.Contains(targets[t]))
                    replaceWithCopiedLine(editorBeatmap, targets[t], source);
            }

            syncGranularity(editorBeatmap, keepAuthoredWords: true);
            editorBeatmap.EndChange();
        }

        /// <summary>
        /// The line paste with NO target line selected (backlog 339): the copied line is inserted as a
        /// NEW line at <paramref name="time"/> (the playhead), by <see cref="AddLine"/>, and then takes
        /// the copied words and timing exactly as a <see cref="PasteLine"/> target would. One undo step.
        ///
        /// <para>Returns null, changing nothing, when the line carries no text or when
        /// <see cref="AddLine"/> refuses the time (an existing line starts within
        /// <see cref="MIN_SPAN_MS"/> of it).</para>
        /// </summary>
        public static TypeBeatHitObject? InsertCopiedLine(EditorBeatmap editorBeatmap, double time, LyricTimingClipboard.LineTimings source)
        {
            if (!source.HasText || !CanAddLineAt(editorBeatmap, time))
                return null;

            editorBeatmap.BeginChange();

            // A stand-in with the copied word COUNT, since that is all AddLine reads off the text (the
            // appended span); the copied words replace it straight away. The stand-in also keeps the
            // copied spelling away from AddLine's Normalize, which would strip a freestyle marker.
            var added = AddLine(editorBeatmap, time, string.Join(' ', Enumerable.Repeat("x", source.Units.Count)));

            if (added != null)
            {
                var handedOver = added.Line.BackingVocals;
                replaceWithCopiedLine(editorBeatmap, added, source);

                // The backing vocals AddLine took over from the line before stay beside the copied ones. A last line, whose
                // end follows its pasted words, reaches as far as they need within the tail it may have.
                if (handedOver.Count > 0)
                {
                    var line = added.Line;
                    double end = isLastLine(editorBeatmap, added)
                        ? Math.Max(line.EndTime, Math.Min(handedOver.Max(w => w.EndTime), line.SingEndTime + LAST_LINE_TAIL_MS))
                        : line.EndTime;

                    setLine(editorBeatmap, added, rebuild(line, end: end, backing: handedOver.Concat(line.BackingVocals).ToArray()));
                }

                syncGranularity(editorBeatmap, keepAuthoredWords: true);
            }

            editorBeatmap.EndChange();
            return added;
        }

        /// <summary>
        /// Where a copy of <paramref name="hitObject"/> goes to follow it: the least number of whole beats later that is past
        /// everything sung in the line, so that the copy's words sit on the beat as the line's own do. Without timing points
        /// it is where the singing ends. Null when the copy would not fit before the next line, or the song's end.
        /// </summary>
        public static double? TimeForCopyBehind(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject)
        {
            var line = hitObject.Line;

            if (line.Units.Count == 0)
                return null;

            double length = Math.Max(MIN_SPAN_MS, line.Units[^1].EndTime - line.StartTime);

            if (line.BackingVocals.Count > 0)
                length = Math.Max(length, line.BackingVocals.Max(w => w.EndTime) - line.StartTime);

            double time = line.StartTime + length;

            if (editorBeatmap.ControlPointInfo.TimingPoints.Count > 0)
            {
                double beat = editorBeatmap.ControlPointInfo.TimingPointAt(line.StartTime).BeatLength;

                // Times are saved in whole milliseconds, so words that end on the beat may end a hair behind it.
                time = line.StartTime + Math.Max(1, Math.Ceiling((length - 1) / beat)) * beat;
            }

            double wall = orderedLines(editorBeatmap).FirstOrDefault(o => o.Line.StartTime > line.StartTime)?.Line.StartTime ?? TrackLengthOf(editorBeatmap);

            return time + length <= wall + 1 ? time : null;
        }

        /// <summary>
        /// Whether <see cref="AddLine"/> would accept <paramref name="time"/>: no existing line starts
        /// within <see cref="MIN_SPAN_MS"/> of it.
        /// </summary>
        public static bool CanAddLineAt(EditorBeatmap editorBeatmap, double time) => CanAddLineAt(orderedLines(editorBeatmap), time);

        /// <summary><see cref="CanAddLineAt(EditorBeatmap, double)"/> in a map whose lines are <paramref name="lines"/>.</summary>
        public static bool CanAddLineAt(IEnumerable<TypeBeatHitObject> lines, double time) => !lines.Any(o => Math.Abs(o.Line.StartTime - Math.Max(0, time)) < MIN_SPAN_MS);

        /// <summary>
        /// One target of the text paste: its words become <paramref name="source"/>'s, timed as the
        /// source timed them relative to its start and rebased onto the target's. See
        /// <see cref="PasteLine"/> for the rules; the caller owns the transaction and the granularity sync.
        /// </summary>
        private static void replaceWithCopiedLine(EditorBeatmap editorBeatmap, TypeBeatHitObject target, LyricTimingClipboard.LineTimings source)
        {
            var line = target.Line;
            double start = line.StartTime;
            bool isLast = isLastLine(editorBeatmap, target);

            // The wall the words may run to: the next line's start, or for the last line the song's end.
            double wall = isLast ? lastLineCap(editorBeatmap, line) : line.EndTime;

            bool handTimed = source.Granularity != TimingGranularity.Line;

            var units = clampUnits(source.Units.Select(span => pasteUnit(new TimedUnit { Text = span.Text!, Original = span.Original, OriginalSplits = span.OriginalSplits ?? Array.Empty<OriginalLyricSplit>(), StartTime = start + span.Start, EndTime = start + span.End, Objects = LyricTimingClipboard.ObjectsOf(span, start) }, span, start,
                handTimed ? TimingSource.Explicit : TimingSource.Interpolated, handTimed ? 1 : 0.5, spellingTravels: true)).ToArray(), start, wall);

            // The copied line's BACKING VOCALS (backlog 445) come with it, rebased onto the target's start.
            var backing = source.Backing?.Select(b => new BackingVocal(BackingVocals.CleanText(b.Text), start + b.Start, start + b.End, b.Anchor, b.Joined)).ToArray() ?? Array.Empty<BackingVocal>();
            double singEnd, end;

            if (isLast)
            {
                // The end follows the pasted words (backlog 336): never short of the last word.
                singEnd = Math.Clamp(Math.Max(start + source.SingEndOffset, units[^1].EndTime), start + MIN_SPAN_MS, Math.Max(start + MIN_SPAN_MS, wall));
                end = lastLineEnd(line, singEnd, wall, backing);
            }
            else
            {
                // As the timing paste does: the sung end rebased into the window the target keeps.
                singEnd = Math.Clamp(start + source.SingEndOffset, Math.Min(start + MIN_SPAN_MS, line.EndTime), line.EndTime);
                end = line.EndTime;
            }

            setLine(editorBeatmap, target, new LyricLine
            {
                RawText = source.RawText!,
                StartTime = start,
                EndTime = end,
                SingEndTime = singEnd,
                Units = units,
                SealGraceMs = source.SealGraceMs ?? line.SealGraceMs,
                Estimated = source.Estimated ?? false,
                // The copied line's ORIGINAL (backlog 330) comes with its words; the target's own goes.
                Original = source.Original == source.RawText ? null : source.Original,
                BackingVocals = BackingVocals.Fit(backing, start, end),
            });
        }

        /// <summary>
        /// Snapshots the given word units (in ascending index order, gaps collapsed) as offsets from
        /// the FIRST selected unit's start. Pair with <see cref="PasteUnitTimings"/>.
        ///
        /// <para>Since backlog 343 each word travels WHOLE, as a line payload's words do
        /// (<see cref="CopyLineTimings"/>): its span, its TEXT (the existing
        /// <see cref="LyricTimingClipboard.UnitSpan.Text"/>, the author's form) and ORIGINAL (backlog
        /// 330, where it has one), its character count, and its sub-word timing (subdivision
        /// boundaries and rests as offsets from the same anchor, the authored split verbatim). The
        /// text is what lets a paste recognise the SAME word and carry that sub-word timing onto it;
        /// see <see cref="PasteUnitTimings"/> for the policy.</para>
        /// </summary>
        public static LyricTimingClipboard.UnitTimingsPayload? CopyUnitTimings(TypeBeatHitObject hitObject, IEnumerable<int> indices)
        {
            var line = hitObject.Line;
            var sorted = indices.Where(i => i >= 0 && i < line.Units.Count).Distinct().OrderBy(i => i).ToList();

            if (sorted.Count == 0)
                return null;

            double anchor = line.Units[sorted[0]].StartTime;
            var payload = new LyricTimingClipboard.UnitTimingsPayload();

            foreach (int i in sorted)

            {
                var unit = line.Units[i];

                payload.Units.Add(new LyricTimingClipboard.UnitSpan
                {
                    Start = unit.StartTime - anchor,
                    End = unit.EndTime - anchor,
                    Chars = unit.Text.Length,
                    Text = unit.Text,
                    Original = unit.Original, OriginalSplits = unit.OriginalSplits.Count == 0 ? null : unit.OriginalSplits,
                    Holds = LyricTimingClipboard.SpanHolds(unit, anchor),
                    Boundaries = unit.SyllableBoundaries.Count == 0 ? null : unit.SyllableBoundaries.Select(b => b - anchor).ToList(),
                    Splits = unit.SyllableSplits.Count == 0 ? null : unit.SyllableSplits.ToList(),
                    Rests = unit.Pauses.Count == 0
                        ? null
                        : unit.Pauses.Select(p => new LyricTimingClipboard.RestSpan
                        {
                            Start = p.StartTime - anchor,
                            End = p.EndTime - anchor,
                            SplitChar = p.SplitChar,
                        }).ToList(),
                });
            }


            return payload;
        }

        /// <summary>
        /// Whether a copied word and a target word are the SAME word (backlog 343): both spelled out
        /// and equal ignoring case. The one gate on a word paste's sub-word timing; a payload written
        /// before the text travelled has none and is never the same word.
        /// </summary>
        public static bool IsSameWord(LyricTimingClipboard.UnitSpan copied, TimedUnit target)
            => !string.IsNullOrEmpty(copied.Text) && string.Equals(copied.Text, target.Text, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// THE TIMING-ONLY WORD PASTE (Paste timings, Ctrl+Shift+V by default): the copied run re-times
        /// the SELECTED word of <paramref name="hitObject"/> and those after it
        /// (<see cref="PasteUnitTimings"/>). With no word selected (or an index that names none) it is
        /// refused, never landing on word zero, which is the defect 343 replaced.
        ///
        /// <para>The two word pastes are two gestures. Until this split one keystroke did either, by
        /// whether a word was selected, and a word stays selected after it is copied, so pasting it back
        /// into its own line re-timed the copied word onto its own timing and visibly did nothing.
        /// Inserting is now always <see cref="PasteWordsAtTime"/> (Paste, Ctrl+V).</para>
        /// </summary>
        public static WordPasteResult RetimeWords(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int selectedIndex, LyricTimingClipboard.UnitTimingsPayload payload)
        {
            int n = hitObject.Line.Units.Count;

            if (selectedIndex < 0 || selectedIndex >= n)
                return new WordPasteResult(WordPasteOutcome.NoWordSelected);

            return PasteUnitTimings(editorBeatmap, hitObject, selectedIndex, payload)
                ? new WordPasteResult(WordPasteOutcome.Retimed, selectedIndex, Math.Min(payload.Units.Count, n - selectedIndex))
                : new WordPasteResult(WordPasteOutcome.RetimeNoRoom);
        }

        /// <summary>
        /// THE WORD PASTE (Paste, Ctrl+V by default; backlog 344), whatever is selected: the copied words are INSERTED into the
        /// line as new words at <paramref name="time"/> (the playhead). Each carries everything the
        /// copy took (<see cref="CopyUnitTimings"/>): its text (added to <see cref="LyricLine.RawText"/>
        /// at the matching position), its span, its subdivision boundaries, its authored split, its
        /// rests and its ORIGINAL (backlog 330), all through the same validating path the line paste's
        /// text arm uses (<see cref="pasteUnit"/> with the spelling travelling). One undo step.
        ///
        /// <para>PLACEMENT. No existing word moves (the rule 340 set for the line box and 343 for the
        /// word paste). Every word that STARTS at or before the playhead stays in front of the run.
        /// The run begins at the playhead, or, when the playhead is inside a word, at that word's END:
        /// a word is never split, and the mapper's evident intent (the copied word goes HERE) is
        /// honoured just after rather than refused. It may use the room up to the next word's start,
        /// or at the tail of the line up to <see cref="unitCeiling"/> (the line's end, and for the LAST
        /// line the song's end, so there the line grows with it, backlog 336).</para>
        ///
        /// <para>FIT. A run longer than its room is SCALED about its start by room / length, with
        /// length the LARGEST copied end (343's rule and 343's exact arithmetic, multiply before
        /// dividing); one that fits lands at its own size. The refusal threshold is
        /// <see cref="MIN_WORD_SPAN_MS"/> of room PER copied word: that is what keeps the scale from
        /// reaching the degenerate extreme (a 1200 ms word squeezed into a 50 ms gap is still
        /// accepted, 5 is the floor), and below it the paste is refused rather than moving a
        /// neighbour to make room.</para>
        ///
        /// <para>REFUSALS change nothing and open no undo step: a LINE-granularity map (it persists no
        /// word timing, so an inserted word would be re-interpolated away on reload), a payload
        /// without text (copied by a build before 343: there is nothing to insert), a playhead
        /// outside the line's window, and no room. A line whose tokens and words are out of step is
        /// refused as no room, as <see cref="AddWord"/> refuses it.</para>
        ///
        /// <para>The line's own ORIGINAL caption is left as it is, as every other word edit leaves it
        /// (<see cref="AddWord"/>, <see cref="RemoveWord"/>): it is the author's text in the song's own
        /// spelling and spacing, which no word edit can rebuild faithfully, while each inserted word
        /// keeps its own original. An unromanised word keeps its place relative to the run: it goes
        /// behind the run when it sits behind the run's start.</para>
        /// </summary>
        public static WordPasteResult PasteWordsAtTime(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, double time, LyricTimingClipboard.UnitTimingsPayload payload)
        {
            if (wordPasteRefusal(hitObject, payload) is WordPasteResult refused)
                return refused;

            return time < hitObject.Line.StartTime || time > hitObject.Line.EndTime
                ? new WordPasteResult(WordPasteOutcome.OutsideLine)
                : insertWords(editorBeatmap, hitObject, time, payload);
        }

        /// <summary>
        /// The word paste anywhere in the song: <see cref="PasteWordsAtTime"/> into <paramref name="hitObject"/>, except past
        /// either end of the map, where no line is, and the map grows to take the words whichever line is active.
        ///
        /// <para>Past the last line they join it while the silence between is short of a break
        /// (<see cref="InstrumentalGaps.MIN_GAP_MS"/>), and its end follows them. Further out they are a line of their own: a
        /// silence inside a line can not be skipped by the player and counts as playing time, one between two lines can and
        /// does not. Before the first line they are always a line of their own, since joining it would move its start, which
        /// is the mapper's to set (<see cref="SetLineStart"/>).</para>
        ///
        /// <para>A run longer than its room (up to the first line, or to the song's end) is scaled into it, and refused under
        /// <see cref="MIN_WORD_SPAN_MS"/> per word, as inside a line. One undo step.</para>
        /// </summary>
        /// <returns>The result, and the line it is about: the one the words are in when they landed.</returns>
        public static (WordPasteResult Result, TypeBeatHitObject Line) PasteWordsAnywhere(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, double time,
                                                                                          LyricTimingClipboard.UnitTimingsPayload payload)
        {
            var ordered = orderedLines(editorBeatmap);
            var last = ordered[^1];

            bool beforeFirst = time < ordered[0].Line.StartTime;

            if (!beforeFirst && time <= last.Line.EndTime)
                return (PasteWordsAtTime(editorBeatmap, hitObject, time, payload), hitObject);

            if (wordPasteRefusal(last, payload) is WordPasteResult refused)
                return (refused, hitObject);

            if (!beforeFirst && time - last.Line.SingEndTime < InstrumentalGaps.MIN_GAP_MS)
                return (insertWords(editorBeatmap, last, time, payload), last);

            double room = (beforeFirst ? ordered[0].Line.StartTime : TrackLengthOf(editorBeatmap)) - time;

            if (room >= MIN_WORD_SPAN_MS * payload.Units.Count)
            {
                var units = fitInto(payload.Units, room);

                var line = new LyricTimingClipboard.LineTimings
                {
                    Units = units,
                    SingEndOffset = units.Max(u => u.End),
                    Granularity = last.Granularity,
                };

                if (InsertCopiedLine(editorBeatmap, time, line) is TypeBeatHitObject added)
                    return (new WordPasteResult(WordPasteOutcome.Inserted, 0, units.Count), added);
            }

            return (new WordPasteResult(WordPasteOutcome.InsertNoRoom), hitObject);
        }

        /// <summary>Why a word paste can not go into <paramref name="hitObject"/> wherever it is aimed, or null when it can.</summary>
        private static WordPasteResult? wordPasteRefusal(TypeBeatHitObject hitObject, LyricTimingClipboard.UnitTimingsPayload payload)
        {
            if (hitObject.Granularity == TimingGranularity.Line)
                return new WordPasteResult(WordPasteOutcome.LineGranularity);

            if (payload.Units.Count == 0 || payload.Units.Any(u => string.IsNullOrEmpty(u.Text) || u.Text.Contains(' ')))
                return new WordPasteResult(WordPasteOutcome.NoText);

            return null;
        }

        /// <summary>
        /// A copied run as it is when it fits in <paramref name="room"/>, else scaled about its start to end there.
        /// </summary>
        private static List<LyricTimingClipboard.UnitSpan> fitInto(List<LyricTimingClipboard.UnitSpan> run, double room)
        {
            double length = run.Max(s => s.End);

            if (length <= room)
                return run;

            // Multiply before dividing, so a whole-millisecond fit lands on whole milliseconds.
            double fit(double offset) => offset * room / length;

            return run.Select(span => new LyricTimingClipboard.UnitSpan
            {
                Start = fit(span.Start),
                End = fit(span.End),
                Chars = span.Chars,
                Text = span.Text,
                Original = span.Original,
                OriginalSplits = span.OriginalSplits,
                Boundaries = span.Boundaries?.Select(fit).ToList(),
                Splits = span.Splits,
                Rests = span.Rests?.Select(r => new LyricTimingClipboard.RestSpan { Start = fit(r.Start), End = fit(r.End), SplitChar = r.SplitChar }).ToList(),
                Holds = span.Holds?.Select(h => new LyricTimingClipboard.HoldSpan { Char = h.Char, Start = fit(h.Start), End = fit(h.End), Ticks = h.Ticks?.Select(fit).ToList(), OriginalChar = h.OriginalChar }).ToList(),
            }).ToList();
        }

        /// <summary><see cref="PasteWordsAtTime"/>'s insertion, for a paste nothing refuses outright. <paramref name="time"/> may be past the end of the last line.</summary>
        private static WordPasteResult insertWords(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, double time, LyricTimingClipboard.UnitTimingsPayload payload)
        {
            var line = hitObject.Line;
            int n = line.Units.Count;
            string[] tokens = line.RawText.Split(' ');

            if (n == 0 || tokens.Length != n)
                return new WordPasteResult(WordPasteOutcome.InsertNoRoom);

            // Every word starting at or before the playhead stays in front; the run starts at the
            // playhead, or at the end of the word the playhead is inside.
            int insertAt = 0;

            while (insertAt < n && line.Units[insertAt].StartTime <= time)
                insertAt++;

            double from = insertAt > 0 ? Math.Max(time, line.Units[insertAt - 1].EndTime) : time;
            double wall = insertAt < n ? line.Units[insertAt].StartTime : unitCeiling(editorBeatmap, hitObject, n - 1);
            double room = wall - from;
            int count = payload.Units.Count;

            if (room < MIN_WORD_SPAN_MS * count)
                return new WordPasteResult(WordPasteOutcome.InsertNoRoom);

            var run = fitInto(payload.Units, room);
            var units = line.Units.ToList();
            var newTokens = tokens.ToList();

            for (int k = 0; k < count; k++)
            {
                var span = run[k];

                units.Insert(insertAt + k, pasteUnit(new TimedUnit { Text = span.Text!, Original = span.Original == span.Text ? null : span.Original, OriginalSplits = span.OriginalSplits ?? Array.Empty<OriginalLyricSplit>(), StartTime = from + span.Start, EndTime = from + span.End, Objects = LyricTimingClipboard.ObjectsOf(span, from) },
                    span, from, spellingTravels: true));

                newTokens.Insert(insertAt + k, span.Text!);
            }

            double previousLastEnd = lastUnitEnd(line);

            // The run already fits, so the clamp moves nothing; it only guards the order. The LAST
            // line's run may sit past its current EndTime (the sync below then moves EndTime out).
            double windowEnd = Math.Max(line.EndTime, units[^1].EndTime);

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, new LyricLine
            {
                RawText = string.Join(' ', newTokens),
                StartTime = line.StartTime,
                EndTime = line.EndTime,
                SingEndTime = line.SingEndTime,
                Units = clampUnits(units, line.StartTime, windowEnd),
                SealGraceMs = line.SealGraceMs,
                Estimated = false, // pasted hand timing is acoustic evidence, as the word paste's is.
                Original = line.Original,
                UnromanisedWords = line.UnromanisedWords
                                       .Select(w => w.Position > insertAt || (w.Position == insertAt && w.StartTime >= from) ? w with { Position = w.Position + count } : w)
                                       .ToArray(),
                BackingVocals = line.BackingVocals,
            });
            // A pasted subdivision has to reach Syllable, as the word paste's does.
            syncGranularity(editorBeatmap, keepAuthoredWords: true);
            // A run at the tail gives the line a new last word, so its sung end follows.
            syncSingEndToLastUnit(editorBeatmap, hitObject, previousLastEnd);
            editorBeatmap.EndChange();

            return new WordPasteResult(WordPasteOutcome.Inserted, insertAt, count);
        }

        /// <summary>
        /// Applies a copied word run to consecutive words starting at <paramref name="anchorIndex"/>,
        /// anchored at that word's CURRENT start (the phrase stays where it sits; its internal rhythm
        /// is overwritten). Spans past the end of the line's word list are dropped. Single undo step.
        /// Returns false, changing nothing, when there is nothing to paste or no room to paste into.
        ///
        /// <para>THE SAME WORD TAKES ITS SUB-WORD TIMING (backlog 343). A target word spelled like the
        /// copied word (<see cref="IsSameWord"/>) takes the source's subdivision boundaries, authored
        /// split, rests and holds (when on the same letters), rebased onto the anchor and validated through the same path the line
        /// paste's text arm uses (<see cref="pasteUnit"/> with the spelling travelling): the split
        /// is re-checked against the boundaries that survive, the rests through
        /// <see cref="PausedWord.UsableRests"/>. The word keeps its own text and original.</para>
        ///
        /// <para>A DIFFERENT WORD keeps the conservative rule: its own boundaries, re-clamped into
        /// the pasted span, and its own split, dropped to derived only when the clamp cost it a
        /// boundary. The anchor is wherever the mapper points, so a split copied off "apple" landing
        /// on "pie" would cut it somewhere meaningless; that reasoning is sound for a different word
        /// and was wrong only for the same one. A payload written before the text travelled pastes
        /// every word this way.</para>
        ///
        /// <para>THE RUN IS FITTED INTO THE ROOM IT HAS, and no neighbour moves (backlog 343, the
        /// rule 340 set for the line box). The room runs from the anchor to the start of the first
        /// UNTOUCHED word after the run, or for a run reaching the line's last word to
        /// <see cref="unitCeiling"/> (the line's end, and for the LAST line the song's end, so there
        /// the line grows, backlog 336). A pattern longer than the room is SCALED by room / length
        /// about the anchor, every span, boundary, rest and hold with it, so its rhythm survives in
        /// proportion; one that fits lands at its own size. Laying it down full length pushed the
        /// next word to zero width, which is the crush this replaced.</para>
        /// </summary>
        public static bool PasteUnitTimings(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int anchorIndex, LyricTimingClipboard.UnitTimingsPayload payload)
        {
            var line = hitObject.Line;

            if (anchorIndex < 0 || anchorIndex >= line.Units.Count || payload.Units.Count == 0)
                return false;

            int count = Math.Min(payload.Units.Count, line.Units.Count - anchorIndex);
            double anchor = line.Units[anchorIndex].StartTime;
            double room = unitCeiling(editorBeatmap, hitObject, anchorIndex + count - 1) - anchor;

            // No room to land in (the next word starts right at the anchor): nowhere to put it.
            if (room < MIN_WORD_SPAN_MS * count)
                return false;

            var run = fitInto(payload.Units.Take(count).ToList(), room);
            var units = line.Units.ToArray();

            for (int k = 0; k < count; k++)
            {
                var span = run[k];
                var target = units[anchorIndex + k];

                units[anchorIndex + k] = IsSameWord(span, target)
                    ? pasteUnit(target, span, anchor, spellingTravels: true)
                    : retime(target, anchor + span.Start, anchor + span.End, TimingSource.Explicit, 1);
            }

            double previousLastEnd = lastUnitEnd(line);

            // The run already fits, so the clamp moves nothing after it; it only guards the order.
            // The LAST line's wall is the song's end (its EndTime then follows the last word below).
            double wall = isLastLine(editorBeatmap, hitObject) ? lastLineCap(editorBeatmap, line) : line.EndTime;

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, new LyricLine
            {
                RawText = line.RawText,
                StartTime = line.StartTime,
                EndTime = line.EndTime,
                SingEndTime = line.SingEndTime,
                Units = clampUnits(units, line.StartTime, wall),
                SealGraceMs = line.SealGraceMs,
                Estimated = false,
                Original = line.Original,
                UnromanisedWords = line.UnromanisedWords,
                BackingVocals = line.BackingVocals,
            });

            promoteToWordGranularity(editorBeatmap);
            // A pasted subdivision has to reach Syllable (and one pasted over the map's last
            // subdivided word with an undivided pattern falls back to Word), as the line paste does.

            syncGranularity(editorBeatmap, keepAuthoredWords: true);
            // A pasted run that reaches the last word overwrites its end, so the sung end follows.
            syncSingEndToLastUnit(editorBeatmap, hitObject, previousLastEnd);
            editorBeatmap.EndChange();
            return true;
        }

        private static LyricTimingClipboard.UnitSpan copyTiming(TimedUnit unit, double origin) => new LyricTimingClipboard.UnitSpan
        {
            Start = unit.StartTime - origin,
            End = unit.EndTime - origin,
            Chars = unit.Text.Length,
            Text = unit.Text,
            Boundaries = unit.SyllableBoundaries.Select(time => time - origin).ToList(),
            Splits = unit.SyllableSplits.ToList(),
            Rests = unit.Pauses.Select(pause => new LyricTimingClipboard.RestSpan
            {
                Start = pause.StartTime - origin,
                End = pause.EndTime - origin,
                SplitChar = pause.SplitChar,
            }).ToList(),
        };

        private static TimedUnit pasteTiming(TimedUnit target, LyricTimingClipboard.UnitSpan source, double origin)
        {
            // Null means an older span-only clipboard payload. An empty list in a new payload
            // instead means the source had no such shape, so it clears the target's old shape.
            var boundaries = source.Boundaries == null
                ? target.SyllableBoundaries
                : clampBoundaries(source.Boundaries.Select(offset => origin + offset).ToArray(), target.StartTime, target.EndTime);

            IReadOnlyList<int> splits = source.Boundaries == null
                ? target.SyllableSplits
                : source.Text == target.Text && source.Splits != null
                  && SyllableSegments.IsAuthoredValid(target.Text, boundaries.Count + 1, source.Splits)
                    ? source.Splits.ToArray()
                    : Array.Empty<int>();

            IReadOnlyList<WordPause> pauses = source.Rests == null
                ? target.Pauses
                : pastedPauses(target, source, origin);

            return new TimedUnit
            {
                Text = target.Text,
                StartTime = target.StartTime,
                EndTime = target.EndTime,
                Source = target.Source,
                Confidence = target.Confidence,
                SyllableBoundaries = boundaries,
                SyllableSplits = splits,
                Pauses = pauses,
            };
        }

        private static IReadOnlyList<WordPause> pastedPauses(TimedUnit target, LyricTimingClipboard.UnitSpan source, double origin)
        {
            var pauses = new List<WordPause>();
            int previousCells = 0;

            foreach (var copied in source.Rests!)
            {
                int cut = source.Text == target.Text
                    ? copied.SplitChar
                    : mapPauseCut(source.Text, copied.SplitChar, target.Text, previousCells);

                if (cut <= 0)
                    continue;

                previousCells = Typeability.TypeableCount(target.Text.Substring(0, cut));
                pauses.Add(new WordPause(origin + copied.Start, origin + copied.End, cut));
            }

            return PausedWord.UsableRests(target.Text, target.StartTime, target.EndTime, pauses);
        }

        private static int mapPauseCut(string? sourceText, int sourceCut, string targetText, int previousCells)
        {
            int sourceCells = Typeability.TypeableCount(sourceText ?? string.Empty);
            int targetCells = Typeability.TypeableCount(targetText);

            if (sourceCells < 2 || targetCells < 2 || previousCells >= targetCells - 1)
                return -1;

            int before = Typeability.TypeableCount(sourceText!.Substring(0, Math.Clamp(sourceCut, 0, sourceText.Length)));
            int wanted = Math.Clamp((int)Math.Round(before * (double)targetCells / sourceCells), previousCells + 1, targetCells - 1);
            int seen = 0;

            for (int i = 0; i < targetText.Length; i++)
            {
                if (Typeability.IsCell(targetText[i]) && ++seen == wanted)
                    return i + 1;
            }

            return -1;
        }

        #endregion

        #region Invariant maintenance

        /// <summary>Hit objects in typing order (LineIndex is renumbered from this ordering).</summary>
        public static List<TypeBeatHitObject> OrderedLines(EditorBeatmap editorBeatmap) => OrderedLines(editorBeatmap.HitObjects);

        /// <summary>
        /// <paramref name="hitObjects"/>' lines in the editor's typing order, for a map that is not open in the editor (a
        /// decoded chart). Review anchors count lines in this order, so anything that anchors a flag on a decoded chart must
        /// order it here to land on the same lines the editor shows.
        /// </summary>
        public static List<TypeBeatHitObject> OrderedLines(IEnumerable<Rulesets.Objects.HitObject> hitObjects)
            => hitObjects.OfType<TypeBeatHitObject>().OrderBy(o => o.Line.StartTime).ThenBy(o => o.LineIndex).ToList();

        private static List<TypeBeatHitObject> orderedLines(EditorBeatmap editorBeatmap) => OrderedLines(editorBeatmap);

        /// <summary>
        /// The reload-faithful units for a line after its window changed. Line-granularity maps
        /// persist no words[]; the loader re-interpolates units over [start, singEnd] on every
        /// load, so the editor must derive them the same way or unit times drift on reload.
        /// Word maps persist units verbatim; they are preserved, clamped into the new window.
        /// </summary>
        /// <remarks>A re-interpolated word keeps its ORIGINAL (backlog 330) when the word count is unchanged.</remarks>
        private static IReadOnlyList<TimedUnit> unitsFor(TypeBeatHitObject hitObject, string rawText, IReadOnlyList<TimedUnit> currentUnits, double start, double singEnd, double end)
            => unitsForGranularity(hitObject.Granularity, rawText, currentUnits, start, singEnd, end);

        private static IReadOnlyList<TimedUnit> unitsForGranularity(TimingGranularity granularity, string rawText, IReadOnlyList<TimedUnit> currentUnits, double start, double singEnd, double end)
        {
            if (granularity != TimingGranularity.Line)
                return clampUnits(currentUnits, start, end);

            var interpolated = LrcParser.InterpolateUnits(rawText, start, singEnd);

            return interpolated.Count == currentUnits.Count && currentUnits.Any(u => u.Original != null)
                ? interpolated.Select((u, i) => LrcParser.WithOriginal(u, currentUnits[i].Original)).ToArray()
                : interpolated;
        }

        /// <summary>A line's last word end, or NaN when it has no units (so any comparison reads as "moved").</summary>
        private static double lastUnitEnd(LyricLine line) => line.Units.Count > 0 ? line.Units[^1].EndTime : double.NaN;

        private static readonly ConditionalWeakTable<EditorBeatmap, Func<double?>> track_length_sources = new ConditionalWeakTable<EditorBeatmap, Func<double?>>();

        /// <summary>
        /// Tells the operations how long the song is for <paramref name="editorBeatmap"/>, as a live
        /// source (the track may finish loading after the editor opens). The source answers null while
        /// the length is unknown. The only thing that reads it is the LAST line, which has no following
        /// line to wall it off and is therefore capped by the song itself (see
        /// <see cref="lastLineCap"/>). Without a source the last line is uncapped.
        /// </summary>
        public static void SetTrackLengthSource(EditorBeatmap editorBeatmap, Func<double?> source)
            => track_length_sources.AddOrUpdate(editorBeatmap, source);

        /// <summary>The registered song length, or +infinity when none is known.</summary>
        internal static double TrackLengthOf(EditorBeatmap editorBeatmap)
            => track_length_sources.TryGetValue(editorBeatmap, out var source) && source() is double length && length > 0
                ? length
                : double.PositiveInfinity;

        private static bool isLastLine(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject)
        {
            var ordered = orderedLines(editorBeatmap);
            return ordered.Count > 0 && ordered[^1] == hitObject;
        }

        /// <summary>
        /// How far the LAST line may reach (backlog 336): the song's end, never tighter than the
        /// window the line already has (a map whose last line already runs past a shorter track is
        /// not squeezed by an unrelated edit).
        /// </summary>
        private static double lastLineCap(EditorBeatmap editorBeatmap, LyricLine line)
            => Math.Max(TrackLengthOf(editorBeatmap), line.EndTime);

        /// <summary>
        /// The latest a line's word <paramref name="unitIndex"/> may END: the next word's start, or,
        /// for the line's last word, the line's end. The one exception is the last word of the LAST
        /// line, whose right-hand wall is the song's end rather than the line's own EndTime: the last
        /// line has no following line, so its EndTime is derived from its last word
        /// (<see cref="syncSingEndToLastUnit"/>) and would otherwise be a wall that only ever
        /// shrinks. An interior line keeps the next line's start as its wall.
        /// </summary>
        private static double unitCeiling(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int unitIndex)
        {
            var line = hitObject.Line;

            if (unitIndex < line.Units.Count - 1)
                return line.Units[unitIndex + 1].StartTime;

            return isLastLine(editorBeatmap, hitObject) ? lastLineCap(editorBeatmap, line) : line.EndTime;
        }

        /// <summary>
        /// The LAST line's typeable end for a new sung end: the sung end plus the tail the line
        /// already carried (EndTime - SingEndTime, kept inside [0, <see cref="LAST_LINE_TAIL_MS"/>]),
        /// capped at <paramref name="cap"/>. Staying inside [singEnd, singEnd + tail] is what makes it
        /// reload-stable: the decoder derives min(song_end_ms, end_ms + tail), and the encoder writes
        /// song_end_ms from this very EndTime. <paramref name="backing"/> are the backing vocals the
        /// line will have: the tail grows as far as it may to keep holding the last of them, which
        /// would otherwise be cut short by a typed word's edit.
        /// </summary>
        private static double lastLineEnd(LyricLine line, double singEnd, double cap, IReadOnlyList<BackingVocal> backing)
        {
            double tail = Math.Clamp(line.EndTime - line.SingEndTime, 0, LAST_LINE_TAIL_MS);
            double end = Math.Max(singEnd + tail, backing.Select(w => w.EndTime).DefaultIfEmpty(singEnd).Max());
            return Math.Max(singEnd, Math.Min(Math.Min(end, singEnd + LAST_LINE_TAIL_MS), cap));
        }

        /// <summary>
        /// Auto-derives a line's sung end (persisted as end_ms) from its LAST WORD's end. Backlog 246
        /// removed the editor's sung-end marker, so end_ms is no longer authored directly: it follows
        /// the last word. Call this from inside an op's transaction, passing the end that unit had
        /// BEFORE the edit (<see cref="lastUnitEnd"/> taken up front).
        ///
        /// <para>ONLY when that end actually MOVED, and this is the whole point of the guard. A
        /// changed end_ms is genuine map CONTENT, not bookkeeping: it is what
        /// <see cref="Gameplay.InstrumentalGaps"/> perceives an instrumental stretch from
        /// (next.FirstVocalTime - prev.SingEndTime), and the SERVER mirrors those rules to compute the
        /// skip allowance its play-time anti-cheat gate subtracts. Rewriting end_ms on an edit that
        /// did not touch the last word would therefore silently re-rank honest plays. So a map whose
        /// stored end_ms sits past its last word (trailing vocals, an aligner estimate, a sung-end
        /// flag dragged before this rule existed) keeps that value verbatim until the last word is
        /// itself re-timed, at which point the mapper HAS made a content decision and end_ms follows.</para>
        ///
        /// <para>The LAST line has no wall on its right (backlog 336). Its EndTime is not a boundary
        /// with a following line, it is DERIVED: the last word's end plus the tail the line already
        /// carried (<see cref="lastLineEnd"/>), capped at the song's end. So a last word dragged later
        /// carries the whole window (and the timeline's grey map zone, which is drawn from the line
        /// bands) with it, and one pulled earlier shrinks it by the same amount. An interior line keeps
        /// the next line's start as its EndTime, exactly as before. Both stay reload-stable: the loader
        /// derives the last line's window as min(song_end, singEnd + tail), and an untouched last line
        /// never reaches this code at all (the guard above).</para>
        /// </summary>
        private static void syncSingEndToLastUnit(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, double previousLastUnitEnd)
        {
            var line = hitObject.Line;

            if (line.Units.Count == 0)
                return;

            double moved = line.Units[^1].EndTime;

            // Not this edit's doing: leave the stored end_ms exactly as the map carries it.
            if (moved == previousLastUnitEnd)
                return;

            bool isLast = isLastLine(editorBeatmap, hitObject);
            double cap = isLast ? lastLineCap(editorBeatmap, line) : line.EndTime;
            double singEnd = Math.Clamp(moved, line.StartTime, Math.Max(line.StartTime, cap));
            double end = isLast ? lastLineEnd(line, singEnd, cap, line.BackingVocals) : line.EndTime;

            if (singEnd == line.SingEndTime && end == line.EndTime)
                return;

            editorBeatmap.BeginChange();
            setLine(editorBeatmap, hitObject, rebuild(line, singEnd: singEnd, end: end));
            editorBeatmap.EndChange();
        }

        private static IReadOnlyList<TimedUnit> clampUnits(IReadOnlyList<TimedUnit> units, double start, double end)
        {
            var result = new TimedUnit[units.Count];
            double previousEnd = start;
            double minimum = end - start >= units.Count * MIN_WORD_SPAN_MS ? MIN_WORD_SPAN_MS : 0;

            for (int i = 0; i < units.Count; i++)
            {
                double ceiling = end - minimum * (units.Count - i - 1);
                double s = Math.Clamp(units[i].StartTime, previousEnd, ceiling - minimum);
                double e = Math.Clamp(units[i].EndTime, s + minimum, ceiling);
                result[i] = retime(units[i], s, e);
                previousEnd = e;
            }

            return result;
        }

        /// <summary>
        /// Promotes a Line-granularity beatmap to Word once any unit timing is Explicit. Keyed off
        /// <see cref="InferGranularity"/>'s predicate so boundary drags (which merely re-clamp
        /// Interpolated units) never trigger a spurious promotion. Idempotent.
        /// </summary>
        private static void promoteToWordGranularity(EditorBeatmap editorBeatmap)
        {
            var objects = editorBeatmap.HitObjects.OfType<TypeBeatHitObject>().ToList();

            if (objects.Count == 0 || objects[0].Granularity != TimingGranularity.Line)
                return;

            if (InferGranularity(objects.Select(o => o.Line).ToList()) != TimingGranularity.Word)
                return;

            foreach (var o in objects)
            {
                o.Granularity = TimingGranularity.Word;
                editorBeatmap.Update(o);
            }
        }

        /// <summary>
        /// Sets every line to the granularity its unit data now requires (<see cref="InferGranularity"/>):
        /// promotes when subdivision boundaries appear (up to Syllable), demotes Syllable→Word when the
        /// last boundary is removed. Never falls below Word while any hand timing remains (removing a
        /// boundary leaves the word Explicit). Idempotent; used by the syllable ops, which can move
        /// granularity in either direction, unlike <see cref="promoteToWordGranularity"/>.
        ///
        /// <paramref name="keepAuthoredWords"/> floors an already-authored map at Word: removing a
        /// WORD can strip the map's last Explicit unit, and demoting to Line there would make the
        /// encoder omit words[] and silently discard every remaining hand timing on save.
        /// </summary>
        private static void syncGranularity(EditorBeatmap editorBeatmap, bool keepAuthoredWords = false)
        {
            var objects = editorBeatmap.HitObjects.OfType<TypeBeatHitObject>().ToList();

            if (objects.Count == 0)
                return;

            var target = InferGranularity(objects.Select(o => o.Line).ToList());

            if (keepAuthoredWords && target == TimingGranularity.Line && objects[0].Granularity != TimingGranularity.Line)
                target = TimingGranularity.Word;

            foreach (var o in objects)
            {
                if (o.Granularity != target)
                {
                    o.Granularity = target;
                    editorBeatmap.Update(o);
                }
            }
        }

        private static void renumber(EditorBeatmap editorBeatmap)
        {
            var ordered = orderedLines(editorBeatmap);

            for (int i = 0; i < ordered.Count; i++)
            {
                if (ordered[i].LineIndex != i)
                {
                    ordered[i].LineIndex = i;
                    editorBeatmap.Update(ordered[i]);
                }
            }
        }

        #endregion
    }

    /// <summary>The outcome of <see cref="TypeBeatEditorOperations.AddHoldTickAt"/>.</summary>
    public enum HoldTickPlacement
    {
        /// <summary>No hold of the word has the time inside its tick window; nothing changed.</summary>
        NotOnHold,

        /// <summary>The tick was added.</summary>
        Added,

        /// <summary>The time is on a hold but within <see cref="HoldTicks.MIN_GAP_MS"/> of another tick; nothing changed.</summary>
        Refused,
    }

    /// <summary>What a word paste did (<see cref="TypeBeatEditorOperations.PasteWords"/>).</summary>
    public enum WordPasteOutcome
    {
        /// <summary>The selected word and those after it took the copied timing (backlog 343).</summary>
        Retimed,

        /// <summary>The copied words went in as new words at the playhead (backlog 344).</summary>
        Inserted,

        /// <summary>Refused: the selected word has no room to take the run.</summary>
        RetimeNoRoom,

        /// <summary>Refused: less than <see cref="TypeBeatEditorOperations.MIN_WORD_SPAN_MS"/> per copied word of room at the playhead.</summary>
        InsertNoRoom,

        /// <summary>Refused: an insert with the playhead outside the line's window, in another line's.</summary>
        OutsideLine,

        /// <summary>Refused: an insert whose payload carries no words (copied before backlog 343).</summary>
        NoText,

        /// <summary>Refused: an insert on a LINE-granularity map, which persists no word timing.</summary>
        LineGranularity,

        /// <summary>Refused: a timing-only paste with no word selected to put the timing on.</summary>
        NoWordSelected,
    }

    /// <summary>
    /// The result of a word paste: its <see cref="Outcome"/>, and for a paste that landed the words
    /// it touched (<see cref="FirstIndex"/>, <see cref="Count"/>), so the caller can select them.
    /// </summary>
    public readonly record struct WordPasteResult(WordPasteOutcome Outcome, int FirstIndex = -1, int Count = 0)
    {
        public bool Landed => Outcome == WordPasteOutcome.Retimed || Outcome == WordPasteOutcome.Inserted;
    }
}

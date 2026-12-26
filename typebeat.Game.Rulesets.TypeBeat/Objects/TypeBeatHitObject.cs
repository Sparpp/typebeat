// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Threading;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Objects;
using typebeat.Game.Rulesets.Objects.Types;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Judgements;

namespace typebeat.Game.Rulesets.TypeBeat.Objects
{
    /// <summary>
    /// One hit object per lyric line. Carries the full <see cref="LyricLine"/> payload; nested
    /// <see cref="TypeBeatCharObject"/>s (one per typeable cell, flattened by the regression-anchored
    /// <see cref="TypingLine"/> logic) provide osu scoring granularity. The line object itself is
    /// scoring-inert (<see cref="TypeBeatLineJudgement"/>), resolved when the engine seals the line.
    /// </summary>
    public class TypeBeatHitObject : HitObject, IHasDuration
    {
        /// <summary>Typing order position of this line in the beatmap (lines seal strictly in this order).</summary>
        public int LineIndex { get; set; }

        /// <summary>The line payload; times are absolute milliseconds (StartTime == Line.StartTime).</summary>
        public required LyricLine Line { get; set; }

        /// <summary>Beatmap-wide timing granularity, replicated per object so the beatmap round-trips it.</summary>
        public TimingGranularity Granularity { get; set; }

        /// <summary>
        /// Literate mod: flatten this line exactly as authored (punctuation + case) instead of into
        /// the default stripped stream, so the nested per-cell scoring objects line up with the
        /// engine's cells INDEX FOR INDEX (a <see cref="Gameplay.CharJudgement"/> is routed by cell
        /// index; a mismatch would silently drop every judgement). Stamped by
        /// <see cref="Mods.TypeBeatModLiterate"/> after conversion and before ApplyDefaults, the one
        /// window in which nested objects have not been built yet. Play-time only, never persisted.
        /// </summary>
        public bool Literate { get; set; }


        /// <summary>
        /// Polyglot mod (backlog 331): flatten this line in its ORIGINAL script instead of its romanised
        /// text (see <see cref="Gameplay.PolyglotLine"/>), for the same index-for-index reason as
        /// <see cref="Literate"/>. Stamped by <see cref="Mods.TypeBeatModPolyglot"/> in the same
        /// window. Play-time only, never persisted.
        /// </summary>
        public bool Polyglot { get; set; }

        /// <summary>
        /// The language the map's originals romanise under, stamped with <see cref="Polyglot"/> so
        /// the nested objects carry the romanised syllable cuts back exactly as the engine does.
        /// </summary>
        public string? PolyglotLanguage { get; set; }

        /// <summary>
        /// The Japanese Polyglot SPACE era of the replay this beatmap plays back (backlog 415): set,
        /// an authored original-script space between Japanese words stays a cell, as it did before
        /// extended bit 8 (see <see cref="Gameplay.PolyglotLine.Derive"/>). Stamped with
        /// <see cref="Polyglot"/> from <see cref="Mods.TypeBeatModPolyglot.LegacyJapaneseSpaces"/>,
        /// and read by both engine factories, so the engine and the nested objects cut the same
        /// cells. Play-time only, never persisted.
        /// </summary>
        public bool LegacyJapaneseSpaces { get; set; }

        /// <summary>
        /// The Japanese Polyglot AUTHORED READING era of the replay this beatmap plays back: set, a word keeps
        /// the dictionary reading it had before extended bit 16 (see
        /// <see cref="Gameplay.TypingEngine.JapaneseAuthoredReadings"/>), so the nested objects carry the
        /// minimum romaji inputs that replay was scored on. Stamped with <see cref="Polyglot"/> from
        /// <see cref="Mods.TypeBeatModPolyglot.LegacyJapaneseReadings"/>. Play-time only, never persisted.
        /// </summary>
        public bool LegacyJapaneseReadings { get; set; }

        public bool LegacyJapaneseAlignment { get; set; }

        public bool LegacyJapaneseSyllables { get; set; }

        /// <summary>Shorthand mod, stamped like <see cref="Literate"/>. Play-time only.</summary>
        public bool Shorthand { get; set; }

        /// <summary>
        /// Spaceless mod, stamped like <see cref="Literate"/>: every space is completed, so no nested
        /// scoring object is built for one. Play-time only.
        /// </summary>
        public bool Spaceless { get; set; }


        /// <summary>The line remains typeable until EndTime + SealGraceMs; osu sees that as the object's end.</summary>
        public double EndTime => Line.EndTime + Line.SealGraceMs;

        public double Duration
        {
            get => EndTime - StartTime;
            set { } // fixed by the lyric data; required by IHasDuration.
        }

        public override Rulesets.Judgements.Judgement CreateJudgement() => new TypeBeatLineJudgement();

        protected override HitWindows CreateHitWindows() => HitWindows.Empty;

        protected override void CreateNestedHitObjects(CancellationToken cancellationToken)
        {
            base.CreateNestedHitObjects(cancellationToken);

            // The engine's flattening (TypingLine.FromLyricLine) is the single source of truth for
            // per-cell target times; the nested objects mirror its typeable cells. They are built with
            // ForMods' era defaults, though, so on a subdivided word without split_chars a StartTime
            // here can differ from the live engine's aligned TargetTime: anything that has to agree
            // with judgement reads the engine's cells instead (see TypeBeatPlayfield's seal grant).

            var typingLine = TypingLine.ForMods(Line, Literate, Polyglot, PolyglotLanguage, japaneseCharacterTiming: true, legacyJapaneseSpaces: LegacyJapaneseSpaces, shorthand: Shorthand,
                spaceless: Spaceless, japaneseAuthoredReadings: !LegacyJapaneseReadings, legacyJapaneseAlignment: LegacyJapaneseAlignment, legacyJapaneseSyllables: LegacyJapaneseSyllables);


            for (int i = 0; i < typingLine.Cells.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var cell = typingLine.Cells[i];

                if (!cell.IsTypeable)
                    continue;

                AddNested(new TypeBeatCharObject
                {
                    StartTime = cell.TargetTime,
                    LineIndex = LineIndex,
                    CellIndex = i,
                    Expected = cell.Expected,
                    IsFreestyle = cell.IsFreestyle,
                    MinimumRomajiInputs = cell.MinimumRomajiInputs,
                    JapaneseInputScoring = cell.MinimumRomajiInputs > 0,
                });
                if (cell.EndTargetTime is double endTarget)
                    AddNested(new TypeBeatCharObject
                    {
                        StartTime = endTarget, LineIndex = LineIndex, CellIndex = i, Expected = cell.Expected, IsFreestyle = cell.IsFreestyle, Phase = 1,
                        ScoringEnabled = false,
                    });

                if (cell.HoldTickTimes is { } ticks)
                {
                    for (int k = 0; k < ticks.Count; k++)
                    {
                        AddNested(new TypeBeatHoldTickObject
                        {
                            StartTime = ticks[k],
                            LineIndex = LineIndex,
                            CellIndex = i,
                            TickIndex = k,
                        });
                    }
                }

                if (cell.HoldEnd is double holdEnd)
                {
                    AddNested(new TypeBeatHoldTailObject
                    {
                        StartTime = holdEnd,
                        LineIndex = LineIndex,
                        CellIndex = i,
                    });
                }
            }
        }
    }
}

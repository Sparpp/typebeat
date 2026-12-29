// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Objects;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Scoring;

namespace typebeat.Game.Rulesets.TypeBeat.Tutorial
{
    /// <summary>
    /// A line that shows one mechanic, and what the player has to get right in it. Its first word is sung at 0.
    /// </summary>
    internal sealed class TutorialPractice
    {
        // How long the game takes to go back to its typo, then to type the right letter, and then to go on (ms).
        private const double notices_typo_after = 900;
        private const double fixes_typo_after = 350;
        private const double goes_on_after = 250;

        public required IReadOnlyList<TimedUnit> Words { get; init; }

        /// <summary>
        /// How long the player has to finish the line once it is sung (ms).
        /// </summary>
        public double ExtraTime { get; init; }

        /// <summary>
        /// How many of the syllables the player has to begin with a Great.
        /// </summary>
        public int GreatsNeeded { get; init; }

        /// <summary>
        /// A typo the game makes for the player to fix: which character of the line, and what it types there. The player goes on from it.
        /// </summary>
        public (int Character, char Typed)? Typo { get; init; }

        /// <summary>
        /// What there is to type.
        /// </summary>
        public string Text => string.Join(' ', Words.Select(w => w.Text));

        /// <summary>
        /// When each syllable is sung.
        /// </summary>
        public IEnumerable<double> SyllableTimes => Words.SelectMany(w => w.SyllableBoundaries.Prepend(w.StartTime));

        /// <summary>
        /// The line as a map. A new one each time, as whoever plays it changes it.
        /// </summary>
        public Beatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<HitObject>() };
            beatmap.BeatmapInfo.Ruleset = ruleset;

            var line = new LyricLine
            {
                RawText = Text,
                StartTime = Words[0].StartTime,
                EndTime = Words[^1].EndTime + ExtraTime,
                SingEndTime = Words[^1].EndTime,
                Units = Words,
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = line.StartTime,
                Line = line,
                Granularity = TimingGranularity.Syllable,
            });

            return beatmap;
        }

        /// <summary>
        /// The line played by the game, without a mistake other than the <see cref="Typo"/>, which it fixes.
        /// </summary>
        public Score CreateDemo(Ruleset ruleset, IBeatmap playable) => createScore(ruleset, playable, true);

        /// <summary>
        /// What the game plays of the line before the player: up to and with the <see cref="Typo"/>. Null for a line without one.
        /// </summary>
        public Score? CreateStart(Ruleset ruleset, IBeatmap playable) => Typo == null ? null : createScore(ruleset, playable, false);

        private Score createScore(Ruleset ruleset, IBeatmap playable, bool toTheEnd)
        {
            var score = ruleset.GetAutoplayMod()!.CreateScoreFromReplayData(playable, Array.Empty<Mod>());
            var frames = score.Replay.Frames;

            // Something else each time, as anything can be typed there.
            for (int i = 0; i < frames.Count; i++)
            {
                if (frames[i] is TypeBeatAutoGenerator.AutoplayFrame press && Text[press.Cell] == Typeability.FREESTYLE_MARKER)
                    frames[i] = new TypeBeatAutoGenerator.AutoplayFrame(press.Time, (char)RNG.Next('a', 'z' + 1), press.Line, press.Cell);
            }

            if (Typo is not var (character, typed))
                return score;

            int index = frames.FindIndex(f => f is TypeBeatAutoGenerator.AutoplayFrame press && press.Cell == character);
            var right = (TypeBeatReplayFrame)frames[index];

            frames[index] = new TypeBeatReplayFrame(right.Time, typed);

            if (toTheEnd)
            {
                double back = right.Time + notices_typo_after;
                double again = back + fixes_typo_after;

                foreach (var frame in frames.Skip(index + 1))
                    frame.Time = Math.Max(frame.Time, again + goes_on_after);

                frames.Insert(index + 1, new TypeBeatReplayFrame(back, TypeBeatReplayFrame.BACKSPACE));
                frames.Insert(index + 2, new TypeBeatReplayFrame(again, right.Character));
            }
            else
                frames.RemoveRange(index + 1, frames.Count - index - 1);

            return score;
        }

        /// <summary>
        /// Whether a finished play got the line right: every character of it, what is held until its end, and enough of the timing.
        /// </summary>
        public bool PassedBy(TypingEngine engine)
        {
            var line = engine.Lines[0];

            return line.Cells.All(c => !c.IsTypeable || c.State == CellState.Correct)
                   && engine.HoldTailJudgements.All(t => t.Type == JudgementType.Great)
                   && engine.GroupingOf(line).Groups.Count(s => line.Cells[s.StartCell].JudgedTier == JudgementType.Great) >= GreatsNeeded;
        }
    }
}

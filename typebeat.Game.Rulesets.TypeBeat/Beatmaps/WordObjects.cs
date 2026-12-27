// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;

namespace typebeat.Game.Rulesets.TypeBeat.Beatmaps
{
    /// <summary>
    /// A HOLD: the character at <paramref name="Char"/> (index into <see cref="TimedUnit.Text"/>) is held
    /// from <paramref name="StartTime"/> to <paramref name="EndTime"/>. <c>HeldWord.UsableHolds</c> decides
    /// which holds a play honours.
    /// </summary>
    public readonly record struct WordHold(int Char, double StartTime, double EndTime)
    {
        private readonly IReadOnlyList<double>? ticks;

        /// <summary>The hold's authored ticks, absolute ms, ascending. Never null.</summary>
        public IReadOnlyList<double> Ticks
        {
            get => ticks ?? Array.Empty<double>();
            init => ticks = value;
        }

        /// <summary>
        /// The character of <see cref="TimedUnit.Original"/> that is held under Polyglot, as the mapper marked it, or
        /// null: the hold is then a plain press there. The original can be written differently from the typed text, so
        /// nothing guesses it. See <see cref="OriginalHolds"/>.
        /// </summary>
        public int? OriginalChar { get; init; }

        /// <summary>
        /// On a hold as Polyglot plays it (<see cref="OriginalHolds"/>): when the key that is held is due. The keys before it
        /// that spell the same character are due from <see cref="StartTime"/>. Null on an authored hold; never stored or compared.
        /// </summary>
        internal double? KeyTime { get; init; }

        // Ticks compare by content, so a decoded hold equals the one that was saved.
        public bool Equals(WordHold other)
            => Char == other.Char && StartTime.Equals(other.StartTime) && EndTime.Equals(other.EndTime) && OriginalChar == other.OriginalChar
               && Ticks.SequenceEqual(other.Ticks);

        public override int GetHashCode() => HashCode.Combine(Char, StartTime, EndTime, OriginalChar, Ticks.Count);
    }

    /// <summary>
    /// The mapper-authored objects a word carries beyond its timing. One record, so every unit rebuild
    /// carries them all with one assignment.
    /// </summary>
    public sealed record WordObjects
    {
        public static WordObjects None { get; } = new WordObjects();

        /// <summary>The word's holds, in character order.</summary>
        public IReadOnlyList<WordHold> Holds { get; init; } = Array.Empty<WordHold>();

        public bool IsEmpty => Holds.Count == 0;

        /// <summary>These objects with each hold mapped linearly from the old word span to the new one.</summary>
        public WordObjects Retimed(double oldStart, double oldEnd, double newStart, double newEnd)
        {
            if (Holds.Count == 0 || (oldStart == newStart && oldEnd == newEnd))
                return this;

            double scale = oldEnd > oldStart ? (newEnd - newStart) / (oldEnd - oldStart) : 1;

            double map(double t) => newStart + (t - oldStart) * scale;

            return this with { Holds = Holds.Select(h => HoldTicks.Stretched(h, map(h.StartTime), map(h.EndTime))).ToArray() };
        }

        /// <summary>
        /// These objects moved whole by <paramref name="deltaMs"/>: the same sum as the word's dividers and rests, so a hold
        /// edge on one of them stays exactly on it (<see cref="Retimed"/>'s scaling can land an ulp past).
        /// </summary>
        public WordObjects Shifted(double deltaMs)
        {
            if (Holds.Count == 0 || deltaMs == 0)
                return this;

            return this with
            {
                Holds = Holds.Select(h => h with
                {
                    StartTime = h.StartTime + deltaMs,
                    EndTime = h.EndTime + deltaMs,
                    Ticks = h.Ticks.Select(t => t + deltaMs).ToArray(),
                }).ToArray()
            };
        }

        /// <summary>These objects for a retyped word: holds index characters, so a new spelling drops them.</summary>
        public WordObjects ForText(string oldText, string newText)
            => Holds.Count == 0 || string.Equals(oldText, newText, StringComparison.Ordinal)
                ? this
                : this with { Holds = Array.Empty<WordHold>() };

        /// <summary>
        /// These objects for another original: the marks index its characters, so a new one drops them. A word without an
        /// original is played, and marked, in its typed text, which is then what to give here.
        /// </summary>
        public WordObjects ForOriginal(string? oldOriginal, string? newOriginal)
            => string.Equals(oldOriginal, newOriginal, StringComparison.Ordinal) ? this : WithoutOriginalMarks();

        /// <summary>These objects with no hold marked in the original.</summary>
        public WordObjects WithoutOriginalMarks()
            => Holds.All(h => h.OriginalChar == null) ? this : this with { Holds = Holds.Select(h => h with { OriginalChar = null }).ToArray() };

        public bool Equals(WordObjects? other)
            => other is not null && (ReferenceEquals(this, other) || Holds.SequenceEqual(other.Holds));

        public override int GetHashCode() => Holds.Count;
    }

    /// <summary>
    /// Submission of maps with word objects. The server rates holds as stored and cannot run
    /// <see cref="HeldWord.UsableHolds"/>, so a map is submitted only when every hold is one a play
    /// honours; otherwise the rating and the play would disagree.
    /// </summary>
    public static class WordObjectsSubmission
    {
        public static string? Refusal(IBeatmap beatmap)
        {
            var units = beatmap.HitObjects.OfType<TypeBeatHitObject>().SelectMany(h => h.Line.Units).Where(u => !u.Objects.IsEmpty).ToList();
            int holds = units.Sum(u => u.Objects.Holds.Count - HeldWord.UsableHolds(u).Count);

            if (units.Any(u => u.Objects.Holds.Any(h => h.OriginalChar != null)))
            {
                string? language = Mods.TypeBeatModPolyglot.LanguageFor(beatmap);
                holds += beatmap.HitObjects.OfType<TypeBeatHitObject>().Sum(h => OriginalHolds.UnplayableMarks(h.Line, language));
            }

            if (holds == 0)
                return null;

            return $"This map has {holds} hold{(holds == 1 ? string.Empty : "s")} that can't be played where {(holds == 1 ? "it sits" : "they sit")}. "
                   + "Fix or remove them in the lyric editor to submit it";
        }
    }
}

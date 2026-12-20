// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;

namespace typebeat.Game.Beatmaps
{
    /// <summary>
    /// A playable beatmap that can describe its own typing pace. Implemented by the typebeat
    /// ruleset's beatmap; song select's metadata wedge consumes it through this interface for the
    /// same reason it consumes <see cref="BeatmapStatistic"/>s that way, the game project cannot
    /// reference the ruleset project (the dependency runs the other way).
    /// </summary>
    public interface IHasTypingPace
    {
        /// <summary>
        /// The pace profile of this beatmap, or null when it carries nothing typeable to measure.
        /// Potentially expensive; call it off the update thread.
        ///
        /// <para>"This beatmap" is the CONVERTED one: a caller that converted with mods gets a
        /// profile of what those mods produced, so the Literate mod's punctuation cells count in
        /// the target and average WPM exactly as they do in the play. Polyglot projects supported
        /// originals to their required inputs for all three figures, using minimum accepted romaji
        /// for Japanese. The peak uses the shared curve algorithm with a floor at the map's average.</para>
        /// </summary>
        /// <param name="rate">
        /// The CLOCK to read it at: 1 for no rate mod, 1.5 for DoubleTime, 0.75 for HalfTime, and
        /// whatever a custom rate mod asks for. The peak and curve are recomputed at that clock. The average is
        /// recomputed because each pause is capped at one playback second; the target is recomputed
        /// because its window is re-expressed at a fixed reading duration.
        /// </param>
        TypingPaceProfile? GetTypingPace(double rate = 1);

        /// <summary>
        /// How much of what this beatmap asks to be typed is freestyle, in percent: its freestyle characters out of those and
        /// its letters and digits, spaces left out. 0 for a beatmap with nothing to type.
        /// </summary>
        double GetFreestylePercentage();
    }

    /// <summary>
    /// Peak, target and average typing pace for a beatmap, plus a WPM curve over its length. All
    /// three are WPM, in the typing-test unit of 5 characters to the word, the same unit as the
    /// gameplay HUD's live counter. They are three different questions: <see cref="PeakWpm"/> is the
    /// fastest window meeting the rating's minimum duration and character count, floored at the average,
    /// <see cref="AverageWpm"/> is the whole map's cells over sung time and capped pauses,
    /// and <see cref="TargetWpm"/> is the map's hardest window by raw speed re-expressed as the
    /// speed an equally demanding thirty-second stretch would ask for. The CPM twins they used
    /// to carry alongside are gone: since the typing-test redefinition a CPM is its WPM times five
    /// exactly, so it said nothing its own row did not.
    /// </summary>
    public sealed class TypingPaceProfile
    {
        /// <summary>
        /// Raise a displayed peak below the whole-map average to that average, like the target's
        /// pace floor. This presentation parameter changes neither the raw curve nor difficulty ratings.
        /// </summary>
        private const bool pace_floor_peak = true;

        /// <summary>The characters to a word in every WPM here.</summary>
        public const double CHARS_PER_WORD = 5;

        /// <summary>Apply the same peak presentation floor to local and online beatmap statistics.</summary>
        public static double ApplyPeakFloor(double peak, double average)
            => pace_floor_peak ? Math.Max(peak, average) : peak;

        /// <summary>Raw (unnormalised) WPM at evenly spaced points from the map's first to its last typed cell.</summary>
        public required IReadOnlyList<double> WpmCurve { get; init; }

        /// <summary>
        /// When <see cref="WpmCurve"/> begins: the map's first typed cell, in beatmap time. With <see cref="CurveEndTime"/>
        /// it says which stretch of the map a point covers. Both are 0 on a profile read from stored figures.
        /// </summary>
        public double CurveStartTime { get; init; }

        /// <summary>When <see cref="WpmCurve"/> ends: the map's last typed cell, in beatmap time.</summary>
        public double CurveEndTime { get; init; }

        /// <summary>
        /// Highest WPM over the shortest window meeting the rating's time and character floors,
        /// raised to <see cref="AverageWpm"/> when the average is higher. The raw curve is unchanged.
        /// </summary>
        public required double PeakWpm { get; init; }

        /// <summary>
        /// The pace to sustain: the map's PEAK difficulty window read at a fixed duration, i.e.
        /// <c>LyricPaceStatistics.TargetWpm</c>, read off the chunked rating axis's own windows. The
        /// peak's difficulty is a ratio (WPM over what a typist can
        /// sustain for that many seconds), so reading it at one duration keeps maps comparable; it
        /// replaced a per-line mean over the map's fastest lines, which answered a different
        /// question and is kept as <c>LyricPaceStatistics.LineAverageWpm</c>. Typability, the
        /// judgement windows and the rhythm boost are left out of both the window choice and the
        /// conversion, so this figure does not move when any of them does.
        /// </summary>
        public required double TargetWpm { get; init; }

        /// <summary>
        /// The whole map's typing pace: every typeable cell over sung spans, counting each pause
        /// inside or between lines up to one second of playback time; freestyle slots are not counted
        /// (<c>LyricPaceStatistics.AverageWpm</c>). A supported punctuation mark counts here when
        /// the mods this profile was asked of turned it into a typed cell.
        /// </summary>
        public required double AverageWpm { get; init; }

    }
}

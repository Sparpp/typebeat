// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Logging;
using osu.Framework.Timing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Fonts;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Compare
{
    /// <summary>
    /// The open difficulty compared with another one of its set (View > Compare), for the bar, the line list and the word strip
    /// to draw. It sits ahead of them in the screen, so what they read each frame is current, and it does nothing on a frame
    /// where neither difficulty nor what is compared changed.
    /// </summary>
    public partial class LyricCompareState : Component
    {
        [Resolved(canBeNull: true)]
        private EditorComparison? comparison { get; set; }

        [Resolved(canBeNull: true)]
        private BeatmapManager? beatmaps { get; set; }

        [Resolved(canBeNull: true)]
        private LyricFontManager? fontManager { get; set; }

        [Resolved]
        private EditorBeatmap editorBeatmap { get; set; } = null!;

        [Resolved]
        private EditorClock editorClock { get; set; } = null!;

        [Resolved]
        private LyricEditState state { get; set; } = null!;

        [Resolved]
        private LyricReviewState review { get; set; } = null!;

        /// <summary>Whether two difficulties are compared. As a screen comes up, that is so a moment before there is a <see cref="Current"/>.</summary>
        public bool Active => comparison?.Active == true;

        /// <summary>The comparison, or null when there is none.</summary>
        public LyricComparison? Current { get; private set; }

        /// <summary>The comparison of the words to type, also while <see cref="Current"/> is one of the backing vocals.</summary>
        public LyricComparison? Typed { get; private set; }

        /// <summary>Changes whenever <see cref="Current"/> does.</summary>
        public int Revision { get; private set; }

        /// <summary>The open difficulty.</summary>
        public BeatmapInfo Open => editorBeatmap.BeatmapInfo;

        /// <summary>The difficulty it is compared with, or null.</summary>
        public BeatmapInfo? Other { get; private set; }

        /// <summary>Whether words that were only swapped for freestyle characters are left unlit.</summary>
        public readonly BindableBool HideFreestyle = new BindableBool();

        /// <summary>Whether the backing vocals are compared rather than the words to type.</summary>
        public readonly BindableBool BackingVocals = new BindableBool();

        private IReadOnlyList<LyricLine> otherLines = Array.Empty<LyricLine>();
        private (int Lines, bool BackingVocals, bool Originals)? comparedAt;

        private IReadOnlyList<double> stops = Array.Empty<double>();
        private (int Revision, bool HideFreestyle)? stopsAt;

        [BackgroundDependencyLoader]
        private void load()
        {
            if (comparison == null)
                return;

            HideFreestyle.BindTo(comparison.HideFreestyle);
            BackingVocals.BindTo(comparison.BackingVocals);
        }

        protected override void Update()
        {
            base.Update();

            if (comparison?.Other.Value?.ID != Other?.ID)
                compareWith(comparison?.Other.Value);

            if (Other == null)
                return;

            var snapshot = EditorLineSnapshot.For(editorBeatmap);
            var at = (snapshot.Revision, BackingVocals.Value, state.ShowOriginalLyrics.Value);

            if (comparedAt == at)
                return;

            comparedAt = at;

            var openLines = snapshot.Lines.Select(line => line.Line).ToArray();

            Current = new LyricComparison(openLines, otherLines, BackingVocals.Value, state.ShowOriginalLyrics.Value);
            Typed = BackingVocals.Value ? new LyricComparison(openLines, otherLines) : Current;
            Revision++;
        }

        private void compareWith(BeatmapInfo? other)
        {
            var lines = other == null ? null : linesOf(other);

            if (lines == null)
            {
                Close();
                other = null;
                lines = Array.Empty<LyricLine>();
            }

            Other = other;
            otherLines = lines;
            comparedAt = null;
            Current = Typed = null;
            Revision++;

            review.Compare(other, lines);

            // Nothing is selected in a comparison: what lights up is what differs.
            if (other != null)
                state.DropSelection();

            state.Comparing.Value = other != null;
        }

        /// <summary>The lines of a difficulty that is not open, in order, or null when it can't be read.</summary>
        private IReadOnlyList<LyricLine>? linesOf(BeatmapInfo difficulty)
        {
            try
            {
                var playable = beatmaps?.GetWorkingBeatmap(difficulty, true).GetPlayableBeatmap(difficulty.Ruleset);

                if (playable == null)
                    return null;

                var lines = TypeBeatEditorOperations.OrderedLines(playable.HitObjects).Select(line => line.Line).ToArray();

                fontManager?.EnsureCoverage(lines.SelectMany(LyricComposeScreen.ScriptCharactersOf));
                return lines;
            }
            catch (Exception e)
            {
                Logger.Error(e, "Could not load beatmap successfully!");
                return null;
            }
        }

        /// <summary>Whether <paramref name="word"/> lights up.</summary>
        public bool IsLit(ComparedWord word) => LyricComparison.IsLit(word.Change, HideFreestyle.Value);

        /// <summary>The place the player is asked about (see <see cref="LyricReviewState.Repeats"/>) that <paramref name="word"/> is, or null.</summary>
        /// <param name="word">A word of either difficulty.</param>
        /// <param name="onOther">Whether it is the other one's.</param>
        public ReviewRepeatPlace? RepeatOn(ComparedWord word, bool onOther)
            => word.Unit == null ? null : (onOther ? review.ComparedRepeats : review.Repeats).FirstOrDefault(place => place.Flag.LineIndex == word.Line && place.Flag.UnitIndex == word.Index);

        /// <summary>The times <see cref="Step"/> goes through, in order.</summary>
        public IReadOnlyList<double> Stops
        {
            get
            {
                if (stopsAt != (Revision, HideFreestyle.Value))
                {
                    stopsAt = (Revision, HideFreestyle.Value);
                    stops = Current?.Stops(HideFreestyle.Value) ?? Array.Empty<double>();
                }

                return stops;
            }
        }

        /// <summary>Seeks to the next change, or to the previous one when <paramref name="direction"/> is negative.</summary>
        public void Step(int direction)
        {
            double now = editorClock.CurrentTimeAccurate;

            // While the song plays, the change that has just gone by is not the previous one yet.
            double lenience = editorClock.IsRunning ? 1000 * ((IAdjustableClock)editorClock).Rate : 0;

            double? stop = direction < 0
                ? Stops.Cast<double?>().LastOrDefault(time => time < now - lenience - 1)
                : Stops.Cast<double?>().FirstOrDefault(time => time > now + 1);

            if (stop is double to)
                goTo(to);
        }

        /// <summary>Goes to a word to type of either difficulty.</summary>
        /// <param name="start">When it starts.</param>
        public void ShowWord(double start)
        {
            BackingVocals.Value = false;
            goTo(start);
        }

        private void goTo(double time)
        {
            editorClock.SeekSmoothlyTo(time);
            state.RequestViewSnap(time);
        }

        /// <summary>Ends the comparison.</summary>
        public void Close()
        {
            if (comparison != null)
                comparison.Other.Value = null;
        }
    }
}

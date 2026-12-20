// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Play.Preview;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// What gameplay shows once a backing word has popped up, put in the editor's place while the word's anchor is dragged
    /// (<see cref="Editor.ShowPreview"/>): a still of the map as it stands, unsaved edits included, autoplayed up to that moment
    /// under the player's own gameplay settings. The word's line follows the anchor as it moves, without the map being read
    /// again.
    /// </summary>
    public partial class BackingVocalPreview : CompositeDrawable
    {
        private readonly TypeBeatHitObject hitObject;
        private readonly int index;
        private readonly IBeatmap snapshot;

        private GameplayPreviewPlayback playback = null!;
        private LyricLineDisplay? display;
        private LyricLine? placed;

        /// <summary>The moment shown (see <see cref="MomentOf"/>).</summary>
        public double Moment { get; }

        /// <param name="editorBeatmap">The editor's map, copied as it stands.</param>
        /// <param name="hitObject">The line the word is on, in the editor's map: followed as its anchor moves.</param>
        /// <param name="index">The word's entry in the line's backing vocals.</param>
        public BackingVocalPreview(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, int index)
        {
            this.hitObject = hitObject;
            this.index = index;

            snapshot = RulesetBeatmapChangeHandler.Snapshot(new TypeBeatRuleset(), editorBeatmap);
            Moment = MomentOf(hitObject.Line, index);
        }

        /// <summary>
        /// The moment a preview of backing word <paramref name="index"/> shows: the word at rest after its pop
        /// (<see cref="LyricLineDisplay.BACKING_POP_DURATION_MS"/>), or just before its line ends if that comes first.
        /// </summary>
        public static double MomentOf(LyricLine line, int index)
        {
            var word = line.BackingVocals[index];
            return Math.Max(word.StartTime, Math.Min(word.StartTime + LyricLineDisplay.BACKING_POP_DURATION_MS, line.EndTime - 1));
        }

        [BackgroundDependencyLoader]
        private void load(IBindable<WorkingBeatmap> beatmap)
        {
            InternalChild = playback = GameplayPreviewPlayback.Still(new TypeBeatRuleset(), snapshot, beatmap.Value, Array.Empty<Mod>(), Moment);
        }

        protected override void Update()
        {
            base.Update();

            display ??= findDisplay();

            if (display == null || ReferenceEquals(hitObject.Line, placed))
                return;

            placed = hitObject.Line;

            if (index < placed.BackingVocals.Count)
            {
                display.PlaceBackingVocals(placed.BackingVocals);

                // Shown whatever the mapper's own "Show backing vocals" says: placing them is the point.
                display.SetBackingVocalsEnabled(true);
            }
        }

        /// <summary>The line on show, once it is (test support).</summary>
        internal LyricLineDisplay? Display => display;

        // The line in the copy is found by when it starts, as the copy was made from the same map.
        private LyricLineDisplay? findDisplay()
        {
            if (!playback.IsLoaded || playback.DrawableRuleset is not DrawableTypeBeatRuleset ruleset || ruleset.Playfield is not TypeBeatPlayfield playfield)
                return null;

            var lines = ruleset.Engine.Lines;
            int best = -1;

            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Source.BackingVocals.Count == hitObject.Line.BackingVocals.Count
                    && Math.Abs(lines[i].Source.StartTime - hitObject.Line.StartTime) < 1
                    && (best < 0 || Math.Abs(lines[i].Source.StartTime - hitObject.Line.StartTime) < Math.Abs(lines[best].Source.StartTime - hitObject.Line.StartTime)))
                    best = i;
            }

            return best < 0 ? null : playfield.Stage.DisplayAt(best);
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Bindables;
using typebeat.Game.Beatmaps;

namespace typebeat.Game.Screens.Edit
{
    /// <summary>
    /// The comparison of the open difficulty with another one of its set (View > Compare). The ruleset's compose screen
    /// shows what differs, and edits nothing meanwhile.
    /// </summary>
    public class EditorComparison
    {
        /// <summary>The difficulty the open one is compared with, or null when there is no comparison.</summary>
        public readonly Bindable<BeatmapInfo?> Other = new Bindable<BeatmapInfo?>();

        /// <summary>Whether words that were only swapped for freestyle characters are left unlit.</summary>
        public readonly BindableBool HideFreestyle = new BindableBool();

        /// <summary>Whether the backing vocals are compared rather than the words to type.</summary>
        public readonly BindableBool BackingVocals = new BindableBool();

        public bool Active => Other.Value != null;

        /// <summary>What a difficulty is called where two are compared.</summary>
        public static string NameOf(BeatmapInfo difficulty) => string.IsNullOrEmpty(difficulty.DifficultyName) ? "(unnamed)" : difficulty.DifficultyName;

        /// <summary>The comparison as the next editor should take it up, or null when there is none.</summary>
        public State? Capture(BeatmapInfo open) => Other.Value is BeatmapInfo other ? new State(open, other, HideFreestyle.Value, BackingVocals.Value) : null;

        /// <summary>
        /// Goes on with the comparison of the editor before this one. The difficulty that was compared with stays the other
        /// one, unless it is the one that is open now: that is then compared with the one that was open.
        /// </summary>
        /// <param name="state">What <see cref="Capture"/> gave.</param>
        /// <param name="open">The difficulty that is open now.</param>
        /// <param name="difficulties">Every difficulty of its set.</param>
        public void Restore(State? state, BeatmapInfo open, IEnumerable<BeatmapInfo> difficulties)
        {
            if (state == null)
            {
                Other.Value = null;
                return;
            }

            var others = difficulties.Where(d => d.ID != open.ID).ToArray();

            HideFreestyle.Value = state.HideFreestyle;
            BackingVocals.Value = state.BackingVocals;
            Other.Value = find(others, state.Other) ?? find(others, state.Open);
        }

        // A review's copy of a set, or one that was updated, has the same difficulties under other ids.
        private static BeatmapInfo? find(IReadOnlyList<BeatmapInfo> difficulties, BeatmapInfo wanted)
            => difficulties.FirstOrDefault(d => d.ID == wanted.ID)
               ?? (wanted.OnlineID > 0 ? difficulties.FirstOrDefault(d => d.OnlineID == wanted.OnlineID) : difficulties.FirstOrDefault(d => d.DifficultyName == wanted.DifficultyName));

        /// <summary>A comparison as it is carried from one editor to the next.</summary>
        public record State(BeatmapInfo Open, BeatmapInfo Other, bool HideFreestyle, bool BackingVocals);
    }
}

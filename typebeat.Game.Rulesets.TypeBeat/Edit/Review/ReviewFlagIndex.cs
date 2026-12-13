// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// The shown flags resolved against the map, grouped the way the line list and the timeline draw them. Call
    /// <see cref="Update(IReadOnlyList{APIMapReviewFlag}, int, IReadOnlyList{LyricLine}, int)"/> every frame: it
    /// resolves again only when the flags' or the lines' revision changed, and otherwise does nothing and allocates
    /// nothing. The lists it hands out are reused across rebuilds, so read them again after each update rather than
    /// keeping them.
    /// </summary>
    public sealed class ReviewFlagIndex
    {
        private static readonly IReadOnlyList<ReviewFlagEntry> none = Array.Empty<ReviewFlagEntry>();

        private readonly List<List<ReviewFlagEntry>> perLine = new List<List<ReviewFlagEntry>>();
        private readonly List<ReviewFlagEntry> placed = new List<ReviewFlagEntry>();
        private readonly List<ReviewFlagEntry> unplaced = new List<ReviewFlagEntry>();
        private readonly List<ReviewFlagEntry> settings = new List<ReviewFlagEntry>();
        private readonly Dictionary<long, ResolvedAnchor> anchors = new Dictionary<long, ResolvedAnchor>();
        private readonly List<LyricLine> projectedLines = new List<LyricLine>();

        private bool built;
        private int flagsRevision;
        private int linesRevision;
        private int lineCount;

        /// <summary>Increases every time the index is rebuilt, so a consumer can redraw only then.</summary>
        public int Revision { get; private set; }

        /// <summary>
        /// Every word and lines flag that has a place in the lines (exact, moved or changed), in the order given.
        /// </summary>
        public IReadOnlyList<ReviewFlagEntry> TimelineEntries => placed;

        /// <summary>
        /// The flags with no place in the lines: whole-difficulty and whole-set flags, then those whose word or line
        /// could not be found any more, each group in the order given. Setting flags are not among them; they are in
        /// <see cref="SettingEntries"/>.
        /// </summary>
        public IReadOnlyList<ReviewFlagEntry> UnanchoredAndDetached => unplaced;

        /// <summary>
        /// The flags on a field of the setup or timing screen, in the order given. They have no place in the lines
        /// (each is <see cref="ReviewAnchorState.Unanchored"/>), and are drawn on those screens rather than with the
        /// lyrics.
        /// </summary>
        public IReadOnlyList<ReviewFlagEntry> SettingEntries => settings;

        /// <summary>
        /// The flags on line <paramref name="lineIndex"/>, in the order given: its word flags and every lines flag whose
        /// run covers it. Empty for a line without flags or an index outside the lines.
        /// </summary>
        public IReadOnlyList<ReviewFlagEntry> OnLine(int lineIndex) =>
            lineIndex >= 0 && lineIndex < lineCount ? perLine[lineIndex] : none;

        /// <summary>Where the flag with <paramref name="key"/> (see <see cref="APIMapReviewFlag.Key"/>) points.</summary>
        public bool TryGetAnchor(long key, out ResolvedAnchor anchor) => anchors.TryGetValue(key, out anchor);

        /// <summary>
        /// Resolves <paramref name="flags"/> against <paramref name="lines"/> when either revision differs from the last
        /// call (or on the first call).
        /// </summary>
        public void Update(IReadOnlyList<APIMapReviewFlag> flags, int flagsRevision, IReadOnlyList<LyricLine> lines, int linesRevision)
        {
            if (built && flagsRevision == this.flagsRevision && linesRevision == this.linesRevision)
                return;

            built = true;
            this.flagsRevision = flagsRevision;
            this.linesRevision = linesRevision;

            rebuild(flags, lines);
        }

        /// <summary>
        /// As <see cref="Update(IReadOnlyList{APIMapReviewFlag}, int, IReadOnlyList{LyricLine}, int)"/>, for the
        /// editor's ordered hit objects (<see cref="EditorLineSnapshot.Lines"/> with its
        /// <see cref="EditorLineSnapshot.Revision"/>). Their lines are read again only when the revision changed.
        /// </summary>
        public void Update(IReadOnlyList<APIMapReviewFlag> flags, int flagsRevision, IReadOnlyList<TypeBeatHitObject> lines, int linesRevision)
        {
            if (!built || linesRevision != this.linesRevision)
            {
                projectedLines.Clear();

                for (int i = 0; i < lines.Count; i++)
                    projectedLines.Add(lines[i].Line);
            }

            Update(flags, flagsRevision, projectedLines, linesRevision);
        }

        private void rebuild(IReadOnlyList<APIMapReviewFlag> flags, IReadOnlyList<LyricLine> lines)
        {
            Revision++;

            lineCount = lines.Count;

            while (perLine.Count < lineCount)
                perLine.Add(new List<ReviewFlagEntry>());

            for (int i = 0; i < perLine.Count; i++)
                perLine[i].Clear();

            placed.Clear();
            unplaced.Clear();
            settings.Clear();
            anchors.Clear();

            int unanchoredCount = 0;

            for (int f = 0; f < flags.Count; f++)
            {
                var flag = flags[f];
                var anchor = ReviewAnchorResolver.Resolve(flag, lines);
                var entry = new ReviewFlagEntry(flag, anchor);

                anchors[flag.Key] = anchor;

                if (ReviewFlags.ScopeOf(flag) == ReviewFlagScope.Setting)
                {
                    settings.Add(entry);
                    continue;
                }

                switch (anchor.State)
                {
                    case ReviewAnchorState.Unanchored:
                        unplaced.Insert(unanchoredCount++, entry);
                        break;

                    case ReviewAnchorState.Detached:
                        unplaced.Add(entry);
                        break;

                    default:
                        placed.Add(entry);

                        for (int l = anchor.LineIndex; l < anchor.LineIndex + anchor.LineCount; l++)
                            perLine[l].Add(entry);

                        break;
                }
            }
        }
    }
}

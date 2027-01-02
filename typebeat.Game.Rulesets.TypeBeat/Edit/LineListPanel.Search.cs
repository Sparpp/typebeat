// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osuTK.Graphics;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// Find and replace over the lines, in the text the list shows: the lyrics with their backing vocals, or the original
    /// script while that is shown. Going to a match goes to its line as clicking the row does; typing a search only brings
    /// the nearest match into view.
    /// </summary>
    public partial class LineListPanel
    {
        // Level with the first row, and clear of the scrollbar.
        private const float search_top = 8;
        private const float search_right_inset = 19;

        /// <summary>What is behind text a search found, and behind the match gone to.</summary>
        internal static readonly Color4 MATCH_COLOUR = new Color4(234, 92, 0, 110);

        internal static readonly Color4 CURRENT_MATCH_COLOUR = new Color4(190, 120, 0, 255);

        public readonly LyricSearchBar Search;

        [Resolved]
        private EditorClock editorClock { get; set; } = null!;

        [Resolved(canBeNull: true)]
        private LyricReviewState? review { get; set; }

        private readonly record struct SearchMatch(TypeBeatHitObject HitObject, int Order, Match Match);

        private readonly List<SearchMatch> matches = new List<SearchMatch>();
        private int currentMatch = -1;

        // Where the search looks from: the first match here or after it is the current one.
        private (int Order, int Position) searchFrom;

        // The lines "find in selection" was switched on for. Going to a match changes the selection itself.
        private List<TypeBeatHitObject>? searchScope;

        // How many lines the map had when they were last found in it, and its revision then.
        private int scopeLineCount;
        private int scopeRevision;

        // What to do with the current match once the search has run over the lines as they now are.
        private bool goToMatch;
        private bool scrollToMatch;

        private bool searchChanged;
        private int searchedRevision = -1;
        private bool searchedOriginal;

        // A line is immutable, so its text is only made again once the line was edited.
        private Dictionary<LyricLine, (string Box, string Shown)> searchTexts = new Dictionary<LyricLine, (string, string)>();

        private float headerHeight;
        private float listTop = -1;

        protected override void LoadComplete()
        {
            base.LoadComplete();

            Search.Open.BindValueChanged(_ => queryChanged());
            Search.Query.BindValueChanged(_ => queryChanged());
            Search.MatchCase.BindValueChanged(_ => queryChanged());
            Search.WholeWord.BindValueChanged(_ => queryChanged());
            Search.UseRegex.BindValueChanged(_ => queryChanged());
            Search.InSelection.BindValueChanged(e =>
            {
                searchScope = null;

                if (e.NewValue)
                {
                    var snapshot = EditorLineSnapshot.For(editorBeatmap);

                    searchScope = state.SelectedLinesInOrder(snapshot.Lines);
                    scopeLineCount = snapshot.Lines.Count;
                    scopeRevision = snapshot.Revision;

                    if (searchScope.Count == 0 && state.ActiveLine.Value is TypeBeatHitObject active)
                        searchScope.Add(active);
                }

                queryChanged();
            });

            void queryChanged()
            {
                searchChanged = true;
                scrollToMatch = Search.Open.Value;
            }
        }

        /// <summary>Opens the search, on the lyric text selected in a row if there is any, looking from the active line on.</summary>
        public void OpenSearch()
        {
            string? selected = rows.Select(r => r.SelectedText).FirstOrDefault(t => t.Length > 0);

            if (!Search.Open.Value || selected != null)
                searchFrom = (state.ActiveLine.Value is TypeBeatHitObject active ? Math.Max(0, displayed.IndexOf(active)) : 0, 0);

            Search.Show(selected);
        }

        private void updateSearch(EditorLineSnapshot snapshot)
        {
            Search.AvailableWidth = DrawWidth - search_right_inset - search_top;
            Search.Y = headerHeight + search_top;

            updateListTop();
            rebindScope(snapshot);

            if (!searchChanged && (!Search.Open.Value || (searchedRevision == snapshot.Revision && searchedOriginal == state.ShowOriginalLyrics.Value)))
                return;

            if (searchedOriginal != state.ShowOriginalLyrics.Value)
                searchTexts.Clear();

            searchChanged = false;
            searchedRevision = snapshot.Revision;
            searchedOriginal = state.ShowOriginalLyrics.Value;

            bool invalid = !findMatches(snapshot.Lines);

            currentMatch = matches.FindIndex(m => (m.Order, m.Match.Index).CompareTo(searchFrom) >= 0);

            if (currentMatch < 0 && matches.Count > 0)
                currentMatch = 0;

            showMatches(invalid);

            if (goToMatch)
                presentMatch();
            else if (scrollToMatch)
                scrollToCurrentMatch();

            goToMatch = scrollToMatch = false;
        }

        /// <summary>
        /// The list starts under the open bar, so no line is ever behind it. The magnifying glass lies over the end of the
        /// first row, except while a review shows flags, which sit at the end of the rows. Neither is there in a comparison.
        /// </summary>
        private void updateListTop()
        {
            float top = headerHeight + (comparing ? 0
                : Search.Open.Value ? search_top + Search.OpenHeight
                : review?.Index.TimelineEntries.Count > 0 ? search_top + LyricSearchBar.ICON_SIZE
                : 0);

            if (top == listTop)
                return;

            listArea.TransformTo(nameof(listArea.Padding), new MarginPadding { Top = top }, listTop < 0 ? 0 : 200, Easing.OutQuint);
            listTop = top;
        }

        /// <summary>
        /// Finds the lines of "find in selection" again after an edit: an undo replaces every line's object, and a line that
        /// was deleted or merged into another leaves the selection.
        /// </summary>
        private void rebindScope(EditorLineSnapshot snapshot)
        {
            if (searchScope == null || scopeRevision == snapshot.Revision)
                return;

            searchScope = rebound(searchScope, snapshot.Lines, scopeLineCount);
            scopeLineCount = snapshot.Lines.Count;
            scopeRevision = snapshot.Revision;
        }

        // On its own: the method above runs on every frame, and what this one captures is created where it is declared.
        private static List<TypeBeatHitObject> rebound(List<TypeBeatHitObject> scope, IReadOnlyList<TypeBeatHitObject> lines, int lineCount)
            => scope.Select(s => lines.Contains(s) ? s : LyricEditState.Rebound(lines, s, lineCount)).OfType<TypeBeatHitObject>().ToList();

        /// <summary>Finds every match. Returns false when what is searched for is not a valid expression.</summary>
        private bool findMatches(IReadOnlyList<TypeBeatHitObject> lines)
        {
            matches.Clear();

            string query = Search.Query.Value;

            if (!Search.Open.Value || query.Length == 0)
                return true;

            var regex = LyricTextSearch.Compile(query, Search.MatchCase.Value, Search.WholeWord.Value, Search.UseRegex.Value);

            if (regex == null)
                return false;

            var texts = new Dictionary<LyricLine, (string, string)>();

            try
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    if (searchScope?.Contains(lines[i]) == false)
                        continue;

                    var text = textOf(lines[i].Line);
                    texts[lines[i].Line] = text;

                    foreach (var match in LyricTextSearch.MatchesIn(regex, text.Shown))
                        matches.Add(new SearchMatch(lines[i], i, match));
                }
            }
            catch (RegexMatchTimeoutException)
            {
                matches.Clear();
                return false;
            }

            searchTexts = texts;
            return true;
        }

        private (string Box, string Shown) textOf(LyricLine line)
        {
            if (searchTexts.TryGetValue(line, out var text))
                return text;

            string box = TypeBeatEditorOperations.LineBoxText(editorBeatmap, line, searchedOriginal);
            return searchTexts[line] = (box, LyricTextSearch.ShownTextOf(box));
        }

        private void showMatches(bool invalid = false)
        {
            Search.SetResult(currentMatch + 1, matches.Count, invalid, !state.ReadOnly.Value);
            highlightMatches();
        }

        private void highlightMatches()
        {
            int next = 0;

            foreach (LineRow row in rows)
            {
                int first = next;

                while (next < matches.Count && matches[next].HitObject == row.HitObject)
                    next++;

                row.SetSearchMatches(next == first
                    ? Array.Empty<(int, int)>()
                    : matches.GetRange(first, next - first).Select(m => (m.Match.Index, m.Match.Length)).ToArray(), currentMatch - first);
            }
        }

        private void stepSearch(int direction)
        {
            if (matches.Count == 0)
                return;

            currentMatch = (currentMatch + direction + matches.Count) % matches.Count;
            searchFrom = (matches[currentMatch].Order, matches[currentMatch].Match.Index);

            showMatches();
            presentMatch();
        }

        private void presentMatch()
        {
            if (currentMatch < 0)
                return;

            var line = matches[currentMatch].HitObject;

            state.SelectLine(line);
            editorClock.SeekSmoothlyTo(line.Line.StartTime);
            state.RequestViewSnap(line.Line.StartTime);
            scrollToCurrentMatch();
        }

        private void scrollToCurrentMatch()
        {
            if (currentMatch < 0)
                return;

            var line = matches[currentMatch].HitObject;

            // After the rows, which this frame may be rebuilding.
            ScheduleAfterChildren(() =>
            {
                if (rows.FirstOrDefault(r => r.HitObject == line) is LineRow row)
                    scroll.ScrollIntoView(row);
            });
        }

        // A press on a button takes the focus out of a row's box only after it was handled. So both of these commit the text
        // being typed there first, as it would otherwise go over the replacement.
        private void replaceCurrentMatch()
        {
            if (state.ReadOnly.Value || currentMatch < 0 || state.RefuseDuringTapPass())
                return;

            var (line, order, match) = matches[currentMatch];
            var before = line.Line;

            CommitPendingText();

            // Found again in what was typed: still this match, unless the typing took it out of its line.
            searchFrom = (order, line.Line == before ? match.Index : 0);
            updateSearch(EditorLineSnapshot.For(editorBeatmap));

            if (currentMatch < 0 || matches[currentMatch].HitObject != line)
                return;

            (line, order, match) = matches[currentMatch];

            if (!replaceIn(line, new[] { match }))
                state.Refuse();

            // On to the next match, past what was just written.
            searchFrom = (order, match.Index + LyricTextSearch.ShownTextOf(replacementFor(match)).Length);
            searchChanged = goToMatch = true;
        }

        private void replaceAllMatches()
        {
            if (state.ReadOnly.Value || matches.Count == 0 || state.RefuseDuringTapPass())
                return;

            CommitPendingText();
            updateSearch(EditorLineSnapshot.For(editorBeatmap));

            bool refused = false;
            bool changed = false;

            editorBeatmap.BeginChange();

            foreach (var line in matches.GroupBy(m => m.HitObject).ToArray())
            {
                var before = line.Key.Line;
                refused |= !replaceIn(line.Key, line.Select(m => m.Match));
                changed |= line.Key.Line != before;
            }

            // Only what can be asked for as "replace this with that everywhere".
            if (changed && matches.Count > 1 && searchScope == null && !Search.UseRegex.Value)
            {
                ReviewEditLog.Replaced(editorBeatmap, new ReviewReplace(Search.Query.Value, Search.Replacement.Value, Search.MatchCase.Value,
                    Search.WholeWord.Value, Search.PreserveCase.Value, searchedOriginal));
            }

            editorBeatmap.EndChange();

            if (refused)
                state.Refuse();

            searchChanged = true;
        }

        /// <summary>Replaces the <paramref name="found"/> matches of a line. Returns false when the line cannot take the new text.</summary>
        private bool replaceIn(TypeBeatHitObject line, IEnumerable<Match> found)
        {
            if (!editorBeatmap.HitObjects.Contains(line))
                return false;

            string before = textOf(line.Line).Box;
            string after = LyricTextSearch.ReplaceMatches(before, found, replacementFor);

            return after == before || TypeBeatEditorOperations.SetLineBoxText(editorBeatmap, line, after, searchedOriginal);
        }

        private string replacementFor(Match match)
            => LyricTextSearch.ReplacementFor(match, Search.Replacement.Value, Search.UseRegex.Value, Search.PreserveCase.Value);
    }
}

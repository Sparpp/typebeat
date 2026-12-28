// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// Copy flags and Paste flags, which the copy and paste keys (and the Edit menu's Copy and Paste) are while a review is
    /// placed: the flags on the selected words are copied, and pasted as new unsent flags onto the active line's words from
    /// its first selected word on, as the word timing paste lays copied words out (<see cref="retimeUnitRun"/>). A focused
    /// text box keeps both keys, and an open flag popover takes them first for its own flag.
    /// </summary>
    public partial class LyricComposeScreen : IKeyBindingHandler<GlobalAction>
    {
        private ReviewFlagClipboard.FlagsPayload? clipboardFlags;

        /// <summary>
        /// Whether a review is being placed, which makes the copy and paste keys copy and paste flags. Not while two difficulties
        /// are compared, as no words can be selected then.
        /// </summary>
        internal bool PlacingFlags => state.ReadOnly.Value && !state.Comparing.Value && review.Session != null;

        /// <summary>Whether the selected words carry any shown flag for Copy flags to copy.</summary>
        internal bool CanCopyFlags => selectedFlags() != null;

        /// <summary>Whether the clipboard holds flags for Paste flags to put down.</summary>
        internal bool CanPasteFlags => PlacingFlags && clipboardFlags != null;

        // The Edit menu's Copy and Paste while a review is placed: Copy flags and Paste flags, as the keys are.
        public override bool HasReviewClipboard => true;

        public override void ReviewCopy() => CopyFlags();

        public override LocalisableString ReviewCopyLabel => "Copy flags";

        public override void ReviewPaste() => PasteFlags();

        public override LocalisableString ReviewPasteLabel => "Paste flags";

        /// <summary>Keeps the Edit menu's Copy flags and Paste flags in step with the selection, the flags and the clipboard.</summary>
        private void updateFlagClipboardAvailability()
        {
            CanReviewCopy.Value = CanCopyFlags;
            CanReviewPaste.Value = CanPasteFlags;
        }

        /// <summary>
        /// Copy flags: every shown flag on the active line's selected words onto the editor's clipboard, each with which of
        /// those words it is on and the part of it. Nothing is copied when they carry none.
        /// </summary>
        internal void CopyFlags()
        {
            if (selectedFlags() is ReviewFlagClipboard.FlagsPayload payload)
                clipboard.Content.Value = ReviewFlagClipboard.Serialize(payload);
        }

        /// <summary>
        /// Paste flags: the copied flags as new unsent flags on the active line, the first copied word's onto its first
        /// selected word and the rest after it in order, as one step of Undo. A flag whose word or subdivision the line
        /// does not have is left out, as is what the popover's paste would not carry (<see cref="ReviewFlagClipboard.PlacedFlag.PlaceOn"/>);
        /// past the review's room for flags the rest are left out too, and the editor says the limit is reached. One flag on its own
        /// is looked for in the rest of the mapset, as one placed by hand is.
        /// </summary>
        internal void PasteFlags()
        {
            var session = review.Session;

            if (!PlacingFlags || session == null || clipboardFlags == null || state.ActiveLine.Value is not TypeBeatHitObject active)
                return;

            int first = state.SelectedUnitIndices.Count > 0 ? state.SelectedUnitIndices.Min() : state.SelectedUnitIndex.Value;
            var lines = orderedLyricLines(out int lineIndex, active);

            if (lineIndex < 0 || first < 0 || first >= active.Line.Units.Count)
            {
                state.Refuse();
                return;
            }

            var pasted = new List<APIMapReviewFlag>();

            foreach (var copied in clipboardFlags.Flags)
            {
                if (copied.PlaceOn(lines, lineIndex, first + copied.Word) is APIMapReviewFlag flag)
                    pasted.Add(flag);
            }

            if (pasted.Count == 0)
            {
                state.Refuse();
                return;
            }

            var added = session.AddDrafts(pasted);

            if (added.Count < pasted.Count)
                refuse(EditorReviewStrings.ReviewFull.ToString());
            else if (added.Count == 1)
                session.LookForRepeats(added[0]);
        }

        /// <summary>
        /// The shown word flags on the active line's selected words, in word order and then in the order shown, or null
        /// when there are none (or no review is being placed).
        /// </summary>
        private ReviewFlagClipboard.FlagsPayload? selectedFlags()
        {
            if (!PlacingFlags || state.ActiveLine.Value is not TypeBeatHitObject active)
                return null;

            var words = state.SelectedUnitsInOrder(active.Line.Units.Count);
            var lines = orderedLyricLines(out int lineIndex, active);

            if (words.Length == 0 || lineIndex < 0)
                return null;

            review.Refresh();

            var entries = review.Index.OnLine(lineIndex);
            var payload = new ReviewFlagClipboard.FlagsPayload();

            for (int w = 0; w < words.Length; w++)
            {
                var unit = lines[lineIndex].Units[words[w]];

                foreach (var entry in entries)
                {
                    if (ReviewFlags.ScopeOf(entry.Flag) != ReviewFlagScope.Word || entry.Anchor.LineIndex != lineIndex || entry.Anchor.UnitIndex != words[w])
                        continue;

                    var part = ReviewFlags.PartOf(entry.Flag);
                    int boundaryIndex = entry.Anchor.BoundaryIndex;
                    double? anchorMs = entry.Flag.AnchorMs;

                    // A subdivision flag whose subdivision is gone points at the whole word, as its pin shows.
                    if (part == ReviewFlagPart.Boundary && boundaryIndex < 0)
                    {
                        part = ReviewFlagPart.Whole;
                        anchorMs = null;
                    }

                    if (part == ReviewFlagPart.Unknown)
                        continue;

                    double spot = part switch
                    {
                        ReviewFlagPart.End => unit.EndTime,
                        ReviewFlagPart.Boundary => unit.SyllableBoundaries[boundaryIndex],
                        _ => unit.StartTime,
                    };

                    payload.Flags.Add(ReviewFlagClipboard.PlacedFlag.Of(entry.Flag, w, part, boundaryIndex, anchorMs ?? spot));
                }
            }

            return payload.Flags.Count > 0 ? payload : null;
        }

        /// <summary>The lyric lines in order, with the index of <paramref name="hitObject"/>'s among them (-1 when it is gone).</summary>
        private List<LyricLine> orderedLyricLines(out int index, TypeBeatHitObject hitObject)
        {
            var ordered = EditorLineSnapshot.For(EditorBeatmap).Lines;
            var lines = new List<LyricLine>(ordered.Count);

            index = -1;

            for (int i = 0; i < ordered.Count; i++)
            {
                if (ordered[i] == hitObject)
                    index = i;

                lines.Add(ordered[i].Line);
            }

            return lines;
        }

        /// <summary>
        /// The back key while something is selected, the find key, and the paste key while a review is placed: Paste flags (the editor would refuse its own paste then).
        /// </summary>
        public bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            if (e.Action == GlobalAction.Back)
                return !e.Repeat && dropSelection();

            if (e.Action == GlobalAction.EditorFind)
                return !e.Repeat && openSearch();

            if (e.Action != GlobalAction.EditorPaste || !PlacingFlags || GetContainingInputManager()?.FocusedDrawable is TextBox)
                return false;

            if (!e.Repeat)
                PasteFlags();

            return true;
        }

        public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
        {
        }

        /// <summary>
        /// The copy key while a review is placed: Copy flags. Taken even when the words carry no flag, so a stray press does
        /// not put the words on the clipboard in place of flags copied before.
        /// </summary>
        private bool copyFlagsKey(KeyBindingPressEvent<PlatformAction> e)
        {
            if (e.Action != PlatformAction.Copy || !PlacingFlags || GetContainingInputManager()?.FocusedDrawable is TextBox)
                return false;

            if (!e.Repeat)
                CopyFlags();

            return true;
        }
    }
}

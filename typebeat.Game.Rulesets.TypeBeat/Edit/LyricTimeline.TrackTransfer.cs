// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// DRAGGING WORDS ACROSS THE TRACKS. The body of a word block (or of the selection it belongs to)
    /// dragged up into the backing lane, or of a backing block dragged down into the main track, moves
    /// those words onto that track on release (<see cref="TypeBeatEditorOperations.MoveWordsToBacking"/>,
    /// <see cref="TypeBeatEditorOperations.MoveBackingToMain"/>), with their times exactly as they were:
    /// while the cursor is over the other track the drag shows the words back where they started,
    /// however far it has also moved sideways, and lights the track they would land on. Back over
    /// their own track, the drag is the ordinary move again. Only a body drag crosses; an edge being
    /// resized stays on its track wherever the cursor goes. A drop the operation refuses (an overlap,
    /// the line's last typed word) changes nothing and flashes the usual refusal.
    ///
    /// <para>Which track the cursor is over is decided as a click in empty space decides it
    /// (<see cref="trackAt"/>): the top <see cref="BACKING_LANE_HEIGHT"/> of the strip is the backing
    /// lane, whichever of its stacked tracks shows there; the rest is the main track.</para>
    /// </summary>
    public partial class LyricTimeline
    {
        /// <summary>The track a cross-track drag would drop its words on right now (lit, whichever track is selected), or none.</summary>
        private LyricTrack? trackDropTarget;

        /// <summary>The track a screen-space point on the strip is over: the backing lane at the top, the main track below it.</summary>
        private LyricTrack trackAt(Vector2 screenSpacePosition)
            => ToLocalSpace(screenSpacePosition).Y < DrawHeight * BACKING_LANE_HEIGHT ? LyricTrack.Backing : LyricTrack.Main;

        /// <summary>The track a cross-track drag is offering right now (test support).</summary>
        internal LyricTrack? TrackDropTarget => trackDropTarget;

        /// <summary>
        /// Puts the typed words at <paramref name="unitIndices"/> of <paramref name="hitObject"/>'s line on its
        /// backing track and selects what they became there, or refuses. Each new piece is placed over
        /// where its letters sat, against the line's measured width in gameplay; until that is measured,
        /// on its default place.
        /// </summary>
        private void dropOnBacking(TypeBeatHitObject hitObject, IReadOnlyList<int> unitIndices)
        {
            double? share = BackingLineEdges(hitObject) is { } edges ? edges.End - edges.Start : null;

            if (TypeBeatEditorOperations.MoveWordsToBacking(editorBeatmap, hitObject, unitIndices, share) is not { Length: > 0 } landed)
            {
                state.Refuse();
                return;
            }

            if (state.ActiveLine.Value == hitObject)
                state.SetBackingSelection(landed, landed[0]);
            else
                state.SelectLineAtBackingWord(hitObject, landed[0]);
        }

        /// <summary>Puts the backing words at <paramref name="backingIndices"/> of <paramref name="hitObject"/>'s line on its main track and selects the words they became, or refuses.</summary>
        private void dropOnMain(TypeBeatHitObject hitObject, IReadOnlyList<int> backingIndices)
        {
            if (TypeBeatEditorOperations.MoveBackingToMain(editorBeatmap, hitObject, backingIndices) is not { Length: > 0 } landed)
            {
                state.Refuse();
                return;
            }

            if (state.ActiveLine.Value == hitObject)
                state.SetUnitSelection(landed, landed[0]);
            else
                state.SelectLineAtWord(hitObject, landed[0]);
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using typebeat.Game.Rulesets.TypeBeat.Objects;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// What the right-click menus of the word strip (LyricTimeline.ContextMenus.cs) and the line list
    /// (LineListPanel.ContextMenu.cs) ask of the screen: the same paths its keys run, reachable from a menu item.
    /// </summary>
    public partial class LyricComposeScreen
    {
        /// <summary>The panel whose word and line buttons the menus' items press.</summary>
        internal ActiveLineDetailPanel DetailPanel => detailPanel;

        /// <summary>Whether a menu may change the map: not while it is under review, nor during a tap pass (when every editing key is refused).</summary>
        internal bool MenuCanEdit => !state.ReadOnly.Value && !tapOverlay.Active;

        /// <summary>
        /// Makes what a right-click just selected active NOW rather than on the next frame, by the rule every frame applies
        /// (<see cref="updateActiveLine"/>), so the menu it opens is built against the selection it will act on: a word on
        /// another line is selected only once its line is active. While the song plays the line under the playhead stays
        /// active, as it does for a left click.
        /// </summary>
        internal void ApplySelection() => updateActiveLine();

        /// <summary>Whether Delete would delete anything right now (see <see cref="deleteSelection"/>).</summary>
        internal bool CanDeleteSelection => selectedDeletion() != null;

        /// <summary>Delete, as the key presses it.</summary>
        internal void DeleteSelection() => deleteSelection();

        /// <summary>Copies <paramref name="lines"/> as Copy copies a line selection.</summary>
        internal void CopyLines(IReadOnlyList<TypeBeatHitObject> lines) => copyLines(lines);

        /// <summary>Deletes <paramref name="lines"/> as Delete deletes a line selection.</summary>
        internal void DeleteLines(IReadOnlyList<TypeBeatHitObject> lines)
        {
            if (MenuCanEdit)
                deleteLines(lines);
        }

        /// <summary>Whether the clipboard holds copied LINES (and nothing else Paste timings would take first).</summary>
        internal bool ClipboardHoldsLines => clipboardLines != null && clipboardUnits == null && clipboardBacking == null;

        /// <summary>Whether the clipboard holds a copied run of words, which Paste inserts.</summary>
        internal bool ClipboardHoldsWords => clipboardUnits != null;

        /// <summary>Lays the copied lines' timing over <paramref name="targets"/>, as <see cref="PasteTimings"/> does over its targets.</summary>
        internal void PasteLineTimingsOnto(IReadOnlyList<TypeBeatHitObject> targets)
        {
            if (!MenuCanEdit || clipboardLines is not LyricTimingClipboard.LineTimingsPayload lines)
                return;

            TypeBeatEditorOperations.PasteLineTimings(EditorBeatmap, targets, lines);
        }

        /// <summary>
        /// The word paste (<see cref="Paste"/> with copied words) into <paramref name="line"/> at <paramref name="time"/>
        /// instead of the active line at the playhead, with the same result: the inserted words selected, or the refusal
        /// flashed and shown.
        /// </summary>
        internal void PasteWordsAt(TypeBeatHitObject line, double time)
        {
            if (!MenuCanEdit || clipboardUnits is not LyricTimingClipboard.UnitTimingsPayload words)
                return;

            showWordPasteResult(TypeBeatEditorOperations.PasteWordsAtTime(EditorBeatmap, line, time, words));
        }

        /// <summary>The R key: replays the active line.</summary>
        internal void ReplayActiveLine()
        {
            if (state.ActiveLine.Value is TypeBeatHitObject line)
                replayLine(line);
        }
    }
}

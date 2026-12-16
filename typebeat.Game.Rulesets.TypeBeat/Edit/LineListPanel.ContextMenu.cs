// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using static typebeat.Game.Rulesets.TypeBeat.Edit.LyricMenuItems;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    public partial class LineListPanel
    {
        /// <summary>
        /// A row's right-click menu. A right-click on a row outside the line selection selects that line, as a click does
        /// but without the seek; inside a multi-line selection it keeps it, and the menu acts on every selected line. While
        /// a review is placed it offers Copy alone.
        /// </summary>
        public partial class LineRow : IHasContextMenu
        {
            [Resolved]
            private LyricComposeScreen compose { get; set; } = null!;

            public MenuItem[]? ContextMenuItems
            {
                get
                {
                    bool selected = state.MultiSelectedLines.Count > 0 ? state.MultiSelectedLines.Contains(HitObject) : state.SelectedLine.Value == HitObject;

                    if (!selected)
                        state.SelectLine(HitObject);

                    // Taken now, so the menu acts on the lines it was opened on even once playback has moved the
                    // selection on; an undo in between leaves only the lines still in the map.
                    var lines = state.SelectedLinesInOrder(TypeBeatEditorOperations.OrderedLines(editorBeatmap));

                    if (lines.Count == 0)
                        return null;

                    List<TypeBeatHitObject> live() => lines.Where(editorBeatmap.HitObjects.Contains).ToList();

                    var copy = Item(CommonStrings.Copy, true, () => compose.CopyLines(live()), new Hotkey(PlatformAction.Copy));

                    if (state.ReadOnly.Value)
                        return new MenuItem[] { copy };

                    bool editable = compose.MenuCanEdit;

                    return new MenuItem[]
                    {
                        copy,
                        Item("Paste timings", editable && compose.ClipboardHoldsLines, () => compose.PasteLineTimingsOnto(live()), new Hotkey(GlobalAction.EditorPasteTimings)),
                        // Always greyed: the editor's Clone copies the selection and pastes it straight back, and a copied
                        // line pastes onto the selected lines it came from, which changes nothing.
                        Item(CommonStrings.Clone, false, () =>
                        {
                            compose.Copy();
                            compose.Paste();
                        }, new Hotkey(GlobalAction.EditorCloneSelection)),
                        Separator(),
                        Item("Merge next line", editable && lines.Count == 1 && TypeBeatEditorOperations.CanMergeWithNext(editorBeatmap, lines[0]), () =>
                        {
                            if (compose.MenuCanEdit && live() is { Count: 1 } line)
                                TypeBeatEditorOperations.MergeWithNext(editorBeatmap, line[0]);
                        }, Shortcut(InputKey.M)),
                        Item("Quantize line", editable, () =>
                        {
                            if (compose.MenuCanEdit)
                                compose.DetailPanel.QuantizeLines(live());
                        }),
                        Item("Delete line", editable, () => compose.DeleteLines(live()), type: MenuItemType.Destructive),
                    };
                }
            }
        }
    }
}

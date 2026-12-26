// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using osuTK;
using osuTK.Input;
using static typebeat.Game.Rulesets.TypeBeat.Edit.LyricMenuItems;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// THE STRIP'S RIGHT-CLICK MENUS. A right-click on something that is not selected selects it first, as a left click
    /// would (switching the active line and the track with it), but never seeks; one inside the selection keeps it, and
    /// the menu acts on all of it.
    /// <list type="bullet">
    /// <item>A word block on either track, and every handle drawn on a word (a subdivision, a rest's edges, a hold's
    /// edges and ticks, a backing word's divider and anchor): the WORD menu, whose items are the word and line buttons
    /// and keys, plus moving the words to the other track as a drag across the tracks does.</item>
    /// <item>Empty strip space: a line added, or copied words pasted, at the time right-clicked, not the playhead.</item>
    /// <item>While a review is being placed (the map is read-only) a word offers flagging it, copying and replaying its
    /// line, and nothing else has a menu; a flag offers copying and withdrawing it, whether placing or not.</item>
    /// </list>
    ///
    /// <para>The editor's context menu container takes the right press, so every handle here leaves that button alone
    /// (<see cref="ownsPress"/>). The container asks the front-most target under the cursor for its items, once per
    /// right-click, and that is where the selecting is done: in a press handler it would also run on what lies behind
    /// the target (the line band behind a word picks the track again, dropping a backing selection).</para>
    /// </summary>
    public partial class LyricTimeline : IHasContextMenu
    {
        [Resolved]
        private LyricComposeScreen compose { get; set; } = null!;

        /// <summary>Whether a handle on the strip takes a press for itself: every button but the right one, which opens these menus.</summary>
        private static bool ownsPress(MouseDownEvent e) => e.Button != MouseButton.Right;

        /// <summary>Empty space: the strip's own menu, where nothing under the cursor (a word, a handle on one, a flag) has one.</summary>
        public MenuItem[]? ContextMenuItems => emptySpaceMenu();

        private MenuItem[]? emptySpaceMenu()
        {
            if (state.ReadOnly.Value || GetContainingInputManager() is not InputManager input)
                return null;

            var position = input.CurrentState.Mouse.Position;
            double time = SnapToGrid(TimeAt(ToLocalSpace(position).X));
            var line = bandAt(position);

            // What a left click here selects (the line whose band it is, and the track), without its seek.
            if (line != null)
            {
                state.DropSection();
                state.SelectedLine.Value = line;
            }

            selectTrackAt(position);
            compose.ApplySelection();

            bool editable = compose.MenuCanEdit;

            // Past either end of the map there is no line under the cursor, and the active one stands in, as it does for Paste.
            var pasteLine = line ?? state.ActiveLine.Value;

            // Copied backing words have no such way to extend the map: they only go into the line under the cursor.
            bool canPaste = compose.ClipboardHoldsWords || (line != null && compose.ClipboardHoldsBackingWords);

            return new MenuItem[]
            {
                // The "add line" button's, at the time right-clicked (snapped as a click there seeks).
                Item("Add line here", editable && TypeBeatEditorOperations.CanAddLineAt(editorBeatmap, time), () =>
                {
                    if (compose.MenuCanEdit)
                        compose.DetailPanel.AddLineAt(time);
                }),
                // The word paste, into the line right-clicked at the time right-clicked: what a click there and Paste do.
                Item("Paste words here", editable && pasteLine != null && state.ActiveLine.Value == pasteLine && canPaste, () =>
                {
                    if (pasteLine != null && state.ActiveLine.Value == pasteLine)
                        compose.PasteWordsAt(pasteLine, time);
                }),
            };
        }

        /// <summary>The line whose band a press at <paramref name="screenSpacePosition"/> lands on, or null outside every band.</summary>
        private TypeBeatHitObject? bandAt(Vector2 screenSpacePosition)
        {
            for (int i = bands.Count - 1; i >= 0; i--)
            {
                if (takesInputAt(bands[i], screenSpacePosition))
                    return bands[i].HitObject;
            }

            return null;
        }

        /// <summary>The word menu of word <paramref name="index"/> of <paramref name="hitObject"/>'s line (the main track).</summary>
        private MenuItem[]? wordMenu(TypeBeatHitObject hitObject, int index)
        {
            if (state.ReadOnly.Value || index >= hitObject.Line.Units.Count)
                return null;

            state.DropSection();

            // Inside the selection it is kept, with this word the one "here" means (a split goes before it). Anything
            // else is selected as a click selects it.
            if (state.ActiveLine.Value == hitObject && !state.BackingTrackSelected && state.SelectedUnitIndices.Contains(index))
                state.SelectedUnitIndex.Value = index;
            else
            {
                if (state.ActiveLine.Value != hitObject)
                    state.SelectLineAtWord(hitObject, index);
                else
                    state.SelectUnit(index);

                compose.ApplySelection();
            }

            // A move to the backing track places each word over its letters by the line's width in gameplay, which
            // asking for starts measuring, as a drag over the lane does.
            _ = BackingLineEdges(hitObject);

            return wordItems(hitObject, backing: false);
        }

        /// <summary>The word menu of backing word <paramref name="index"/> of <paramref name="hitObject"/>'s line (any piece of it).</summary>
        private MenuItem[]? backingWordMenu(TypeBeatHitObject hitObject, int index)
        {
            var words = hitObject.Line.BackingVocals;

            if (state.ReadOnly.Value || index >= words.Count)
                return null;

            state.DropSection();

            int head = BackingVocals.RunStart(words, index);

            if (state.ActiveLine.Value == hitObject && state.BackingTrackSelected && state.SelectedBackingIndices.Contains(head))
                state.SelectedBackingIndex.Value = head;
            else
            {
                selectBackingWord(hitObject, head);
                compose.ApplySelection();
            }

            return wordItems(hitObject, backing: true);
        }

        /// <summary>
        /// The word menu's items, for the selection on <paramref name="hitObject"/>'s line. Each runs the button's or key's
        /// own code on the selection as it is when the item is clicked, and only while that line is still the active one.
        /// </summary>
        private MenuItem[] wordItems(TypeBeatHitObject hitObject, bool backing)
        {
            var panel = compose.DetailPanel;
            var line = hitObject.Line;

            // Where the selection landed: while the song plays, the line under the playhead stays the active one
            // instead, and then nothing here applies.
            bool here = state.ActiveLine.Value == hitObject;
            bool editable = here && compose.MenuCanEdit;
            bool wordTiming = hitObject.Granularity != TimingGranularity.Line;
            var lineActions = panel.AvailableLineActions();
            var actions = panel.AvailableWordActions();
            int words = state.SelectedUnitsInOrder(line.Units.Count).Length;
            int backingWords = state.SelectedBackingInOrder(line.BackingVocals.Count).Length;

            Action onThisLine(Action action) => () =>
            {
                if (state.ActiveLine.Value == hitObject)
                    action();
            };

            return new MenuItem[]
            {
                Item(CommonStrings.Copy, here, onThisLine(compose.Copy), new Hotkey(PlatformAction.Copy)),
                Item("Paste timings", editable && compose.CanPasteTimings.Value, onThisLine(compose.PasteTimings), new Hotkey(GlobalAction.EditorPasteTimings)),
                Item("Delete", here && compose.CanDeleteSelection, onThisLine(compose.DeleteSelection), new Hotkey(PlatformAction.Delete), MenuItemType.Destructive),
                Separator(),
                Item("Subdivide", editable && actions.Subdivide, onThisLine(panel.SubdivideSelectedWords), Shortcut(InputKey.D)),
                Item("Unsubdivide", editable && actions.Unsubdivide, onThisLine(panel.UnsubdivideSelectedWords)),
                Item("Insert pause", editable && actions.InsertPause, onThisLine(panel.InsertPauseOnSelectedWords), Shortcut(InputKey.P)),
                Item("Ripple trim", editable && !backing && panel.RippleTrimTarget() >= 0, onThisLine(panel.RippleTrim), Shortcut(InputKey.W)),
                Item("Freestyle", editable && actions.Freestyle, onThisLine(panel.ConvertSelectedWordsToFreestyle)),
                Item("Quantize", editable && actions.Quantize, onThisLine(panel.QuantizeSelectedWords), Shortcut(InputKey.Q)),
                Separator(),
                Item("Split line here", editable && lineActions.SplitLine, onThisLine(panel.SplitAtSelectedWord), Shortcut(InputKey.S)),
                Item("Merge next line", editable && lineActions.MergeNext, onThisLine(panel.MergeNext), Shortcut(InputKey.M)),
                Separator(),
                // The drag across the tracks, with the words kept where they are sung. A line needs a word left to type.
                backing
                    ? Item("Move to main track", editable && wordTiming && backingWords > 0,
                        onThisLine(() => dropOnMain(hitObject, state.SelectedBackingInOrder(hitObject.Line.BackingVocals.Count))))
                    : Item("Move to backing track", editable && wordTiming && words > 0 && words < line.Units.Count,
                        onThisLine(() => dropOnBacking(hitObject, state.SelectedUnitsInOrder(hitObject.Line.Units.Count)))),
            };
        }

        private partial class WordBlock : IHasContextMenu
        {
            public MenuItem[]? ContextMenuItems => strip.wordMenu(hitObject, index);
        }

        private partial class SyllableHandle : IHasContextMenu
        {
            public MenuItem[]? ContextMenuItems => strip.wordMenu(hitObject, unitIndex);
        }

        private partial class PauseEdgeHandle : IHasContextMenu
        {
            public MenuItem[]? ContextMenuItems => strip.wordMenu(hitObject, unitIndex);
        }

        private abstract partial class HoldHandle : IHasContextMenu
        {
            public MenuItem[]? ContextMenuItems => Strip.wordMenu(HitObject, UnitIndex);
        }

        private partial class BackingBlock : IHasContextMenu
        {
            public MenuItem[]? ContextMenuItems => strip.backingWordMenu(HitObject, Index);
        }

        private partial class BackingDivider : IHasContextMenu
        {
            public MenuItem[]? ContextMenuItems => strip.backingWordMenu(HitObject, Index);
        }

        private partial class BackingAnchor : IHasContextMenu
        {
            public MenuItem[]? ContextMenuItems => strip.backingWordMenu(HitObject, Index);
        }

        internal partial class ReviewLayer : IHasContextMenu
        {
            [Resolved(canBeNull: true)]
            private EditorClipboard? clipboard { get; set; }

            /// <summary>
            /// While a review is placed, the layer takes every right-click on the strip as it takes every press: a word
            /// (or its edge or subdivision, which a click there would flag) offers flagging it as that click does, copying
            /// the flags on the selected words, pasting copied flags onto them and replaying its line; anything else has no
            /// menu, and no edit is ever offered.
            /// </summary>
            public MenuItem[]? ContextMenuItems
            {
                get
                {
                    if (!placing || GetContainingInputManager() is not InputManager input)
                        return null;

                    var pick = pickAt(input.CurrentState.Mouse.Position);

                    if (pick.HitObject is not TypeBeatHitObject hitObject || pick.What is not (PickKind.Word or PickKind.WordEdge or PickKind.Subdivision))
                        return Array.Empty<MenuItem>();

                    if (state.ActiveLine.Value == hitObject && !state.BackingTrackSelected && state.SelectedUnitIndices.Contains(pick.UnitIndex))
                        state.SelectedUnitIndex.Value = pick.UnitIndex;
                    else
                    {
                        select(pick);
                        strip.compose.ApplySelection();
                    }

                    bool here = state.ActiveLine.Value == hitObject;

                    return new MenuItem[]
                    {
                        Item("Flag this word", review?.Session != null, () =>
                        {
                            // As a click on it does, and not once placing has stopped.
                            if (!placing)
                                return;

                            select(pick);
                            open(pick, null);
                        }),
                        Item("Copy flags", here && strip.compose.CanCopyFlags, () =>
                        {
                            if (state.ActiveLine.Value == hitObject)
                                strip.compose.CopyFlags();
                        }, new Hotkey(PlatformAction.Copy)),
                        Item("Paste flags", here && strip.compose.CanPasteFlags, () =>
                        {
                            if (state.ActiveLine.Value == hitObject)
                                strip.compose.PasteFlags();
                        }, new Hotkey(GlobalAction.EditorPaste)),
                        Item("Replay line", here, () =>
                        {
                            if (state.ActiveLine.Value == hitObject)
                                strip.compose.ReplayActiveLine();
                        }, Shortcut(InputKey.R)),
                    };
                }
            }

            /// <summary>
            /// A flag's menu: the popover's Copy and Withdraw, Withdraw greyed wherever the popover would not offer it (a
            /// flag that is not the player's own sent one, or no longer open, or while another write is under way). The map's
            /// owner can do neither, so they get no menu.
            /// </summary>
            private MenuItem[]? flagMenu(long key)
            {
                if (review?.Find(key) is not APIMapReviewFlag flag)
                    return null;

                if (!review.CanCopyFlag)
                    return Array.Empty<MenuItem>();

                return new MenuItem[]
                {
                    Item("Copy flag", clipboard != null, () => copyFlag(key)),
                    Item("Withdraw", canWithdraw(flag), () =>
                    {
                        if (review?.Find(key) is APIMapReviewFlag current && canWithdraw(current))
                            review.Session?.Withdraw(key);
                    }),
                };
            }

            private bool canWithdraw(APIMapReviewFlag flag) => review != null && review.CanWithdraw(flag) && review.Session?.IsBusy.Value == false;

            /// <summary>The popover's Copy for a flag as it stands: its kind, severity and detail onto the editor's clipboard.</summary>
            private void copyFlag(long key)
            {
                if (clipboard != null && review?.Find(key) is APIMapReviewFlag flag)
                    clipboard.Content.Value = ReviewFlagClipboard.Serialize(flag);
            }

            private partial class Pin : IHasContextMenu
            {
                public MenuItem[]? ContextMenuItems => layer.flagMenu(Key);

                // The marker takes every press so nothing beneath it acts on one; the right press opens its menu instead.
                protected override bool OnMouseDown(MouseDownEvent e) => ownsPress(e) && base.OnMouseDown(e);
            }
        }
    }
}

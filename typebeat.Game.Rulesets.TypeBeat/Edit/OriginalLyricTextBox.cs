// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Platform;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// The editor's lyric text box. Converts Japanese punctuation on committed input, leaving IME
    /// composition alone.
    ///
    /// <para>It also fixes how a line longer than the box is scrolled. The framework scrolls the
    /// text to keep the CARET in view, and setting <see cref="osu.Framework.Graphics.UserInterface.TextBox.Text"/>
    /// puts the caret at the end, so an unfocused long line showed its END with its start clipped.
    /// Unfocused, the caret is therefore kept at the start, and the view with it. The framework
    /// also re-fits the scroll only when the text or the caret changes, never when the box
    /// changes width, so a widened box kept the old offset and showed empty space on the right
    /// while the start stayed clipped. A width change now re-runs the framework's own fit, which
    /// clamps the offset to the new width. Both go through the framework's caret path, so where a
    /// click puts the caret, and how a focused box follows it, are unchanged.</para>
    /// </summary>
    public partial class OriginalLyricTextBox : OsuTextBox
    {
        public Func<bool> IsJapaneseOriginal { get; init; } = () => false;

        [Resolved]
        private TextInputSource textInput { get; set; } = null!;

        [Resolved]
        private Clipboard clipboard { get; set; } = null!;

        [Resolved(CanBeNull = true)]
        private LyricEditState? state { get; set; }

        // Typed during a tap pass, a text would go again when the pass is finished, which writes the lines it started from.
        public override bool AcceptsFocus => state?.TapSession == null && base.AcceptsFocus;

        // The text the unfocused view was last anchored to the start of; null after a focus loss,
        // which anchors again whatever the text.
        private string? anchoredText;

        // The width the scroll was last fitted to.
        private float fittedWidth = -1;

        private bool anchoring;

        protected override void Update()
        {
            base.Update();

            // A caret move cannot land during a composition (the framework refuses it), so the
            // fit waits for the composition to end rather than being lost.
            if (textInput.ImeActive || ImeCompositionActive)
                return;

            if (!HasFocus && !ReferenceEquals(anchoredText, Text))
            {
                anchoring = true;
                MoveCursorBy(-Text.Length);
                anchoring = false;

                anchoredText = Text;
                fittedWidth = DrawWidth;
            }
            else if (DrawWidth != fittedWidth && SelectedText.Length == 0)
            {
                // A caret move by nothing re-runs the framework's fit and changes nothing else. It
                // would collapse a selection, so a box with one is re-fitted once the selection ends.
                MoveCursorBy(0);
                fittedWidth = DrawWidth;
            }
        }

        private static readonly char[] word_breaks = { '\r', '\n', '\t' };

        public override bool OnPressed(KeyBindingPressEvent<PlatformAction> e)
        {
            // The framework drops line ends and tabs, which would glue the words around them together.
            if (e.Action == PlatformAction.Paste && HasFocus && clipboard.GetText() is string text && text.IndexOfAny(word_breaks) >= 0)
            {
                InsertString(string.Join(' ', text.Split(word_breaks, StringSplitOptions.RemoveEmptyEntries)));
                return true;
            }

            return base.OnPressed(e);
        }

        /// <summary>How many characters are before the cursor. For a box about to go: what is selected in it no longer is after this.</summary>
        internal int TakeCursor()
        {
            anchoring = true;
            MoveCursorBy(0);
            ExpandSelectionBy(-Text.Length);
            anchoring = false;

            return SelectedText.Length;
        }

        /// <summary>Puts the cursor behind the first <paramref name="characters"/> of the text.</summary>
        internal void PlaceCursor(int characters)
        {
            anchoring = true;
            MoveCursorBy(-Text.Length);
            MoveCursorBy(Math.Min(characters, Text.Length));
            anchoring = false;
        }

        protected override void OnFocusLost(FocusLostEvent e)
        {
            base.OnFocusLost(e);
            anchoredText = null;
        }

        protected override void OnCaretMoved(bool selecting)
        {
            // Anchoring an unfocused box, or carrying the caret over to one, is not the user's caret move, so it makes no sound.
            if (!anchoring)
                base.OnCaretMoved(selecting);
        }

        protected override void OnUserTextAdded(string added)
        {
            base.OnUserTextAdded(added);
            if (!ImeCompositionActive)
                convertInserted(added);
        }

        protected override void OnImeResult(string result, bool successful)
        {
            base.OnImeResult(result, successful);
            if (!successful || !IsJapaneseOriginal())
                return;
            // The framework is still clearing its composition bookkeeping in this callback.
            // Defer the replacement until that cleanup completes.
            string committed = Text;
            Schedule(() =>
            {
                if (Text == committed && !ImeCompositionActive)
                    convertInserted(result);
            });
        }

        private void convertInserted(string added)
        {
            if (!IsJapaneseOriginal() || added.Length == 0)
                return;
            if (TypeBeatEditorOperations.JapaneseOriginalPunctuation(added) == added)
                return;
            // Each replacement has the same UTF-16 length. Replace only the committed run,
            // preserving the caret when editing punctuation in the middle of a lyric.
            MoveCursorBy(-added.Length);
            // A mark after a backslash is escaped, so it stays; the backslash may have been typed before this run.
            ExpandSelectionBy(-Text.Length);
            string before = SelectedText;
            string mask = LyricEscapes.Mask(before + added)[before.Length..];
            string normalized = Typeability.ToPlain(TypeBeatEditorOperations.JapaneseOriginalPunctuation(mask)).Replace('\0', '\\');
            MoveCursorBy(before.Length);
            ExpandSelectionBy(added.Length);
            InsertString(normalized);
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input;
using osu.Framework.Input.Events;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Fonts;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// THE TWO-ROW WORD EDITOR (backlog 330): for the active line, one column per sung word with its
    /// ORIGINAL above and its ROMANISATION below, the unromanised words included (their lower box is
    /// empty and marked). Shown only for a line that has an original at all, and taking no room
    /// otherwise.
    ///
    /// <list type="bullet">
    /// <item>The upper box sets the word's original; an original the romaniser can spell also
    /// PROPOSES the lower box's text (<see cref="TypeBeatEditorOperations.SetWordOriginal"/>).</item>
    /// <item>The lower box overwrites the word's typed text; it is the only way to give an
    /// unromanised word one (<see cref="TypeBeatEditorOperations.SetWordText"/>).</item>
    /// <item>The first column is the LINE's own original, the caption shown over the line
    /// (<see cref="TypeBeatEditorOperations.SetLineOriginal"/>).</item>
    /// </list>
    /// <para>Both script rows edit the same timed subdivisions with '|'.</para>
    /// </summary>
    public partial class WordScriptEditor : CompositeDrawable
    {
        [Resolved]
        private EditorBeatmap editorBeatmap { get; set; } = null!;

        [Resolved]
        private LyricEditState state { get; set; } = null!;

        [Resolved(CanBeNull = true)]
        private TypeBeatRulesetConfigManager? lyricFontConfig { get; set; }

        [Resolved(CanBeNull = true)]
        private LyricFontManager? lyricFontManager { get; set; }

        private readonly EditorLyricFontResolutionCache lyricFontResolution = new EditorLyricFontResolutionCache();
        private string? resolvedLyricFont;
        private readonly FillFlowContainer columns;
        private string shown = string.Empty;
        private TypeBeatHitObject? shownLine;
        private LyricLine? shownContent;

        // The line's signature is rebuilt only when the line is replaced: it is immutable, and this is asked every frame.
        private LyricLine? signedLine;
        private string signedAs = string.Empty;

        public WordScriptEditor()
        {
            RelativeSizeAxes = Axes.X;
            AutoSizeAxes = Axes.Y;

            InternalChild = new OsuScrollContainer(Direction.Horizontal)
            {
                RelativeSizeAxes = Axes.X,
                Height = 0,
                ScrollbarVisible = false,
                Child = columns = new FillFlowContainer
                {
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(4, 0),
                },
            };
        }

        /// <summary>How many word columns are showing (the line-original column excluded). For tests.</summary>
        public int WordColumnCount => Math.Max(0, columns.Count - 2);

        protected override void Update()
        {
            base.Update();

            string? nextLyricFont = lyricFontResolution.ResolveForEditor(lyricFontConfig, lyricFontManager);

            if (!string.Equals(nextLyricFont, resolvedLyricFont, StringComparison.Ordinal))
            {
                resolvedLyricFont = nextLyricFont;

                // A settings change should reach already-open inputs immediately, including a
                // focused one. Updating FontFamily preserves the text box and its caret.
                foreach (var column in columns.OfType<ScriptColumn>())
                    column.SetFontFamily(resolvedLyricFont);
            }

            var line = state.ActiveLine.Value;
            bool live = line != null && editorBeatmap.HitObjects.Contains(line) && !state.HiddenByTapScope(line);

            if (live && !ReferenceEquals(line!.Line, signedLine))
            {
                signedLine = line.Line;
                signedAs = signatureOf(signedLine);
            }

            string signature = live ? signedAs : string.Empty;

            if (signature == shown && line == shownLine)
                return;

            (int Column, int Box, int Place)? cursor = null;
            int columnsBefore = columns.Count;

            for (int i = 0; i < columnsBefore; i++)
            {
                if (columns[i] is not ScriptColumn column || column.FocusedBox is not int box)
                    continue;

                // Never rebuilt under a box with something typed in it: the mapper's half-typed word would be destroyed.
                if (column.HasPendingText || shownLine == null)
                    return;

                // The boxes stay on their line while one of them has the cursor. An undo replaces every line: they then go
                // on to the one that took its place, as what is typed next would be lost in the old one.
                var own = editorBeatmap.HitObjects.Contains(shownLine)
                    ? shownLine
                    : state.Rebound(TypeBeatEditorOperations.OrderedLines(editorBeatmap), shownLine);

                if (own == null)
                    continue;

                // With a word less, the cursor's own column is another one now (see slotOf).
                if (own == shownLine && (ReferenceEquals(own.Line, shownContent) || TypeBeatEditorOperations.WordSlots(own.Line).Count != WordColumnCount))
                    return;

                line = own;
                live = true;
                signature = signatureOf(own.Line);
                cursor = (i, box, column.TakeCursor(box));
            }

            shown = signature;
            shownLine = line;
            shownContent = line?.Line;

            // A box gives the cursor back before it goes. Thrown away with it, it would switch text input off a second time when the
            // new box takes the cursor, and no text box in the whole client would take text again until a restart.
            if (IsTyping)
                GetContainingFocusManager()?.ChangeFocus(null);

            columns.Clear();

            var scroll = (OsuScrollContainer)InternalChild;

            if (!live || TypeBeatEditorOperations.OriginalCaption(line!.Line) == null)
            {
                scroll.Height = 0;
                return;
            }

            scroll.Height = 58;

            var hitObject = line;
            var slots = TypeBeatEditorOperations.WordSlots(hitObject.Line);

            columns.Add(new Container
            {
                Width = 44,
                Height = 58,
                Child = new OsuSpriteText
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Text = "script",
                    Font = TypeBeatStyle.Mono(11),
                    Colour = TypeBeatStyle.UntypedChar,
                },
            });

            string? language = TypeBeatEditorOperations.OriginalSubdivisionLanguage(editorBeatmap, hitObject.Line);
            columns.Add(new ScriptColumn(TypeBeatEditorOperations.OriginalPipeDisplayText(hitObject.Line, language) ?? string.Empty, "line original", null, false,
                upper => TypeBeatEditorOperations.SetLineOriginal(editorBeatmap, hitObject, upper), null, 180, resolvedLyricFont, JapaneseReading.IsJapanese(language)));

            // Where each column's word is in the line now. Emptying an unromanised word's original takes the word out, and
            // the columns stay up while another box has the focus: its own column then reaches no word, the later ones theirs.
            int[] slotOf = Enumerable.Range(0, slots.Count).ToArray();

            for (int i = 0; i < slots.Count; i++)
            {
                int column = i;

                var unit = slots[i].UnitIndex is int index ? hitObject.Line.Units[index] : null;
                columns.Add(new ScriptColumn(unit?.Original == null ? LyricEscapes.Escape(slots[i].Original ?? string.Empty) : TypeBeatEditorOperations.OriginalWordText(unit, language), "original",
                    LyricEscapes.Escape(unit == null ? slots[i].Text : OriginalLyricSubdivisions.PipeText(unit, language, false)), slots[i].Unromanised,
                    upper => setOriginal(column, upper),
                    lower => TypeBeatEditorOperations.SetWordText(editorBeatmap, hitObject, slotOf[column], lower), fontFamily: resolvedLyricFont, japanese: JapaneseReading.IsJapanese(language)));
            }

            if (cursor is (int at, int boxAt, int place) && columns.Count == columnsBefore && columns[at] is ScriptColumn again)
                ScheduleAfterChildren(() => again.Focus(boxAt, place));

            bool setOriginal(int column, string text)
            {
                int words = TypeBeatEditorOperations.WordSlots(hitObject.Line).Count;

                if (!TypeBeatEditorOperations.SetWordOriginal(editorBeatmap, hitObject, slotOf[column], text))
                    return false;

                if (TypeBeatEditorOperations.WordSlots(hitObject.Line).Count < words)
                {
                    slotOf[column] = -1;

                    for (int later = column + 1; later < slotOf.Length; later++)
                        slotOf[later]--;
                }

                return true;
            }
        }

        /// <summary>Commits the word box being typed in, which keeps its focus.</summary>
        public void CommitPendingText()
        {
            foreach (var column in columns.OfType<ScriptColumn>())
                column.CommitPendingText();

            // The box typed in shows it already, and keeps its cursor where it is.
            shownContent = shownLine?.Line;
        }

        /// <summary>Whether the cursor is in a word box.</summary>
        public bool IsTyping => columns.OfType<ScriptColumn>().Any(c => c.HasFocusedBox);

        private static string signatureOf(LyricLine line)
            => string.Join('\u0001', new[] { line.Original ?? string.Empty }
                .Concat(TypeBeatEditorOperations.WordSlots(line).Select(s => $"{s.Original != null}:{s.Original}\u0002{s.Text}\u0002{s.Unromanised}"))
                .Concat(line.Units.Select(u => $"{string.Join(',', u.SyllableBoundaries)}:{string.Join(',', u.SyllableSplits)}:{string.Join(',', u.Pauses)}:{string.Join(',', u.Objects.Holds.Select(h => h.OriginalChar))}")));

        /// <summary>One column: an upper (original) box and, for a word, a lower (romanised) box.</summary>
        private partial class ScriptColumn : FillFlowContainer
        {
            [Resolved]
            private LyricEditState state { get; set; } = null!;

            private readonly List<ScriptTextBox> boxes = new List<ScriptTextBox>();
            private readonly List<Action> commits = new List<Action>();
            private string? fontFamily;

            public bool HasFocusedBox => boxes.Any(b => b.HasFocus);

            /// <summary>Which of its boxes the cursor is in: 0 the original, 1 the romanised one.</summary>
            public int? FocusedBox => boxes.FindIndex(b => b.HasFocus) is var index and >= 0 ? index : null;

            public bool HasPendingText => boxes.Any(b => b.HasPendingText);

            /// <summary>Where the cursor is in a box that is about to go, for <see cref="Focus"/> on the one that takes its place.</summary>
            public int TakeCursor(int index)
            {
                int place = boxes[index].TakeCursor();
                return place == boxes[index].Text.Length ? int.MaxValue : place;
            }

            /// <summary>Puts the cursor in a box, behind the first <paramref name="place"/> characters of its text.</summary>
            public void Focus(int index, int place)
            {
                GetContainingFocusManager()?.ChangeFocus(boxes[index]);
                boxes[index].PlaceCursor(place);
            }

            public ScriptColumn(string upper, string upperPlaceholder, string? lower, bool unromanised,
                                Func<string, bool> commitUpper, Func<string, bool>? commitLower, float? width = null, string? fontFamily = null, bool japanese = false)
            {
                this.fontFamily = fontFamily;
                Direction = FillDirection.Vertical;
                AutoSizeAxes = Axes.Y;
                Width = width ?? Math.Clamp(Math.Max(upper.Length * 16, (lower ?? string.Empty).Length * 9) + 24, 70, 220);
                Spacing = new Vector2(0, 2);

                Add(box(upper, upperPlaceholder, commitUpper, japanese: japanese));

                if (commitLower == null)
                    return;

                // An unromanised word is the thing standing between the map and submission, so its
                // empty box is marked.
                Add(box(lower ?? string.Empty, unromanised ? "romanise me" : "romanised", commitLower, unromanised));
            }

            /// <summary>
            /// Commits the focused box. An emptied one waits until it is left: its word may go with its text, and the
            /// columns are not rebuilt under a focused box, so what is typed into it next would reach another word.
            /// </summary>
            public void CommitPendingText()
            {
                for (int i = 0; i < boxes.Count; i++)
                {
                    if (boxes[i].HasFocus && !string.IsNullOrWhiteSpace(boxes[i].Text))
                        commits[i]();
                }
            }

            public void SetFontFamily(string? family)
            {
                if (string.Equals(fontFamily, family, StringComparison.Ordinal))
                    return;

                fontFamily = family;

                foreach (var textBox in boxes)
                    textBox.FontFamily = family;
            }

            private OsuTextBox box(string text, string placeholder, Func<string, bool> commit, bool marked = false, bool japanese = false)
            {
                string committed = text;

                var textBox = new ScriptTextBox(marked)
                {
                    CommittedText = () => committed,
                    RelativeSizeAxes = Axes.X,
                    Height = 26,
                    FontSize = 14,
                    FontFamily = fontFamily,
                    IsJapaneseOriginal = () => japanese,
                    Text = text,
                    PlaceholderText = placeholder,
                    CommitOnFocusLost = true,
                };

                textBox.OnCommit += (_, _) => commitText();

                boxes.Add(textBox);
                commits.Add(commitText);
                return textBox;

                void commitText()
                {
                    if (textBox.Text == committed)
                        return;

                    // Someone else's map under review: nothing typed here is kept.
                    if (state.ReadOnly.Value)
                    {
                        textBox.Text = committed;
                        return;
                    }

                    if (!commit(textBox.Text))
                    {
                        textBox.Text = committed;
                        state.Refuse();
                        return;
                    }

                    committed = textBox.Text;
                }
            }
        }

        private partial class ScriptTextBox : OriginalLyricTextBox
        {
            private readonly bool marked;

            public Func<string> CommittedText { get; init; } = () => string.Empty;

            /// <summary>Whether the cursor is in it and something was typed.</summary>
            public bool HasPendingText => HasFocus && Text != CommittedText();

            public ScriptTextBox(bool marked)
            {
                this.marked = marked;
            }

            // As in the line box: while something is typed an undo takes that back, not the last edit of the map.
            public override bool OnPressed(KeyBindingPressEvent<PlatformAction> e)
            {
                if (!HasFocus || (e.Action != PlatformAction.Undo && e.Action != PlatformAction.Redo))
                    return base.OnPressed(e);

                if (!HasPendingText)
                    return false;

                if (e.Action == PlatformAction.Undo)
                    Text = CommittedText();

                return true;
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                // After load: the base loader assigns its own default background.
                if (marked)
                    BackgroundUnfocused = TypeBeatStyle.ErrorChar.Darken(1.5f);
            }
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input.Events;
using typebeat.Game.Localisation;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Screens.Play.Danmu
{
    /// <summary>
    /// The box a danmu is written in, at the bottom centre of a play: a terminal's prompt straight on the play, its line always
    /// in the middle. It takes only what a danmu may hold (see <see cref="DanmuText"/>), refusing the rest as it is typed. In a
    /// replay it is read only and shows what the tape typed.
    /// </summary>
    public partial class DanmuBox : BasicTextBox
    {
        /// <summary>Room for the longest danmu in the widest characters.</summary>
        public const float WIDTH = 900;

        public const float HEIGHT = 40;

        /// <summary>Raised when the box loses the keyboard without sending: Escape, or anything else taking it.</summary>
        public event Action? Abandoned;

        private const float font_size = 24;

        /// <summary>The gap between the prompt and the line.</summary>
        private const float prompt_gap = 8;

        private readonly Drawable prompt;
        private readonly Drawable hint;
        private readonly Box readOnlyCursor;

        private static float cursorWidth => TerminalText.CellWidth(font_size);

        public DanmuBox()
        {
            Width = WIDTH;
            Height = HEIGHT;
            Anchor = Anchor.BottomCentre;
            Origin = Anchor.BottomCentre;

            LengthLimit = DanmuText.MAX_LENGTH;
            ReleaseFocusOnCommit = false;
            FontSize = font_size;

            BackgroundFocused = Color4.Transparent;
            BackgroundUnfocused = Color4.Transparent;
            BackgroundCommit = Color4.Transparent;

            // What is in it is white, so a refused character can turn the whole line red for a moment.
            TextContainer.Colour = TerminalText.GREEN;
            TextContainer.Add(hint = new TerminalText(DanmuStrings.BoxPlaceholder, font_size)
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                X = cursorWidth,
                Alpha = 0.5f,
            });
            TextContainer.Add(readOnlyCursor = new Box
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Size = new Vector2(cursorWidth, font_size),
                Alpha = 0,
            });

            Add(prompt = new TerminalText(">", font_size)
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreRight,
                Colour = TerminalText.GREEN,
                Alpha = 0.6f,
            });
        }

        /// <summary>A box that only shows a replay's typing is never focused, so it never takes a key from the replay's controls.</summary>
        public override bool AcceptsFocus => !ReadOnly;

        protected override bool CanAddCharacter(char character) => DanmuText.IsDrawable(character);

        protected override Drawable GetDrawableCharacter(char c) => TerminalText.CreateCharacter(c, font_size);

        protected override Caret CreateCaret() => new BlockCaret(() => TextFlow.DrawWidth);

        protected override void NotifyInputError()
        {
            TextContainer.FlashColour(TerminalText.RED, 200);
            prompt.FlashColour(TerminalText.RED, 200);
        }

        /// <summary>How wide the line is with its cursor: what is typed, or the hint while nothing is.</summary>
        private float lineWidth => (Text.Length > 0 ? TextFlow.DrawWidth : hint.DrawWidth) + cursorWidth;

        // The same room on both sides, which keeps the line in the middle however long it is. The text box asks for it while it
        // is being built, before there is a line.
        protected override float LeftRightPadding => hint == null ? base.LeftRightPadding : Math.Max(0, (DrawWidth - lineWidth) / 2);

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            hint.Alpha = Text.Length > 0 ? 0 : 0.5f;

            // The text box slides its text along; a terminal's line is in its place at once.
            TextContainer.ClearTransforms(targetMember: nameof(X));
            TextContainer.X = LeftRightPadding;
            prompt.X = TextContainer.X - prompt_gap;

            // The box's own cursor only shows while it has the keyboard, which it never has in a replay.
            readOnlyCursor.X = TextFlow.DrawWidth;
            readOnlyCursor.Alpha = ReadOnly ? 1 : 0;

            ScaleToFit(this, lineWidth + 2 * (prompt_gap + cursorWidth));
        }

        /// <summary>Makes a line narrower than the screen by scaling it down where it would not fit, as on a phone held upright.</summary>
        internal static void ScaleToFit(Drawable line, float width)
        {
            float room = line.Parent?.ChildSize.X ?? 0;
            line.Scale = new Vector2(room > 0 && width > room ? room / width : 1);
        }

        /// <summary>Whether a loss of focus in progress is the box's own closing, which is no abandoning.</summary>
        private bool closing;

        /// <summary>Lets go of the keyboard without raising <see cref="Abandoned"/>.</summary>
        public void Close()
        {
            closing = true;
            KillFocus();
            closing = false;
        }

        protected override void OnFocusLost(FocusLostEvent e)
        {
            base.OnFocusLost(e);

            if (!closing)
                Abandoned?.Invoke();
        }

        protected override bool OnKeyDown(KeyDownEvent e)
        {
            if (base.OnKeyDown(e))
                return true;

            if (!HasFocus)
                return false;

            // What the box has no use for stops here, so a key typed into it does nothing else in the play (the space skips no
            // intro, the minus moves no offset). What it passes on: function keys (the danmu key closes the box), chords with
            // a modifier and the editing keys, which reach the box again as platform actions (paste, select all, a word back).
            if (e.Key >= Key.F1 && e.Key <= Key.F35)
                return false;

            if (e.ControlPressed || e.AltPressed || e.SuperPressed)
                return false;

            switch (e.Key)
            {
                case Key.BackSpace:
                case Key.Delete:
                case Key.Left:
                case Key.Right:
                case Key.Up:
                case Key.Down:
                case Key.Home:
                case Key.End:
                    return false;
            }

            return true;
        }

        /// <summary>A terminal's cursor: a block that blinks, full after the text and see-through over a letter.</summary>
        private partial class BlockCaret : Caret
        {
            private const double blink_ms = 530;

            private readonly Func<float> textWidth;
            private readonly Box block;

            private double placedAt;
            private bool blinks;

            public BlockCaret(Func<float> textWidth)
            {
                this.textWidth = textWidth;

                InternalChild = block = new Box { RelativeSizeAxes = Axes.Both };
            }

            public override void Hide() => this.FadeOut();

            public override void DisplayAt(Vector2 position, float? selectionWidth)
            {
                Position = position;
                Width = selectionWidth ?? cursorWidth;
                Alpha = selectionWidth == null && position.X >= textWidth() ? 1 : 0.4f;

                blinks = selectionWidth == null;
                placedAt = Time.Current;
            }

            protected override void Update()
            {
                base.Update();

                // Lit first after every move, so it never goes out while the player types.
                block.Alpha = !blinks || (Time.Current - placedAt) % (blink_ms * 2) < blink_ms ? 1 : 0;
            }
        }
    }
}

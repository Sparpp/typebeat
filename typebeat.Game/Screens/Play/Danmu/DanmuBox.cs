// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input.Events;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Localisation;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Screens.Play.Danmu
{
    /// <summary>
    /// The box a danmu is written in, at the bottom centre of a play. It takes only what a danmu may hold (see
    /// <see cref="DanmuText"/>), refusing the rest as it is typed. In a replay it is read only and shows what the tape typed.
    /// </summary>
    public partial class DanmuBox : BasicTextBox
    {
        public const float WIDTH = 420;
        public const float HEIGHT = 40;

        /// <summary>Raised when the box loses the keyboard without sending: Escape, or anything else taking it.</summary>
        public event Action? Abandoned;

        public DanmuBox()
        {
            Width = WIDTH;
            Height = HEIGHT;
            Anchor = Anchor.BottomCentre;
            Origin = Anchor.BottomCentre;

            LengthLimit = DanmuText.MAX_LENGTH;
            ReleaseFocusOnCommit = false;
            PlaceholderText = DanmuStrings.BoxPlaceholder;
            Masking = true;
            CornerRadius = 5;

            BackgroundFocused = Color4.Black.Opacity(0.7f);
            BackgroundUnfocused = Color4.Black.Opacity(0.7f);
            BackgroundCommit = Color4.Black.Opacity(0.7f);
        }

        /// <summary>A box that only shows a replay's typing is never focused, so it never takes a key from the replay's controls.</summary>
        public override bool AcceptsFocus => !ReadOnly;

        protected override bool CanAddCharacter(char character) => DanmuText.IsDrawable(character);

        protected override Drawable GetDrawableCharacter(char c) => new FallingDownContainer
        {
            AutoSizeAxes = Axes.Both,
            Child = new OsuSpriteText { Text = c.ToString(), Font = OsuFont.Inter.With(size: FontSize) },
        };

        protected override SpriteText CreatePlaceholder() => new FadingPlaceholderText
        {
            Colour = Color4.White.Opacity(0.5f),
            Font = OsuFont.Inter.With(size: DanmuFlyer.FONT_SIZE * 0.8f),
            Anchor = Anchor.CentreLeft,
            Origin = Anchor.CentreLeft,
            X = CaretWidth,
        };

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
    }
}

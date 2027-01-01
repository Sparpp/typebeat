// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;

namespace typebeat.Game.Screens.Play.Danmu
{
    /// <summary>
    /// The server's answer to a danmu, in red where the box was: why it was not taken, or that an older one went for it. It only
    /// shows: the play has its keyboard back, and nothing here takes a click.
    /// </summary>
    public partial class DanmuAnswer : Container
    {
        /// <summary>How long a message stays.</summary>
        public const double DURATION = 3000;

        private const float font_size = 20;

        public override bool HandlePositionalInput => false;
        public override bool HandleNonPositionalInput => false;

        public DanmuAnswer()
        {
            Anchor = Anchor.BottomCentre;
            Origin = Anchor.BottomCentre;
            AutoSizeAxes = Axes.X;
            Height = DanmuBox.HEIGHT;
            Alpha = 0;
            Colour = TerminalText.RED;
        }

        /// <summary>The message shown last.</summary>
        public string Message { get; private set; } = string.Empty;

        public void Show(string message)
        {
            Message = message;

            Child = new TerminalText(message, font_size)
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
            };

            ClearTransforms();
            this.FadeIn().Delay(DURATION).FadeOut(300);
        }

        /// <summary>Makes room for the box at once.</summary>
        public void Dismiss()
        {
            ClearTransforms();
            Alpha = 0;
        }

        protected override void Update()
        {
            base.Update();
            DanmuBox.ScaleToFit(this, DrawWidth);
        }
    }
}

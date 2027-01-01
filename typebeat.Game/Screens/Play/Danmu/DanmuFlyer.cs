// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Graphics;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Play.Danmu
{
    /// <summary>One danmu crossing the screen once: the replay ticker's scrolling, moved as far as its layer says each frame.</summary>
    public partial class DanmuFlyer : ScrollingMessage
    {
        /// <summary>The size a danmu is written at.</summary>
        public const float FONT_SIZE = 24;

        private readonly OsuSpriteText text;

        /// <summary>How long the danmu moves for this frame, in real milliseconds, as its layer works it out.</summary>
        public Func<double>? Movement { get; set; }

        /// <summary>The lane it flies in.</summary>
        public int Lane { get; set; }

        /// <summary>The time it entered on the right, on its layer's time.</summary>
        public double EnteredAt { get; set; }

        public string Text
        {
            get => text.Text.ToString();
            set => text.Text = value;
        }

        public DanmuFlyer()
        {
            Repeats = false;
            FadesIn = false;

            SetContent(text = new OsuSpriteText
            {
                Font = OsuFont.Inter.With(size: FONT_SIZE),
                Colour = Color4.White,
                Shadow = true,
            });
        }

        /// <summary>The width of its text.</summary>
        public float TextWidth => text.DrawWidth;

        protected override double MovementElapsed => Movement?.Invoke() ?? 0;

        protected override void FreeAfterUse()
        {
            base.FreeAfterUse();
            Movement = null;
        }
    }
}

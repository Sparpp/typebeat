// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Rulesets.TypeBeat.UI;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.Tutorial
{
    /// <summary>
    /// Shows what the tutorial says, one thing at a time.
    /// </summary>
    internal partial class TutorialCaptionDisplay : CompositeDrawable
    {
        private const float width = 880;

        private const double fade_out_duration = 100;

        /// <summary>
        /// How far above the middle of the screen, where the lyrics are, the bottom of what is said is.
        /// </summary>
        private const float above_lyrics = 110;

        [Resolved]
        private OsuColour colours { get; set; } = null!;

        private Drawable? current;

        /// <summary>
        /// What is shown.
        /// </summary>
        public string Text { get; private set; } = string.Empty;

        public TutorialCaptionDisplay()
        {
            RelativeSizeAxes = Axes.Both;
        }

        public void Say(TutorialCaption caption)
        {
            Text = caption.Text;

            var text = createText(caption.Alone ? 40 : 26, Color4.White);

            if (caption.Link is var (link, url))
            {
                string[] around = caption.Text.Split(link, 2);

                text.AddText(around[0]);
                text.AddLink(link, url);
                text.AddText(around[1]);
            }
            else
                text.AddText(caption.Text);

            show(text, !caption.Alone);
        }

        /// <summary>
        /// Shows that it is up to the player.
        /// </summary>
        public void Prompt(string prompt)
        {
            Text = prompt;

            var text = createText(32, TypeBeatStyle.Caret);
            text.AddText(prompt);

            show(text, true);
        }

        /// <summary>
        /// Shows that the player got it right.
        /// </summary>
        public void Tick() => show(new SpriteIcon
        {
            Icon = FontAwesome.Solid.Check,
            Size = new Vector2(38),
            Colour = colours.Lime1,
        }, true);

        private LinkFlowContainer createText(float size, Color4 colour) => new LinkFlowContainer(t =>
        {
            t.Font = OsuFont.GetFont(size: size, weight: FontWeight.SemiBold);
            t.Colour = colour;
        })
        {
            Width = Math.Min(width, DrawWidth * 0.9f),
            AutoSizeAxes = Axes.Y,
            TextAnchor = Anchor.TopCentre,
            LineSpacing = 0.2f,
        };

        public void Clear()
        {
            Text = string.Empty;

            current?.FadeOut(fade_out_duration).Expire();
            current = null;
        }

        private void show(Drawable next, bool aboveLyrics)
        {
            current?.FadeOut(fade_out_duration).Expire();

            next.Anchor = Anchor.Centre;
            next.Origin = aboveLyrics ? Anchor.BottomCentre : Anchor.Centre;

            float y = aboveLyrics ? -above_lyrics : 0;

            AddInternal(current = next);

            next.MoveToY(y + 10)
                .FadeOut()
                .Delay(fade_out_duration)
                .MoveToY(y, 400, Easing.OutQuint)
                .FadeIn(300, Easing.OutQuint);
        }
    }
}

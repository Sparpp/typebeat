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

        /// <summary>
        /// How far below the middle of the screen the space between song select's details and its cards is.
        /// </summary>
        private const float below_details = 86;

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

        /// <param name="caption">What to say.</param>
        /// <param name="fromTop">How far from the top of the screen it goes, if it has a place of its own there.</param>
        public void Say(TutorialCaption caption, float? fromTop = null)
        {
            Text = caption.Text;

            var text = createText(caption.Alone ? 40 : 26, Color4.White);

            string rest = caption.Text;

            foreach (var mod in caption.Mods)
            {
                text.AddText(upTo(mod.Name));
                text.AddArbitraryDrawable(new TutorialModIcon(mod));
            }

            if (caption.Link is var (link, url))
            {
                text.AddText(upTo(link));
                text.AddLink(link, url);
            }

            text.AddText(rest);

            if (fromTop is float y)
                show(text, Anchor.Centre, y - DrawHeight / 2);
            else if (caption.Focus == TutorialFocus.Mods)
                show(text, Anchor.Centre, below_details);
            else
                show(text, !caption.Alone);

            string upTo(string part)
            {
                string[] around = rest.Split(part, 2);
                rest = around[1];
                return around[0];
            }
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
            => show(next, aboveLyrics ? Anchor.BottomCentre : Anchor.Centre, aboveLyrics ? -above_lyrics : 0);

        private void show(Drawable next, Anchor origin, float y)
        {
            current?.FadeOut(fade_out_duration).Expire();

            next.Anchor = Anchor.Centre;
            next.Origin = origin;

            AddInternal(current = next);

            next.MoveToY(y + 10)
                .FadeOut()
                .Delay(fade_out_duration)
                .MoveToY(y, 400, Easing.OutQuint)
                .FadeIn(300, Easing.OutQuint);
        }
    }
}

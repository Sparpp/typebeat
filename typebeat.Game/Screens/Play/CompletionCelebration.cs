// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Audio;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Play
{
    public partial class CompletionCelebration : CompositeDrawable
    {
        private readonly double duration;

        internal static void PlayAudio(AudioManager audio, string announcement, bool voiceEnabled, bool sfxEnabled)
        {
            if (voiceEnabled)
                audio.Samples.Get("Completion/" + announcement.ToLowerInvariant().Replace(' ', '-'))?.Play();
            if (sfxEnabled)
                audio.Samples.Get("Completion/impact")?.Play();
        }

        private readonly Drawable banner;
        private readonly Drawable flash;
        private readonly Drawable[] rings;
        private readonly Drawable lettering;

        public static ColourInfo GradientFor(string announcement) => announcement switch
        {
            "LIVE CLEAR" => gradient("#B8EFFF", "#1757CA"),
            "ALL CLEAR" => gradient("#D2FF9C", "#179B48"),
            "FULL COMBO" => gradient("#FFB6EF", "#9446D5"),
            "ALL PERFECT" => ColourInfo.GradientHorizontal(Color4Extensions.FromHex("#FFE66C"), Color4Extensions.FromHex("#83ED9B")),
            "ALL JUSTICE" => gradient("#FFF36A", "#FF8A19"),
            _ => ColourInfo.SingleColour(Color4.White),
        };

        private static ColourInfo gradient(string top, string bottom) => ColourInfo.GradientVertical(Color4Extensions.FromHex(top), Color4Extensions.FromHex(bottom));

        public CompletionCelebration(string announcement, double duration = 3000)
        {
            this.duration = duration;
            RelativeSizeAxes = Axes.Both;
            Depth = -10000;
            rings = new Drawable[3];
            AddInternal(new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.Black, Alpha = 0.45f });
            for (int i = 0; i < rings.Length; i++)
            {
                AddInternal(rings[i] = new CircularContainer
                {
                    Anchor = Anchor.Centre, Origin = Anchor.Centre,
                    Size = new osuTK.Vector2(120), Masking = true,
                    BorderThickness = 3, BorderColour = Color4.White,
                    Child = new Box { RelativeSizeAxes = Axes.Both, Alpha = 0.05f },
                    Alpha = 0,
                });
            }
            AddInternal(banner = new Container
            {
                Anchor = Anchor.Centre, Origin = Anchor.Centre,
                RelativeSizeAxes = Axes.X, Height = 110,
                Children = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.Black, Alpha = 0.65f },
                    lettering = new CompletionLettering(announcement, 54) { Anchor = Anchor.Centre, Origin = Anchor.Centre },
                    flash = new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.White, Alpha = 0 },
                },
            });
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            double unit = duration / 1800;
            this.FadeInFromZero(100 * unit).Delay(1400 * unit).FadeOut(300 * unit);
            banner.ScaleTo(0.75f).ScaleTo(1.08f, 220 * unit, Easing.OutQuint).Then().ScaleTo(1, 180 * unit, Easing.OutQuint);
            lettering.FadeInFromZero(160 * unit);
            flash.FadeTo(0.65f, 60 * unit).Then().FadeOut(350 * unit);
            for (int i = 0; i < rings.Length; i++)
            {
                using (rings[i].BeginDelayedSequence(i * 100 * unit))
                {
                    rings[i].FadeTo(0.8f, 60 * unit).Then().FadeOut(650 * unit);
                    rings[i].ScaleTo(0.5f).ScaleTo(5, 710 * unit, Easing.OutQuint);
                }
            }
        }
    }
}

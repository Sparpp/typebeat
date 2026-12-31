// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Audio;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps.Drawables;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Ranking.Expanded;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Ranking
{
    public partial class ScorePanel : CompositeDrawable
    {
        public const float HEIGHT = 194;

        /// <summary>
        /// Time for the panel to come into view before its contents do.
        /// </summary>
        private const double content_delay = 200;

        /// <summary>
        /// Duration for the panel contents to fade in.
        /// </summary>
        private const double content_fade_duration = 50;

        public readonly ScoreInfo Score;

        [Resolved]
        private OsuGameBase game { get; set; } = null!;

        private AudioContainer audioContent = null!;

        private readonly bool displayWithFlair;

        private DrawableSample? samplePanelFocus;

        public ScorePanel(ScoreInfo score, bool isNewLocalScore = false)
        {
            Score = score;
            displayWithFlair = isNewLocalScore;

            RelativeSizeAxes = Axes.X;
            Height = HEIGHT;
        }

        [BackgroundDependencyLoader]
        private void load(AudioManager audio)
        {
            InternalChild = audioContent = new AudioContainer
            {
                RelativeSizeAxes = Axes.Both,
                Children = new Drawable[]
                {
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        CornerRadius = 10,
                        Masking = true,
                        Children = new Drawable[]
                        {
                            new Box { RelativeSizeAxes = Axes.Both, Colour = Color4.Black },
                            new UpdateableBeatmapBackgroundSprite
                            {
                                RelativeSizeAxes = Axes.Both,
                                BackgroundLoadDelay = 0,
                                Beatmap = { Value = Score.BeatmapInfo },
                            },
                            // Darkest where the numbers are.
                            new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = ColourInfo.GradientHorizontal(Color4.Black.Opacity(0.85f), Color4.Black.Opacity(0.5f)),
                            },
                            new Box
                            {
                                Anchor = Anchor.BottomLeft,
                                Origin = Anchor.BottomLeft,
                                RelativeSizeAxes = Axes.Both,
                                Height = 0.75f,
                                Colour = ColourInfo.GradientVertical(Color4.Black.Opacity(0), Color4.Black.Opacity(0.95f)),
                            },
                        }
                    },
                    samplePanelFocus = new DrawableSample(audio.Samples.Get(@"Results/score-panel-focus"))
                }
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            if (!displayWithFlair)
                PlayFocusSample();

            var content = new ExpandedPanelContent(Score, displayWithFlair) { Alpha = 0 };
            audioContent.Add(content);
            content.Delay(content_delay).FadeIn(content_fade_duration);
        }

        protected override void Update()
        {
            base.Update();
            audioContent.Balance.Value = (Math.Clamp(ScreenSpaceDrawQuad.Centre.X / game.ScreenSpaceDrawQuad.Width, -1, 1) * 2 - 1) * OsuGameBase.SFX_STEREO_STRENGTH;
        }

        public void PlayFocusSample()
        {
            var channel = samplePanelFocus?.GetChannel();
            if (channel == null) return;

            channel.Frequency.Value = 0.99 + RNG.NextDouble(0.2);
            channel.Play();
        }
    }
}

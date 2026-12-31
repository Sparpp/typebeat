// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Framework.Utils;
using typebeat.Game.Audio;
using typebeat.Game.Graphics;
using typebeat.Game.Online.Leaderboards;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Skinning;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Ranking.Expanded.Accuracy
{
    /// <summary>
    /// The letter of the rank on the results screen, which fills from the bottom up to the player's accuracy,
    /// its colour sliding from that of one rank to that of the next as it climbs.
    /// </summary>
    public partial class AccuracyLetter : CompositeDrawable
    {
        /// <summary>
        /// The total duration of the animation.
        /// </summary>
        public const double TOTAL_DURATION = APPEAR_DURATION + ACCURACY_TRANSFORM_DELAY + ACCURACY_TRANSFORM_DURATION;

        /// <summary>
        /// Duration for the transforms causing this component to appear.
        /// </summary>
        public const double APPEAR_DURATION = 200;

        /// <summary>
        /// Delay before the letter starts filling.
        /// </summary>
        public const double ACCURACY_TRANSFORM_DELAY = 450;

        /// <summary>
        /// Duration for the fill of the letter.
        /// </summary>
        public const double ACCURACY_TRANSFORM_DURATION = 3000;

        /// <summary>
        /// Delay after <see cref="ACCURACY_TRANSFORM_DURATION"/> at which the letter lights up, as good as filled.
        /// </summary>
        public const double LAND_DELAY = ACCURACY_TRANSFORM_DURATION / 2;

        /// <summary>
        /// The height of the letter, but for one that would get wider than <see cref="max_width"/>.
        /// </summary>
        private const float letter_height = 175;

        private const float max_width = 330;

        /// <summary>
        /// The easing of the fill.
        /// </summary>
        public static readonly Easing ACCURACY_TRANSFORM_EASING = Easing.OutPow10;

        private readonly ScoreInfo score;
        private readonly ScoreRank displayRank;
        private readonly ScoreProcessor scoreProcessor;

        private static readonly ScoreRank[] ranks = { ScoreRank.D, ScoreRank.C, ScoreRank.B, ScoreRank.A, ScoreRank.S, ScoreRank.X };

        /// <summary>
        /// The colour the fill has at the level where each rank starts, up to the rank of this score.
        /// </summary>
        private readonly List<(double level, Color4 colour)> colourStops = new List<(double level, Color4 colour)>();

        private Container letter = null!;
        private Container fill = null!;
        private Drawable glow = null!;
        private Drawable flash = null!;

        private PoolableSkinnableSample? scoreTickSound;
        private PoolableSkinnableSample? badgeTickSound;
        private PoolableSkinnableSample? badgeMaxSound;
        private PoolableSkinnableSample? swooshUpSound;
        private PoolableSkinnableSample? rankImpactSound;

        private readonly Bindable<double> tickPlaybackRate = new Bindable<double>();

        private double lastTickPlaybackTime;
        private bool isTicking;

        private readonly bool withFlair;

        /// <summary>
        /// The 0..1 value the letter fills to: the metric the rank is graded on (<see cref="ScoreProcessor.GradeProgress"/>),
        /// which is accuracy. A play that clears the S band but misses too many letters is an A, as full as its accuracy says.
        /// </summary>
        private readonly double gradeProgress;

        public AccuracyLetter(ScoreInfo score, bool withFlair = false)
        {
            this.score = score;
            displayRank = score.GetDisplayRank();
            this.withFlair = withFlair;

            scoreProcessor = score.Ruleset.CreateInstance().CreateScoreProcessor();
            gradeProgress = scoreProcessor.GradeProgress(score);

            foreach (var rank in ranks)
            {
                if (rank == ScoreRank.D || getRank(rank) <= displayRank)
                    colourStops.Add((rank == ScoreRank.D ? 0 : scoreProcessor.AccuracyCutoffFromRank(rank), OsuColour.ForRank(rank)));
            }
        }

        [BackgroundDependencyLoader]
        private void load(LargeTextureStore textures)
        {
            string rankLetter = DrawableRank.GetRankLetter(displayRank);
            var texture = textures.Get($@"Ranks/{rankLetter}");
            float height = letter_height;
            float width = texture == null ? height : height * texture.DisplayWidth / texture.DisplayHeight;

            if (width > max_width)
            {
                height *= max_width / width;
                width = max_width;
            }

            Sprite create() => new Sprite { Name = rankLetter, Texture = texture, Size = new Vector2(width, height) };

            Drawable createGlow(float blur, float opacity)
            {
                var sprite = create();
                sprite.Anchor = sprite.Origin = Anchor.Centre;
                sprite.Colour = OsuColour.ForRank(displayRank).Opacity(opacity);

                return new BufferedContainer(cachedFrameBuffer: true)
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Size = new Vector2(width + blur * 6, height + blur * 6),
                    BlurSigma = new Vector2(blur),
                    Blending = BlendingParameters.Additive,
                    Alpha = 0,
                    Child = sprite,
                };
            }

            InternalChild = letter = new Container
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Size = new Vector2(width, height),
                Children = new[]
                {
                    glow = createGlow(12, 0.5f),
                    create().With(s => s.Colour = OsuColour.Gray(37)),
                    fill = new Container
                    {
                        Anchor = Anchor.BottomLeft,
                        Origin = Anchor.BottomLeft,
                        RelativeSizeAxes = Axes.Both,
                        Height = 0,
                        Masking = true,
                        Child = create().With(s =>
                        {
                            s.Anchor = Anchor.BottomLeft;
                            s.Origin = Anchor.BottomLeft;
                        }),
                    },
                    flash = createGlow(25, 1),
                }
            };

            if (withFlair)
            {
                AddRangeInternal(new Drawable[]
                {
                    rankImpactSound = new PoolableSkinnableSample(new SampleInfo(impactSampleName)),
                    scoreTickSound = new PoolableSkinnableSample(new SampleInfo(@"Results/score-tick")),
                    badgeTickSound = new PoolableSkinnableSample(new SampleInfo(@"Results/badge-dink")),
                    badgeMaxSound = new PoolableSkinnableSample(new SampleInfo(@"Results/badge-dink-max")),
                    swooshUpSound = new PoolableSkinnableSample(new SampleInfo(@"Results/swoosh-up")),
                });
            }
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            this.ScaleTo(0).Then().ScaleTo(1, APPEAR_DURATION, Easing.OutQuint);

            if (withFlair)
            {
                const double swoosh_pre_delay = 443f;
                const double swoosh_volume = 0.4f;

                this.Delay(swoosh_pre_delay).Schedule(() =>
                {
                    swooshUpSound!.VolumeTo(swoosh_volume);
                    swooshUpSound!.Play();
                });
            }

            using (BeginDelayedSequence(ACCURACY_TRANSFORM_DELAY))
            {
                // An SS is full, whatever it lacks to 100%.
                double targetAccuracy = displayRank is ScoreRank.X or ScoreRank.XH ? 1 : Math.Clamp(gradeProgress, 0, 1);

                fill.ResizeHeightTo((float)targetAccuracy, ACCURACY_TRANSFORM_DURATION, ACCURACY_TRANSFORM_EASING);

                if (withFlair)
                {
                    Schedule(() =>
                    {
                        const double score_tick_debounce_rate_start = 18f;
                        const double score_tick_debounce_rate_end = 300f;
                        const double score_tick_volume_start = 0.6f;
                        const double score_tick_volume_end = 1.0f;

                        this.TransformBindableTo(tickPlaybackRate, score_tick_debounce_rate_start);
                        this.TransformBindableTo(tickPlaybackRate, score_tick_debounce_rate_end, ACCURACY_TRANSFORM_DURATION, Easing.OutSine);

                        scoreTickSound!.FrequencyTo(1 + targetAccuracy, ACCURACY_TRANSFORM_DURATION, Easing.OutSine);
                        scoreTickSound!.VolumeTo(score_tick_volume_start).Then().VolumeTo(score_tick_volume_end, ACCURACY_TRANSFORM_DURATION, Easing.OutSine);

                        isTicking = true;
                    });
                }

                if (withFlair && displayRank != ScoreRank.F)
                {
                    // One sound for each rank the fill passes.
                    int passed = 0;

                    foreach (var rank in ranks)
                    {
                        if (getRank(rank) > displayRank)
                            continue;

                        double share = targetAccuracy > 0 ? Math.Min(1, scoreProcessor.AccuracyCutoffFromRank(rank) / targetAccuracy) : 0;

                        using (BeginDelayedSequence(inverseEasing(ACCURACY_TRANSFORM_EASING, share) * ACCURACY_TRANSFORM_DURATION))
                        {
                            Schedule(() =>
                            {
                                var dink = rank == ScoreRank.X ? badgeMaxSound : badgeTickSound;

                                dink!.FrequencyTo(1 + passed++ * 0.05);
                                dink!.Play();
                            });
                        }
                    }
                }

                using (BeginDelayedSequence(LAND_DELAY))
                {
                    land();

                    if (withFlair)
                    {
                        Schedule(() =>
                        {
                            isTicking = false;
                            rankImpactSound!.Play();
                        });
                    }
                }
            }
        }

        private void land()
        {
            glow.FadeIn(200, Easing.OutQuint);

            if (displayRank < ScoreRank.A)
            {
                if (displayRank <= ScoreRank.D)
                {
                    letter.Delay(700)
                          .RotateTo(5, 150, Easing.In)
                          .MoveToOffset(new Vector2(0, 3), 150, Easing.In);
                }

                return;
            }

            flash.FadeOutFromOne(displayRank >= ScoreRank.X ? 3000 : 1200, Easing.OutQuint);

            if (displayRank >= ScoreRank.S)
                letter.ScaleTo(1.05f).ScaleTo(1, 3000, Easing.OutQuint);
        }

        protected override void Update()
        {
            base.Update();

            fill.Colour = colourAt(fill.Height);

            if (isTicking && Clock.CurrentTime - lastTickPlaybackTime >= tickPlaybackRate.Value)
            {
                scoreTickSound?.Play();
                lastTickPlaybackTime = Clock.CurrentTime;
            }
        }

        private Color4 colourAt(double level)
        {
            int next = colourStops.FindIndex(s => s.level > level);

            if (next < 0)
                return colourStops[^1].colour;

            var from = colourStops[next - 1];
            var to = colourStops[next];

            float amount = (float)((level - from.level) / (to.level - from.level));

            return new Color4(
                float.Lerp(from.colour.R, to.colour.R, amount),
                float.Lerp(from.colour.G, to.colour.G, amount),
                float.Lerp(from.colour.B, to.colour.B, amount),
                1);
        }

        private string impactSampleName
        {
            get
            {
                switch (displayRank)
                {
                    default:
                    case ScoreRank.D:
                        return @"Results/rank-impact-fail-d";

                    case ScoreRank.C:
                    case ScoreRank.B:
                        return @"Results/rank-impact-fail";

                    case ScoreRank.A:
                    case ScoreRank.S:
                    case ScoreRank.SH:
                        return @"Results/rank-impact-pass";

                    case ScoreRank.X:
                    case ScoreRank.XH:
                        return @"Results/rank-impact-pass-ss";
                }
            }
        }

        private ScoreRank getRank(ScoreRank rank)
        {
            foreach (var mod in score.Mods.OfType<IApplicableToScoreProcessor>())
                rank = mod.AdjustRank(rank, score.Accuracy);

            return rank;
        }

        private double inverseEasing(Easing easing, double targetValue)
        {
            double test = 0;
            double result = 0;
            int count = 2;

            while (Math.Abs(result - targetValue) > 0.005)
            {
                int dir = Math.Sign(targetValue - result);

                test += dir * 1.0 / count;
                result = Interpolation.ApplyEasing(easing, test);

                count++;
            }

            return test;
        }
    }
}

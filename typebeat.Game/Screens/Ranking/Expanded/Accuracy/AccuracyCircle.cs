// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Textures;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Utils;
using SixLabors.ImageSharp.PixelFormats;
using typebeat.Game.Audio;
using typebeat.Game.Graphics;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Skinning;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Ranking.Expanded.Accuracy
{
    /// <summary>
    /// The component that displays the player's accuracy on the results screen.
    /// </summary>
    public partial class AccuracyCircle : CompositeDrawable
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
        /// Delay before the accuracy circle starts filling.
        /// </summary>
        public const double ACCURACY_TRANSFORM_DELAY = 450;

        /// <summary>
        /// Duration for the accuracy circle fill.
        /// </summary>
        public const double ACCURACY_TRANSFORM_DURATION = 3000;

        /// <summary>
        /// Delay after <see cref="ACCURACY_TRANSFORM_DURATION"/> for the rank text (A/B/C/D/S/SS) to appear.
        /// </summary>
        public const double TEXT_APPEAR_DELAY = ACCURACY_TRANSFORM_DURATION / 2;

        /// <summary>
        /// Delay before the rank circles start filling.
        /// </summary>
        public const double RANK_CIRCLE_TRANSFORM_DELAY = 150;

        /// <summary>
        /// Duration for the rank circle fills.
        /// </summary>
        public const double RANK_CIRCLE_TRANSFORM_DURATION = 800;

        /// <summary>
        /// Relative width of the rank circles.
        /// </summary>
        public const float RANK_CIRCLE_RADIUS = 0.05f;

        /// <summary>
        /// Relative width of the circle showing the accuracy.
        /// </summary>
        private const float accuracy_circle_radius = 0.2f;

        /// <summary>
        /// SS is displayed as a 1% region, otherwise it would be invisible.
        /// </summary>
        public const double VIRTUAL_SS_PERCENTAGE = 0.01;

        /// <summary>
        /// The width of spacing in terms of accuracy between the grade circles.
        /// </summary>
        public const double GRADE_SPACING_PERCENTAGE = 2.0 / 360;

        /// <summary>
        /// The easing for the circle filling transforms.
        /// </summary>
        public static readonly Easing ACCURACY_TRANSFORM_EASING = Easing.OutPow10;

        private readonly ScoreInfo score;
        private readonly ScoreRank displayRank;

        [Resolved]
        private ResultsScreen? resultsScreen { get; set; }

        private CircularProgress accuracyCircle = null!;
        private GradedCircles gradedCircles = null!;
        private Container<RankBadge> badges = null!;
        private RankText rankText = null!;
        private RankText? sPrelude;
        private RankText? ssPrelude;
        private readonly bool swapPreludesInPlace;
        private RankText? sssPrelude;
        private const double sss_reveal_delay = 1000;
        private const double x_reveal_delay = 500;
        private const double first_lap_duration = 1000;
        private const double second_lap_duration = 1000;

        private PoolableSkinnableSample? scoreTickSound;
        private PoolableSkinnableSample? badgeTickSound;
        private PoolableSkinnableSample? badgeMaxSound;
        private PoolableSkinnableSample? swooshUpSound;
        private PoolableSkinnableSample? rankImpactSound;
        private PoolableSkinnableSample? xRankImpactSound;
        private PoolableSkinnableSample? xRankPingSound;

        private readonly Bindable<double> tickPlaybackRate = new Bindable<double>();

        private double lastTickPlaybackTime;
        private bool isTicking;

        private readonly double accuracyX;
        private readonly double accuracyS;
        private readonly double accuracyA;
        private readonly double accuracyB;
        private readonly double accuracyC;
        private readonly double accuracyD;
        private readonly bool withFlair;

        private readonly bool isFailedSDueToMisses;
        private RankText failedSRankText = null!;

        /// <summary>
        /// The 0..1 value the gauge fills to: the metric the rank is graded on
        /// (<see cref="ScoreProcessor.GradeProgress"/>), so the gauge lands on the shown grade. That
        /// is accuracy, in type!beat too, where <c>TypeBeatScoreProcessor</c> grades on the
        /// <c>ACCURACY_CUTOFF_*</c> bands plus a missed-cell limit (<c>S_MISS_LIMIT</c>) and a play
        /// that clears the S band but misses too many cells shows A.
        /// </summary>
        private readonly double gradeProgress;
        private readonly double bonusProgress;
        private readonly bool showPrecisionRanks;
        private CircularProgress? precisionRing;
        private RankBadge? precisionBadge;

        // Keep both revolutions inside the existing results animation.

        private static readonly ConditionalWeakTable<IRenderer, Texture> rainbowTextures = new ConditionalWeakTable<IRenderer, Texture>();

        private static Texture createRainbow(IRenderer renderer)
        {
            const int size = 128;
            var image = new SixLabors.ImageSharp.Image<Rgba32>(size, size);

            // One hue cycle clockwise from twelve o'clock, with no seam at the wrap.
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    double angle = Math.Atan2(x + 0.5 - size / 2, size / 2 - y - 0.5);
                    image[x, y] = new Rgba32(channel(angle), channel(angle - Math.Tau / 3), channel(angle + Math.Tau / 3), 255);
                }
            }

            var texture = renderer.CreateTexture(size, size);
            texture.SetData(new TextureUpload(image));
            return texture;

            static byte channel(double angle) => (byte)Math.Round(165 + 90 * Math.Cos(angle));
        }

        public AccuracyCircle(ScoreInfo score, bool withFlair = false)
        {
            this.score = score;
            displayRank = score.GetDisplayRank();
            this.withFlair = withFlair;

            ScoreProcessor scoreProcessor = score.Ruleset.CreateInstance().CreateScoreProcessor();
            accuracyX = scoreProcessor.AccuracyCutoffFromRank(ScoreRank.X);
            accuracyS = scoreProcessor.AccuracyCutoffFromRank(ScoreRank.S);

            accuracyA = scoreProcessor.AccuracyCutoffFromRank(ScoreRank.A);
            accuracyB = scoreProcessor.AccuracyCutoffFromRank(ScoreRank.B);
            accuracyC = scoreProcessor.AccuracyCutoffFromRank(ScoreRank.C);
            accuracyD = scoreProcessor.AccuracyCutoffFromRank(ScoreRank.D);

            gradeProgress = scoreProcessor.GradeProgress(score);
            showPrecisionRanks = displayRank is ScoreRank.SSS or ScoreRank.EX;
            bool hasPF = score.Mods.Any(m => m.Acronym == "PF");
            // Exactly 100% with PF has no bonus ring but still uses instant swaps.
            swapPreludesInPlace = showPrecisionRanks && (hasPF || score.Accuracy > 1);
            if (displayRank != ScoreRank.F && score.Accuracy > 1 && hasPF)
                bonusProgress = Math.Clamp((score.Accuracy - 1) * 100, 0, 1);

            isFailedSDueToMisses = gradeProgress >= accuracyS && displayRank == ScoreRank.A;
        }

        [BackgroundDependencyLoader]
        private void load(IRenderer renderer)
        {
            InternalChildren = new Drawable[]
            {
                new CircularProgress
                {
                    Name = "Background circle",
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    RelativeSizeAxes = Axes.Both,
                    Colour = OsuColour.Gray(47),
                    Alpha = 0.5f,
                    InnerRadius = accuracy_circle_radius + 0.01f, // Extends a little bit into the circle
                    Progress = 1,
                },
                accuracyCircle = new CircularProgress
                {
                    Name = "Accuracy circle",
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    RelativeSizeAxes = Axes.Both,
                    Colour = ColourInfo.GradientVertical(Color4Extensions.FromHex("#7CF6FF"), Color4Extensions.FromHex("#BAFFA9")),
                    InnerRadius = accuracy_circle_radius,
                },
                new Container
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    RelativeSizeAxes = Axes.Both,
                    Size = new Vector2(0.8f),
                    Padding = new MarginPadding(2.5f),
                    Child = gradedCircles = new GradedCircles(accuracyC, accuracyB, accuracyA, accuracyS, accuracyX)
                    {
                        RelativeSizeAxes = Axes.Both
                    }
                },
                badges = new Container<RankBadge>
                {
                    Name = "Rank badges",
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Vertical = -15, Horizontal = -20 },
                    Children = new[]
                    {
                        new RankBadge(accuracyD, Interpolation.Lerp(accuracyD, accuracyC, 0.5), getRank(ScoreRank.D)),
                        new RankBadge(accuracyC, Interpolation.Lerp(accuracyC, accuracyB, 0.5), getRank(ScoreRank.C)),
                        new RankBadge(accuracyB, Interpolation.Lerp(accuracyB, accuracyA, 0.5), getRank(ScoreRank.B)),
                        // Make room only for ranks earned on this play.
                        new RankBadge(accuracyA, Interpolation.Lerp(accuracyA, accuracyS, 0.25), getRank(ScoreRank.A)),
                        new RankBadge(accuracyS, Interpolation.Lerp(accuracyS, (accuracyX - VIRTUAL_SS_PERCENTAGE), 0.25), getRank(ScoreRank.S)),
                        new RankBadge(accuracyX, accuracyX, getRank(ScoreRank.X)),
                    }
                },
                rankText = new RankText(displayRank)
            };

            if (displayRank is ScoreRank.X or ScoreRank.XH or ScoreRank.SSS or ScoreRank.EX)
                AddInternal(sPrelude = new RankText(getRank(ScoreRank.S)));
            if (showPrecisionRanks)
                AddInternal(ssPrelude = new RankText(getRank(ScoreRank.X)));
            if (displayRank == ScoreRank.EX)
                AddInternal(sssPrelude = new RankText(ScoreRank.SSS));

            if (showPrecisionRanks)
                badges.Add(new RankBadge(1, 1, ScoreRank.SSS));

            if (bonusProgress > 0)
            {
                AddInternal(precisionRing = new CircularProgress
                {
                    Name = "Precision ring",
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    RelativeSizeAxes = Axes.Both,
                    InnerRadius = accuracy_circle_radius,
                    Texture = rainbowTextures.GetValue(renderer, createRainbow),
                    Alpha = 0,
                });
                if (displayRank == ScoreRank.EX)
                {
                    badges.Add(precisionBadge = new RankBadge(1.01, 1, ScoreRank.EX));
                }
            }

            if (isFailedSDueToMisses)
                AddInternal(failedSRankText = new RankText(ScoreRank.S));

            if (withFlair)
            {
                AddRangeInternal(new Drawable[]
                {
                    rankImpactSound = new PoolableSkinnableSample(new SampleInfo(impactSampleName)),
                    xRankImpactSound = new PoolableSkinnableSample(new SampleInfo(@"Results/rank-impact-pass-ss")),
                    xRankPingSound = new PoolableSkinnableSample(new SampleInfo(@"Results/badge-dink-max")),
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

            using (BeginDelayedSequence(RANK_CIRCLE_TRANSFORM_DELAY))
                gradedCircles.TransformTo(nameof(GradedCircles.Progress), 1.0, RANK_CIRCLE_TRANSFORM_DURATION, ACCURACY_TRANSFORM_EASING);

            using (BeginDelayedSequence(ACCURACY_TRANSFORM_DELAY))
            {
                double targetAccuracy = gradeProgress;
                double[] notchPercentages =
                {
                    accuracyS,
                    accuracyA,
                    accuracyB,
                    accuracyC,
                };

                // Ensure the gauge overshoots or undershoots a bit so it doesn't land in the gaps of the inner graded circle (caused by `RankNotch`es),
                // to prevent ambiguity on what grade it's pointing at.
                foreach (double p in notchPercentages)
                {
                    if (Precision.AlmostEquals(p, targetAccuracy, GRADE_SPACING_PERCENTAGE / 2))
                    {
                        int tippingDirection = targetAccuracy - p >= 0 ? 1 : -1; // We "round up" here to match rank criteria
                        targetAccuracy = p + tippingDirection * (GRADE_SPACING_PERCENTAGE / 2);
                        break;
                    }
                }

                // The final gap between 99.999...% (S) and 100% (SS) is exaggerated by `virtual_ss_percentage`. We don't want to land there either.
                if (bonusProgress > 0 || displayRank is ScoreRank.X or ScoreRank.XH or ScoreRank.SSS or ScoreRank.EX)
                    targetAccuracy = 1;
                else
                    targetAccuracy = Math.Min(accuracyX - VIRTUAL_SS_PERCENTAGE - GRADE_SPACING_PERCENTAGE / 2, targetAccuracy);

                // The accuracy circle gauge visually fills up a bit too much.
                // This wouldn't normally matter but we want it to align properly with the inner graded circle in the above cases.
                const double visual_alignment_offset = 0.001;

                if (targetAccuracy < 1 && targetAccuracy >= visual_alignment_offset)
                    targetAccuracy -= visual_alignment_offset;

                double fillDuration = bonusProgress > 0 ? first_lap_duration : ACCURACY_TRANSFORM_DURATION;
                var fillEasing = bonusProgress > 0 ? Easing.OutQuad : ACCURACY_TRANSFORM_EASING;
                accuracyCircle.ProgressTo(targetAccuracy, fillDuration, fillEasing);

                double badgeTime(double accuracy) => targetAccuracy <= 0 ? 0 :
                    inverseEasing(fillEasing, Math.Min(accuracyX - VIRTUAL_SS_PERCENTAGE, accuracy) / targetAccuracy) * fillDuration;

                if (precisionRing != null)
                {
                    using (BeginDelayedSequence(first_lap_duration))
                    {
                        precisionRing.FadeIn(80);
                        precisionRing.ProgressTo(bonusProgress, second_lap_duration, Easing.OutCubic);
                    }
                }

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

                int badgeNum = 0;

                if (displayRank != ScoreRank.F)
                {
                    foreach (var badge in badges)
                    {
                        if (badge == precisionBadge || badge.Rank > displayRank || (ssPrelude != null && badge.Rank == ScoreRank.SSS))
                            continue;

                        using (BeginDelayedSequence(badgeTime(badge.Accuracy)))
                        {
                            badge.Appear();

                            if (withFlair)
                            {
                                Schedule(() =>
                                {
                                    var dink = badgeNum < badges.Count - 1 ? badgeTickSound : badgeMaxSound;

                                    dink!.FrequencyTo(1 + badgeNum++ * 0.05);
                                    dink!.Play();
                                });
                            }
                        }
                    }
                }

                // Match S and SS to the wheel without shifting the SSS or X cues.
                double revealTime = TEXT_APPEAR_DELAY;
                if (sPrelude != null)
                {
                    using (BeginDelayedSequence(badgeTime(accuracyS)))
                        sPrelude.Appear();

                    revealTime = badgeTime(accuracyX);
                    using (BeginDelayedSequence(revealTime))
                    {
                        dismissPrelude(sPrelude);
                        if (ssPrelude != null)
                        {
                            ssPrelude.Appear();
                            if (withFlair)
                                Schedule(() => rankImpactSound!.Play());
                        }
                    }

                    if (ssPrelude != null)
                        revealTime = bonusProgress > 0 ? first_lap_duration : TEXT_APPEAR_DELAY + sss_reveal_delay;
                }

                double finalRankDelay = bonusProgress > 0
                    ? Math.Max(0, ACCURACY_TRANSFORM_DURATION - revealTime - 950)
                    : x_reveal_delay;

                using (BeginDelayedSequence(revealTime))
                {
                    (sssPrelude ?? rankText).Appear();
                    if (ssPrelude != null)
                    {
                        dismissPrelude(ssPrelude);
                        moveBadge(ScoreRank.A, 0.87);
                        moveBadge(ScoreRank.S, 0.915);
                        moveBadge(ScoreRank.X, 0.96);
                        badges.Single(b => b.Rank == ScoreRank.SSS).Appear();
                    }

                    if (withFlair)
                    {
                        Schedule(() =>
                        {
                            isTicking = false;
                            rankImpactSound!.Play();
                        });
                        if (ssPrelude != null)
                        {
                            for (int i = 0; i <= 12; i++)
                            {
                                double pitch = Math.Pow(2, i / 12.0);
                                using (BeginDelayedSequence(i * 18))
                                    Schedule(() =>
                                    {
                                        badgeMaxSound!.FrequencyTo(pitch);
                                        badgeMaxSound.Play();
                                    });
                            }
                        }
                    }

                    if (sssPrelude != null)
                    {
                        using (BeginDelayedSequence(finalRankDelay))
                        {
                            rankText.Appear();
                            sssPrelude.RotateTo(10, 1000, Easing.Out)
                                .MoveToY(100, 1000, Easing.In)
                                .FadeOut(800, Easing.Out);
                            moveBadge(ScoreRank.A, 0.84);
                            moveBadge(ScoreRank.S, 0.88);
                            moveBadge(ScoreRank.X, 0.92);
                            moveBadge(ScoreRank.SSS, 0.96);
                            precisionBadge?.Appear();
                            if (withFlair)
                                Schedule(playXRankSound);
                        }
                    }

                    if (withFlair)
                    {
                        using (BeginDelayedSequence(545 + (sssPrelude != null ? finalRankDelay : 0)))
                            Schedule(() => resultsScreen?.PlayApplause(displayRank));
                    }
                }

                if (isFailedSDueToMisses)
                {
                    const double adjust_duration = 200;

                    using (BeginDelayedSequence(TEXT_APPEAR_DELAY - adjust_duration))
                    {
                        failedSRankText.FadeIn(adjust_duration);

                        using (BeginDelayedSequence(adjust_duration))
                        {
                            failedSRankText
                                .FadeColour(Color4.Red, 800, Easing.Out)
                                .RotateTo(10, 1000, Easing.Out)
                                .MoveToY(100, 1000, Easing.In)
                                .FadeOut(800, Easing.Out);

                            accuracyCircle
                                .ProgressTo(accuracyS - GRADE_SPACING_PERCENTAGE / 2 - visual_alignment_offset, 70, Easing.OutQuint);

                            badges.Single(b => b.Rank == getRank(ScoreRank.S))
                                  .FadeOut(70, Easing.OutQuint);
                        }
                    }
                }
            }
        }

        protected override void Update()
        {
            base.Update();

            if (isTicking && Clock.CurrentTime - lastTickPlaybackTime >= tickPlaybackRate.Value)
            {
                scoreTickSound?.Play();
                lastTickPlaybackTime = Clock.CurrentTime;
            }
        }

        private void dismissPrelude(RankText outgoing)
        {
            if (swapPreludesInPlace)
            {
                outgoing.FadeOut(0);
                return;
            }

            outgoing.RotateTo(10, 1000, Easing.Out)
                    .MoveToY(100, 1000, Easing.In)
                    .FadeOut(800, Easing.Out);
        }

        private void moveBadge(ScoreRank rank, double position)
        {
            var badge = badges.Single(b => b.Rank == getRank(rank));
            badge.TransformTo(nameof(RankBadge.DisplayPosition), position, 200, Easing.OutQuint);
        }

        private void playXRankSound()
        {
            xRankImpactSound!.FrequencyTo(0.5);
            xRankImpactSound.Play();

            xRankPingSound!.FrequencyTo(0.5);
            xRankPingSound.Play();

            Scheduler.AddDelayed(() =>
            {
                xRankImpactSound.FrequencyTo(0.75);
                xRankImpactSound.Play();

                xRankPingSound.FrequencyTo(0.75);
                xRankPingSound.Play();
            }, 50);

            Scheduler.AddDelayed(() =>
            {
                xRankImpactSound.FrequencyTo(1);
                xRankImpactSound.Play();

                xRankPingSound.FrequencyTo(1);
                xRankPingSound.Play();
            }, 150);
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

                    case ScoreRank.EX:
                    case ScoreRank.SSS:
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
            if (!double.IsFinite(targetValue) || targetValue <= 0)
                return 0;
            if (targetValue > 1)
                return 1;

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

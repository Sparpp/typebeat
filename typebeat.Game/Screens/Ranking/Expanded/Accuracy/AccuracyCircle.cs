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
using typebeat.Game.Configuration;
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
        private const double first_lap_duration = 800;
        private const double second_lap_duration = 1000;

        private PoolableSkinnableSample? scoreTickSound;
        private PoolableSkinnableSample? badgeTickSound;
        private PoolableSkinnableSample? badgeMaxSound;
        private PoolableSkinnableSample? swooshUpSound;
        private PoolableSkinnableSample? rankImpactSound;
        private PoolableSkinnableSample? sssChime;
        private const double sss_chime_volume = 0.75;
        private const int sss_semitones = 7;
        private const double sss_step_delay = 25;
        private const double takeover_duration = 350;
        private const double badge_dropout_delay = 350;
        private readonly Bindable<double> rankLayout = new Bindable<double>();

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

        private PassingRankCycle.Step[] cycle = Array.Empty<PassingRankCycle.Step>();
        private ScoreRank? missedRank;
        private RankText? missedRankText;
        private RankBadge? missedBadge;

        /// <summary>
        /// The 0..1 value the gauge fills to: the metric the rank is graded on
        /// (<see cref="ScoreProcessor.GradeProgress"/>), so the gauge lands on the shown grade. That
        /// is accuracy, in type!beat too, where <c>TypeBeatScoreProcessor</c> grades on the
        /// <c>ACCURACY_CUTOFF_*</c> bands plus a missed-cell limit (<c>S_MISS_LIMIT</c>) and a play
        /// that clears the S band but misses too many cells shows A.
        /// </summary>
        private readonly double gradeProgress;
        private readonly bool usePrecisionWheel;
        private const double precision_start = 0.06;
        private const double standard_sss_width = 0.02;
        private const double sss_sliver = 0.01;
        private const double precision_limit = 1 - sss_sliver;
        private readonly double bonusProgress;
        private readonly bool showPrecisionRanks;
        private bool replaceSS;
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
            // PF switches to the precision wheel as soon as the score reaches 100%.
            swapPreludesInPlace = showPrecisionRanks && (hasPF || score.Accuracy > 1);
            usePrecisionWheel = hasPF && showPrecisionRanks && score.Accuracy >= 1;
            if (usePrecisionWheel)
                bonusProgress = Math.Clamp((score.Accuracy - 1) * 100, 0, 1);
        }

        [BackgroundDependencyLoader]
        private void load(IRenderer renderer, OsuConfigManager config)
        {
            bool isTypeBeat = score.Ruleset.ShortName == "typebeat";

            // A cycle always stops at the awarded grade, even if the raw accuracy would
            // normally preview a higher rank and roll it back for misses.
            if (isTypeBeat && config.Get<bool>(OsuSetting.CyclePassingRanks))
                cycle = PassingRankCycle.Steps(displayRank, usePrecisionWheel ? first_lap_duration : null);
            else if (displayRank is ScoreRank.S or ScoreRank.SH or ScoreRank.A)
            {
                if (gradeProgress >= 1)
                    missedRank = ScoreRank.SSS;
                else if (gradeProgress >= accuracyX)
                    missedRank = getRank(ScoreRank.X);
                else if (displayRank == ScoreRank.A && gradeProgress >= accuracyS)
                    missedRank = getRank(ScoreRank.S);
            }

            replaceSS = displayRank == ScoreRank.SSS && score.Accuracy >= 1
                        && !score.Mods.Any(m => m.Acronym == "PF")
                        && config.Get<bool>(OsuSetting.SSSTakeover);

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
            {
                badges.Add(new RankBadge(1, replaceSS ? accuracyX : 1, ScoreRank.SSS));
            }

            if (usePrecisionWheel)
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
            }

            if (displayRank == ScoreRank.EX)
                badges.Add(precisionBadge = new RankBadge(1.01, 1, ScoreRank.EX));

            if (showPrecisionRanks && !replaceSS)
            {
                var sss = badges.Single(b => b.Rank == ScoreRank.SSS);
                var originalBadges = badges.Where(b => b != sss && b != precisionBadge)
                                            .Select(b => (Badge: b, Position: b.DisplayPosition))
                                            .ToArray();
                rankLayout.BindValueChanged(change =>
                {
                    double t = Math.Min(1, change.NewValue);
                    double originalSS = accuracyX - VIRTUAL_SS_PERCENTAGE;

                    if (change.NewValue > 1 && precisionBadge != null)
                    {
                        // Collapse the previous layout toward twelve o'clock as X expands.
                        double x = Math.Clamp(change.NewValue - 1, 0, 1);
                        double shrink(double normal, double pf) => (usePrecisionWheel ? pf : normal - standard_sss_width) * (1 - x);

                        double startSSS = shrink(1, precision_start);
                        double startX = 1.0 - x;
                        gradedCircles.SetBoundaries(
                            shrink(accuracyC, 0.01), shrink(accuracyB, 0.02),
                            shrink(accuracyA, 0.03), shrink(accuracyS, 0.04),
                            shrink(originalSS, 0.05), startSSS, startX);
                        return;
                    }

                    if (!usePrecisionWheel)
                    {
                        // Shift all dividers equally. Only D gives up space for SSS.
                        double shift = standard_sss_width * t;
                        gradedCircles.SetBoundaries(accuracyC - shift, accuracyB - shift,
                            accuracyA - shift, accuracyS - shift, originalSS - shift, 1 - shift, 1);

                        foreach (var (badge, position) in originalBadges)
                            badge.DisplayPosition = position - (badge.Rank == ScoreRank.D ? shift / 2 : shift);

                        // Follow the midpoint of the expanding SSS arc. X keeps the top spot.
                        if (displayRank == ScoreRank.SSS)
                            sss.DisplayPosition = 1 - shift / 2;

                        return;
                    }

                    // PF compresses D through SS to 1% each until the X reveal.
                    gradedCircles.SetBoundaries(
                        Interpolation.Lerp(accuracyC, 0.01, t),
                        Interpolation.Lerp(accuracyB, 0.02, t),
                        Interpolation.Lerp(accuracyA, 0.03, t),
                        Interpolation.Lerp(accuracyS, 0.04, t),
                        Interpolation.Lerp(originalSS, 0.05, t),
                        Interpolation.Lerp(1.0, precision_start, t), 1);
                });
            }

            if (missedRank is ScoreRank preview)
            {
                AddInternal(missedRankText = new RankText(preview));
                if (preview == ScoreRank.SSS)
                    badges.Add(missedBadge = new RankBadge(1, 1, preview));
                else
                    missedBadge = badges.Single(b => b.Rank == preview);
            }

            if (withFlair)
            {
                AddRangeInternal(new Drawable[]
                {
                    sssChime = new PoolableSkinnableSample(new SampleInfo(@"Results/badge-dink-max")),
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

                // Fill through the SS region before rolling an unearned SS or SSS back.
                if (displayRank is ScoreRank.X or ScoreRank.XH or ScoreRank.SSS or ScoreRank.EX
                    || missedRank is ScoreRank.X or ScoreRank.XH or ScoreRank.SSS)
                    targetAccuracy = 1;
                else
                {
                    double ceiling = cycle.Length > 0 && displayRank == ScoreRank.A ? accuracyS : accuracyX - VIRTUAL_SS_PERCENTAGE;
                    targetAccuracy = Math.Min(ceiling - GRADE_SPACING_PERCENTAGE / 2, targetAccuracy);
                }

                // The accuracy circle gauge visually fills up a bit too much.
                // This wouldn't normally matter but we want it to align properly with the inner graded circle in the above cases.
                const double visual_alignment_offset = 0.001;

                if (targetAccuracy < 1 && targetAccuracy >= visual_alignment_offset)
                    targetAccuracy -= visual_alignment_offset;

                double fillDuration = usePrecisionWheel ? first_lap_duration : ACCURACY_TRANSFORM_DURATION;
                var fillEasing = usePrecisionWheel ? Easing.OutQuad : ACCURACY_TRANSFORM_EASING;
                if (cycle.Length > 0)
                    animatePassingRanks(targetAccuracy, fillDuration);
                else
                    accuracyCircle.ProgressTo(targetAccuracy, fillDuration, fillEasing);

                double badgeTime(ScoreRank rank, double accuracy)
                {
                    if (cycle.Length > 0)
                        return PassingRankCycle.BadgeTime(cycle, rank);

                    return targetAccuracy <= 0 ? 0 :
                        inverseEasing(fillEasing, Math.Min(accuracyX - VIRTUAL_SS_PERCENTAGE, accuracy) / targetAccuracy) * fillDuration;
                }

                if (precisionRing != null)
                {
                    using (BeginDelayedSequence(fillDuration))
                    {
                        precisionRing.FadeIn(80);
                        double target = displayRank == ScoreRank.EX ? 1.0 : Interpolation.Lerp(precision_start, precision_limit, bonusProgress);
                        precisionRing.ProgressTo(target, second_lap_duration, Easing.OutCubic);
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
                    foreach (var badge in badges.OrderBy(b => b.Accuracy))
                    {
                        if (badge == precisionBadge || badge.Rank > displayRank || (ssPrelude != null && badge.Rank == ScoreRank.SSS))
                            continue;

                        using (BeginDelayedSequence(badgeTime(badge.Rank, badge.Accuracy)))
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

                // Match S and SS to the wheel, then hand off to the SSS and X reveals.
                double revealTime = cycle.Length > 0 ? cycle[^1].Time : TEXT_APPEAR_DELAY;
                if (sPrelude != null)
                {
                    using (BeginDelayedSequence(badgeTime(ScoreRank.S, accuracyS)))
                        sPrelude.Appear();

                    revealTime = badgeTime(ScoreRank.X, accuracyX);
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
                        revealTime = usePrecisionWheel ? fillDuration : TEXT_APPEAR_DELAY + sss_reveal_delay;
                }

                // The delay starts when the gauge finishes. A saved X without PF has only one lap.
                double remainingFill = usePrecisionWheel ? second_lap_duration : Math.Max(0, ACCURACY_TRANSFORM_DURATION - revealTime);
                double finalRankDelay = remainingFill + x_reveal_delay;

                using (BeginDelayedSequence(revealTime))
                {
                    (sssPrelude ?? rankText).Appear();
                    if (ssPrelude != null)
                    {
                        dismissPrelude(ssPrelude);
                        revealSSSBadge();
                    }

                    if (withFlair)
                    {
                        Schedule(() =>
                        {
                            isTicking = false;
                            rankImpactSound!.Play();
                        });

                        if (ssPrelude != null)
                            playSSSRankSound();
                    }

                    if (sssPrelude != null)
                    {
                        using (BeginDelayedSequence(finalRankDelay))
                        {
                            rankText.Appear();
                            sssPrelude.RotateTo(10, takeover_duration, Easing.Out)
                                .MoveToY(100, takeover_duration, Easing.In)
                                .FadeOut(takeover_duration, Easing.Out);

                            // Saved X results without PF still show the lower badges until now.
                            if (!usePrecisionWheel)
                                fadeLowerBadges();

                            this.TransformBindableTo(rankLayout, 2.0, takeover_duration, Easing.OutQuint);
                            // X takes the complete inner ring as the SSS badge drops out.
                            var outgoingBadge = badges.Single(b => b.Rank == ScoreRank.SSS);
                            dropBadge(outgoingBadge);
                            precisionBadge?.Appear(Math.Min(50, takeover_duration));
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

                if (missedRankText != null && missedBadge != null)
                {
                    const double preview_duration = 200;
                    const double rollback_duration = 70;
                    double boundary = displayRank == ScoreRank.A ? accuracyS : accuracyX - VIRTUAL_SS_PERCENTAGE;

                    using (BeginDelayedSequence(revealTime - preview_duration))
                    {
                        missedRankText.FadeIn(preview_duration);
                        missedBadge.Appear();
                    }

                    using (BeginDelayedSequence(revealTime))
                    {
                        missedRankText.FadeColour(Color4.Red, 800, Easing.Out)
                                      .RotateTo(10, 1000, Easing.Out)
                                      .MoveToY(100, 1000, Easing.In)
                                      .FadeOut(800, Easing.Out);

                        accuracyCircle.ProgressTo(boundary - GRADE_SPACING_PERCENTAGE / 2 - visual_alignment_offset,
                            rollback_duration, Easing.OutQuint);
                        missedBadge.FadeOut(rollback_duration, Easing.OutQuint);
                    }
                }
            }
        }

        private double stepAccuracy(PassingRankCycle.Step step) => step.Rank switch
        {
            ScoreRank.D => accuracyD,
            ScoreRank.C => accuracyC,
            ScoreRank.B => accuracyB,
            ScoreRank.A => accuracyA,
            ScoreRank.S => accuracyS,
            ScoreRank.X => accuracyX,
            _ => throw new ArgumentOutOfRangeException(nameof(step)),
        };

        private void animatePassingRanks(double target, double duration)
        {
            var centre = sPrelude ?? rankText;
            var current = new Bindable<int>(-1);

            // Use transforms so skipping a result also leaves the right final letters.
            current.BindValueChanged(change =>
            {
                if (change.NewValue < 0)
                    return;

                var step = cycle[change.NewValue];
                if (step.Rank == ScoreRank.X)
                    return; // The existing SS reveal takes over from S.

                centre.SetLetters(step.Rank == ScoreRank.S ? getRank(ScoreRank.S) : step.Rank, step.Letters);

            });

            if (cycle.Length > 1)
                centre.FadeIn(60);

            for (int i = 0; i < cycle.Length; i++)
            {
                double start = cycle[i].Time;
                using (BeginDelayedSequence(start))
                {
                    this.TransformBindableTo(current, i);

                    if (i == cycle.Length - 1)
                        accuracyCircle.ProgressTo(target, duration - start, Easing.OutQuint);
                    else
                    {
                        double next = Math.Min(stepAccuracy(cycle[i + 1]), accuracyX - VIRTUAL_SS_PERCENTAGE);
                        accuracyCircle.ProgressTo(Math.Min(next, target), cycle[i + 1].Time - start,
                            i == 0 ? Easing.OutQuad : Easing.None);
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
            if (swapPreludesInPlace || cycle.Length > 0)
            {
                outgoing.FadeOut(0);
                return;
            }

            outgoing.RotateTo(10, takeover_duration, Easing.Out)
                    .MoveToY(100, takeover_duration, Easing.In)
                    .FadeOut(takeover_duration, Easing.Out);
        }

        private void revealSSSBadge()
        {
            var sss = badges.Single(b => b.Rank == ScoreRank.SSS);
            if (replaceSS)
            {
                var ss = badges.Single(b => b.Rank == getRank(ScoreRank.X));
                ss.MoveToY(42, takeover_duration, Easing.In)
                  .FadeOut(takeover_duration, Easing.Out);
                gradedCircles.ReplaceSSWithSSS(takeover_duration);
            }
            else
            {
                if (usePrecisionWheel)
                    fadeLowerBadges();

                this.TransformBindableTo(rankLayout, 1.0, takeover_duration, Easing.OutQuint);
            }

            sss.Appear(Math.Min(50, takeover_duration));
        }

        private void dropBadge(RankBadge badge)
        {
            // Delay only the outgoing badge, relative to its rank reveal.
            using (BeginDelayedSequence(badge_dropout_delay))
            {
                badge.MoveToY(42, takeover_duration, Easing.In)
                     .FadeOut(takeover_duration, Easing.Out);
            }
        }

        private void fadeLowerBadges()
        {
            foreach (var badge in badges)
            {
                if (badge.Rank != ScoreRank.SSS && badge != precisionBadge)
                    badge.FadeOut(takeover_duration / 2, Easing.Out);
            }
        }

        private void playSSSRankSound()
        {
            var chime = sssChime!;
            chime.Volume.Value = sss_chime_volume;

            for (int i = 0; i <= sss_semitones; i++)
            {
                double pitch = Math.Pow(2, i / 12.0);
                using (BeginDelayedSequence(i * sss_step_delay))
                {
                    Schedule(() =>
                    {
                        chime.FrequencyTo(pitch);
                        chime.Play();
                    });
                }
            }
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

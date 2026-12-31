// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Drawables;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Screens.Ranking.Expanded.Accuracy;
using typebeat.Game.Screens.Ranking.Expanded.Statistics;
using osuTK;

namespace typebeat.Game.Screens.Ranking.Expanded
{
    /// <summary>
    /// What a <see cref="ScorePanel"/> shows of its score: the grade and the total on the left, the map and the rest on the right.
    /// </summary>
    public partial class ExpandedPanelContent : CompositeDrawable
    {
        private const float padding = 12;

        /// <summary>
        /// The size <see cref="AccuracyCircle"/> has its text and its badges for.
        /// </summary>
        private const float circle_size = 230;

        private const float circle_scale = 0.54f;

        /// <summary>
        /// How far the badges stand out of the circle, at its scale.
        /// </summary>
        private const float badge_room = 10;

        private const float left_width = circle_size * circle_scale + badge_room * 2;

        private readonly ScoreInfo score;
        private readonly bool withFlair;

        private readonly List<StatisticDisplay> statisticDisplays = new List<StatisticDisplay>();

        private RollingCounter<long> scoreCounter = null!;

        [Resolved]
        private ScoreManager scoreManager { get; set; } = null!;

        /// <summary>
        /// Creates a new <see cref="ExpandedPanelContent"/>.
        /// </summary>
        /// <param name="score">The score to display.</param>
        /// <param name="withFlair">Whether to add flair for a new score being set.</param>
        public ExpandedPanelContent(ScoreInfo score, bool withFlair = false)
        {
            this.score = score;
            this.withFlair = withFlair;

            RelativeSizeAxes = Axes.Both;
            Masking = true;

            Padding = new MarginPadding(padding);
        }

        [BackgroundDependencyLoader]
        private void load(RealmAccess realmAccess, BeatmapDifficultyCache beatmapDifficultyCache)
        {
            var beatmap = score.BeatmapInfo!;
            var metadata = beatmap.BeatmapSet?.Metadata ?? beatmap.Metadata;
            string creator = metadata.Author.Username;

            StarDifficulty starDifficulty = new StarDifficulty(beatmap.StarRating, 0);

            // In some cases, the beatmap ferried through ScoreInfo actually represents an online beatmap.
            // If it isn't, we may be able to compute a more accurate difficulty from the ruleset and mods.
            if (realmAccess.Run(r => r.Find<BeatmapInfo>(score.BeatmapInfo!.ID)) != null)
                starDifficulty = beatmapDifficultyCache.GetDifficultyAsync(score.BeatmapInfo!, score.Ruleset, score.Mods).GetResultSafely() ?? starDifficulty;

            var topStatistics = new List<StatisticDisplay>
            {
                new AccuracyStatistic(score.Accuracy),
                new ComboStatistic(score.MaxCombo, score.Ruleset.CreateInstance().GetMaximumAchievableCombo(score, starDifficulty.DifficultyAttributes)),
                new PerformanceStatistic(score),
            };

            var bottomStatistics = new List<HitResultStatistic>();

            foreach (var result in score.GetStatisticsForDisplay())
                bottomStatistics.Add(new HitResultStatistic(result));

            statisticDisplays.AddRange(topStatistics);
            statisticDisplays.AddRange(bottomStatistics);

            var details = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Children = new Drawable[]
                {
                    new TruncatingSpriteText
                    {
                        RelativeSizeAxes = Axes.X,
                        Text = new RomanisableString(metadata.TitleUnicode, metadata.Title),
                        Font = OsuFont.Torus.With(size: 20, weight: FontWeight.SemiBold),
                    },
                    new TruncatingSpriteText
                    {
                        RelativeSizeAxes = Axes.X,
                        Text = new RomanisableString(metadata.ArtistUnicode, metadata.Artist),
                        Font = OsuFont.Torus.With(size: 14, weight: FontWeight.SemiBold),
                    },
                    new GridContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Margin = new MarginPadding { Top = 4 },
                        ColumnDimensions = new[]
                        {
                            new Dimension(GridSizeMode.AutoSize),
                            new Dimension(),
                            new Dimension(GridSizeMode.AutoSize),
                        },
                        RowDimensions = new[] { new Dimension(GridSizeMode.AutoSize) },
                        Content = new[]
                        {
                            new Drawable[]
                            {
                                new StarRatingDisplay(starDifficulty)
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                },
                                new FillFlowContainer
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    RelativeSizeAxes = Axes.X,
                                    AutoSizeAxes = Axes.Y,
                                    Direction = FillDirection.Vertical,
                                    Padding = new MarginPadding { Horizontal = 6 },
                                    Children = new Drawable[]
                                    {
                                        new TruncatingSpriteText
                                        {
                                            RelativeSizeAxes = Axes.X,
                                            Text = beatmap.DifficultyName,
                                            Font = OsuFont.Torus.With(size: 14, weight: FontWeight.SemiBold),
                                        },
                                        new OsuTextFlowContainer(t => t.Font = OsuFont.Torus.With(size: 11))
                                        {
                                            RelativeSizeAxes = Axes.X,
                                            AutoSizeAxes = Axes.Y,
                                        }.With(t =>
                                        {
                                            if (!string.IsNullOrEmpty(creator))
                                            {
                                                t.AddText("mapped by ");
                                                t.AddText(creator, c => c.Font = c.Font.With(weight: FontWeight.SemiBold));
                                            }
                                        }),
                                    },
                                },
                                new Container
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    AutoSizeAxes = Axes.Both,
                                    // Takes up no space without mods.
                                    Child = new ModDisplay
                                    {
                                        ExpansionMode = ExpansionMode.AlwaysExpanded,
                                        Scale = new Vector2(0.5f),
                                        Alpha = score.Mods.Length > 0 ? 1 : 0,
                                        Current = { Value = score.Mods },
                                    },
                                },
                            },
                        },
                    },
                },
            };

            var statistics = new FillFlowContainer
            {
                Anchor = Anchor.BottomLeft,
                Origin = Anchor.BottomLeft,
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 4),
                Children = new Drawable[]
                {
                    createStatisticsRow(topStatistics.ToArray<Drawable>(), new[]
                    {
                        new Dimension(),
                        // For the combo, which has the full one and a word beside it.
                        new Dimension(GridSizeMode.Relative, 0.44f),
                        new Dimension(),
                    }),
                    createStatisticsRow(bottomStatistics.Where(s => s.Result <= HitResult.Perfect).ToArray<Drawable>()),
                    createStatisticsRow(bottomStatistics.Where(s => s.Result > HitResult.Perfect).ToArray<Drawable>()),
                },
            };

            if (score.Date != default)
                statistics.Add(new PlayedOnText(score.Date, true) { Anchor = Anchor.TopCentre, Origin = Anchor.TopCentre });

            InternalChildren = new Drawable[]
            {
                new Container
                {
                    RelativeSizeAxes = Axes.Y,
                    Width = left_width,
                    Children = new Drawable[]
                    {
                        new Container
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                            Y = badge_room * 0.8f,
                            Size = new Vector2(circle_size),
                            Scale = new Vector2(circle_scale),
                            Child = new AccuracyCircle(score, withFlair)
                            {
                                Anchor = Anchor.Centre,
                                Origin = Anchor.Centre,
                                RelativeSizeAxes = Axes.Both,
                                BadgeScale = 1.4f,
                            },
                        },
                        scoreCounter = new TotalScoreCounter(!withFlair)
                        {
                            Anchor = Anchor.BottomCentre,
                            Origin = Anchor.BottomCentre,
                            Width = 2,
                            Scale = new Vector2(0.5f),
                            Current = { Value = 0 },
                            Alpha = 0,
                            AlwaysPresent = true,
                        },
                    },
                },
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Left = left_width + padding },
                    Children = new Drawable[] { details, statistics },
                },
            };
        }

        private static GridContainer createStatisticsRow(Drawable[] statistics, Dimension[]? columns = null) => new GridContainer
        {
            RelativeSizeAxes = Axes.X,
            AutoSizeAxes = Axes.Y,
            Content = new[] { statistics },
            ColumnDimensions = columns ?? Array.Empty<Dimension>(),
            RowDimensions = new[] { new Dimension(GridSizeMode.AutoSize) },
            Alpha = statistics.Length > 0 ? 1 : 0,
        };

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // Score counter value setting must be scheduled so it isn't transferred instantaneously
            ScheduleAfterChildren(() =>
            {
                using (BeginDelayedSequence(AccuracyCircle.ACCURACY_TRANSFORM_DELAY))
                {
                    scoreCounter.FadeIn();
                    scoreCounter.Current = scoreManager.GetBindableTotalScore(score);

                    double delay = 0;

                    foreach (var stat in statisticDisplays)
                    {
                        using (BeginDelayedSequence(delay))
                            stat.Appear();

                        delay += 200;
                    }
                }

                if (!withFlair)
                    FinishTransforms(true);
            });
        }
    }
}

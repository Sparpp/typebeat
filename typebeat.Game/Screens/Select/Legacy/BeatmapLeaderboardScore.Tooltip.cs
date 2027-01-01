// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Localisation;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Online.Leaderboards;
using typebeat.Game.Overlays;
using typebeat.Game.Resources.Localisation.Web;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.UI;
using typebeat.Game.Scoring;
using typebeat.Game.Utils;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Select.Legacy
{
    public partial class BeatmapLeaderboardScore
    {
        public partial class LeaderboardScoreTooltip : VisibilityContainer, ITooltip<ScoreInfo>
        {
            private const float spacing = 20f;

            private DateAndStatisticsPanel dateAndStatistics = null!;
            private ModsPanel modsPanel = null!;
            private TotalScoreRankPanel totalScoreRankPanel = null!;

            [Cached]
            private readonly OverlayColourProvider colourProvider;

            public LeaderboardScoreTooltip(OverlayColourProvider colourProvider)
            {
                this.colourProvider = colourProvider;
            }

            [BackgroundDependencyLoader]
            private void load()
            {
                Width = 170;
                AutoSizeAxes = Axes.Y;

                InternalChild = new ReverseChildIDFillFlowContainer<Drawable>
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Spacing = new Vector2(0f, -spacing),
                    Children = new Drawable[]
                    {
                        dateAndStatistics = new DateAndStatisticsPanel(),
                        modsPanel = new ModsPanel(),
                        totalScoreRankPanel = new TotalScoreRankPanel(),
                    },
                };
            }

            private ScoreInfo? lastContent;

            public void SetContent(ScoreInfo content)
            {
                if (lastContent != null && lastContent.Equals(content))
                    return;

                dateAndStatistics.Score = content;
                modsPanel.Score = content;
                totalScoreRankPanel.Score = content;
                lastContent = content;
            }

            protected override void PopIn() => this.FadeIn(300, Easing.OutQuint);
            protected override void PopOut() => this.FadeOut(300, Easing.OutQuint);
            public void Move(Vector2 pos) => Position = pos;

            private partial class DateAndStatisticsPanel : CompositeDrawable
            {
                private OsuSpriteText absoluteDate = null!;
                private DrawableDate relativeDate = null!;
                private FillFlowContainer statistics = null!;

                [Resolved]
                private OsuColour colours { get; set; } = null!;

                [Resolved]
                private OverlayColourProvider colourProvider { get; set; } = null!;

                private ScoreInfo score = null!;

                public ScoreInfo Score
                {
                    get => score;
                    set
                    {
                        score = value;

                        updateAbsoluteDate();
                        relativeDate.Date = value.Date;

                        var judgementsStatistics = value.GetStatisticsForDisplay().Select(s =>
                            new StatisticRow(colours.HitResultLabel(s.Result, s.DisplayName).ToUpper(), s.Count.ToLocalisableString("N0"), colours.ForHitResult(s.Result)));

                        var ruleset = value.Ruleset.CreateInstance();
                        var scoreMultiplierCalculator = ruleset.CreateScoreMultiplierCalculator(new ScoreMultiplierContext(score.BeatmapInfo!.Difficulty));
                        double multiplier = scoreMultiplierCalculator.CalculateFor(value.Mods);

                        var generalStatistics = new[]
                        {
                            new StatisticRow(BeatmapsetsStrings.ShowScoreboardHeadersCombo, value.MaxCombo.ToLocalisableString(@"0\x")),
                            new StatisticRow(BeatmapsetsStrings.ShowScoreboardHeadersAccuracy, value.Accuracy.FormatAccuracy()),
                            new PerformanceStatisticRow(BeatmapsetsStrings.ShowScoreboardHeaderspp.ToUpper(), score),
                            Empty().With(d => d.Height = 20),
                            new StatisticRow(ModSelectOverlayStrings.ScoreMultiplier, ModUtils.FormatScoreMultiplier(multiplier)),
                        };

                        statistics.ChildrenEnumerable = judgementsStatistics
                                                        .Append(Empty().With(d => d.Height = 20))
                                                        .Concat(generalStatistics);
                    }
                }

                [BackgroundDependencyLoader]
                private void load()
                {
                    RelativeSizeAxes = Axes.X;
                    AutoSizeAxes = Axes.Y;
                    CornerRadius = corner_radius;
                    Masking = true;

                    EdgeEffect = new EdgeEffectParameters
                    {
                        Type = EdgeEffectType.Shadow,
                        Colour = Color4.Black.Opacity(0.25f),
                        Radius = 4f,
                    };

                    InternalChildren = new Drawable[]
                    {
                        new Box
                        {
                            Colour = colourProvider.Background4,
                            RelativeSizeAxes = Axes.Both,
                        },
                        new FillFlowContainer
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                            RelativeSizeAxes = Axes.X,
                            AutoSizeAxes = Axes.Y,
                            Direction = FillDirection.Vertical,
                            Spacing = new Vector2(0f, 4f),
                            Margin = new MarginPadding { Top = 8f },
                            Children = new Drawable[]
                            {
                                absoluteDate = new OsuSpriteText
                                {
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                    Font = OsuFont.Style.Caption1.With(weight: FontWeight.SemiBold),
                                    UseFullGlyphHeight = false,
                                },
                                relativeDate = new DrawableDate(default, OsuFont.Style.Caption1.Size)
                                {
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                    Colour = colourProvider.Content2,
                                    UseFullGlyphHeight = false,
                                },
                                new Container
                                {
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                    RelativeSizeAxes = Axes.X,
                                    AutoSizeAxes = Axes.Y,
                                    CornerRadius = corner_radius,
                                    Masking = true,
                                    Margin = new MarginPadding { Top = 4f },
                                    Children = new Drawable[]
                                    {
                                        new Box
                                        {
                                            RelativeSizeAxes = Axes.Both,
                                            Colour = colourProvider.Background3,
                                        },
                                        statistics = new FillFlowContainer
                                        {
                                            RelativeSizeAxes = Axes.X,
                                            AutoSizeAxes = Axes.Y,
                                            Spacing = new Vector2(0f, 2f),
                                            Padding = new MarginPadding(8f),
                                        },
                                    },
                                },
                            },
                        },
                    };
                }

                protected override void LoadComplete()
                {
                    base.LoadComplete();

                    updateAbsoluteDate();
                }

                private void updateAbsoluteDate()
                    => absoluteDate.Text = score.Date.ToLocalTime().ToLocalisableString(@"d MMMM yyyy HH:mm");
            }

            public partial class StatisticRow : CompositeDrawable
            {
                private readonly OsuSpriteText labelText;
                protected readonly OsuSpriteText ValueText;

                private readonly Color4? colour;

                public StatisticRow(LocalisableString label, LocalisableString value, Color4? colour = null)
                {
                    this.colour = colour;

                    RelativeSizeAxes = Axes.X;
                    AutoSizeAxes = Axes.Y;

                    InternalChildren = new[]
                    {
                        labelText = new OsuSpriteText
                        {
                            Text = label,
                            Font = OsuFont.Style.Caption2.With(weight: FontWeight.SemiBold),
                        },
                        ValueText = new OsuSpriteText
                        {
                            Anchor = Anchor.TopRight,
                            Origin = Anchor.TopRight,
                            Text = value,
                            Colour = Color4.White,
                            Font = OsuFont.Style.Caption2,
                        },
                    };
                }

                [BackgroundDependencyLoader]
                private void load(OverlayColourProvider colourProvider)
                {
                    labelText.Colour = colour ?? colourProvider.Content2;
                    ValueText.Colour = Interpolation.ValueAt(0.85f, colourProvider.Content1, colour ?? colourProvider.Content1, 0, 1);
                }
            }

            public partial class PerformanceStatisticRow : StatisticRow
            {
                private readonly ScoreInfo score;

                public PerformanceStatisticRow(LocalisableString label, ScoreInfo score)
                    : base(label, @"0pp")
                {
                    this.score = score;
                }

                [BackgroundDependencyLoader]
                private void load(BeatmapDifficultyCache difficultyCache, CancellationToken? cancellationToken)
                {
                    // Same rule as the results screen's readout (Ranking.Expanded.Statistics.PerformanceStatistic):
                    // a play that can never earn pp shows no number, because 0 is a price a real play
                    // can earn and this is not that. A server-supplied value is proof of eligibility
                    // on its own, so it is what the shared gate checks first.
                    if (!Ranking.Expanded.Statistics.PerformanceStatistic.ScoreEarnsPerformancePoints(score))
                    {
                        ValueText.Text = Ranking.Expanded.Statistics.PerformanceStatistic.INELIGIBLE_TEXT;
                        Alpha = 0.5f;
                        return;
                    }

                    // Re-priced when the client can still price it, so the tooltip reads the play's
                    // CURRENT worth; the archived number covers the plays it cannot price (see
                    // PerformanceStatistic). The ruleset's own gate is asked rather than the shared one,
                    // which a stored value alone already satisfies.
                    if (score.Ruleset?.CreateInstance().ScoreCanDisplayPerformancePoints(score) != true)
                    {
                        if (score.PP is double archived)
                            setPerformanceValue(archived);

                        return;
                    }

                    Task.Run(async () =>
                    {
                        var attributes = await difficultyCache.GetDifficultyAsync(score.BeatmapInfo!, score.Ruleset, score.Mods, cancellationToken ?? CancellationToken.None).ConfigureAwait(false);
                        var performanceCalculator = score.Ruleset.CreateInstance().CreatePerformanceCalculator();

                        // Performance calculation requires the beatmap and ruleset to be locally
                        // available; without them the archived number is all there is.
                        if (attributes?.DifficultyAttributes == null || performanceCalculator == null)
                        {
                            if (score.PP is double archived)
                                Schedule(() => setPerformanceValue(archived));

                            return;
                        }

                        if (!attributes.Value.DifficultyAttributes.CanCalculatePerformance)
                        {
                            Schedule(() =>
                            {
                                ValueText.Text = Ranking.Expanded.Statistics.PerformanceStatistic.INELIGIBLE_TEXT;
                                Alpha = 0.5f;
                            });
                            return;
                        }

                        var result = await performanceCalculator.CalculateAsync(score, attributes.Value.DifficultyAttributes, cancellationToken ?? CancellationToken.None).ConfigureAwait(false);

                        Schedule(() => setPerformanceValue(result.Total));
                    }, cancellationToken ?? CancellationToken.None);
                }

                private void setPerformanceValue(double pp)
                {
                    int ppValue = (int)Math.Round(pp, MidpointRounding.AwayFromZero);
                    ValueText.Text = LocalisableString.Interpolate(@$"{ppValue:N0}pp");
                    Alpha = 1f;
                }
            }

            private partial class ModsPanel : CompositeDrawable
            {
                private FillFlowContainer modsFlow = null!;

                public ScoreInfo Score
                {
                    set
                    {
                        var mods = value.Mods;

                        if (!mods.Any())
                            Hide();
                        else
                        {
                            Show();

                            modsFlow.ChildrenEnumerable = mods.AsOrdered().Select(m => new ModIcon(m)
                            {
                                Anchor = Anchor.Centre,
                                Origin = Anchor.Centre,
                                Scale = new Vector2(0.3f),
                            });
                        }
                    }
                }

                [BackgroundDependencyLoader]
                private void load(OverlayColourProvider colourProvider)
                {
                    RelativeSizeAxes = Axes.X;
                    AutoSizeAxes = Axes.Y;
                    CornerRadius = corner_radius;
                    Masking = true;

                    EdgeEffect = new EdgeEffectParameters
                    {
                        Type = EdgeEffectType.Shadow,
                        Colour = Color4.Black.Opacity(0.25f),
                        Radius = 4f,
                    };

                    InternalChildren = new Drawable[]
                    {
                        new Box
                        {
                            Colour = colourProvider.Background4,
                            RelativeSizeAxes = Axes.Both,
                        },
                        new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = Color4.Transparent,
                        },
                        modsFlow = new FillFlowContainer
                        {
                            RelativeSizeAxes = Axes.X,
                            AutoSizeAxes = Axes.Y,
                            Margin = new MarginPadding { Bottom = 6f, Top = 6f + spacing },
                            Padding = new MarginPadding { Horizontal = 16f },
                            Spacing = new Vector2(2f, -4f),
                        },
                    };
                }
            }

            public partial class TotalScoreRankPanel : CompositeDrawable
            {
                private Box rankBackground = null!;
                private Container<DrawableRank> rankContainer = null!;
                private OsuSpriteText totalScore = null!;

                [Resolved]
                private ScoreManager scoreManager { get; set; } = null!;

                public ScoreInfo Score
                {
                    set
                    {
                        ScoreRank displayRank = value.GetDisplayRank();
                        rankBackground.Colour = ColourInfo.GradientVertical(
                            OsuColour.ForRank(displayRank).Opacity(0f),
                            OsuColour.ForRank(displayRank).Opacity(0.5f));
                        rankContainer.Child = new DrawableRank(displayRank);
                        totalScore.Current = scoreManager.GetBindableTotalScoreString(value);
                    }
                }

                [BackgroundDependencyLoader]
                private void load()
                {
                    RelativeSizeAxes = Axes.X;
                    AutoSizeAxes = Axes.Y;
                    CornerRadius = corner_radius;
                    Masking = true;

                    EdgeEffect = new EdgeEffectParameters
                    {
                        Type = EdgeEffectType.Shadow,
                        Colour = Color4.Black.Opacity(0.25f),
                        Radius = 4f,
                    };

                    InternalChildren = new Drawable[]
                    {
                        new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = Color4Extensions.FromHex("#353535"),
                        },
                        rankBackground = new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                        },
                        rankContainer = new Container<DrawableRank>
                        {
                            Anchor = Anchor.BottomCentre,
                            Origin = Anchor.BottomCentre,
                            Size = new Vector2(25f, 14f),
                            Margin = new MarginPadding { Bottom = 5f },
                        },
                        totalScore = new OsuSpriteText
                        {
                            Anchor = Anchor.BottomCentre,
                            Origin = Anchor.BottomCentre,
                            Margin = new MarginPadding { Bottom = 25f, Top = 10f + spacing },
                            Font = OsuFont.Style.Subtitle.With(weight: FontWeight.Light, fixedWidth: true),
                            Spacing = new Vector2(-1.5f),
                            UseFullGlyphHeight = false,
                        },
                    };
                }
            }
        }
    }
}

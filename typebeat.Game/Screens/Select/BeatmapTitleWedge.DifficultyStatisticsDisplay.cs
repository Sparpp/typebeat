// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Localisation;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Select
{
    public partial class BeatmapTitleWedge
    {
        public partial class DifficultyStatisticsDisplay : CompositeDrawable
        {
            private readonly FillFlowContainer<StatisticDifficulty> statisticsFlow;

            private IReadOnlyList<StatisticDifficulty.Data> statistics = Array.Empty<StatisticDifficulty.Data>();

            public IReadOnlyList<StatisticDifficulty.Data> Statistics
            {
                get => statistics;
                set
                {
                    statistics = value;

                    if (IsLoaded)
                        updateStatistics();
                }
            }

            private Color4 accentColour;

            public Color4 AccentColour
            {
                get => accentColour;
                set
                {
                    if (accentColour == value)
                        return;

                    accentColour = value;

                    foreach (var statistic in statisticsFlow)
                        statistic.AccentColour = value;
                }
            }

            /// <param name="autoSize">Whether this is as wide as its statistics in a line. Otherwise, given less width than that line
            /// takes, its statistics wrap onto further lines.</param>
            public DifficultyStatisticsDisplay(bool autoSize = false)
            {
                if (autoSize)
                    AutoSizeAxes = Axes.Both;
                else
                    AutoSizeAxes = Axes.Y;

                InternalChild = statisticsFlow = new FillFlowContainer<StatisticDifficulty>
                {
                    RelativeSizeAxes = autoSize ? Axes.None : Axes.X,
                    AutoSizeAxes = autoSize ? Axes.Both : Axes.Y,
                    Spacing = new Vector2(8f, 4f),
                    Direction = autoSize ? FillDirection.Horizontal : FillDirection.Full,
                    AlwaysPresent = true,
                };
            }

            [Resolved]
            private LocalisationManager localisations { get; set; } = null!;

            private IBindable<LocalisationParameters>? localisationParameters;

            protected override void LoadComplete()
            {
                base.LoadComplete();

                localisationParameters = localisations.CurrentParameters.GetBoundCopy();
                localisationParameters.BindValueChanged(_ => updateStatisticsSizing());

                updateStatistics();
            }

            private void updateStatisticsSizing() => SchedulerAfterChildren.AddOnce(() =>
            {
                if (statisticsFlow.Count == 0)
                    return;

                float statisticWidth = Math.Max(65, statisticsFlow.Max(s => s.LabelWidth));

                foreach (var statistic in statisticsFlow)
                {
                    statistic.Width = statisticWidth;
                    // Slow fade hides fill flow layout weirdness.
                    statistic.FadeIn(200, Easing.InQuint);
                }
            });

            private void updateStatistics() => Scheduler.AddOnce(() =>
            {
                if (statisticsFlow.Select(s => s.Value.Label)
                                  .SequenceEqual(statistics.Select(s => s.Label)))
                {
                    for (int i = 0; i < statistics.Count; i++)
                        statisticsFlow[i].Value = statistics[i];
                }
                else
                {
                    statisticsFlow.ChildrenEnumerable = statistics.Select(d => new StatisticDifficulty
                    {
                        Alpha = 0,
                        AccentColour = accentColour,
                        Value = d
                    });
                    updateStatisticsSizing();
                }
            });
        }
    }
}

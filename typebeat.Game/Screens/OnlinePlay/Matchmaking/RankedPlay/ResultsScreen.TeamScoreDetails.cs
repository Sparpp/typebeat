// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Scoring;
using osuTK;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay
{
    public partial class ResultsScreen
    {
        /// <summary>
        /// The scores of both players of a team, whose total is shown below.
        /// </summary>
        public partial class TeamScoreDetails(ScoreInfo[] scores, RankedPlayColourScheme colours) : CompositeDrawable
        {
            [BackgroundDependencyLoader]
            private void load()
            {
                InternalChild = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(45),
                    Children = scores.Select(createRow).ToArray(),
                };
            }

            private Drawable createRow(ScoreInfo score) => new Container
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Children =
                [
                    new Container
                    {
                        Width = 95,
                        RelativeSizeAxes = Axes.Y,
                        Child = new ScoreRankDisplay(score)
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            Scale = new Vector2(0.5f),
                        },
                    },
                    new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Padding = new MarginPadding { Left = 105 },
                        Direction = FillDirection.Vertical,
                        Spacing = new Vector2(5),
                        Children =
                        [
                            new TruncatingSpriteText
                            {
                                RelativeSizeAxes = Axes.X,
                                Text = score.User.Username,
                                Font = OsuFont.GetFont(size: 22, weight: FontWeight.SemiBold),
                                Colour = colours.Primary,
                            },
                            new OsuSpriteText
                            {
                                Text = score.TotalScore.ToLocalisableString(@"N0"),
                                Font = OsuFont.GetFont(size: 34, weight: FontWeight.SemiBold),
                                UseFullGlyphHeight = false,
                            },
                            new FillFlowContainer
                            {
                                AutoSizeAxes = Axes.Both,
                                Direction = FillDirection.Horizontal,
                                Spacing = new Vector2(15),
                                Children =
                                [
                                    new OsuSpriteText
                                    {
                                        Text = score.DisplayAccuracy,
                                        Font = OsuFont.GetFont(size: 20),
                                    },
                                    new OsuSpriteText
                                    {
                                        Text = $"{score.MaxCombo}x",
                                        Font = OsuFont.GetFont(size: 20),
                                    },
                                ]
                            },
                        ]
                    },
                ]
            };
        }
    }
}

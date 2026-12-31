// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Components;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay
{
    public partial class EndedScreen
    {
        /// <summary>
        /// A player's wins and losses. They start without this match, which <see cref="CountResult"/> adds.
        /// </summary>
        /// <param name="user">The player, with a record that has this match already.</param>
        /// <param name="colours">The colours of the player's side.</param>
        /// <param name="won">Whether this match counts as a win or a loss, null if as neither.</param>
        public partial class PlayerRecord(APIUser user, RankedPlayColourScheme colours, bool? won) : CompositeDrawable
        {
            public const float HEIGHT = 44;

            private readonly int wins = user.VersusStatistics?.Wins ?? 0;
            private readonly int losses = user.VersusStatistics?.Losses ?? 0;

            private RankedPlayScoreCounter winCounter = null!;
            private RankedPlayScoreCounter lossCounter = null!;
            private Drawable winChange = null!;
            private Drawable lossChange = null!;

            [BackgroundDependencyLoader]
            private void load(OsuColour osuColours)
            {
                RelativeSizeAxes = Axes.X;
                Height = HEIGHT;
                Shear = OsuGame.SHEAR;
                Masking = true;
                CornerRadius = 8;

                InternalChildren =
                [
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Color4.Black,
                        Alpha = 0.5f,
                    },
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Padding = new MarginPadding { Horizontal = 15 },
                        Shear = -OsuGame.SHEAR,
                        Children =
                        [
                            new TruncatingSpriteText
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                MaxWidth = 210,
                                Text = user.Username,
                                Font = OsuFont.Style.Heading1,
                                Colour = colours.Primary,
                            },
                            new FillFlowContainer
                            {
                                Anchor = Anchor.CentreRight,
                                Origin = Anchor.CentreRight,
                                AutoSizeAxes = Axes.Both,
                                Direction = FillDirection.Horizontal,
                                Children =
                                [
                                    createCount(RankedPlayStrings.Won, won == true ? wins - 1 : wins, osuColours.Green1, out winCounter, out winChange),
                                    createCount(RankedPlayStrings.Lost, won == false ? losses - 1 : losses, osuColours.Red1, out lossCounter, out lossChange),
                                ]
                            },
                        ]
                    },
                ];
            }

            private static Drawable createCount(LocalisableString label, int count, Color4 changeColour, out RankedPlayScoreCounter counter, out Drawable change) => new Container
            {
                Size = new Vector2(125, HEIGHT),
                Child = new FillFlowContainer
                {
                    Anchor = Anchor.CentreRight,
                    Origin = Anchor.CentreRight,
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(5),
                    Children =
                    [
                        counter = new RankedPlayScoreCounter
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Font = OsuFont.Style.Heading1,
                            Value = Math.Max(0, count),
                        },
                        new OsuSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Text = label,
                            Font = OsuFont.Style.Heading1.With(weight: FontWeight.Regular),
                        },
                        change = new OsuSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Text = "+1",
                            Font = OsuFont.Style.Caption1,
                            Colour = changeColour,
                            Alpha = 0,
                            AlwaysPresent = true,
                        },
                    ]
                }
            };

            public void CountResult()
            {
                winCounter.Value = wins;
                lossCounter.Value = losses;

                if (won != null)
                    (won.Value ? winChange : lossChange).FadeIn(250, Easing.OutQuad);
            }
        }
    }
}

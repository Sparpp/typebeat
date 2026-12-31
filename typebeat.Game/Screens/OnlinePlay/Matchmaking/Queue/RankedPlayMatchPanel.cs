// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Multiplayer.MatchTypes.RankedPlay;
using typebeat.Game.Overlays;
using typebeat.Game.Users;
using typebeat.Game.Users.Drawables;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.Queue
{
    public partial class RankedPlayMatchPanel : CompositeDrawable
    {
        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        [Resolved]
        private OsuColour colours { get; set; } = null!;

        [Resolved]
        private UserLookupCache userLookupCache { get; set; } = null!;

        private readonly RankedPlayRoomState state;

        private Drawable leftResultLight = null!;
        private Drawable rightResultLight = null!;
        private OsuSpriteText leftLifeText = null!;
        private OsuSpriteText rightLifeText = null!;

        public RankedPlayMatchPanel(RankedPlayRoomState state)
        {
            this.state = state;

            Width = 280;
            AutoSizeAxes = Axes.Y;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            Masking = true;
            CornerRadius = 10;
            BorderThickness = 2;
            BorderColour = colours.YellowDarker;

            (int UserId, RankedPlayUserInfo Info)[] users = state.Users.Select(kvp => (kvp.Key, kvp.Value)).ToArray();
            APIUser?[] leftUsers = userLookupCache.GetUsersAsync(state.GetPlayers(users[0].UserId)).GetResultSafely();
            APIUser?[] rightUsers = userLookupCache.GetUsersAsync(state.GetPlayers(users[1].UserId)).GetResultSafely();

            FillFlowContainer userLeft;
            FillFlowContainer userRight;

            InternalChildren = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = colourProvider.Background4
                },
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Children = new Drawable[]
                    {
                        new BufferedContainer
                        {
                            Name = "Middle part",
                            RelativeSizeAxes = Axes.X,
                            AutoSizeAxes = Axes.Y,
                            BackgroundColour = colourProvider.Background4.Opacity(0),
                            Children = new[]
                            {
                                new Container
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Height = 0.5f,
                                    Masking = true,
                                    Colour = ColourInfo.GradientHorizontal(Color4.White.Opacity(0.7f), colourProvider.Background4.Opacity(0)),
                                    Child = new CoverBackground
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Model = leftUsers[0]
                                    }
                                },
                                new Container
                                {
                                    Anchor = Anchor.BottomCentre,
                                    Origin = Anchor.BottomCentre,
                                    RelativeSizeAxes = Axes.Both,
                                    Height = 0.5f,
                                    Masking = true,
                                    Colour = ColourInfo.GradientHorizontal(colourProvider.Background4.Opacity(0), Color4.White.Opacity(0.7f)),
                                    Child = new CoverBackground
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Model = rightUsers[0]
                                    }
                                },
                                leftResultLight = new Container
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    RelativeSizeAxes = Axes.X,
                                    Size = new Vector2(0.4f, 3),
                                    Child = new Box
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Colour = ColourInfo.GradientHorizontal(Color4.White, Color4.White.Opacity(0))
                                    }
                                },
                                rightResultLight = new Container
                                {
                                    Anchor = Anchor.CentreRight,
                                    Origin = Anchor.CentreRight,
                                    RelativeSizeAxes = Axes.X,
                                    Size = new Vector2(0.4f, 3),
                                    Child = new Box
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Colour = ColourInfo.GradientHorizontal(Color4.White.Opacity(0), Color4.White)
                                    },
                                },
                                new OsuSpriteText
                                {
                                    Anchor = Anchor.Centre,
                                    Origin = Anchor.Centre,
                                    Text = "vs",
                                    Font = OsuFont.GetFont(size: 50, weight: FontWeight.Bold),
                                    UseFullGlyphHeight = false,
                                    Colour = colourProvider.Light3,
                                },
                                new FillFlowContainer
                                {
                                    RelativeSizeAxes = Axes.X,
                                    AutoSizeAxes = Axes.Y,
                                    Direction = FillDirection.Vertical,
                                    Children = new Drawable[]
                                    {
                                        userLeft = new FillFlowContainer
                                        {
                                            RelativeSizeAxes = Axes.X,
                                            AutoSizeAxes = Axes.Y,
                                            Direction = FillDirection.Horizontal,
                                            Colour = Color4.White.Opacity(0.4f),
                                            Padding = new MarginPadding(5),
                                            Spacing = new Vector2(5),
                                            ChildrenEnumerable = leftUsers.SelectMany(u => createUser(u, Anchor.CentreLeft)),
                                        },
                                        userRight = new FillFlowContainer
                                        {
                                            RelativeSizeAxes = Axes.X,
                                            AutoSizeAxes = Axes.Y,
                                            Direction = FillDirection.Horizontal,
                                            Colour = Color4.White.Opacity(0.4f),
                                            Padding = new MarginPadding(5),
                                            Spacing = new Vector2(5),
                                            ChildrenEnumerable = rightUsers.SelectMany(u => createUser(u, Anchor.CentreRight)),
                                        }
                                    }
                                }
                            }
                        },
                        new Container
                        {
                            Name = "Bottom part",
                            RelativeSizeAxes = Axes.X,
                            AutoSizeAxes = Axes.Y,
                            Children = new Drawable[]
                            {
                                new Box
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Colour = colourProvider.Background5
                                },
                                new Container
                                {
                                    RelativeSizeAxes = Axes.X,
                                    AutoSizeAxes = Axes.Y,
                                    Padding = new MarginPadding(5),
                                    Child = new FillFlowContainer
                                    {
                                        RelativeSizeAxes = Axes.X,
                                        AutoSizeAxes = Axes.Y,
                                        Direction = FillDirection.Vertical,
                                        Spacing = new Vector2(5),
                                        Children = new Drawable[]
                                        {
                                            new Container
                                            {
                                                RelativeSizeAxes = Axes.X,
                                                AutoSizeAxes = Axes.Y,
                                                Children = new Drawable[]
                                                {
                                                    new IconWithTooltip
                                                    {
                                                        Anchor = Anchor.Centre,
                                                        Origin = Anchor.Centre,
                                                        Size = new Vector2(12),
                                                        Icon = FontAwesome.Solid.Heart,
                                                        Colour = Color4.Red,
                                                        TooltipText = RankedPlayLobbyStrings.RemainingLife
                                                    },
                                                    leftLifeText = new OsuSpriteText
                                                    {
                                                        Anchor = Anchor.Centre,
                                                        Origin = Anchor.CentreRight,
                                                        X = -15,
                                                        Colour = colourProvider.Foreground1,
                                                        Text = users[0].Info.Life.ToString("N0"),
                                                        UseFullGlyphHeight = false,
                                                    },
                                                    rightLifeText = new OsuSpriteText
                                                    {
                                                        Anchor = Anchor.Centre,
                                                        Origin = Anchor.CentreLeft,
                                                        X = 15,
                                                        Colour = colourProvider.Foreground1,
                                                        Text = users[1].Info.Life.ToString("N0"),
                                                        UseFullGlyphHeight = false,
                                                    }
                                                },
                                            },
                                            new Container
                                            {
                                                RelativeSizeAxes = Axes.X,
                                                AutoSizeAxes = Axes.Y,
                                                Children = new Drawable[]
                                                {
                                                    new IconWithTooltip
                                                    {
                                                        Anchor = Anchor.Centre,
                                                        Origin = Anchor.Centre,
                                                        Size = new Vector2(10),
                                                        Colour = colourProvider.Foreground1,
                                                        Icon = FontAwesome.Solid.Trophy,
                                                        TooltipText = RankedPlayLobbyStrings.RoundsWon,
                                                    },
                                                    new OsuSpriteText
                                                    {
                                                        Anchor = Anchor.Centre,
                                                        Origin = Anchor.CentreRight,
                                                        X = -15,
                                                        Colour = colourProvider.Foreground1,
                                                        Text = users[0].Info.RoundsWon.ToString(),
                                                        UseFullGlyphHeight = false,
                                                    },
                                                    new OsuSpriteText
                                                    {
                                                        Anchor = Anchor.Centre,
                                                        Origin = Anchor.CentreLeft,
                                                        X = 15,
                                                        Colour = colourProvider.Foreground1,
                                                        Text = users[1].Info.RoundsWon.ToString(),
                                                        UseFullGlyphHeight = false,
                                                    }
                                                },
                                            }
                                        }
                                    }
                                },
                                new BufferedContainer(cachedFrameBuffer: true)
                                {
                                    Name = "Status pill",
                                    Anchor = Anchor.BottomLeft,
                                    Origin = Anchor.BottomLeft,
                                    AutoSizeAxes = Axes.Both,
                                    Masking = true,
                                    CornerRadius = 10,
                                    CornerExponent = 6,
                                    Padding = new MarginPadding { Left = 10, Bottom = 10 },
                                    Margin = new MarginPadding { Left = -10, Bottom = -10 },
                                    Children = new Drawable[]
                                    {
                                        new Box
                                        {
                                            RelativeSizeAxes = Axes.Both,
                                            Colour = colours.YellowDarker
                                        },
                                        new OsuSpriteText
                                        {
                                            Anchor = Anchor.Centre,
                                            Origin = Anchor.Centre,
                                            Margin = new MarginPadding { Horizontal = 8, Vertical = 5 },
                                            Colour = colourProvider.Background5,
                                            Text = RankedPlayLobbyStrings.Completed,
                                            Font = OsuFont.GetFont(size: 12, weight: FontWeight.SemiBold),
                                            UseFullGlyphHeight = false,
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            };

            // Not told from the life left, as a match can be forfeited.
            if (state.WinningUserId == null)
            {
                leftResultLight.Colour = colours.Yellow;
                rightResultLight.Colour = colours.Yellow;
            }
            else if (state.WinningUserId == users[0].UserId)
            {
                leftResultLight.Colour = colours.Green;
                rightResultLight.Colour = colours.Red;

                leftLifeText.Colour = userLeft.Colour = Color4.White;
                leftLifeText.Font = OsuFont.GetFont(weight: FontWeight.SemiBold);
            }
            else
            {
                leftResultLight.Colour = colours.Red;
                rightResultLight.Colour = colours.Green;

                rightLifeText.Colour = userRight.Colour = Color4.White;
                rightLifeText.Font = OsuFont.GetFont(weight: FontWeight.SemiBold);
            }
        }

        private IEnumerable<Drawable> createUser(APIUser? user, Anchor anchor)
        {
            yield return new CircularContainer
            {
                Anchor = anchor,
                Origin = anchor,
                Size = new Vector2(25),
                Masking = true,
                Child = new UpdateableAvatar(user)
                {
                    RelativeSizeAxes = Axes.Both
                }
            };

            yield return new TruncatingSpriteText
            {
                Anchor = anchor,
                Origin = anchor,
                // Room for two names on a line.
                MaxWidth = state.Teams.Count > 0 ? 65 : float.PositiveInfinity,
                Text = user?.Username ?? "Unknown",
                Font = OsuFont.GetFont(weight: FontWeight.SemiBold),
                UseFullGlyphHeight = false,
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            this.FadeInFromZero(750, Easing.OutQuint);
        }

        private partial class IconWithTooltip : SpriteIcon, IHasTooltip
        {
            public LocalisableString TooltipText { get; set; }
        }
    }
}

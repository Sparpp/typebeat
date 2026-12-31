// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osuTK;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.Match;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.Queue
{
    /// <summary>
    /// The player in the middle of the queue, with the others of their room and its free places beside them.
    /// </summary>
    public partial class RoomPlaces : FillFlowContainer
    {
        private int?[] shown = [];

        public RoomPlaces()
        {
            AutoSizeAxes = Axes.Both;
            Direction = FillDirection.Horizontal;
            Spacing = new Vector2(40, 0);
        }

        /// <param name="localUser">The player.</param>
        /// <param name="teammates">The players next to them.</param>
        /// <param name="rivals">The players opposite them.</param>
        /// <param name="teamSize">How many places each team has, taken or free.</param>
        public void SetPlayers(APIUser localUser, IReadOnlyList<APIUser?> teammates, IReadOnlyList<APIUser?> rivals, int teamSize)
        {
            APIUser?[] ownTeam = [..free(teamSize - 1 - teammates.Count), ..teammates, localUser];
            APIUser?[] otherTeam = [..rivals, ..free(teamSize - rivals.Count)];
            int?[] ids = [..ownTeam.Select(u => u?.Id), ..otherTeam.Select(u => u?.Id)];

            if (ids.SequenceEqual(shown))
                return;

            shown = ids;
            ChildrenEnumerable = new[] { ownTeam, otherTeam }.Where(t => t.Length > 0).Select(t => new FillFlowContainer
            {
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(5, 0),
                ChildrenEnumerable = t.Select(user => new Place(user, user == localUser, ids.Length > 1)),
            });

            static IEnumerable<APIUser?> free(int count) => Enumerable.Repeat<APIUser?>(null, int.Max(0, count));
        }

        private partial class Place : FillFlowContainer
        {
            private readonly APIUser? user;
            private readonly bool isOwnUser;
            private readonly bool showName;

            public Place(APIUser? user, bool isOwnUser, bool showName)
            {
                this.user = user;
                this.isOwnUser = isOwnUser;
                this.showName = showName;

                // The same for every place, so that names do not push the avatars around.
                Width = 100;
                AutoSizeAxes = Axes.Y;
                Direction = FillDirection.Vertical;
                Spacing = new Vector2(0, 10);
            }

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                Child = new Container
                {
                    Anchor = Anchor.TopCentre,
                    Origin = Anchor.TopCentre,
                    Size = MatchmakingAvatar.SIZE * 3,
                    Child = user != null
                        ? new MatchmakingAvatar(user, isOwnUser) { Scale = new Vector2(3) }
                        : new CircularContainer
                        {
                            RelativeSizeAxes = Axes.Both,
                            Masking = true,
                            BorderThickness = 3,
                            BorderColour = colourProvider.Light4,
                            Children = new Drawable[]
                            {
                                new Box
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Colour = colourProvider.Background5,
                                },
                                new SpriteIcon
                                {
                                    Anchor = Anchor.Centre,
                                    Origin = Anchor.Centre,
                                    Size = new Vector2(24),
                                    Icon = FontAwesome.Solid.UserPlus,
                                    Colour = colourProvider.Light4,
                                },
                            }
                        }
                };

                if (showName)
                {
                    Add(new TruncatingSpriteText
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        MaxWidth = Width,
                        Text = user?.Username ?? RankedPlayLobbyStrings.FreePlace,
                        Font = OsuFont.Style.Heading2,
                    });
                }
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();
                this.FadeInFromZero(300, Easing.OutQuint);
            }
        }
    }
}

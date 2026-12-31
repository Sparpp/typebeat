// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osu.Framework.Utils;
using typebeat.Game.Extensions;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Backgrounds;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Online;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Multiplayer.MatchTypes.RankedPlay;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Users.Drawables;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Components
{
    public partial class RankedPlayUserDisplay : CompositeDrawable
    {
        public readonly BindableInt Health = new BindableInt
        {
            MaxValue = 1_000_000,
            MinValue = 0,
            Value = 1_000_000,
        };

        public HealthBar HealthDisplay { get; private set; } = null!;

        private readonly APIUser[] users;
        private readonly Anchor contentAnchor;
        private readonly RankedPlayColourScheme colourScheme;

        private OsuSpriteText nameText = null!;
        private FillFlowContainer? teamStates;
        private readonly Dictionary<int, BufferedContainer> grayScaleContainers = [];
        private readonly Dictionary<int, OsuSpriteText> userStates = [];
        private OsuSpriteText damageMultiplierText = null!;
        private OsuSpriteText lastStandText = null!;

        [Resolved]
        private MultiplayerClient client { get; set; } = null!;

        [Resolved]
        private RankedPlayCornerPiece? cornerPiece { get; set; }

        /// <param name="users">The players of one side, who share its health. Up to two.</param>
        /// <param name="contentAnchor">The corner of the screen this is in.</param>
        /// <param name="colourScheme">The colours of the side.</param>
        public RankedPlayUserDisplay(APIUser[] users, Anchor contentAnchor, RankedPlayColourScheme colourScheme)
        {
            this.users = users;
            this.contentAnchor = contentAnchor;
            this.colourScheme = colourScheme;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            var shear = contentAnchor == Anchor.TopLeft || contentAnchor == Anchor.BottomRight
                ? -OsuGame.SHEAR
                : OsuGame.SHEAR;

            var damageMultiplierAnchor = (contentAnchor & Anchor.x0) != 0
                ? Anchor.CentreRight
                : Anchor.CentreLeft;

            var lastStandAnchor = (contentAnchor & Anchor.x0) != 0
                ? Anchor.CentreLeft
                : Anchor.CentreRight;

            const float avatar_size = 72;

            var userStateAnchor = (contentAnchor & Anchor.x0) != 0
                ? Anchor.CentreLeft
                : Anchor.CentreRight;

            foreach (var user in users)
            {
                userStates[user.Id] = new OsuSpriteText
                {
                    Anchor = userStateAnchor,
                    Origin = userStateAnchor,
                    Font = OsuFont.Torus.With(size: 12, weight: FontWeight.SemiBold),
                };
            }

            InternalChildren =
            [
                new Container
                {
                    Size = new Vector2(avatar_size),
                    Anchor = contentAnchor,
                    Origin = contentAnchor,
                    // Two players overlap in the space of one, the first in front.
                    Children = users.Length == 1
                        ? [createAvatar(users[0], avatar_size, Anchor.Centre)]
                        : [createAvatar(users[1], 48, Anchor.BottomRight), createAvatar(users[0], 48, Anchor.TopLeft)],
                },
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = (contentAnchor & Anchor.x0) != 0 ? new MarginPadding { Left = avatar_size } : new MarginPadding { Right = avatar_size },
                    Direction = FillDirection.Vertical,
                    Children =
                    [
                        new Container
                        {
                            Anchor = contentAnchor,
                            Origin = contentAnchor,
                            RelativeSizeAxes = Axes.X,
                            Height = 16,
                            Padding = new MarginPadding { Horizontal = 4, Vertical = 6 },
                            Children =
                            [
                                damageMultiplierText = new OsuSpriteText
                                {
                                    Anchor = damageMultiplierAnchor,
                                    Origin = damageMultiplierAnchor,
                                    Font = OsuFont.GetFont(size: 12, weight: FontWeight.SemiBold),
                                    UseFullGlyphHeight = false,
                                },
                                lastStandText = new OsuSpriteText
                                {
                                    // Its usual place is taken by the states of two players.
                                    Anchor = users.Length == 1 ? lastStandAnchor : damageMultiplierAnchor,
                                    Origin = users.Length == 1 ? lastStandAnchor : damageMultiplierAnchor,
                                    Text = RankedPlayStrings.LastStand,
                                    Font = OsuFont.GetFont(size: 12, weight: FontWeight.SemiBold),
                                    Alpha = 0,
                                },
                                ..users.Length == 1
                                    ? Array.Empty<Drawable>()
                                    :
                                    [
                                        teamStates = new FillFlowContainer
                                        {
                                            Anchor = lastStandAnchor,
                                            Origin = lastStandAnchor,
                                            AutoSizeAxes = Axes.Both,
                                            Direction = FillDirection.Horizontal,
                                            Spacing = new Vector2(8, 0),
                                            Children = users.Select(user => userStates[user.Id]).ToArray(),
                                        }
                                    ],
                            ]
                        },
                        HealthDisplay = new HealthBar(colourScheme, (contentAnchor & Anchor.x0) != 0, shear)
                        {
                            Health = { BindTarget = Health },
                            RelativeSizeAxes = Axes.X,
                            Height = 22,
                            Anchor = contentAnchor,
                            Origin = contentAnchor,
                        },
                        new FillFlowContainer
                        {
                            Name = "Username/beatmap state container",
                            AutoSizeAxes = Axes.Both,
                            Anchor = contentAnchor,
                            Origin = contentAnchor,
                            Direction = FillDirection.Horizontal,
                            Padding = new MarginPadding { Horizontal = 4, Vertical = 6 },
                            Spacing = new Vector2(5, 0),
                            Children =
                            [
                                nameText = new OsuSpriteText
                                {
                                    Name = "Username",
                                    Text = users.Length == 1 ? users[0].Username : RankedPlayStrings.Teammates(users[0].Username, users[1].Username),
                                    Anchor = contentAnchor,
                                    Origin = contentAnchor,
                                    Font = OsuFont.GetFont(size: 24, weight: FontWeight.SemiBold),
                                    UseFullGlyphHeight = false,
                                },
                                ..users.Length == 1 ? new Drawable[] { userStates[users[0].Id] } : [],
                            ],
                        },
                    ]
                }
            ];
        }

        private Drawable createAvatar(APIUser user, float size, Anchor anchor)
        {
            BufferedContainer grayScaleContainer;

            var avatar = new CircularContainer
            {
                Name = "Avatar",
                Size = new Vector2(size),
                Masking = true,
                BorderThickness = users.Length == 1 ? 0 : 2,
                BorderColour = colourScheme.Surface,
                Anchor = anchor,
                Origin = anchor,
                Children =
                [
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = colourScheme.Surface,
                        Alpha = 0.5f,
                    },
                    grayScaleContainer = new BufferedContainer(cachedFrameBuffer: false, pixelSnapping: true)
                    {
                        RelativeSizeAxes = Axes.Both,
                        Child = new UpdateableAvatar(user)
                        {
                            RelativeSizeAxes = Axes.Both,
                        }
                    }
                ]
            };

            grayScaleContainers[user.Id] = grayScaleContainer;
            return avatar;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            Health.BindValueChanged(e =>
            {
                updateAvatars();
                cornerPiece?.OnHealthChanged(e.NewValue);

                if (e.NewValue == 1)
                    lastStandText.FadeIn(100).Delay(3000).FadeOut(400);
            });

            client.RoomUpdated += onRoomUpdated;
            onRoomUpdated();
        }

        protected override void Update()
        {
            base.Update();

            if (teamStates == null)
                return;

            // The states of two players can take up the space of the damage.
            damageMultiplierText.Alpha = lastStandText.Alpha > 0 || teamStates.DrawWidth + damageMultiplierText.DrawWidth > teamStates.Parent!.ChildSize.X ? 0 : 1;

            // Two long names get smaller until both fit.
            nameText.Scale = new Vector2(Math.Min(1, teamStates.Parent!.ChildSize.X / nameText.DrawWidth));
        }

        private void updateAvatars()
        {
            foreach (var (userId, container) in grayScaleContainers)
            {
                container.GrayscaleTo(Health.Value <= 0 || isAway(userId) ? 1 : 0, 300);
                container.FadeColour(isAway(userId) ? Color4.Gray : Color4.White, 300);
            }
        }

        private bool isAway(int userId) => (client.Room?.MatchState as RankedPlayRoomState)?.DisconnectedUsers.Contains(userId) == true;

        private void onRoomUpdated()
        {
            foreach (var user in users)
                updateUserState(user, userStates[user.Id]);

            updateAvatars();
            updateDamageMultiplier();
        }

        private void updateUserState(APIUser user, OsuSpriteText userState)
        {
            BeatmapAvailability? availability = client.Room?.Users.SingleOrDefault(u => u.UserID == user.Id)?.BeatmapAvailability;

            LocalisableString? text = null;

            if (isAway(user.Id))
                text = RankedPlayStrings.Away;
            else
            {
                switch (availability?.State)
                {
                    case DownloadState.NotDownloaded:
                        text = RankedPlayStrings.MissingBeatmap;
                        break;

                    case DownloadState.Downloading:
                        double progress = Math.Clamp(availability.DownloadProgress ?? 0, 0, 1);
                        text = RankedPlayStrings.DownloadingBeatmap(progress.ToLocalisableString(@"P0"));
                        break;

                    case DownloadState.Importing:
                        text = RankedPlayStrings.ImportingBeatmap;
                        break;
                }
            }

            if (text != null)
                userState.Text = users.Length == 1 ? text.Value : LocalisableString.Interpolate($"{user.Username}: {text.Value}");

            userState.FadeTo(text != null ? 1 : 0, 50);
        }

        private void updateDamageMultiplier()
        {
            if (client.Room?.MatchState is not RankedPlayRoomState roomState)
                return;

            if (!roomState.Users.TryGetValue(roomState.GetSide(users[0].Id), out var userInfo))
                return;

            double totalMultiplier = roomState.DamageMultiplier + userInfo.DamageMultiplier;
            damageMultiplierText.Text = RankedPlayStrings.DamageMultiplier(totalMultiplier.ToStandardFormattedString(maxDecimalDigits: 1));
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (client.IsNotNull())
                client.RoomUpdated -= onRoomUpdated;
        }

        public partial class HealthBar : CompositeDrawable
        {
            private readonly bool leftToRight;

            public readonly BindableInt Health = new BindableInt
            {
                MaxValue = 1_000_000,
                MinValue = 0,
                Value = 1_000_000,
            };

            private readonly BindableInt healthTextValue = new BindableInt();

            /// <summary>
            /// relative health threshold below which the health bar starts flashing red
            /// </summary>
            public float HealthFlashThreshold { get; set; } = 0.3f;

            private readonly ColourInfo healthBarColour;

            private readonly Container healthBar;
            private readonly Box healthBarBackground;
            private readonly Container damageIndicator;
            private readonly TrianglesV2 triangles;
            private readonly SpriteIcon heartIcon;
            private readonly OsuSpriteText healthText;

            /// <summary>
            /// Impact position for damage animation
            /// </summary>
            public Vector2 ScreenSpaceImpactPosition
            {
                get
                {
                    var rect = healthBar.ScreenSpaceDrawQuad.AABBFloat;

                    return leftToRight ? new Vector2(rect.Right, rect.Centre.Y) : new Vector2(rect.Left, rect.Centre.Y);
                }
            }

            public HealthBar(RankedPlayColourScheme colourScheme, bool leftToRight, Vector2 shear)
            {
                this.leftToRight = leftToRight;

                Shear = shear;

                Anchor contentAnchor = leftToRight ? Anchor.CentreLeft : Anchor.CentreRight;

                BufferedContainer content;

                InternalChildren =
                [
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = 3,
                        BorderThickness = 1f,
                        BorderColour = ColourInfo.GradientVertical(colourScheme.Surface, colourScheme.SurfaceBorder),
                        Child = new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = colourScheme.Surface,
                            Alpha = 0.8f,
                        }
                    },
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Padding = new MarginPadding { Horizontal = 2.2f, Vertical = 2 }, // slightly different ratio to account for shear
                        Children =
                        [
                            healthBar = new Container
                            {
                                RelativeSizeAxes = Axes.Both,
                                Masking = true,
                                CornerRadius = 2,
                                Anchor = contentAnchor,
                                Origin = contentAnchor,
                                Children =
                                [
                                    healthBarBackground = new Box
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Alpha = 0.8f,
                                        Colour = healthBarColour = leftToRight
                                            ? ColourInfo.GradientHorizontal(colourScheme.PrimaryDarker, colourScheme.Primary)
                                            : ColourInfo.GradientHorizontal(colourScheme.Primary, colourScheme.PrimaryDarker),
                                    },
                                    triangles = new TrianglesV2
                                    {
                                        RelativeSizeAxes = Axes.Y,
                                        Anchor = contentAnchor,
                                        Origin = contentAnchor,
                                        SpawnRatio = 0.5f,
                                        ScaleAdjust = 0.75f,
                                        Alpha = 0.1f,
                                        Blending = BlendingParameters.Additive,
                                        Colour = leftToRight
                                            ? ColourInfo.GradientHorizontal(Color4.Transparent, Color4.White)
                                            : ColourInfo.GradientHorizontal(Color4.White, Color4.Transparent),
                                    },
                                ],
                            },
                        ]
                    },
                    content = new BufferedContainer(pixelSnapping: true)
                    {
                        RelativeSizeAxes = Axes.Both,
                        Shear = -shear,
                        BackgroundColour = Color4.White.Opacity(0), // workaround for non-premultiplied alpha blending of white content on transparent background
                        Child = new FillFlowContainer
                        {
                            RelativeSizeAxes = Axes.Both,
                            Direction = FillDirection.Horizontal,
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            Spacing = new Vector2(3),
                            Padding = new MarginPadding { Horizontal = 10 },
                            Children =
                            [
                                new Container
                                {
                                    Size = new Vector2(10),
                                    Anchor = contentAnchor,
                                    Origin = contentAnchor,
                                    Child = heartIcon = new SpriteIcon
                                    {
                                        Icon = FontAwesome.Solid.Heart,
                                        RelativeSizeAxes = Axes.Both,
                                        Anchor = Anchor.Centre,
                                        Origin = Anchor.Centre,
                                    }
                                },
                                healthText = new OsuSpriteText
                                {
                                    Text = "1,000,000",
                                    Anchor = contentAnchor,
                                    Origin = contentAnchor,
                                    Font = OsuFont.GetFont(size: 14, weight: FontWeight.Medium, fixedWidth: true),
                                    Spacing = new Vector2(-1, 0),
                                    UseFullGlyphHeight = false,
                                    Padding = new MarginPadding { Top = 1 },
                                    Shadow = false,
                                }
                            ]
                        }
                    },
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Padding = new MarginPadding { Horizontal = 2.2f, Vertical = 2 }, // slightly different ratio to account for shear
                        Children =
                        [
                            damageIndicator = new Container
                            {
                                RelativeSizeAxes = Axes.Both,
                                RelativePositionAxes = Axes.X,
                                Anchor = contentAnchor,
                                Origin = contentAnchor,
                                Masking = true,
                                CornerRadius = 2,
                                Alpha = 0,
                                EdgeEffect = new EdgeEffectParameters
                                {
                                    Type = EdgeEffectType.Glow,
                                    Radius = 25,
                                    Colour = Color4Extensions.FromHex("FF171B").Opacity(0.5f),
                                    Roundness = 10,
                                    Hollow = true,
                                },
                                Children =
                                [
                                    new Box
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                    },
                                    content.CreateView().With(d =>
                                    {
                                        d.SynchronisedDrawQuad = true;
                                        d.Colour = Color4.Red;
                                    })
                                ],
                            },
                        ]
                    },
                ];
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                Health.BindValueChanged(onHealthChanged, true);

                healthTextValue.BindValueChanged(e => healthText.Text = FormattableString.Invariant($"{e.NewValue:N0}"), true);

                FinishTransforms(true);

                Scheduler.AddDelayed(flashHealth, 1000, true);
            }

#pragma warning disable CS0649 // Field is never assigned to, and will always have its default value
            private float normalizedHealth;
            private float normalizedHealthWithDamage;
#pragma warning restore CS0649 // Field is never assigned to, and will always have its default value

            private void onHealthChanged(ValueChangedEvent<int> e)
            {
                this.TransformBindableTo(healthTextValue, e.NewValue, 500, Easing.OutExpo);

                bool isHealthDecrease = e.NewValue < e.OldValue;

                if (isHealthDecrease)
                {
                    damageIndicator.FadeIn(50)
                                   .Then(delay: 1100)
                                   .FadeOut(200);

                    healthBarBackground.FadeColour(Color4.Red, 100)
                                       .Then()
                                       .FadeColour(healthBarColour, 1000);

                    this.TransformTo(nameof(normalizedHealthWithDamage), Health.NormalizedValue, 400, Easing.OutExpo)
                        .Then(500)
                        .TransformTo(nameof(normalizedHealth), Health.NormalizedValue, 800, Easing.OutExpo);
                }

                else
                {
                    this.TransformTo(nameof(normalizedHealthWithDamage), Health.NormalizedValue, 800, Easing.OutExpo)
                        .TransformTo(nameof(normalizedHealth), Health.NormalizedValue, 800, Easing.OutExpo);
                }
            }

            protected override void Update()
            {
                base.Update();

                triangles.Width = DrawWidth;
                healthBar.Width = normalizedHealth;

                damageIndicator.X = leftToRight ? normalizedHealthWithDamage : -normalizedHealthWithDamage;
                damageIndicator.Width = float.Clamp(normalizedHealth - normalizedHealthWithDamage, 0, 1);
            }

            private void flashHealth()
            {
                if (Health.NormalizedValue > HealthFlashThreshold)
                    return;

                var almostRed = Interpolation.ValueAt(0.75, healthBarColour, ColourInfo.SingleColour(Color4.Red), 0.0, 1.0);

                healthBarBackground.FadeColour(almostRed, 150)
                                   .Then()
                                   .FadeColour(healthBarColour, 800);

                heartIcon
                    .ScaleTo(0.8f, 150, Easing.Out)
                    .Then()
                    .ScaleTo(1f, 400, Easing.OutElasticHalf);
            }
        }
    }
}

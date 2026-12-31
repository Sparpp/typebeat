// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.RankedPlay;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Card;
using typebeat.Game.Users.Drawables;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Hand
{
    public partial class PlayerHandOfCards
    {
        public partial class PlayerHandCard : HandCard
        {
            private Action? playAction;

            public Action? PlayAction
            {
                get => playAction;
                set
                {
                    playAction = value;
                    PlayButton.Action = value;
                    updatePlayButtonVisibility();
                }
            }

            public required Action<PlayerHandCard> Clicked;

            public required Action<PlayerHandCard, Vector2> Dragged;

            public required IBindable<bool> AllowSelection;

            private readonly Drawable cardInputArea;
            private readonly Drawable fullInputArea;

            public readonly ShearedButton PlayButton;

            private readonly FillFlowContainer markFlow;

            public PlayerHandCard(RankedPlayCard card, bool flipped)
                : base(card, flipped)
            {
                AddRangeInternal(new Drawable[]
                {
                    markFlow = new FillFlowContainer
                    {
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(5),
                        // Over the cover, between the difficulty and the title.
                        Position = new Vector2(7, 22),
                    },
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Padding = new MarginPadding(-10)
                        {
                            // card moves upwards on hover which can produce jitter if the hitbox doesn't extend all the way to the bottom of the screen
                            Bottom = -50
                        },
                        Child = cardInputArea = new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                        },
                    },
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Padding = new MarginPadding { Top = -40 },
                        Child = fullInputArea = new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            Child = PlayButton = new ShearedButton
                            {
                                Name = "Play Button",
                                Anchor = Anchor.TopCentre,
                                Origin = Anchor.TopCentre,
                                Size = new Vector2(90, 30),
                                TextSize = 14,
                                LighterColour = Colour4.FromHex("87D8FA"),
                                DarkerColour = Colour4.FromHex("72D5FF")
                            }
                        }
                    }
                });
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                AddInternal(new HoverSounds());
            }

            protected override void OnStateChanged(ValueChangedEvent<RankedPlayCardState> state)
            {
                base.OnStateChanged(state);
                updatePlayButtonVisibility();
            }

            private void updatePlayButtonVisibility()
            {
                PlayButton.Alpha = PlayButton.Action != null && Selected ? 1 : 0;
            }

            private readonly Dictionary<int, PlayerMark> marks = new Dictionary<int, PlayerMark>();

            /// <summary>
            /// Shows which player of a team marked this card, without moving it.
            /// </summary>
            /// <param name="user">The player.</param>
            /// <param name="marked">Whether the card is marked.</param>
            /// <param name="settled">Whether the player has settled on it, rather than only selected it.</param>
            public void SetMark(APIUser user, bool marked, bool settled)
            {
                if (!marks.TryGetValue(user.Id, out var mark))
                {
                    if (!marked)
                        return;

                    markFlow.Add(marks[user.Id] = mark = new PlayerMark(user));
                }

                mark.Alpha = !marked ? 0 : settled ? 1 : 0.65f;
                mark.Check.Alpha = settled ? 1 : 0;
            }

            public partial class PlayerMark : CompositeDrawable
            {
                public readonly APIUser User;

                public readonly Drawable Check;

                public PlayerMark(APIUser user)
                {
                    User = user;
                    Size = new Vector2(28);

                    InternalChildren =
                    [
                        new CircularContainer
                        {
                            RelativeSizeAxes = Axes.Both,
                            Masking = true,
                            BorderThickness = 2,
                            BorderColour = Colour4.White,
                            Children =
                            [
                                new Box
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Colour = RankedPlayColourScheme.BLUE.Surface,
                                },
                                new UpdateableAvatar(user, isInteractive: false)
                                {
                                    RelativeSizeAxes = Axes.Both,
                                },
                            ]
                        },
                        Check = new CircularContainer
                        {
                            Size = new Vector2(14),
                            Anchor = Anchor.BottomRight,
                            Origin = Anchor.BottomRight,
                            Position = new Vector2(3),
                            Masking = true,
                            Children =
                            [
                                new Box
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Colour = Colour4.FromHex("3E9E3E"),
                                },
                                new SpriteIcon
                                {
                                    Anchor = Anchor.Centre,
                                    Origin = Anchor.Centre,
                                    Size = new Vector2(8),
                                    Icon = FontAwesome.Solid.Check,
                                },
                            ]
                        },
                    ];
                }
            }

            public override bool ReceivePositionalInputAt(Vector2 screenSpacePos)
            {
                if (PlayButton.Alpha > 0)
                    return fullInputArea.ReceivePositionalInputAt(screenSpacePos);

                // input events are handled for an area that's slightly larger than the actual card so the cursor always hovers a card when moving over a gap between two cards
                return cardInputArea.ReceivePositionalInputAt(screenSpacePos);
            }

            protected override bool OnHover(HoverEvent e)
            {
                CardHovered = true;

                return true;
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                CardHovered = false;
            }

            protected override bool OnMouseDown(MouseDownEvent e)
            {
                if (e.Button == MouseButton.Left && AllowSelection.Value)
                {
                    CardPressed = true;

                    return true;
                }

                return false;
            }

            protected override void OnMouseUp(MouseUpEvent e)
            {
                if (e.Button == MouseButton.Left)
                    CardPressed = false;
            }

            protected override bool OnClick(ClickEvent e)
            {
                if (!AllowSelection.Value)
                    return false;

                Clicked(this);

                return true;
            }

            public override bool AcceptsFocus => true;

            public override bool ChangeFocusOnClick => false;

            protected override void OnFocus(FocusEvent e)
            {
                base.OnFocus(e);

                CardHovered = true;
            }

            protected override void OnFocusLost(FocusLostEvent e)
            {
                base.OnFocusLost(e);

                CardHovered = false;
            }

            #region Drag/Drop

            private Vector2 dragOffset;

            protected override bool OnDragStart(DragStartEvent e)
            {
                dragOffset = DrawPosition + AnchorPosition - e.MouseDownPosition;

                CardDragged = true;

                return true;
            }

            protected override void OnDrag(DragEvent e)
            {
                DragPosition = e.MousePosition - AnchorPosition + dragOffset;

                Dragged(this, e.ScreenSpaceMousePosition);
            }

            protected override void OnDragEnd(DragEndEvent e)
            {
                base.OnDragEnd(e);

                CardDragged = false;
            }

            #endregion
        }
    }
}

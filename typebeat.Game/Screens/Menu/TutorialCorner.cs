// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// A faint yellow light in the bottom right corner of the main menu. A graduation cap comes out of the corner while the mouse is
    /// there, and a click opens the tutorial. A new player has the cap out from the start, and is told to click it until they have.
    /// </summary>
    public partial class TutorialCorner : VisibilityContainer
    {
        /// <summary>
        /// How far the light reaches along the edges of the screen.
        /// </summary>
        private const float size = 150;

        private const float cap_size = 46;

        /// <summary>
        /// Where the middle of the cap and its name is, from the corner, once they are out.
        /// </summary>
        private static readonly Vector2 cap_place = new Vector2(-46, -43);

        /// <summary>
        /// The same while they are put away, out of the screen.
        /// </summary>
        private static readonly Vector2 cap_away = new Vector2(56);

        /// <summary>
        /// Where the hint's arrow ends, from the corner.
        /// </summary>
        private static readonly Vector2 hint_place = new Vector2(-118, -74);

        /// <summary>
        /// The height of the screen from which on the hint is at its own size, as the menu's buttons are.
        /// </summary>
        private const float full_height = 768;

        /// <summary>
        /// How far the buttons reach from the middle of the screen, with a little space after them.
        /// </summary>
        private const float buttons_reach = MainMenuTile.WIDTH * 2.5f + 12;

        // How far it is turned meanwhile (degrees).
        private const float cap_turn = 30;

        private static readonly Color4 yellow = Color4Extensions.FromHex(@"ffd53d");

        public Action? Action { get; init; }

        private readonly Container light;
        private readonly Drawable cap;
        private readonly Container hintPlace;
        private readonly TutorialHint hint;

        private Bindable<bool> showHint = null!;

        private Sample? sampleHover;
        private Sample? sampleClick;

        public TutorialCorner()
        {
            Size = new Vector2(size);

            // The distance from the corner to the middle of the light's long side.
            float reach = size / MathF.Sqrt(2);

            Children = new Drawable[]
            {
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    Children = new[]
                    {
                        light = new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            Alpha = 0.4f,
                            // Turned for its lower side to go through the corner, which leaves a triangle of it on the screen.
                            Child = new Box
                            {
                                Anchor = Anchor.BottomRight,
                                Origin = Anchor.BottomCentre,
                                Size = new Vector2(reach * 2, reach),
                                Rotation = -45,
                                Colour = ColourInfo.GradientVertical(yellow.Opacity(0.05f), yellow.Opacity(0.55f)),
                                EdgeSmoothness = new Vector2(1),
                            },
                        },
                        cap = new FillFlowContainer
                        {
                            Anchor = Anchor.BottomRight,
                            Origin = Anchor.Centre,
                            AutoSizeAxes = Axes.Both,
                            Direction = FillDirection.Vertical,
                            Colour = yellow,
                            Position = cap_away,
                            Rotation = cap_turn,
                            Children = new Drawable[]
                            {
                                new SpriteIcon
                                {
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                    Size = new Vector2(cap_size),
                                    Icon = OsuIcon.GraduationCap,
                                },
                                new OsuSpriteText
                                {
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                    Text = "Tutorial",
                                    Font = OsuFont.GetFont(size: 16, weight: FontWeight.SemiBold),
                                },
                            },
                        },
                    },
                },
                hintPlace = new Container
                {
                    Anchor = Anchor.BottomRight,
                    Position = hint_place,
                    Alpha = 0,
                    Child = hint = new TutorialHint { Colour = yellow },
                },
            };
        }

        [BackgroundDependencyLoader]
        private void load(AudioManager audio, SessionStatics statics)
        {
            showHint = statics.GetBindable<bool>(Static.ShowTutorialHint);

            sampleHover = audio.Samples.Get(@"Menu/button-hover");
            sampleClick = audio.Samples.Get(@"UI/button-select");
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            showHint.BindValueChanged(show =>
            {
                hintPlace.FadeTo(show.NewValue ? 1 : 0, 300, Easing.OutQuint);
                updateCap();
            }, true);
        }

        protected override void Update()
        {
            base.Update();

            if (Parent == null)
                return;

            // As small as the buttons where they are smaller, and smaller still where it would reach over them.
            float buttonScale = Math.Min(Parent.DrawHeight / full_height, 1);
            float space = Parent.DrawWidth / 2 - buttons_reach * buttonScale + hint_place.X;

            hintPlace.Scale = new Vector2(Math.Clamp(space / (hint.OriginPosition.X * TutorialHint.GROWTH), 0.4f, buttonScale));
        }

        // The light only, not the rest of the square it is in, and what says to click.
        public override bool ReceivePositionalInputAt(Vector2 screenSpacePos)
        {
            if (showHint.Value && hint.ReceivePositionalInputAt(screenSpacePos))
                return true;

            if (!base.ReceivePositionalInputAt(screenSpacePos))
                return false;

            var fromCorner = DrawSize - ToLocalSpace(screenSpacePos);
            return fromCorner.X + fromCorner.Y <= size;
        }

        protected override bool OnHover(HoverEvent e)
        {
            sampleHover?.Play();

            light.FadeTo(1, 200, Easing.OutQuint);
            updateCap();
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            light.FadeTo(0.4f, 400, Easing.OutQuint);
            updateCap();
        }

        private bool capOut;

        /// <summary>
        /// Brings the cap out, or puts it away.
        /// </summary>
        private void updateCap()
        {
            if (capOut == (IsHovered || showHint.Value))
                return;

            capOut = !capOut;

            cap.MoveTo(capOut ? cap_place : cap_away, capOut ? 450 : 300, capOut ? Easing.OutBack : Easing.InQuad);
            cap.RotateTo(capOut ? 0 : cap_turn, capOut ? 450 : 300, capOut ? Easing.OutBack : Easing.InQuad);
        }

        protected override bool OnClick(ClickEvent e)
        {
            sampleClick?.Play();
            showHint.Value = false;
            Action?.Invoke();
            return true;
        }

        protected override void PopIn() => this.FadeIn(500, Easing.OutQuint);

        protected override void PopOut() => this.FadeOut(200, Easing.OutQuint);
    }
}

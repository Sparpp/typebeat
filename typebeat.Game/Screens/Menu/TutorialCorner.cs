// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using typebeat.Game.Graphics;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// A faint yellow light in the bottom right corner of the main menu. A graduation cap comes out of the corner while the mouse is
    /// there, and a click opens the tutorial.
    /// </summary>
    public partial class TutorialCorner : VisibilityContainer
    {
        /// <summary>
        /// How far the light reaches along the edges of the screen.
        /// </summary>
        private const float size = 150;

        /// <summary>
        /// Where the middle of the cap is, from the corner, once it is out.
        /// </summary>
        private const float cap_place = 46;

        private const float cap_size = 46;

        private static readonly Color4 yellow = Color4Extensions.FromHex(@"ffd53d");

        public Action? Action { get; init; }

        private readonly Container light;
        private readonly SpriteIcon cap;

        private Sample? sampleHover;
        private Sample? sampleClick;

        public TutorialCorner()
        {
            Size = new Vector2(size);
            Masking = true;

            // The distance from the corner to the middle of the light's long side.
            float reach = size / MathF.Sqrt(2);

            Children = new Drawable[]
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
                cap = new SpriteIcon
                {
                    Anchor = Anchor.BottomRight,
                    Origin = Anchor.Centre,
                    Size = new Vector2(cap_size),
                    Icon = OsuIcon.GraduationCap,
                    Colour = yellow,
                },
            };

            putCapAway(0);
        }

        [BackgroundDependencyLoader]
        private void load(AudioManager audio)
        {
            sampleHover = audio.Samples.Get(@"Menu/button-hover");
            sampleClick = audio.Samples.Get(@"UI/button-select");
        }

        // The light only, not the rest of the square it is in.
        public override bool ReceivePositionalInputAt(Vector2 screenSpacePos)
        {
            if (!base.ReceivePositionalInputAt(screenSpacePos))
                return false;

            var fromCorner = DrawSize - ToLocalSpace(screenSpacePos);
            return fromCorner.X + fromCorner.Y <= size;
        }

        protected override bool OnHover(HoverEvent e)
        {
            sampleHover?.Play();

            light.FadeTo(1, 200, Easing.OutQuint);

            cap.MoveTo(new Vector2(-cap_place), 450, Easing.OutBack);
            cap.RotateTo(0, 450, Easing.OutBack);
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            light.FadeTo(0.4f, 400, Easing.OutQuint);
            putCapAway(300);
        }

        /// <summary>
        /// Moves the cap out of the screen.
        /// </summary>
        private void putCapAway(double duration)
        {
            cap.MoveTo(new Vector2(cap_size), duration, Easing.InQuad);
            cap.RotateTo(30, duration, Easing.InQuad);
        }

        protected override bool OnClick(ClickEvent e)
        {
            sampleClick?.Play();
            Action?.Invoke();
            return true;
        }

        protected override void PopIn() => this.FadeIn(500, Easing.OutQuint);

        protected override void PopOut() => this.FadeOut(200, Easing.OutQuint);
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Utils;
using osuTK.Graphics;
using typebeat.Game.Configuration;
using typebeat.Game.Localisation.SkinComponents;
using typebeat.Game.Skinning;

namespace typebeat.Game.Screens.Play.HUD
{
    /// <summary>
    /// Health as a thin rounded bar, which is red while health is below <see cref="LOW_HEALTH_THRESHOLD"/>.
    /// </summary>
    public partial class ArgonHealthDisplay : HealthDisplay, ISerialisableDrawable
    {
        public const float DEFAULT_BAR_HEIGHT = 6;
        public const float MAX_BAR_HEIGHT = 16;

        internal const double LOW_HEALTH_THRESHOLD = 0.2;

        private static readonly Color4 glow_colour = Color4Extensions.FromHex("#7ED7FD").Opacity(0.5f);

        private static readonly Color4 low_health_colour = new Color4(255, 93, 93, 255);
        private static readonly Color4 low_health_glow_colour = new Color4(253, 0, 0, 255).Opacity(0.5f);

        public bool UsesFixedAnchor { get; set; }

        [SettingSource("Bar height")]
        public BindableFloat BarHeight { get; } = new BindableFloat(DEFAULT_BAR_HEIGHT)
        {
            MinValue = 0,
            MaxValue = MAX_BAR_HEIGHT,
            Precision = 1
        };

        [SettingSource(typeof(SkinnableComponentStrings), nameof(SkinnableComponentStrings.UseRelativeSize))]
        public BindableBool UseRelativeSize { get; } = new BindableBool(true);

        private readonly Container background;
        private readonly Container fill;

        private double shownHealth;
        private bool lowHealth;

        public ArgonHealthDisplay()
        {
            // sane default width specification.
            // this only matters if the health display isn't part of the default skin
            // (in which case width will be set via `ArgonSkin.GetDrawableComponent()`),
            // and if the user hasn't applied their own modifications
            // (which are applied via `SerialisedDrawableInfo.ApplySerialisedInfo()`).
            Width = 0.98f;

            InternalChildren = new Drawable[]
            {
                background = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    Child = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Color4.White.Opacity(0.2f),
                    },
                },
                fill = new Container
                {
                    RelativeSizeAxes = Axes.Y,
                    Masking = true,
                    EdgeEffect = new EdgeEffectParameters
                    {
                        Type = EdgeEffectType.Glow,
                        Colour = glow_colour,
                        Radius = 8,
                    },
                    Child = new Box { RelativeSizeAxes = Axes.Both },
                },
            };
        }

        /// <summary>How long the filled part is, as a share of the bar.</summary>
        internal float FilledShare => fill.Alpha > 0 ? fill.Width / DrawWidth : 0;

        internal bool LowHealth => lowHealth;

        private Color4 currentGlowColour => lowHealth ? low_health_glow_colour : glow_colour;

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // we're about to set `RelativeSizeAxes` depending on the value of `UseRelativeSize`.
            // setting `RelativeSizeAxes` internally transforms absolute sizing to relative and back to keep the size the same,
            // but that is not what we want in this case, since the width at this point is valid in the *target* sizing mode.
            // to counteract this, store the numerical value here, and restore it after setting the correct initial relative sizing axes.
            float previousWidth = Width;
            UseRelativeSize.BindValueChanged(v => RelativeSizeAxes = v.NewValue ? Axes.X : Axes.None, true);
            Width = previousWidth;

            BarHeight.BindValueChanged(v =>
            {
                Height = v.NewValue;
                background.CornerRadius = fill.CornerRadius = v.NewValue / 2;
            }, true);
        }

        protected override void Update()
        {
            base.Update();

            updateColour();
            updateFill();
        }

        private void updateColour()
        {
            // Not `Current`, which starts from nothing at the beginning of a play.
            bool low = HealthProcessor.Health.Value < LOW_HEALTH_THRESHOLD;

            if (low == lowHealth)
                return;

            lowHealth = low;

            fill.FadeColour(low ? low_health_colour : Color4.White, 150, Easing.OutQuint);
            fill.FadeEdgeEffectTo(currentGlowColour, 150, Easing.OutQuint);
        }

        private void updateFill()
        {
            // At once while a replay is taken back.
            shownHealth = Time.Elapsed < 0 ? Current.Value : Interpolation.DampContinuously(shownHealth, Current.Value, 50, Time.Elapsed);

            if (Precision.AlmostEquals(shownHealth, Current.Value, 0.001))
                shownHealth = Current.Value;

            // Never shorter than its round ends, so that only an empty bar looks empty.
            fill.Alpha = shownHealth > 0 ? 1 : 0;
            fill.Width = Math.Min(DrawWidth, Math.Max(DrawHeight, (float)shownHealth * DrawWidth));
        }

        protected override void Flash()
        {
            base.Flash();

            fill.FadeEdgeEffectTo(Color4.White, 30, Easing.OutQuint)
                .Then()
                .FadeEdgeEffectTo(currentGlowColour, 300, Easing.OutQuint);
        }
    }
}

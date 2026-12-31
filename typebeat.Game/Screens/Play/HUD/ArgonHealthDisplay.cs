// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Utils;
using osuTK;
using osuTK.Graphics;
using typebeat.Game.Configuration;
using typebeat.Game.Localisation.SkinComponents;
using typebeat.Game.Skinning;

namespace typebeat.Game.Screens.Play.HUD
{
    /// <summary>
    /// Health as two staggered rows of keycaps. Each key stands for an equal share of the bar, and the keys drop off
    /// one by one from the right as health is lost, leaving their empty places behind. The last one stays until the bar is empty.
    /// </summary>
    public partial class ArgonHealthDisplay : HealthDisplay, ISerialisableDrawable
    {
        public bool UsesFixedAnchor { get; set; }

        [SettingSource("Bar height")]
        public BindableFloat BarHeight { get; } = new BindableFloat(20)
        {
            MinValue = 0,
            MaxValue = 64,
            Precision = 1
        };

        [SettingSource(typeof(SkinnableComponentStrings), nameof(SkinnableComponentStrings.UseRelativeSize))]
        public BindableBool UseRelativeSize { get; } = new BindableBool(true);

        /// <summary>
        /// How far below the display's position the line beside it in the default layout points at it. The keys reach
        /// as far above that position, so that in saved layouts they stay clear of what was placed under the bar.
        /// </summary>
        public const float LINE_OFFSET = 10f;

        private const float key_size = 27;
        private const float key_gap = 9;

        // The widths of the keys in each row, as multiples of an ordinary key. Both rows come out equally long.
        private static readonly float[][] rows =
        {
            new[] { 2.5f, 1, 1, 1, 1, 1, 1, 1.5f },
            new[] { 1.5f, 1, 1, 1, 1, 1, 1, 1, 7 / 6f },
        };

        private static readonly Vector2 rows_size = new Vector2(rows[0].Sum() * key_size + (rows[0].Length - 1) * key_gap, rows.Length * (key_size + key_gap) - key_gap);

        /// <summary>The time between two keys when several go or come back at once.</summary>
        private const double key_interval = 30;

        private readonly Container content;

        // From left to right across both rows, so that the highest ones go first.
        private readonly HealthKeycap[] keys;

        private int keysShown;
        private double lastKeyTime = double.NegativeInfinity;

        public ArgonHealthDisplay()
        {
            // sane default width specification.
            // this only matters if the health display isn't part of the default skin
            // (in which case width will be set to 300 via `ArgonSkin.GetDrawableComponent()`),
            // and if the user hasn't applied their own modifications
            // (which are applied via `SerialisedDrawableInfo.ApplySerialisedInfo()`).
            Width = 0.98f;
            Margin = new MarginPadding { Top = -LINE_OFFSET };

            keys = createKeys().OrderBy(k => k.X).ToArray();

            InternalChild = content = new Container
            {
                Size = rows_size,
                Children = keys,
            };

            // In front of every key, and of the empty places.
            foreach (var key in keys)
                content.Add(key.CreateFallingProxy());
        }

        internal int KeysShown => keysShown;

        internal int KeyCount => keys.Length;

        private static IEnumerable<HealthKeycap> createKeys()
        {
            for (int row = 0; row < rows.Length; row++)
            {
                float x = 0;

                foreach (float width in rows[row])
                {
                    yield return new HealthKeycap
                    {
                        Origin = Anchor.Centre,
                        Position = new Vector2(x + width * key_size / 2, row * (key_size + key_gap) + key_size / 2),
                        Size = new Vector2(width * key_size, key_size),
                    };

                    x += width * key_size + key_gap;
                }
            }
        }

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
        }

        protected override void Update()
        {
            base.Update();

            Height = BarHeight.Value + LINE_OFFSET;
            content.Scale = new Vector2(Math.Clamp(DrawWidth / rows_size.X, 0, Height / rows_size.Y));

            updateKeys();
        }

        private void updateKeys()
        {
            // Rounded up, so that an empty row always means an empty bar.
            int target = Math.Clamp((int)Math.Ceiling(Current.Value * keys.Length - 0.0001), 0, keys.Length);

            // Nothing falls while a replay is taken back.
            if (Time.Elapsed < 0)
            {
                keysShown = target;
                lastKeyTime = double.NegativeInfinity;

                for (int i = 0; i < keys.Length; i++)
                    keys[i].SetShown(i < keysShown);

                return;
            }

            while (keysShown != target && Time.Current - lastKeyTime >= key_interval)
            {
                // Starting from the last one keeps the pace even when frames are longer than the interval.
                lastKeyTime = Math.Max(lastKeyTime + key_interval, Time.Current - Time.Elapsed);

                if (keysShown > target)
                    keys[--keysShown].Drop();
                else
                    keys[keysShown++].Return();
            }
        }

        protected override void Flash()
        {
            base.Flash();

            if (keysShown > 0)
                keys[keysShown - 1].Flash();
        }

        private partial class HealthKeycap : CompositeDrawable
        {
            private static readonly Color4 glow_colour = Color4Extensions.FromHex("#7ED7FD").Opacity(0.5f);

            private static readonly Color4 lost_colour = new Color4(255, 147, 147, 255);
            private static readonly Color4 lost_colour_late = new Color4(255, 93, 93, 255);
            private static readonly Color4 lost_glow_colour = new Color4(253, 0, 0, 255);

            private const float corner_radius = 3;
            private const double fall_duration = 550;

            private readonly Container cap;

            // Apart from the cap, so that a key can be back in its place while the one that was lost still falls.
            private readonly Container falling;

            public HealthKeycap()
            {
                InternalChildren = new Drawable[]
                {
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = corner_radius,
                        BorderThickness = 2,
                        BorderColour = Color4.White,
                        Child = new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = Color4.Black.Opacity(0.4f),
                        },
                    },
                    cap = createCap(glow_colour),
                    falling = createCap(lost_glow_colour.Opacity(0.5f)),
                };
            }

            public Drawable CreateFallingProxy() => falling.CreateProxy();

            private static Container createCap(Color4 glow) => new Container
            {
                RelativeSizeAxes = Axes.Both,
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Alpha = 0,
                Masking = true,
                CornerRadius = corner_radius,
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Glow,
                    Colour = glow,
                    Radius = 8,
                },
                Child = new Box { RelativeSizeAxes = Axes.Both },
            };

            public void SetShown(bool shown)
            {
                cap.FinishTransforms(true);
                cap.Alpha = shown ? 1 : 0;
                falling.ClearTransforms();
                falling.Alpha = 0;
            }

            public void Return()
            {
                cap.FadeIn(60).ScaleTo(1.25f).ScaleTo(1, 250, Easing.OutQuint);
            }

            public void Drop()
            {
                cap.FinishTransforms(true);
                cap.Alpha = 0;

                float tilt = RNG.NextSingle(-1, 1);

                falling.ClearTransforms();
                falling.Alpha = 1;
                falling.Position = Vector2.Zero;
                falling.Rotation = 0;
                falling.Colour = lost_colour;

                falling.FadeColour(lost_colour_late, fall_duration)
                       .MoveToX(tilt * key_size / 2, fall_duration)
                       .MoveToY(key_size * 3, fall_duration, Easing.In)
                       .RotateTo(tilt * 45, fall_duration)
                       .Delay(fall_duration / 2)
                       .FadeOut(fall_duration / 2);
            }

            public void Flash()
            {
                cap.FadeEdgeEffectTo(Color4.White, 30, Easing.OutQuint)
                   .Then()
                   .FadeEdgeEffectTo(glow_colour, 300, Easing.OutQuint);
            }
        }
    }
}

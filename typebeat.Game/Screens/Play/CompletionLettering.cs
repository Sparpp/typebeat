using System;
using FontUsage = osu.Framework.Graphics.Sprites.FontUsage;
using osuTK.Graphics;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using osuTK;

namespace typebeat.Game.Screens.Play
{
    public partial class CompletionLettering : CompositeDrawable
    {
        private readonly OsuSpriteText measure;
        private readonly BufferedContainer[] slices = Array.Empty<BufferedContainer>();
        private readonly bool vertical;
        private readonly OsuSpriteText[] texts = Array.Empty<OsuSpriteText>();

        private const double sweep_period = 2400;
        private readonly bool animatedX;
        private static readonly Color4[] perfect =
        {
            Color4Extensions.FromHex("#FFE66C"), Color4Extensions.FromHex("#FF91CC"),
            Color4Extensions.FromHex("#B78AFF"), Color4Extensions.FromHex("#65C8FF"),
            Color4Extensions.FromHex("#83ED9B"),
        };

        public CompletionLettering(string announcement, float size)
            : this(announcement, OsuFont.Torus.With(size: size, weight: FontWeight.Bold), true)
        {
        }

        internal CompletionLettering(string announcement, FontUsage font, bool fullHeight)
        {
            animatedX = announcement == "X";
            vertical = announcement == "ALL JUSTICE";
            Color4[] stops = animatedX || announcement == "ALL PERFECT" ? perfect
                : vertical ? new[] { Color4Extensions.FromHex("#FFF89A"), Color4Extensions.FromHex("#FFC83D"), Color4Extensions.FromHex("#F18A16") }
                : Array.Empty<Color4>();
            measure = new OsuSpriteText
            {
                Text = announcement, Font = font, UseFullGlyphHeight = fullHeight,
                Colour = animatedX ? (ColourInfo)Color4.Black : CompletionCelebration.GradientFor(announcement),
                Shadow = !animatedX,
            };
            AddInternal(measure);
            if (stops.Length == 0) return;
            measure.Alpha = animatedX ? 0.78f : 0;
            if (animatedX)
                measure.Y = font.Size * 0.065f;
            measure.AlwaysPresent = true;
            slices = new BufferedContainer[stops.Length - 1];
            texts = new OsuSpriteText[slices.Length];
            for (int i = 0; i < slices.Length; i++)
            {
                var left = stops[i];
                var right = stops[i + 1];
                // Apply colour to the flattened segment, not to the individual glyph quads.
                AddInternal(slices[i] = new BufferedContainer(cachedFrameBuffer: true)
                {
                    Colour = vertical ? ColourInfo.GradientVertical(left, right) : ColourInfo.GradientHorizontal(left, right),
                    Child = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        Child = texts[i] = new OsuSpriteText { Text = announcement, Font = measure.Font, UseFullGlyphHeight = fullHeight, Shadow = false },
                    },
                });
            }
        }

        // Move light across the five shared stops without shifting their positions.
        protected override void Update()
        {
            base.Update();
            if (!animatedX)
                return;

            double centre = Clock.CurrentTime % sweep_period / sweep_period * 2 - 0.5;
            Color4 previous = litStop(0, centre);
            for (int i = 0; i < slices.Length; i++)
            {
                Color4 next = litStop(i + 1, centre);
                slices[i].Colour = ColourInfo.GradientHorizontal(previous, next);
                previous = next;
            }
        }

        internal static Color4 PerfectStop(int index) => perfect[index];

        internal static Color4 litStop(int index, double centre)
        {
            double distance = (index / (double)(perfect.Length - 1) - centre) / 0.16;
            float light = 0.55f * (float)Math.Exp(-0.5 * distance * distance);
            var c = perfect[index];
            return new Color4(c.R + (1 - c.R) * light, c.G + (1 - c.G) * light, c.B + (1 - c.B) * light, 1f);
        }

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();
            Size = measure.DrawSize;
            if (slices.Length == 0) return;
            for (int i = 0; i < slices.Length; i++)
            {
                Vector2 step = vertical ? new Vector2(0, Height / slices.Length) : new Vector2(Width / slices.Length, 0);
                slices[i].Position = step * i;
                slices[i].Size = vertical ? new Vector2(Width, step.Y) : new Vector2(step.X, Height);
                texts[i].Position = -step * i;
            }
        }
    }
}

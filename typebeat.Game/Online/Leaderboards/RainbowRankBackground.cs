// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.CompilerServices;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using SixLabors.ImageSharp.PixelFormats;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Select;

namespace typebeat.Game.Online.Leaderboards
{
    public partial class RainbowRankBackground : CompositeDrawable
    {
        private const double cycle_duration = 6000;
        private const int scale_factor = 6;
        private const int period = 96 * scale_factor;
        private const int height = BeatmapLeaderboardScore.HEIGHT * scale_factor;
        private const int score_width = (BeatmapLeaderboardScore.RIGHT_WIDTH - BeatmapLeaderboardScore.GRADE_WIDTH) * scale_factor;
        private const int badge_width = BeatmapLeaderboardScore.GRADE_WIDTH * scale_factor;
        private static readonly ConditionalWeakTable<IRenderer, Texture[]> views = new();

        internal enum Section
        {
            Compact,
            Score,
            Badge,
        }

        private readonly Section section;
        private readonly Sprite surface;
        private Texture[] frames = null!;

        public RainbowRankBackground()
            : this(Section.Compact)
        {
        }

        internal RainbowRankBackground(Section section, float opacity = 1)
        {
            this.section = section;
            RelativeSizeAxes = Axes.Both;
            InternalChild = surface = new Sprite { RelativeSizeAxes = Axes.Both, Alpha = opacity };
            if (section == Section.Score)
                surface.Colour = ColourInfo.GradientHorizontal(Colour4.White.Opacity(0), Colour4.White);
        }

        [BackgroundDependencyLoader]
        private void load(IRenderer renderer)
        {
            frames = views.GetValue(renderer, createViews);
            surface.Texture = frames[(int)section * period];
        }

        // These are lightweight views of one texture. The two row sections and score overlay
        // sample adjacent pixels at the same time, without moving outside the row's rounded mask.
        private static Texture[] createViews(IRenderer renderer)
        {
            var texture = createGradient(renderer);
            var result = new Texture[3 * period];
            for (int i = 0; i < period; i++)
            {
                result[i] = texture.Crop(new RectangleF(i, 0, 2 * height, height));
                result[period + i] = texture.Crop(new RectangleF(i, 0, score_width, height));
                result[2 * period + i] = texture.Crop(new RectangleF(i + score_width, 0, badge_width, height));
            }

            return result;
        }

        private static Texture createGradient(IRenderer renderer)
        {
            const int width = period + score_width + badge_width;
            var image = new SixLabors.ImageSharp.Image<Rgba32>(width, height);
            double tilt = Math.Tan(Math.PI / 6);
            for (int y = 0; y < height; y++)
            {
                double v = y / (height - 1.0);
                for (int x = 0; x < period; x++)
                {
                    // Tilt bands 30 degrees from vertical. Interpolate across green back to gold
                    // with the same slope on either side of every stop, including the wrap.
                    double phase = (x + y * tilt) / period;
                    double position = (phase - Math.Floor(phase)) * 5;
                    int i = (int)position;
                    double t = position - i;
                    var a = CompletionLettering.PerfectStop((i + 4) % 5);
                    var b = CompletionLettering.PerfectStop(i);
                    var c = CompletionLettering.PerfectStop((i + 1) % 5);
                    var d = CompletionLettering.PerfectStop((i + 2) % 5);
                    double shine = 0.19 * Math.Pow(0.5 + 0.5 * Math.Cos(2 * Math.PI * phase), 12);

                    byte channel(double p, double q, double r, double s)
                    {
                        double value = q + 0.5 * t * (r - p + t * (2 * p - 5 * q + 4 * r - s + t * (3 * (q - r) + s - p)));
                        value = Math.Clamp(value, 0, 1);
                        value += (1 - value) * shine;
                        return (byte)Math.Round(255 * ((1 - v) * (0.95 * value + 0.05) + v * 0.85 * value));
                    }

                    var pixel = new Rgba32(channel(a.R, b.R, c.R, d.R), channel(a.G, b.G, c.G, d.G), channel(a.B, b.B, c.B, d.B), 255);
                    for (int column = x; column < width; column += period)
                        image[column, y] = pixel;
                }
            }

            var texture = renderer.CreateTexture(width, height);
            texture.SetData(new TextureUpload(image));
            return texture;
        }

        protected override void Update()
        {
            base.Update();
            double time = Clock.CurrentTime / cycle_duration;
            int offset = (int)((time - Math.Floor(time)) * period) % period;
            surface.Texture = frames[(int)section * period + offset];
        }
    }
}

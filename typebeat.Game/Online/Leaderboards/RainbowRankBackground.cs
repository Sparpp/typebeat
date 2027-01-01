// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.CompilerServices;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using SixLabors.ImageSharp.PixelFormats;
using typebeat.Game.Screens.Play;

namespace typebeat.Game.Online.Leaderboards
{
    public partial class RainbowRankBackground : CompositeDrawable
    {
        private const double cycle_duration = 4800;
        private static readonly ConditionalWeakTable<IRenderer, Texture> gradients = new();
        private static readonly ConditionalWeakTable<IRenderer, Texture> highlights = new();
        private Sprite highlight = null!;

        public RainbowRankBackground()
        {
            RelativeSizeAxes = Axes.Both;
            // The parent badge clips both sprites. A second rectangular mask would override its rounded corners.
        }

        [BackgroundDependencyLoader]
        private void load(IRenderer renderer)
        {
            InternalChildren = new Drawable[]
            {
                new Sprite
                {
                    RelativeSizeAxes = Axes.Both,
                    Texture = gradients.GetValue(renderer, createGradient),
                },
                highlight = new Sprite
                {
                    RelativeSizeAxes = Axes.Both,
                    RelativePositionAxes = Axes.X,
                    Width = 1,
                    X = -1,
                    Texture = highlights.GetValue(renderer, createHighlight),
                },
            };
        }

        // Interpolate the five AP stops on a single surface with continuous slopes.
        // Shared textures keep the work per frame to a single translation per badge.
        private static Texture createGradient(IRenderer renderer)
        {
            const int width = 513;
            const int height = 65;
            var image = new SixLabors.ImageSharp.Image<Rgba32>(width, height);
            for (int x = 0; x < width; x++)
            {
                double position = x * 4.0 / (width - 1);
                int i = Math.Min(3, (int)position);
                double t = position - i;
                double blend = t * t * (3 - 2 * t);
                var a = CompletionLettering.PerfectStop(i);
                var b = CompletionLettering.PerfectStop(i + 1);
                for (int y = 0; y < height; y++)
                {
                    double shade = 1 - 0.35 * y / (height - 1);
                    byte channel(float start, float end) => (byte)Math.Round(255 * shade * (start + (end - start) * blend));
                    image[x, y] = new Rgba32(channel(a.R, b.R), channel(a.G, b.G), channel(a.B, b.B), 255);
                }
            }

            var texture = renderer.CreateTexture(width, height);
            texture.SetData(new TextureUpload(image));
            return texture;
        }

        private static Texture createHighlight(IRenderer renderer)
        {
            const int width = 257;
            const int height = 33;
            var image = new SixLabors.ImageSharp.Image<Rgba32>(width, height);
            for (int x = 0; x < width; x++)
            {
                double distance = (x / (width - 1.0) - 0.5) / 0.14;
                double intensity = Math.Max(0, Math.Exp(-0.5 * distance * distance) - 0.002);
                for (int y = 0; y < height; y++)
                {
                    byte alpha = (byte)Math.Round(100 * intensity * (1 - 0.65 * y / (height - 1)));
                    image[x, y] = new Rgba32(255, 255, 255, alpha);
                }
            }

            var texture = renderer.CreateTexture(width, height);
            texture.SetData(new TextureUpload(image));
            return texture;
        }

        protected override void Update()
        {
            base.Update();
            highlight.X = (float)(2 * (Clock.CurrentTime % cycle_duration / cycle_duration) - 1);
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The sound of the music, from low on the left to high on the right, as a row of bars that reach as far up as down.
    /// They fill the space in the middle of the <see cref="MenuSky"/> that the stars go round.
    /// </summary>
    public partial class MenuSpectrum : CompositeDrawable
    {
        /// <summary>
        /// The width of the row, which is that of the buttons below it.
        /// </summary>
        private const float width = MainMenuTile.WIDTH * 5;

        /// <summary>
        /// Half the size of the ellipse the bars come near to the edge of in the loudest music. A little of it is where stars pass.
        /// </summary>
        private const float ellipse_width = 315, ellipse_height = 100;

        private const int bar_count = 60;

        /// <summary>
        /// The width of a bar, out of the space it has.
        /// </summary>
        private const float bar_width = 0.55f;

        /// <summary>
        /// How much more of the sound each bar takes in than the one to its left, which has the bars rise about evenly across pitches.
        /// The lowest take in as little as there is.
        /// </summary>
        private const double band_growth = 0.0292;

        /// <summary>
        /// The time in which a bar falls half of the way, in milliseconds.
        /// </summary>
        private const double half_life = 60;

        /// <summary>
        /// The time in which a bar goes half of the way to where the music has it, in milliseconds.
        /// </summary>
        private const double smoothing = 25;

        [Resolved]
        private IBeatSyncProvider beatSyncSource { get; set; } = null!;

        private readonly Box[] bars;

        // The height each bar comes near to.
        private readonly float[] heights;

        // Where the music has each bar.
        private readonly float[] targets = new float[bar_count];

        // What part of the sound each bar takes in, from its own entry up to the next one's.
        private readonly int[] bands = Enumerable.Range(0, bar_count + 1).Select(i => (int)(1 + (Math.Exp(band_growth * i) - 1) / band_growth)).ToArray();

        public MenuSpectrum()
        {
            Size = new Vector2(width, ellipse_height * 2);

            const float space = width / bar_count;

            InternalChildren = bars = Enumerable.Range(0, bar_count).Select(i => new Box
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                X = (i + 0.5f) * space - width / 2,
                Width = space * bar_width,
                // So thin that some would otherwise be a pixel wider than others.
                EdgeSmoothness = Vector2.One,
                Colour = Color4.White,
            }).ToArray();

            heights = bars.Select(b => 2 * ellipse_height * MathF.Sqrt(1 - MathF.Pow(b.X / ellipse_width, 2))).ToArray();
        }

        protected override void Update()
        {
            base.Update();

            var amplitudes = beatSyncSource.CurrentAmplitudes.FrequencyAmplitudes.Span;
            float decay = (float)Math.Pow(0.5, Time.Elapsed / half_life);

            for (int i = 0; i < bar_count; i++)
            {
                float loudest = 0;

                foreach (float amplitude in amplitudes[bands[i]..bands[i + 1]])
                    loudest = Math.Max(loudest, amplitude);

                // Music is quieter the higher it gets.
                float middle = (bands[i] + bands[i + 1] - 1) / 2f;
                float loudness = 1.9f * loudest * MathF.Pow(middle, 0.6f);

                targets[i] = Math.Max(targets[i] * decay, heights[i] * (1 - MathF.Exp(-loudness)));

                bars[i].Height = (float)Interpolation.DampContinuously(bars[i].Height, targets[i], smoothing, Time.Elapsed);
                // The soft edges are still there without any height.
                bars[i].Alpha = Math.Min(1, bars[i].Height);
            }
        }
    }
}

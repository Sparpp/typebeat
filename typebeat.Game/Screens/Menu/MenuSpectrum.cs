// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Primitives;
using typebeat.Game.Graphics;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The visualiser of the logo unwrapped: its bars hang next to each other from a line in the middle, and stand on it the other way
    /// round, so the two halves move in opposite directions. Around the logo they spread apart as they go out, which tells one from the
    /// next. Here they are parallel, so they are thinner instead, with a gap between them.
    /// </summary>
    public partial class MenuSpectrum : LogoVisualisation
    {
        /// <summary>
        /// The width of the row, which is that of the buttons below it.
        /// </summary>
        private const float width = MainMenuTile.WIDTH * 5;

        /// <summary>
        /// The width of a bar, out of the space it has.
        /// </summary>
        private const float bar_width = 0.6f;

        /// <summary>
        /// How far a bar would reach at full amplitude, up as well as down, if it was not for <see cref="reach"/>.
        /// </summary>
        private const float bar_length = 325;

        /// <summary>
        /// What a bar comes near to in the loudest music, up as well as down. The stars of the <see cref="MenuSky"/> pass from a little
        /// before that on.
        /// </summary>
        private const float reach = 120;

        public MenuSpectrum()
        {
            Size = new Vector2(width, reach * 2);

            // White, as bright as the green of the bars around the logo.
            Colour = OsuColour.Gray(0.89f);
        }

        protected override DrawNode CreateDrawNode() => new SpectrumDrawNode(this);

        private class SpectrumDrawNode : VisualisationDrawNode
        {
            // Those that hang, then those that stand.
            protected override int BarsPerRound => BARS_PER_VISUALISER * 2;

            protected override float BarOpacity => 0.6f;

            public SpectrumDrawNode(MenuSpectrum source)
                : base(source)
            {
            }

            protected override Quad GetBar(int index, int round, float amplitude, out Vector2 barSize)
            {
                const float space = width / BARS_PER_VISUALISER;

                bool stands = index >= BARS_PER_VISUALISER;
                int place = (index + round * (int)(BARS_PER_VISUALISER / VISUALISER_ROUNDS)) % BARS_PER_VISUALISER;

                // Only the longest are noticeably shorter for it.
                float length = reach * (1 - MathF.Exp(-bar_length * amplitude / reach));

                // The ends are smoothed over a pixel, so the halves go into each other by one for the line between them not to show.
                float overlap = DrawInfo.MatrixInverse.ExtractScale().Y / 2;

                barSize = new Vector2(space * bar_width, length + overlap);

                float left = space * place + (space - barSize.X) / 2;
                float right = left + barSize.X;
                float start = reach - overlap;
                float end = reach + length;

                if (stands)
                {
                    (left, right) = (width - left, width - right);
                    (start, end) = (reach * 2 - start, reach * 2 - end);
                }

                return new Quad(new Vector2(left, start), new Vector2(left, end), new Vector2(right, start), new Vector2(right, end));
            }
        }
    }
}

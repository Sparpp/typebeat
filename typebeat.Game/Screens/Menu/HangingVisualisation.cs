// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics;
using osu.Framework.Graphics.Primitives;
using typebeat.Game.Graphics;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The visualiser of the logo unwrapped: its bars hang next to each other from the top. Around the logo they spread apart as they go
    /// out, which tells one from the next. Here they are parallel, so they are thinner instead, with a gap between them.
    /// </summary>
    public partial class HangingVisualisation : MenuLogoVisualisation
    {
        /// <summary>
        /// The number of bars next to each other, for them to be about as close as around the logo.
        /// </summary>
        private const int bar_count = 300;

        /// <summary>
        /// The width of a bar, out of the space it has.
        /// </summary>
        private const float bar_width = 0.6f;

        /// <summary>
        /// The length of a bar at full amplitude, which music comes nowhere near.
        /// </summary>
        private const float bar_length = 650;

        public HangingVisualisation()
        {
            Size = new Vector2(MenuLyrics.WIDTH, bar_length);
        }

        // White, as bright as the green of the bars around the logo.
        protected override Color4 DefaultColour => OsuColour.Gray(0.89f);

        protected override DrawNode CreateDrawNode() => new HangingVisualisationDrawNode(this);

        private class HangingVisualisationDrawNode : VisualisationDrawNode
        {
            protected override int BarsPerRound => bar_count;

            protected override float BarOpacity => 0.6f;

            public HangingVisualisationDrawNode(HangingVisualisation source)
                : base(source)
            {
            }

            protected override Quad GetBar(int index, int round, float amplitude, out Vector2 barSize)
            {
                float space = Size.X / bar_count;
                int place = (index + round * (int)(BARS_PER_VISUALISER / VISUALISER_ROUNDS)) % bar_count;

                barSize = new Vector2(space * bar_width, bar_length * amplitude);

                float left = space * place + (space - barSize.X) / 2;
                float right = left + barSize.X;

                return new Quad(new Vector2(left, 0), new Vector2(left, barSize.Y), new Vector2(right, 0), new Vector2(right, barSize.Y));
            }
        }
    }
}

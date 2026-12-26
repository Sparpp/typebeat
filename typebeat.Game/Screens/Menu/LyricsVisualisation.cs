// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics;
using osu.Framework.Graphics.Primitives;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The visualiser of the logo unwrapped: its bars stand next to each other along the bottom.
    /// </summary>
    public partial class LyricsVisualisation : MenuLogoVisualisation
    {
        /// <summary>
        /// The length of a bar at full amplitude, which music comes nowhere near.
        /// </summary>
        private const float bar_length = 650;

        protected override DrawNode CreateDrawNode() => new LyricsVisualisationDrawNode(this);

        private class LyricsVisualisationDrawNode : VisualisationDrawNode
        {
            public LyricsVisualisationDrawNode(LyricsVisualisation source)
                : base(source)
            {
            }

            protected override Quad GetBar(int index, int round, float amplitude, out Vector2? smoothedSize)
            {
                // Smoothed edges would overlap those of the bars next to it.
                smoothedSize = null;

                int place = (index + round * (int)(BARS_PER_VISUALISER / VISUALISER_ROUNDS)) % BARS_PER_VISUALISER;
                float left = Size.X * place / BARS_PER_VISUALISER;
                float right = Size.X * (place + 1) / BARS_PER_VISUALISER;
                float top = Size.Y - bar_length * amplitude;

                return new Quad(new Vector2(left, top), new Vector2(right, top), new Vector2(left, Size.Y), new Vector2(right, Size.Y));
            }
        }
    }
}

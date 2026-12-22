// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Graphics;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The lines the keycaps of the <see cref="IntroKeyboard"/> shoot out as they light up: straight and white, flying from the
    /// middle of the screen until they are off it, and stretching as they go, as if the screen was speeding forwards.
    /// </summary>
    public partial class IntroLines : IntroQuads
    {
        /// <summary>
        /// How long a line is as it sets out, of the height of the screen. It stretches evenly the further out it gets.
        /// </summary>
        private const float starting_length = 0.03f;

        /// <summary>
        /// How long it is once its front is as far out as a corner of the screen. From there it stays that long.
        /// </summary>
        private const float final_length = 0.55f;

        private const float width = 3;

        /// <summary>
        /// The lines shot out so far: which way each goes, in turns clockwise from the right, and how far its front has got, from 0
        /// at the middle of the screen to 1 as far away as a corner, and on from there.
        /// </summary>
        public IReadOnlyList<(float Direction, float Travelled)> Sent { get; private set; } = Array.Empty<(float, float)>();

        private bool valid;
        private Vector2 validSize;

        /// <param name="sent">See <see cref="Sent"/>.</param>
        public void ShowLines(IReadOnlyList<(float Direction, float Travelled)> sent)
        {
            Sent = sent;
            valid = false;
        }

        protected override void Update()
        {
            base.Update();

            if (valid && validSize == DrawSize)
                return;

            var middle = DrawSize / 2;

            Quads.Clear();

            foreach (var (direction, travelled) in Sent)
            {
                float angle = direction * MathF.Tau;
                var along = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                var across = new Vector2(-along.Y, along.X) * (width / 2);

                // It comes out from the middle, behind the keyboard, front first.
                float front = travelled * middle.Length;
                float length = starting_length + (final_length - starting_length) * Math.Min(travelled, 1);
                float back = Math.Max(0, front - length * DrawHeight);

                Quads.Add(new FlatQuad(middle + along * back + across, middle + along * front + across, middle + along * front - across, middle + along * back - across, 1));
            }

            valid = true;
            validSize = DrawSize;
            Invalidate(Invalidation.DrawNode);
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Graphics;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The lines the keycaps of the <see cref="IntroKeyboard"/> light up for: straight and white, all the same length, flying in
    /// from off the screen towards the middle until they are gone behind the keyboard.
    /// </summary>
    public partial class IntroLines : IntroQuads
    {
        /// <summary>
        /// How long a line is, of the height of the screen.
        /// </summary>
        private const float length = 0.29f;

        private const float width = 3;

        /// <summary>
        /// The lines that have set out so far: which side each comes from, in turns clockwise from the right, how far from the middle
        /// the edge of the keyboard is there, of the width of the screen, and how far its front has left to go to that edge, of the way
        /// from the middle of the screen to a corner. Below 0 it has gone in behind the keyboard.
        /// </summary>
        public IReadOnlyList<(float Direction, float Edge, float Left)> Sent { get; private set; } = Array.Empty<(float, float, float)>();

        private bool valid;
        private Vector2 validSize;

        /// <param name="sent">See <see cref="Sent"/>.</param>
        public void ShowLines(IReadOnlyList<(float Direction, float Edge, float Left)> sent)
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

            foreach (var (direction, edge, left) in Sent)
            {
                float front = edge * DrawWidth + left * middle.Length;
                float back = front + length * DrawHeight;

                if (back <= 0)
                    continue;

                float angle = direction * MathF.Tau;
                var along = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                var across = new Vector2(-along.Y, along.X) * (width / 2);

                // It ends in the middle, behind the keyboard.
                front = Math.Max(0, front);

                Quads.Add(new FlatQuad(middle + along * front + across, middle + along * back + across, middle + along * back - across, middle + along * front - across, 1));
            }

            valid = true;
            validSize = DrawSize;
            Invalidate(Invalidation.DrawNode);
        }
    }
}

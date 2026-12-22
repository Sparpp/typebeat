// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Graphics;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The lines the keycaps of the <see cref="IntroKeyboard"/> send out as they light up: the screen divided from its middle into
    /// equal rays, one for every time a keycap does. With all of them out, the whole screen is covered.
    /// </summary>
    public partial class IntroRays : IntroQuads
    {
        /// <summary>
        /// The rays sent out so far, by their place clockwise from the right, and how far each has got, from 0 at the middle to 1
        /// off the screen.
        /// </summary>
        public IReadOnlyList<(int Ray, float Reach)> Sent { get; private set; } = Array.Empty<(int, float)>();

        private int count = 1;
        private float brightness;

        private bool valid;
        private Vector2 validSize;

        /// <param name="count">How many rays the screen is divided into.</param>
        /// <param name="sent">See <see cref="Sent"/>.</param>
        /// <param name="brightness">How bright they all are, from 0 (black) to 1 (white).</param>
        public void ShowRays(int count, IReadOnlyList<(int Ray, float Reach)> sent, float brightness)
        {
            this.count = count;
            this.brightness = brightness;
            Sent = sent;
            valid = false;
        }

        protected override void Update()
        {
            base.Update();

            if (valid && validSize == DrawSize)
                return;

            var middle = DrawSize / 2;

            // The end of a ray is a straight edge, nearest the middle halfway along it. That has to be off the screen too.
            float length = middle.Length / MathF.Cos(MathF.PI / count);

            // Each reaches slightly over the next, so no gap shows between two side by side.
            float width = MathF.Tau / count, overlap = 0.5f / length;

            Quads.Clear();

            foreach (var (ray, reach) in Sent)
                Quads.Add(new FlatQuad(middle, middle + towards(ray * width) * reach * length, middle + towards((ray + 1) * width + overlap) * reach * length, middle, brightness));

            valid = true;
            validSize = DrawSize;
            Invalidate(Invalidation.DrawNode);
        }

        private static Vector2 towards(float angle) => new Vector2(MathF.Cos(angle), MathF.Sin(angle));
    }
}

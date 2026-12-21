// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The edges of the logo as white lines on black, like the <see cref="IntroKeyboard"/>'s outline, which close in from round the
    /// middle of the screen on where the <see cref="OsuLogo"/> comes up. Only the logo's shape is drawn, with
    /// none of its lettering: the circle, the corners of the square that stick out from behind it, and the square inside.
    /// </summary>
    public partial class IntroLogoOutline : CompositeDrawable
    {
        /// <summary>
        /// The radius of the logo's circle at rest. The logo's middle is the middle of its circle.
        /// </summary>
        internal const float CIRCLE_RADIUS = 117.5f;

        /// <summary>
        /// Outline thickness against the logo's width: the keyboard's, against its own.
        /// </summary>
        private const float line_per_width = 0.0052f;

        private readonly OutlineShape shape;

        public IntroLogoOutline()
        {
            RelativeSizeAxes = Axes.Both;

            // Drawn at twice the resolution and scaled down, which smooths the edges.
            InternalChild = new BufferedContainer
            {
                RelativeSizeAxes = Axes.Both,
                FrameBufferScale = new Vector2(2),
                Child = shape = new OutlineShape { RelativeSizeAxes = Axes.Both },
            };
        }

        /// <summary>
        /// How many times the size of the logo at rest the outline is, but for <see cref="Collapse"/>.
        /// </summary>
        public float Approach
        {
            get => shape.Approach;
            set => shape.Approach = value;
        }

        /// <summary>
        /// How many times larger still it is until it collapses.
        /// </summary>
        public float Collapse
        {
            get => shape.Collapse;
            set => shape.Collapse = value;
        }

        /// <summary>
        /// Closes in on the logo: slowly at first, then sharply over the last three tenths. It is exactly the logo's size when it
        /// ends.
        /// </summary>
        public void Converge(double duration)
        {
            const double collapse_start = 0.7;

            Approach = 1.2f;
            Collapse = 3;

            this.TransformTo(nameof(Approach), 1f, duration, Easing.InQuad);
            this.Delay(duration * collapse_start).TransformTo(nameof(Collapse), 1f, duration * (1 - collapse_start), Easing.InQuint);
        }

        /// <summary>
        /// The lines of the outline, each its points in order, from the logo's middle and at its size at rest.
        /// </summary>
        internal static readonly IReadOnlyList<Vector2[]> EDGES = createEdges();

        private static Vector2[][] createEdges()
        {
            // Measured from the logo's picture (Menu/logo).
            var outer = roundedCorners(-100.43f, -101.51f, 100.5f, 94.41f, 30.25f);
            var inner = roundedCorners(-86.7f, -90.53f, 86.91f, 75.28f, 27.5f);

            const int circle_points = 192;
            var circle = Enumerable.Range(0, circle_points + 1).Select(i => MathF.Tau * i / circle_points).Select(a => new Vector2(MathF.Cos(a), MathF.Sin(a)) * CIRCLE_RADIUS).ToArray();

            var square = inner.SelectMany(corner => corner).ToArray();

            return new[] { circle, square.Append(square[0]).ToArray() }.Concat(outer.Select(corner =>
            {
                // From where the square's edge comes out from behind the circle to where it goes back.
                Vector2 first = corner[0], last = corner[^1];
                return corner.Prepend(whereItMeetsTheCircle(first, last)).Append(whereItMeetsTheCircle(last, first)).ToArray();
            })).ToArray();

            // The side from the corner's end runs straight on, away from the other end.
            static Vector2 whereItMeetsTheCircle(Vector2 end, Vector2 other)
                => MathF.Abs(end.X) > MathF.Abs(other.X)
                    ? new Vector2(end.X, MathF.CopySign(MathF.Sqrt(CIRCLE_RADIUS * CIRCLE_RADIUS - end.X * end.X), end.Y))
                    : new Vector2(MathF.CopySign(MathF.Sqrt(CIRCLE_RADIUS * CIRCLE_RADIUS - end.Y * end.Y), end.X), end.Y);
        }

        /// <summary>
        /// The points of a square's four rounded corners, in order round it. Its straight sides are the lines between them.
        /// </summary>
        private static Vector2[][] roundedCorners(float x0, float y0, float x1, float y1, float radius)
        {
            const int corner_points = 21;

            return new[] { (x1, y1, 0), (x0, y1, 1), (x0, y0, 2), (x1, y0, 3) }.Select(corner => Enumerable.Range(0, corner_points).Select(i =>
            {
                var (x, y, quarter) = corner;
                float angle = MathF.PI / 2 * (quarter + (float)i / (corner_points - 1));
                var middle = new Vector2(x == x0 ? x0 + radius : x1 - radius, y == y0 ? y0 + radius : y1 - radius);
                return middle + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
            }).ToArray()).ToArray();
        }

        private partial class OutlineShape : IntroQuads
        {
            private float approach = 1;
            private float collapse = 1;

            private bool valid;
            private Vector2 validSize;

            public float Approach
            {
                get => approach;
                set
                {
                    approach = value;
                    valid = false;
                }
            }

            public float Collapse
            {
                get => collapse;
                set
                {
                    collapse = value;
                    valid = false;
                }
            }

            protected override void Update()
            {
                base.Update();

                if (valid && validSize == DrawSize)
                    return;

                float scale = approach * collapse;
                float width = Math.Max(0.5f, line_per_width * CIRCLE_RADIUS * 2 * scale);
                var middle = DrawSize / 2;

                Quads.Clear();

                foreach (var edge in EDGES)
                {
                    for (int i = 1; i < edge.Length; i++)
                        AddLine(middle + edge[i - 1] * scale, middle + edge[i] * scale, width);
                }

                valid = true;
                validSize = DrawSize;
                Invalidate(Invalidation.DrawNode);
            }
        }
    }
}

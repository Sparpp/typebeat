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
    /// The edges of the logo as white lines on black, like the <see cref="IntroKeyboard"/>'s outline, which draw themselves round
    /// the middle of the screen and close in on where the <see cref="OsuLogo"/> comes up. Only the logo's shape is drawn, with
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
        /// How far the lines have been drawn, from 0 to 1.
        /// </summary>
        public float Trace
        {
            get => shape.Trace;
            set => shape.Trace = value;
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
        /// Draws the lines in while closing in on the logo: slowly at first, then sharply over the last three tenths. It is
        /// exactly the logo's size when it ends.
        /// </summary>
        public void Converge(double duration)
        {
            const double collapse_start = 0.7;

            Trace = 0;
            Approach = 1.2f;
            Collapse = 3;

            this.TransformTo(nameof(Trace), 1f, duration);
            this.TransformTo(nameof(Approach), 1f, duration, Easing.InQuad);
            this.Delay(duration * collapse_start).TransformTo(nameof(Collapse), 1f, duration * (1 - collapse_start), Easing.InQuint);
        }

        /// <summary>
        /// One line of the outline, from the logo's middle at its size at rest: its points in order, and how far the trace is
        /// when each is reached, which only ever goes up.
        /// </summary>
        internal readonly record struct Edge(Vector2[] Points, float[] Reached);

        internal static readonly IReadOnlyList<Edge> EDGES = createEdges();

        private static Edge[] createEdges()
        {
            // Measured from the logo's picture (Menu/logo).
            var outer = roundedSquare(-100.43f, -101.51f, 100.5f, 94.41f, 30.25f);
            var inner = roundedSquare(-86.7f, -90.53f, 86.91f, 75.28f, 27.5f);

            const int circle_points = 97;
            var edges = new List<Edge>();

            // Every line starts on the left and is drawn both over the top and underneath, to close on the right. The inner square
            // is there almost at once; the rest takes most of the time.
            const float inner_time = 0.15f, outer_time = 0.9f;

            foreach (int side in new[] { -1, 1 })
            {
                edges.Add(edge(Enumerable.Range(0, circle_points).Select(i =>
                {
                    float angle = MathF.PI * i / (circle_points - 1);
                    return new Vector2(-MathF.Cos(angle), side * MathF.Sin(angle)) * CIRCLE_RADIUS;
                }), outer_time));

                // Half the inner square, cut at its left and right.
                edges.Add(edge(new[] { new Vector2(-86.7f, 0) }.Concat(inner.Where(p => p.Y * side > 0)).Append(new Vector2(86.91f, 0)), inner_time));

                foreach (int half in new[] { -1, 1 })
                {
                    // The corner, from where the square's edge comes out from behind the circle to where it goes back.
                    var corner = outer.Where(p => p.X * half > 0 && p.Y * side > 0).ToArray();
                    float x = corner.MaxBy(p => MathF.Abs(p.X)).X, y = corner.MaxBy(p => MathF.Abs(p.Y)).Y;
                    var onSide = new Vector2(x, side * MathF.Sqrt(CIRCLE_RADIUS * CIRCLE_RADIUS - x * x));
                    var onEnd = new Vector2(half * MathF.Sqrt(CIRCLE_RADIUS * CIRCLE_RADIUS - y * y), y);

                    edges.Add(edge(corner.Append(onSide).Append(onEnd), outer_time));
                }
            }

            return edges.ToArray();

            static Edge edge(IEnumerable<Vector2> points, float time)
            {
                // By the angle from the left, which every line runs along in one direction.
                var ordered = points.Select(p => (Point: p, Reached: (1 - MathF.Abs(MathF.Atan2(p.Y, p.X)) / MathF.PI) * time)).OrderBy(p => p.Reached).ToArray();
                return new Edge(ordered.Select(p => p.Point).ToArray(), ordered.Select(p => p.Reached).ToArray());
            }
        }

        /// <summary>
        /// The points of a square's four rounded corners. Its straight sides are the lines between them.
        /// </summary>
        private static Vector2[] roundedSquare(float x0, float y0, float x1, float y1, float radius)
        {
            const int corner_points = 21;

            return new[] { (x1, y1, 0), (x0, y1, 1), (x0, y0, 2), (x1, y0, 3) }.SelectMany(corner => Enumerable.Range(0, corner_points).Select(i =>
            {
                var (x, y, quarter) = corner;
                float angle = MathF.PI / 2 * (quarter + (float)i / (corner_points - 1));
                var middle = new Vector2(x == x0 ? x0 + radius : x1 - radius, y == y0 ? y0 + radius : y1 - radius);
                return middle + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
            })).ToArray();
        }

        private partial class OutlineShape : IntroQuads
        {
            private float trace = 1;
            private float approach = 1;
            private float collapse = 1;

            private bool valid;
            private Vector2 validSize;

            public float Trace
            {
                get => trace;
                set
                {
                    trace = value;
                    valid = false;
                }
            }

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
                    for (int i = 1; i < edge.Points.Length && edge.Reached[i - 1] < trace; i++)
                    {
                        var from = edge.Points[i - 1];
                        var to = edge.Points[i];

                        // The line being drawn ends part of the way along.
                        if (edge.Reached[i] > trace)
                            to = Vector2.Lerp(from, to, (trace - edge.Reached[i - 1]) / (edge.Reached[i] - edge.Reached[i - 1]));

                        AddLine(middle + from * scale, middle + to * scale, width);
                    }
                }

                valid = true;
                validSize = DrawSize;
                Invalidate(Invalidation.DrawNode);
            }
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Rendering.Vertices;
using osu.Framework.Graphics.Shaders;
using osu.Framework.Graphics.Textures;
using osu.Framework.IO.Stores;
using osu.Framework.Logging;
using osuTK;
using osuTK.Graphics;
using SixLabors.Fonts;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Processing;
using typebeat.Game.Graphics;
using ImageColour = SixLabors.ImageSharp.Color;
using ImagePoint = SixLabors.ImageSharp.PointF;
using RgbaImage = SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// Lettered keycaps falling past the camera, drawn with flat polygons like <see cref="IntroKeyboard"/>: the intro rework's
    /// After Effects comp "Keycap fall", drawn as its models look. Each keycap is a black solid with a white bar along each
    /// edge, so only the edges in front show, and its letter on its top in Segoe UI Bold. Farther keycaps are smaller, dimmer
    /// and fall a little slower, and no two ever overlap. Every keycap is drawn, or only those in <see cref="Shown"/>, each at
    /// a size and in a tone of its own.
    /// </summary>
    /// <remarks>
    /// The comp is 1920 by 1080, scaled to cover this drawable. Its camera looks into the screen from 2666.7 in front of the
    /// comp's plane with a zoom of 2666.7, so a keycap drawn at <c>near</c> times its full size is 2666.7 * (1 / near - 1)
    /// behind the plane, and its sway and fall are its path across the screen. Like an After Effects layer, each keycap turns
    /// about Z, then Y, then X, with x to the right, y down and z away from the camera.
    /// </remarks>
    public partial class IntroKeycapFall : CompositeDrawable
    {
        private const float comp_width = 1920;
        private const float comp_height = 1080;
        private const float camera_zoom = 2666.7f;

        /// <summary>
        /// Comp pixels per millimetre for a keycap at full size: After Effects imports the model at 512 pixels to the metre,
        /// and the comp scales it to 1700%.
        /// </summary>
        private const float pixels_per_mm = 0.512f * 17;

        // The keycap in millimetres, about its middle: an 18 mm square base and a 15 mm square top, 8 mm apart.
        private const float base_half = 9;
        private const float top_half = 7.5f;
        private const float half_height = 4;

        /// <summary>
        /// Half the thickness of the square bars along the edges, which also run this far past each corner.
        /// </summary>
        private const float bar_half_mm = 0.25f;

        /// <summary>
        /// How tall a capital letter on the top is. Each letter's ink is centred on the top, just above it.
        /// </summary>
        private const float letter_mm = 7.5f;

        private const float letter_lift_mm = 0.1f;

        /// <summary>
        /// The farthest the keycap reaches from its middle: from a base corner, with the bar's thickness.
        /// </summary>
        private const float reach_mm = 13.6f;

        private readonly FallShape shape;

        public IntroKeycapFall()
        {
            RelativeSizeAxes = Axes.Both;

            // Drawn at twice the resolution and scaled down, which smooths the edges.
            InternalChild = new BufferedContainer
            {
                RelativeSizeAxes = Axes.Both,
                FrameBufferScale = new Vector2(2),
                Child = shape = new FallShape(this) { RelativeSizeAxes = Axes.Both },
            };
        }

        /// <summary>
        /// Seconds into the fall. The comp runs for six seconds; after that the keycaps fall away and none take their place.
        /// </summary>
        public double FallTime { get; set; }

        /// <summary>
        /// The keycaps drawn, each in full at its own size and in its own tone: all of them, as the comp has them, when null, as
        /// by default.
        /// </summary>
        public IReadOnlyList<LitKeycap>? Shown
        {
            get => shape.Shown;
            set => shape.Shown = value;
        }

        /// <summary>
        /// The keycaps whose middle is in view at a moment of the fall, nearest a point of this drawable first.
        /// </summary>
        /// <param name="position">The point, in fractions of this drawable's size.</param>
        /// <param name="fallTime">Seconds into the fall.</param>
        public IEnumerable<int> KeycapsNearest(Vector2 position, double fallTime)
        {
            var size = drawnSize;
            var target = position * size;
            var inView = new List<(int index, float distance)>();

            for (int i = 0; i < keycap_letters.Length; i++)
            {
                var middle = drawnMiddle(i, fallTime);

                if (middle.X >= 0 && middle.Y >= 0 && middle.X <= size.X && middle.Y <= size.Y)
                    inView.Add((i, (middle - target).LengthSquared));
            }

            return inView.OrderBy(k => k.distance).Select(k => k.index);
        }

        /// <summary>
        /// Whether two keycaps, each at its own size, could touch at a moment of the fall: whether the circles round all that
        /// each could cover meet.
        /// </summary>
        public bool CouldTouch(LitKeycap a, LitKeycap b, double fallTime)
        {
            float scale = Math.Max(drawnSize.X / comp_width, drawnSize.Y / comp_height);
            float reach(LitKeycap k) => reach_mm * pixels_per_mm * (k.Near > 0 ? k.Near : layout[k.Index * row_length]) * scale;

            return (drawnMiddle(a.Index, fallTime) - drawnMiddle(b.Index, fallTime)).Length < reach(a) + reach(b);
        }

        /// <summary>
        /// This drawable's size, or the comp's before it has one.
        /// </summary>
        private Vector2 drawnSize => DrawWidth > 0 && DrawHeight > 0 ? DrawSize : new Vector2(comp_width, comp_height);

        /// <summary>
        /// Where a keycap's middle draws in this drawable at a moment of the fall.
        /// </summary>
        private Vector2 drawnMiddle(int index, double fallTime)
        {
            var size = drawnSize;
            float scale = Math.Max(size.X / comp_width, size.Y / comp_height);
            var offset = (size - new Vector2(comp_width, comp_height) * scale) / 2;

            return offset + middleOf(index, (float)fallTime) * scale;
        }

        /// <summary>
        /// Where a keycap's middle draws on the comp, swaying as it falls.
        /// </summary>
        private static Vector2 middleOf(int index, float time)
        {
            int row = index * row_length;

            return new Vector2(
                layout[row + 1] + layout[row + 4] * MathF.Sin(MathF.Tau * layout[row + 5] * time + layout[row + 6]),
                layout[row + 2] + layout[row + 3] * time);
        }

        private partial class FallShape : Drawable
        {
            /// <summary>
            /// The size Segoe UI Bold is rasterised at, in pixels to the em: a capital is about 112 pixels tall, enough for the
            /// nearest keycap's letter on a large screen.
            /// </summary>
            private const float segoe_em = 160;

            private const int glyph_padding = 2;

            private readonly IntroKeycapFall fall;

            private List<LitKeycap>? shown;

            public IReadOnlyList<LitKeycap>? Shown
            {
                get => shown;
                set => shown = value == null ? null : new List<LitKeycap>(value);
            }

            private readonly List<(Quad quad, float tone)> bars = new List<(Quad quad, float tone)>();
            private readonly List<(Quad quad, float tone, Texture texture)> letters = new List<(Quad quad, float tone, Texture texture)>();
            private readonly Glyph?[] glyphs = new Glyph?[26];
            private readonly List<Texture> ownTextures = new List<Texture>();

            private readonly bool[] facing = new bool[6];
            private readonly float[] distances = new float[8];
            private readonly List<Vector2> points = new List<Vector2>();
            private readonly List<Vector2> outline = new List<Vector2>();
            private readonly List<Vector2> clipped = new List<Vector2>();

            private IShader shader = null!;
            private Texture whitePixel = null!;

            public FallShape(IntroKeycapFall fall)
            {
                this.fall = fall;
            }

            [BackgroundDependencyLoader]
            private void load(IRenderer renderer, ShaderManager shaders, FontStore fonts)
            {
                whitePixel = renderer.WhitePixel;
                shader = shaders.Load(VertexShaderDescriptor.TEXTURE_2, FragmentShaderDescriptor.TEXTURE);

                if (!loadSegoeLetters(renderer))
                    loadGameLetters(fonts);
            }

            /// <summary>
            /// The comp's letters are Segoe UI Bold. Where it is installed, as on Windows, each letter is rasterised from it and
            /// its ink measured exactly, so it lands as in the comp: its ink centred on the top, a capital letter_mm tall.
            /// </summary>
            private bool loadSegoeLetters(IRenderer renderer)
            {
                try
                {
                    if (!SystemFonts.TryGet("Segoe UI", out var family) || !family.GetAvailableStyles().Contains(FontStyle.Bold))
                        return false;

                    var font = family.CreateFont(segoe_em, FontStyle.Bold);
                    var options = new TextOptions(font);
                    float mm = letter_mm / TextMeasurer.MeasureBounds("H", options).Height;

                    for (int i = 0; i < glyphs.Length; i++)
                    {
                        string letter = ((char)('A' + i)).ToString();
                        var ink = TextMeasurer.MeasureBounds(letter, options);
                        int width = (int)MathF.Ceiling(ink.Width) + glyph_padding * 2;
                        int height = (int)MathF.Ceiling(ink.Height) + glyph_padding * 2;

                        var image = new RgbaImage(width, height);
                        image.Mutate(c => c.DrawText(letter, font, ImageColour.White, new ImagePoint(glyph_padding - ink.X, glyph_padding - ink.Y)));

                        var texture = renderer.CreateTexture(width, height);
                        texture.SetData(new TextureUpload(image));
                        ownTextures.Add(texture);

                        // The ink starts glyph_padding in from the texture's top left corner.
                        glyphs[i] = new Glyph(texture, new RectangleF((-ink.Width / 2 - glyph_padding) * mm, (-ink.Height / 2 - glyph_padding) * mm, width * mm, height * mm));
                    }

                    return true;
                }
                catch (Exception e)
                {
                    Logger.Log($"The intro's keycap letters could not be drawn in Segoe UI Bold, so they use the game's font: {e.Message}");
                    return false;
                }
            }

            /// <summary>
            /// Without Segoe UI, the game's Torus Bold, each glyph centred on the top in the same way.
            /// </summary>
            private void loadGameLetters(FontStore fonts)
            {
                string font = OsuFont.GetFont(weight: FontWeight.Bold).FontName;
                var capital = fonts.Get(font, 'H');

                if (capital == null || capital.Height <= 0)
                    return;

                float mm = letter_mm / capital.Height;

                for (int i = 0; i < glyphs.Length; i++)
                {
                    var glyph = fonts.Get(font, (char)('A' + i));

                    if (glyph?.Texture == null)
                        continue;

                    glyphs[i] = new Glyph(glyph.Texture, new RectangleF(-glyph.Width / 2 * mm, -glyph.Height / 2 * mm, glyph.Width * mm, glyph.Height * mm));
                }
            }

            protected override void Update()
            {
                base.Update();

                bars.Clear();
                letters.Clear();
                Invalidate(Invalidation.DrawNode);

                if (!fall.IsPresent)
                    return;

                float scale = Math.Max(DrawWidth / comp_width, DrawHeight / comp_height);
                var offset = (DrawSize - new Vector2(comp_width, comp_height) * scale) / 2;
                float time = (float)fall.FallTime;

                if (shown != null)
                {
                    foreach (var lit in shown)
                    {
                        if (lit.Index >= 0 && lit.Index < keycap_letters.Length)
                            addKeycap(lit.Index, time, scale, offset, lit.Near > 0 ? lit.Near : layout[lit.Index * row_length], lit.Tone);
                    }

                    return;
                }

                for (int i = 0; i < keycap_letters.Length; i++)
                {
                    // Skip the ones wholly out of view.
                    var middle = offset + middleOf(i, time) * scale;
                    float reach = reach_mm * pixels_per_mm * layout[i * row_length] * scale;

                    if (middle.X + reach < 0 || middle.X - reach > DrawWidth || middle.Y + reach < 0 || middle.Y - reach > DrawHeight)
                        continue;

                    // Farther keycaps are dimmer, as in the comp.
                    float near = layout[i * row_length];
                    addKeycap(i, time, scale, offset, near, Math.Max(0.45f, 0.45f + 0.55f * (near - 0.25f) / 0.75f));
                }
            }

            /// <summary>
            /// Adds a keycap's bars and letter.
            /// </summary>
            /// <param name="i">Its place in the layout.</param>
            /// <param name="time">Seconds into the fall.</param>
            /// <param name="scale">Drawn pixels per comp pixel.</param>
            /// <param name="offset">Where the comp's top left corner draws.</param>
            /// <param name="near">How big to draw it, as a fraction of its full size: nearer or farther along the line of sight
            /// through its middle than the comp has it, if not its own.</param>
            /// <param name="tone">Its tone, from 0 (black) to 1 (white).</param>
            private void addKeycap(int i, float time, float scale, Vector2 offset, float near, float tone)
            {
                int row = i * row_length;
                var middle = middleOf(i, time);
                var pose = new Pose(near, middle.X, middle.Y, angle(row, 7, time), angle(row, 8, time), angle(row, 9, time), scale, offset);
                var camera = pose.CameraInKeycap();

                for (int f = 0; f < Solid.Normals.Length; f++)
                    facing[f] = Vector3.Dot(Solid.Normals[f], camera) > Solid.Offsets[f];

                // The black solid hides the half of each bar inside it, and the bars along its back. What shows of a bar is
                // what lies beyond a face turned to the camera, and on the outline also what reaches past the outline.
                for (int e = 0; e < Solid.Edges.Length; e++)
                {
                    var edge = Solid.Edges[e];
                    bool seenA = facing[edge.FaceA], seenB = facing[edge.FaceB];

                    if (seenA)
                        addBarBeyond(e, edge.FaceA, pose, tone);

                    if (seenB)
                        addBarBeyond(e, edge.FaceB, pose, tone);

                    if (seenA != seenB)
                        addBarPastOutline(e, seenA ? edge.FaceA : edge.FaceB, pose, tone);
                }

                if (glyphs[keycap_letters[i] - 'A'] is Glyph glyph)
                {
                    var r = glyph.Rectangle;
                    const float z = -half_height - letter_lift_mm;

                    letters.Add((new Quad(
                        pose.Project(new Vector3(r.Left, r.Top, z)),
                        pose.Project(new Vector3(r.Right, r.Top, z)),
                        pose.Project(new Vector3(r.Left, r.Bottom, z)),
                        pose.Project(new Vector3(r.Right, r.Bottom, z))), tone, glyph.Texture));
                }
            }

            /// <summary>
            /// Adds the part of an edge's bar that lies outside the solid beyond one of the edge's faces.
            /// </summary>
            private void addBarBeyond(int edge, int face, Pose pose, float tone)
            {
                var bar = Solid.Bars[edge];
                var normal = Solid.Normals[face];

                for (int c = 0; c < bar.Length; c++)
                    distances[c] = Vector3.Dot(normal, bar[c]) - Solid.Offsets[face];

                points.Clear();

                for (int c = 0; c < bar.Length; c++)
                {
                    if (distances[c] > 0)
                        points.Add(pose.Project(bar[c]));
                }

                foreach (var (a, b) in Solid.BarEdges)
                {
                    if (distances[a] > 0 != distances[b] > 0)
                        points.Add(pose.Project(Vector3.Lerp(bar[a], bar[b], distances[a] / (distances[a] - distances[b]))));
                }

                convexHull(points, outline);
                addPolygon(outline, tone);
            }

            /// <summary>
            /// Adds the part of an outline edge's bar that reaches past the outline, on the side away from the face that shows.
            /// </summary>
            private void addBarPastOutline(int edge, int seenFace, Pose pose, float tone)
            {
                points.Clear();

                foreach (var corner in Solid.Bars[edge])
                    points.Add(pose.Project(corner));

                convexHull(points, outline);

                var from = pose.Project(Solid.Corners[Solid.Edges[edge].A]);
                var to = pose.Project(Solid.Corners[Solid.Edges[edge].B]);
                var inside = pose.Project(Solid.Middles[seenFace]);

                float side(Vector2 p) => (to.X - from.X) * (p.Y - from.Y) - (to.Y - from.Y) * (p.X - from.X);
                float away = side(inside) > 0 ? -1 : 1;

                clipped.Clear();

                for (int k = 0; k < outline.Count; k++)
                {
                    var p = outline[k];
                    var q = outline[(k + 1) % outline.Count];
                    float sp = side(p) * away, sq = side(q) * away;

                    if (sp >= 0)
                        clipped.Add(p);

                    if (sp >= 0 != sq >= 0)
                        clipped.Add(p + (q - p) * (sp / (sp - sq)));
                }

                addPolygon(clipped, tone);
            }

            /// <summary>
            /// Adds a convex polygon as a fan of triangles, each a quad with its last corner doubled.
            /// </summary>
            private void addPolygon(List<Vector2> polygon, float tone)
            {
                for (int k = 1; k + 1 < polygon.Count; k++)
                    bars.Add((new Quad(polygon[0], polygon[k], polygon[k + 1], polygon[k + 1]), tone));
            }

            /// <summary>
            /// The convex hull of <paramref name="input"/>, in order round it, into <paramref name="output"/>.
            /// </summary>
            private static void convexHull(List<Vector2> input, List<Vector2> output)
            {
                output.Clear();

                if (input.Count < 3)
                    return;

                input.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));

                static float turn(Vector2 o, Vector2 a, Vector2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);

                // Lower half, then upper half, each dropping corners that turn the wrong way.
                for (int pass = 0; pass < 2; pass++)
                {
                    int start = output.Count;

                    for (int k = 0; k < input.Count; k++)
                    {
                        var p = input[pass == 0 ? k : input.Count - 1 - k];

                        while (output.Count >= start + 2 && turn(output[^2], output[^1], p) <= 0)
                            output.RemoveAt(output.Count - 1);

                        output.Add(p);
                    }

                    output.RemoveAt(output.Count - 1);
                }
            }

            /// <summary>
            /// A keycap's angle about one axis at a time: its rest angle, wobbling.
            /// </summary>
            /// <param name="row">Where the keycap's row starts in <see cref="layout"/>.</param>
            /// <param name="axis">The rest angle's column: 7 for X, 8 for Y, 9 for Z. Its wobble's size, rate and phase are 3, 6 and 9 further on.</param>
            /// <param name="time">Seconds into the fall.</param>
            private static float angle(int row, int axis, float time)
                => layout[row + axis] + layout[row + axis + 3] * MathF.Sin(MathF.Tau * layout[row + axis + 6] * time + layout[row + axis + 9]);

            protected override DrawNode CreateDrawNode() => new FallDrawNode(this);

            protected override void Dispose(bool isDisposing)
            {
                base.Dispose(isDisposing);

                foreach (var texture in ownTextures)
                    texture.Dispose();
            }

            private class FallDrawNode : DrawNode
            {
                protected new FallShape Source => (FallShape)base.Source;

                private readonly List<(Quad quad, float tone)> bars = new List<(Quad quad, float tone)>();
                private readonly List<(Quad quad, float tone, Texture texture)> letters = new List<(Quad quad, float tone, Texture texture)>();

                private IShader shader = null!;
                private Texture whitePixel = null!;
                private IVertexBatch<TexturedVertex2D>? vertexBatch;

                public FallDrawNode(FallShape source)
                    : base(source)
                {
                }

                public override void ApplyState()
                {
                    base.ApplyState();

                    shader = Source.shader;
                    whitePixel = Source.whitePixel;
                    bars.Clear();
                    bars.AddRange(Source.bars);
                    letters.Clear();
                    letters.AddRange(Source.letters);
                }

                protected override void Draw(IRenderer renderer)
                {
                    base.Draw(renderer);

                    if (bars.Count == 0 && letters.Count == 0)
                        return;

                    vertexBatch ??= renderer.CreateQuadBatch<TexturedVertex2D>(1024, 2);

                    shader.Bind();

                    // No two keycaps overlap, and a letter never reaches its top's edges, so the bars can all go first and the
                    // letters after.
                    foreach (var (quad, tone) in bars)
                        renderer.DrawQuad(whitePixel, toScreen(quad), colour(tone), null, vertexBatch.AddAction);

                    foreach (var (quad, tone, texture) in letters)
                        renderer.DrawQuad(texture, toScreen(quad), colour(tone), null, vertexBatch.AddAction);

                    shader.Unbind();
                }

                private Quad toScreen(Quad quad) => new Quad(
                    Vector2Extensions.Transform(quad.TopLeft, DrawInfo.Matrix),
                    Vector2Extensions.Transform(quad.TopRight, DrawInfo.Matrix),
                    Vector2Extensions.Transform(quad.BottomLeft, DrawInfo.Matrix),
                    Vector2Extensions.Transform(quad.BottomRight, DrawInfo.Matrix));

                /// <summary>
                /// Grey rather than see-through white: the same on the intro's black, and overlapping bar ends stay even.
                /// </summary>
                private ColourInfo colour(float tone)
                {
                    ColourInfo colour = DrawColourInfo.Colour;
                    colour.ApplyChild(new Color4(tone, tone, tone, 1));
                    return colour;
                }

                protected override void Dispose(bool isDisposing)
                {
                    base.Dispose(isDisposing);
                    vertexBatch?.Dispose();
                }
            }
        }

        /// <summary>
        /// A keycap to draw: its place in the layout, how big to draw it as a fraction of its full size (0 for the size the
        /// comp gives it), and its tone from 0 (black) to 1 (white).
        /// </summary>
        public readonly struct LitKeycap
        {
            public readonly int Index;
            public readonly float Near;
            public readonly float Tone;

            public LitKeycap(int index, float near, float tone)
            {
                Index = index;
                Near = near;
                Tone = tone;
            }
        }

        /// <summary>
        /// A letter's texture, and where it goes on the top in millimetres from the top's middle, y down.
        /// </summary>
        private readonly struct Glyph
        {
            public readonly Texture Texture;
            public readonly RectangleF Rectangle;

            public Glyph(Texture texture, RectangleF rectangle)
            {
                Texture = texture;
                Rectangle = rectangle;
            }
        }

        /// <summary>
        /// The keycap as the comp's model is built, in millimetres about its middle, in the comp's axes (x right, y down, z
        /// away from the camera): a frustum with an 18 mm square base 4 mm behind its middle and a 15 mm square top 4 mm in
        /// front of it, and along each of its twelve edges a square bar 0.5 mm thick that runs 0.25 mm past both corners.
        /// </summary>
        private static class Solid
        {
            /// <summary>
            /// The base's corners in order round it, then the top's in the same order.
            /// </summary>
            public static readonly Vector3[] Corners =
            {
                new Vector3(-base_half, -base_half, half_height), new Vector3(base_half, -base_half, half_height),
                new Vector3(base_half, base_half, half_height), new Vector3(-base_half, base_half, half_height),
                new Vector3(-top_half, -top_half, -half_height), new Vector3(top_half, -top_half, -half_height),
                new Vector3(top_half, top_half, -half_height), new Vector3(-top_half, top_half, -half_height),
            };

            /// <summary>
            /// The faces by their corners: the top, the base and the four sides.
            /// </summary>
            private static readonly int[][] faces =
            {
                new[] { 4, 5, 6, 7 }, new[] { 0, 1, 2, 3 },
                new[] { 0, 1, 5, 4 }, new[] { 1, 2, 6, 5 }, new[] { 2, 3, 7, 6 }, new[] { 3, 0, 4, 7 },
            };

            /// <summary>
            /// Each face's plane: the points p with Dot(Normals[f], p) equal to Offsets[f], the normal pointing out of the solid.
            /// </summary>
            public static readonly Vector3[] Normals = new Vector3[6];

            /// <inheritdoc cref="Normals"/>
            public static readonly float[] Offsets = new float[6];

            /// <summary>
            /// Each face's middle.
            /// </summary>
            public static readonly Vector3[] Middles = new Vector3[6];

            /// <summary>
            /// The edges: their two corners and the two faces they join.
            /// </summary>
            public static readonly (int A, int B, int FaceA, int FaceB)[] Edges;

            /// <summary>
            /// Each edge's bar as its eight corners: four round one end, then four round the other in the same order.
            /// </summary>
            public static readonly Vector3[][] Bars;

            /// <summary>
            /// A bar's twelve edges, by its corners.
            /// </summary>
            public static readonly (int, int)[] BarEdges = { (0, 1), (1, 2), (2, 3), (3, 0), (4, 5), (5, 6), (6, 7), (7, 4), (0, 4), (1, 5), (2, 6), (3, 7) };

            static Solid()
            {
                var edges = new Dictionary<(int, int), List<int>>();

                for (int f = 0; f < faces.Length; f++)
                {
                    var p = faces[f].Select(c => Corners[c]).ToArray();
                    var middle = (p[0] + p[1] + p[2] + p[3]) / 4;
                    var normal = Vector3.Normalize(Vector3.Cross(p[1] - p[0], p[2] - p[0]));

                    // The solid's middle is the origin, so an outward normal points away from it.
                    if (Vector3.Dot(normal, middle) < 0)
                        normal = -normal;

                    Normals[f] = normal;
                    Offsets[f] = Vector3.Dot(normal, p[0]);
                    Middles[f] = middle;

                    for (int k = 0; k < 4; k++)
                    {
                        int a = faces[f][k], b = faces[f][(k + 1) % 4];
                        var key = (Math.Min(a, b), Math.Max(a, b));

                        if (!edges.TryGetValue(key, out var joined))
                            edges[key] = joined = new List<int>();

                        joined.Add(f);
                    }
                }

                Edges = edges.Select(e => (e.Key.Item1, e.Key.Item2, e.Value[0], e.Value[1])).ToArray();
                Bars = Edges.Select(e => bar(Corners[e.A], Corners[e.B])).ToArray();
            }

            private static Vector3[] bar(Vector3 from, Vector3 to)
            {
                var along = Vector3.Normalize(to - from);

                // As the model was built: a bar's sides square to the keycap's top, and the sloping side edges' to its x axis.
                var side = Vector3.Normalize(Math.Abs(along.Z) < 0.9f ? Vector3.Cross(along, -Vector3.UnitZ) : Vector3.Cross(along, Vector3.UnitX));
                var other = Vector3.Normalize(Vector3.Cross(along, side));

                var corners = new Vector3[8];
                var ends = new[] { from - along * bar_half_mm, to + along * bar_half_mm };
                var round = new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) };

                for (int end = 0; end < 2; end++)
                {
                    for (int k = 0; k < 4; k++)
                        corners[end * 4 + k] = ends[end] + side * (round[k].Item1 * bar_half_mm) + other * (round[k].Item2 * bar_half_mm);
                }

                return corners;
            }
        }

        /// <summary>
        /// Where one keycap is: its middle in the comp's space, and how it is turned.
        /// </summary>
        private readonly struct Pose
        {
            private readonly Vector3 middle;
            private readonly Vector3 row0, row1, row2;
            private readonly float scale;
            private readonly Vector2 offset;

            /// <param name="near">How big the keycap draws, as a fraction of its full size.</param>
            /// <param name="x">Where its middle draws across the comp.</param>
            /// <param name="y">Where its middle draws down the comp.</param>
            /// <param name="xDegrees">Its turn about X.</param>
            /// <param name="yDegrees">Its turn about Y.</param>
            /// <param name="zDegrees">Its turn about Z.</param>
            /// <param name="scale">Drawn pixels per comp pixel.</param>
            /// <param name="offset">Where the comp's top left corner draws.</param>
            public Pose(float near, float x, float y, float xDegrees, float yDegrees, float zDegrees, float scale, Vector2 offset)
            {
                // Deep enough that the camera draws it at near times its size, with its middle at (x, y).
                middle = new Vector3(
                    comp_width / 2 + (x - comp_width / 2) / near,
                    comp_height / 2 + (y - comp_height / 2) / near,
                    camera_zoom * (1 / near - 1));

                float cx = MathF.Cos(float.DegreesToRadians(xDegrees)), sx = MathF.Sin(float.DegreesToRadians(xDegrees));
                float cy = MathF.Cos(float.DegreesToRadians(yDegrees)), sy = MathF.Sin(float.DegreesToRadians(yDegrees));
                float cz = MathF.Cos(float.DegreesToRadians(zDegrees)), sz = MathF.Sin(float.DegreesToRadians(zDegrees));

                // Turned about Z, then Y, then X: the rows of Rx * Ry * Rz.
                row0 = new Vector3(cy * cz, -cy * sz, sy);
                row1 = new Vector3(cx * sz + sx * sy * cz, cx * cz - sx * sy * sz, -sx * cy);
                row2 = new Vector3(sx * sz - cx * sy * cz, sx * cz + cx * sy * sz, cx * cy);

                this.scale = scale;
                this.offset = offset;
            }

            /// <summary>
            /// Where a point of the keycap draws, given in millimetres from its middle along its own axes.
            /// </summary>
            public Vector2 Project(Vector3 point)
            {
                var p = point * pixels_per_mm;
                var world = middle + new Vector3(Vector3.Dot(row0, p), Vector3.Dot(row1, p), Vector3.Dot(row2, p));
                float f = camera_zoom / (world.Z + camera_zoom);

                return offset + new Vector2(comp_width / 2 + (world.X - comp_width / 2) * f, comp_height / 2 + (world.Y - comp_height / 2) * f) * scale;
            }

            /// <summary>
            /// Where the camera is, in millimetres from the keycap's middle along its own axes.
            /// </summary>
            public Vector3 CameraInKeycap()
            {
                var v = (new Vector3(comp_width / 2, comp_height / 2, -camera_zoom) - middle) / pixels_per_mm;
                return row0 * v.X + row1 * v.Y + row2 * v.Z;
            }
        }

        private const int row_length = 19;

        /// <summary>
        /// The comp's 220 keycaps, one row each: how big it draws (a fraction of its full size, so 1 is the nearest), the middle
        /// of its sway and its height at the start (comp pixels), how fast it falls (pixels a second), its sway's size (pixels),
        /// rate (per second) and phase (radians), its rest angles about X, Y and Z (degrees), and its wobble about each axis:
        /// sizes (degrees), rates (per second) and phases (radians). Laid out so that no two ever overlap.
        /// </summary>
        private static readonly float[] layout =
        {
            0.2526f, 172.76f, -10.26f, 177.639f, 3.35f, 0.173f, 0.332f, -18.1f, 20.28f, -13.98f, 8.04f, 7.16f, 4f, 0.2745f, 0.3144f, 0.1346f, 2.094f, 0.168f, 1.567f,
            0.3058f, 1208.34f, -895.76f, 178.436f, 2.11f, 0.1131f, 3.328f, -4.37f, -22.43f, -8.23f, 9.68f, 7.29f, 3.89f, 0.3044f, 0.2537f, 0.1522f, 1.97f, 0.064f, 4.11f,
            0.9711f, 1355.08f, 987.34f, 229.231f, 10.41f, 0.1352f, 6.095f, 1.78f, 5.71f, -2.61f, 9.09f, 7.76f, 4.84f, 0.2397f, 0.1864f, 0.2167f, 1.548f, 0.691f, 5.104f,
            0.5257f, 125.43f, -914.91f, 198.771f, 6.79f, 0.1828f, 0.193f, -20.4f, 5.28f, 6.08f, 7.68f, 7.07f, 3.49f, 0.4471f, 0.3024f, 0.2795f, 1.85f, 0.719f, 4.295f,
            0.4405f, 1632.11f, -980.31f, 196.482f, 1.94f, 0.1233f, 4.675f, 13.15f, -13.83f, 7.9f, 6.19f, 5.08f, 3.96f, 0.1516f, 0.2082f, 0.102f, 0.066f, 2.132f, 5.581f,
            0.6321f, 859.72f, 1098.84f, 205.183f, 2.2f, 0.1445f, 2.154f, 8.77f, 6.16f, 3.8f, 8.01f, 7.96f, 6.27f, 0.2736f, 0.3827f, 0.1229f, 6.179f, 2.005f, 3.364f,
            0.9904f, 1384.14f, -1306.89f, 232.343f, 5.91f, 0.1876f, 0.151f, -21.89f, 22.13f, 0.34f, 7.16f, 5.48f, 4.3f, 0.1556f, 0.3984f, 0.2413f, 4.84f, 3.027f, 6.026f,
            0.2692f, 280.02f, 696.27f, 175.993f, 2.21f, 0.0987f, 5.648f, -22.25f, -11.92f, -1.6f, 5.21f, 8.43f, 6.45f, 0.276f, 0.2948f, 0.2213f, 1.377f, 2.427f, 4.803f,
            0.2516f, 938.41f, -486.23f, 175.978f, 0.53f, 0.1272f, 2.676f, 4.98f, 13.56f, 3.08f, 8.31f, 5.84f, 6.43f, 0.2303f, 0.4358f, 0.1123f, 4.643f, 2.936f, 5.143f,
            0.772f, 1646.37f, -63.22f, 213.362f, 0.26f, 0.0891f, 1.663f, -20.83f, 22.51f, -6.08f, 9.93f, 7.8f, 5.74f, 0.1896f, 0.2933f, 0.2227f, 0.668f, 5.193f, 2.562f,
            0.9224f, 971.95f, -977.15f, 229.105f, 1.05f, 0.1068f, 1.117f, 24.42f, -21.54f, -1.43f, 8.63f, 9.85f, 6.51f, 0.3322f, 0.3071f, 0.1544f, 1.951f, 1.073f, 0.444f,
            0.987f, 463.54f, -455.64f, 224.39f, 0.94f, 0.1638f, 2.438f, 5.2f, -10.52f, 13.89f, 7.88f, 9f, 6.84f, 0.2316f, 0.4191f, 0.2301f, 5.405f, 1.007f, 5.199f,
            0.2514f, 836.01f, 728f, 180.988f, 3.31f, 0.1399f, 2.466f, -11.9f, 24.24f, -18.96f, 9.34f, 7.87f, 6.19f, 0.183f, 0.2771f, 0.2954f, 2.178f, 1.502f, 5.896f,
            0.4297f, 1725.76f, -614.65f, 186.26f, 4.34f, 0.1205f, 0.846f, 7.6f, 1.79f, 1.73f, 9.93f, 5.38f, 3.67f, 0.3067f, 0.2346f, 0.2555f, 0.355f, 3.35f, 4.368f,
            0.6996f, 1305.88f, 765.78f, 210.59f, 2.4f, 0.0987f, 5.719f, -12.69f, 15.6f, -11.83f, 7.53f, 8.93f, 6.65f, 0.1847f, 0.1654f, 0.1627f, 0.158f, 4.072f, 4.328f,
            0.5386f, 1155.67f, -662.07f, 200.634f, 1.09f, 0.1164f, 4.657f, 22.89f, -2.63f, 15.86f, 9.91f, 5.91f, 4.97f, 0.2868f, 0.3498f, 0.2465f, 0.553f, 0.198f, 1.129f,
            0.4037f, 1045.76f, 0.64f, 183.17f, 3.89f, 0.1143f, 6.064f, 24f, -9.84f, 0.75f, 8.46f, 7.67f, 3.27f, 0.3642f, 0.4352f, 0.2999f, 0.688f, 0.332f, 3.155f,
            0.2583f, 1264.31f, -40.13f, 182.754f, 2.68f, 0.0975f, 1.026f, 19.27f, -5.81f, -17.93f, 9.95f, 7.26f, 3.46f, 0.2608f, 0.1519f, 0.1682f, 1.593f, 3.942f, 2.923f,
            0.7195f, 41.95f, 8.35f, 205.858f, 5.21f, 0.1673f, 1.068f, -16.91f, 8.57f, -13.17f, 7.9f, 9.05f, 4.25f, 0.2852f, 0.3733f, 0.199f, 1.621f, 1.635f, 5.314f,
            0.8693f, 1936.73f, 664.25f, 216.292f, 1.29f, 0.1518f, 5.253f, 8.02f, -15.31f, -19.9f, 8.69f, 7.32f, 5.37f, 0.2338f, 0.4383f, 0.1483f, 3.919f, 0.714f, 3.797f,
            0.4725f, 1514.72f, 742.96f, 193.175f, 2.03f, 0.1965f, 0.823f, -8.61f, 20.1f, 14.39f, 9.08f, 7.43f, 5.03f, 0.2784f, 0.3423f, 0.2954f, 5.373f, 4.984f, 3.383f,
            0.265f, 152.91f, 489.2f, 174.635f, 2.75f, 0.1415f, 5.108f, 20.78f, 24.27f, -2.31f, 5.61f, 6.59f, 5.32f, 0.3582f, 0.183f, 0.2355f, 0.357f, 4.112f, 5.727f,
            0.3342f, 1217.41f, 222.99f, 178.329f, 0.21f, 0.1312f, 4.566f, 22.44f, 2.78f, 17.83f, 8.65f, 8.92f, 3.24f, 0.2997f, 0.3835f, 0.1861f, 3.886f, 0.335f, 0.996f,
            0.2683f, 308.03f, -875.04f, 183.589f, 0.46f, 0.1411f, 3.255f, -10.41f, 17.61f, -12.29f, 9.65f, 9.06f, 5.8f, 0.3899f, 0.3164f, 0.2617f, 2.453f, 1.909f, 5.77f,
            0.3728f, 1165.72f, 57.17f, 185.736f, 3.66f, 0.1014f, 2.899f, 11.78f, -14.28f, -18.72f, 5.61f, 9.35f, 6.22f, 0.3853f, 0.1569f, 0.2592f, 4.848f, 4.285f, 0.821f,
            0.2502f, 308.12f, 154.11f, 175.736f, 0.1f, 0.144f, 1.015f, 18.19f, 5.39f, -16.97f, 7.57f, 6.72f, 4.88f, 0.2539f, 0.3576f, 0.2998f, 0.391f, 0.296f, 3.894f,
            0.9583f, 1496.4f, -911.78f, 224.524f, 1.61f, 0.1683f, 2.845f, 22.29f, -4.21f, -17.44f, 7.68f, 7.06f, 4f, 0.376f, 0.4324f, 0.1023f, 2.211f, 4.393f, 1.961f,
            0.2515f, 953.1f, -248.21f, 178.011f, 2.49f, 0.1115f, 0.208f, 13.19f, -14.91f, -17.79f, 6.36f, 6.9f, 5.76f, 0.286f, 0.3744f, 0.1873f, 0.241f, 3.173f, 0.917f,
            0.3719f, 1642f, 830.06f, 181.362f, 3.45f, 0.1615f, 0.89f, 11.53f, 14.18f, -15.18f, 8.41f, 5.26f, 3.93f, 0.2308f, 0.318f, 0.2503f, 6.051f, 4.442f, 5.831f,
            0.3707f, 1047.06f, -1143.26f, 181.92f, 3.45f, 0.1323f, 3.943f, 14.24f, 7.24f, -8.2f, 5.17f, 7.96f, 4.87f, 0.3084f, 0.2976f, 0.2039f, 2.912f, 3.379f, 0.056f,
            0.9297f, 847.08f, 68.73f, 220.535f, 1.93f, 0.181f, 4.904f, 6.5f, -9.26f, 2.87f, 8.36f, 5.05f, 5.71f, 0.2452f, 0.2278f, 0.2338f, 5.489f, 0.419f, 4.735f,
            0.8351f, 1134.92f, -449.18f, 222.826f, 7.85f, 0.1279f, 4f, 4.68f, 23.62f, 6.87f, 7.68f, 7.47f, 5.39f, 0.3522f, 0.3417f, 0.2687f, 1.852f, 4.378f, 6.248f,
            0.3224f, 1923.97f, 973.25f, 185.59f, 2.4f, 0.1673f, 3.635f, -1.58f, 0.96f, 1.6f, 5.72f, 5.1f, 6.46f, 0.3217f, 0.2865f, 0.2972f, 2.35f, 5.642f, 4.464f,
            0.9013f, 1973.4f, -423.25f, 224.362f, 3.75f, 0.0906f, 1.882f, 12.12f, 18.01f, -3.66f, 9.53f, 7.72f, 3.39f, 0.3951f, 0.1872f, 0.212f, 4.27f, 4.554f, 3.751f,
            0.2603f, 1802.38f, -16.96f, 179.003f, 0.69f, 0.1163f, 2.895f, -7.97f, 8.06f, -1.53f, 8.84f, 5.66f, 3.44f, 0.1539f, 0.3775f, 0.1884f, 4.106f, 4.404f, 6.193f,
            0.2723f, 455.71f, 176.11f, 174.036f, 0.28f, 0.1927f, 4.792f, 18.7f, 6.78f, 6.71f, 7.76f, 6.34f, 4.28f, 0.4324f, 0.2738f, 0.1212f, 4.3f, 4.69f, 4.881f,
            0.3114f, 180.23f, -1100.49f, 183.322f, 2.21f, 0.0861f, 6.137f, -23.33f, -24.24f, -4.98f, 7.31f, 9.83f, 5.46f, 0.3063f, 0.2611f, 0.175f, 5.333f, 0.622f, 1.721f,
            0.3949f, 1115.85f, 994.17f, 182.433f, 3.51f, 0.1065f, 5.866f, 13.23f, -7.05f, 4.38f, 9.27f, 7.68f, 6.74f, 0.3716f, 0.4451f, 0.1487f, 5.149f, 1.775f, 3.052f,
            0.4269f, 296.85f, -491.07f, 189.085f, 2.38f, 0.0891f, 1.111f, -9.27f, -16.7f, 9.03f, 8.25f, 5.31f, 6.35f, 0.3803f, 0.4007f, 0.2902f, 2.239f, 4.813f, 1.774f,
            0.5973f, 639.28f, 885.08f, 201.319f, 0.81f, 0.1043f, 4.196f, -6.6f, -7.67f, -7.77f, 7.71f, 5.19f, 5.79f, 0.4034f, 0.1629f, 0.1483f, 6.162f, 3.588f, 2.59f,
            0.323f, 1333.66f, 541.88f, 185.883f, 2.3f, 0.1244f, 4.088f, 22.71f, -18.24f, 2.83f, 8.33f, 5.31f, 4.02f, 0.3435f, 0.2046f, 0.119f, 6.114f, 5.982f, 5.251f,
            0.581f, 78.66f, -1093.28f, 204.473f, 5.9f, 0.0917f, 3.558f, 22.8f, 8.31f, -4.87f, 6.75f, 6.42f, 6.22f, 0.2368f, 0.2218f, 0.2939f, 4.961f, 4.107f, 2.034f,
            0.3134f, 3.5f, -463.16f, 180.949f, 2.31f, 0.1268f, 0.562f, 0.58f, -10.28f, 13.81f, 5.82f, 9.65f, 4.31f, 0.1573f, 0.3947f, 0.2305f, 3.966f, 1.059f, 0.026f,
            0.3128f, 9.77f, 584.45f, 183.612f, 3.29f, 0.163f, 0.226f, 15.04f, 19.63f, 8.39f, 6.7f, 6.27f, 4.85f, 0.2173f, 0.2814f, 0.2321f, 5.582f, 0.316f, 4.406f,
            0.2825f, 233.08f, 272.21f, 178.501f, 2.16f, 0.143f, 1.253f, -24.18f, -13.41f, 15.53f, 5.22f, 5.09f, 5.91f, 0.2718f, 0.3701f, 0.2957f, 2.959f, 5.051f, 4.658f,
            0.5178f, 96.04f, -423.28f, 191.352f, 2.59f, 0.1864f, 4.873f, -4.5f, -6.65f, 3.39f, 8.37f, 9.41f, 6.22f, 0.2753f, 0.3844f, 0.257f, 0.789f, 0.979f, 4.953f,
            0.2524f, -26.51f, 510.01f, 177.786f, 2.54f, 0.1603f, 5.759f, -3.17f, 13.65f, 1.17f, 9.56f, 6.68f, 4.09f, 0.1686f, 0.325f, 0.1159f, 0.993f, 2.597f, 3.178f,
            0.7476f, 517.65f, -669.68f, 214.718f, 7.58f, 0.1683f, 2.858f, -14.07f, -14.44f, -6.14f, 6.48f, 9.18f, 3.72f, 0.2696f, 0.445f, 0.1441f, 0.935f, 4.278f, 1.24f,
            0.3502f, 1285.08f, 332.16f, 183.598f, 1.82f, 0.0915f, 1.464f, -0.25f, 23.55f, -8.34f, 5.27f, 6.39f, 6.1f, 0.2598f, 0.3528f, 0.1497f, 2.821f, 0.885f, 5.323f,
            0.3055f, 760.04f, 884.1f, 179.435f, 0.05f, 0.0914f, 3.002f, 17.55f, 21.95f, -10.97f, 6.86f, 5.33f, 4.48f, 0.3419f, 0.4391f, 0.2813f, 2.569f, 5.743f, 2.735f,
            0.2842f, 878.18f, 867.41f, 184.787f, 2.32f, 0.1458f, 5.442f, 5.11f, 20.95f, -6f, 8.77f, 7.5f, 6.58f, 0.3473f, 0.4468f, 0.2048f, 2.92f, 1.066f, 4.555f,
            0.2984f, 1729.16f, -785.99f, 176.338f, 2.87f, 0.1204f, 5.805f, 6.8f, -0.91f, -13.68f, 9.14f, 7.26f, 6.19f, 0.369f, 0.3107f, 0.2762f, 0.963f, 1.919f, 1.497f,
            0.829f, 706.7f, -872.97f, 219.729f, 10.61f, 0.0805f, 4.615f, 20.53f, 6.2f, -12.75f, 9.6f, 8.31f, 4.38f, 0.4172f, 0.4383f, 0.2395f, 5.403f, 3.256f, 1.336f,
            0.294f, 1428.67f, 113.84f, 182.983f, 2.98f, 0.1784f, 5.708f, -4.86f, 19.48f, -15.37f, 8.74f, 7.1f, 3.45f, 0.2456f, 0.3313f, 0.1676f, 2.4f, 0.388f, 4.163f,
            0.3047f, 140.96f, 1008.15f, 185.525f, 0.48f, 0.0908f, 1.831f, 4.92f, -14.12f, 3.16f, 5.36f, 5.46f, 6.03f, 0.433f, 0.1633f, 0.1586f, 3.645f, 3.741f, 3.303f,
            0.3342f, 1371.03f, -331.36f, 185.794f, 0.67f, 0.1452f, 5.003f, 12.67f, -7.08f, 19.27f, 8.13f, 6.62f, 6.51f, 0.3979f, 0.1501f, 0.264f, 2.634f, 4.372f, 4.702f,
            0.3946f, 1746.96f, 347.21f, 193.131f, 2.43f, 0.1957f, 4.059f, -22.68f, -21.15f, -8.45f, 7.04f, 6.38f, 4.81f, 0.2231f, 0.3281f, 0.1048f, 6.173f, 6.275f, 3.009f,
            0.8914f, 439.74f, 740.89f, 220.861f, 12.07f, 0.1149f, 4.758f, -0.77f, -10.77f, 6.24f, 9.36f, 5.57f, 3.86f, 0.4204f, 0.2885f, 0.2565f, 3.557f, 4.112f, 4.784f,
            0.4074f, -27.3f, -1116.2f, 191.226f, 0.94f, 0.0818f, 5.599f, -9.57f, 17.06f, -11.87f, 5.05f, 5.15f, 4.23f, 0.3291f, 0.3779f, 0.1529f, 3.537f, 5.507f, 5.826f,
            0.4912f, 755.56f, -295.51f, 188.951f, 4.04f, 0.0815f, 2.019f, 13.14f, -4.3f, 12.73f, 9.9f, 7.19f, 5.82f, 0.2771f, 0.2321f, 0.175f, 5.941f, 0.712f, 0.101f,
            0.7408f, 1971.79f, -74.13f, 216.214f, 6.53f, 0.1965f, 5.034f, 9.43f, -19.54f, 16.89f, 9.48f, 5.4f, 4.88f, 0.22f, 0.2365f, 0.1049f, 2.865f, 5.986f, 1.927f,
            0.2529f, 1279.39f, -612.68f, 181.528f, 0.89f, 0.1837f, 1.669f, 2.22f, -6.48f, -15.14f, 7.88f, 5.09f, 4.32f, 0.166f, 0.153f, 0.199f, 1.005f, 0.223f, 3.04f,
            0.2505f, 663.32f, 638.38f, 179.7f, 2.67f, 0.1584f, 2.238f, 19f, -5.62f, -19.07f, 9.72f, 9.56f, 5.13f, 0.3499f, 0.2003f, 0.287f, 3.989f, 6.233f, 1.582f,
            0.2633f, 1202.69f, 497.15f, 177.966f, 1.22f, 0.1436f, 5.022f, -17.29f, 20.74f, 13.51f, 8.3f, 7.04f, 6.71f, 0.2812f, 0.3804f, 0.22f, 1.789f, 3.363f, 4.423f,
            0.2501f, 524.13f, 468.18f, 176.425f, 3.24f, 0.1133f, 5.919f, -13.86f, -6.87f, 11.56f, 7.04f, 6.78f, 3.35f, 0.2503f, 0.3946f, 0.1937f, 1.589f, 4.261f, 2.457f,
            0.2512f, 257.13f, 532.12f, 175.186f, 0.55f, 0.1197f, 3.663f, -10.27f, 5.95f, 17.46f, 6.6f, 8.7f, 5.75f, 0.3933f, 0.4097f, 0.1553f, 1.84f, 1.647f, 3.842f,
            0.2872f, 1801.23f, 893.13f, 177.497f, 1.95f, 0.1365f, 0.326f, 21.96f, 1.68f, 5.36f, 7.87f, 5.95f, 3.21f, 0.4319f, 0.1566f, 0.1637f, 6.278f, 2.263f, 1.878f,
            0.6203f, 1471.74f, 252.03f, 199.445f, 5.98f, 0.1412f, 5.773f, -0.14f, 10.51f, 3.91f, 9.26f, 7.47f, 3.89f, 0.2052f, 0.1933f, 0.2947f, 4.422f, 3.324f, 5.05f,
            0.5703f, 1658.34f, 662.1f, 204.659f, 7.63f, 0.1285f, 0.937f, -14.62f, 13.51f, 1.79f, 9.79f, 6.08f, 3.94f, 0.3884f, 0.3001f, 0.2129f, 1.467f, 3.02f, 5.447f,
            0.4273f, 1625.92f, 1014.22f, 194.033f, 2.83f, 0.1537f, 4.934f, 3f, 3.12f, 12.54f, 9.64f, 9.21f, 4.87f, 0.3682f, 0.2021f, 0.1482f, 0.581f, 3.561f, 4.165f,
            0.3157f, 1246.78f, -685.51f, 177.709f, 1.07f, 0.1224f, 4.022f, -17.65f, 7.9f, -12.3f, 7.21f, 7.78f, 3.85f, 0.2074f, 0.3613f, 0.2034f, 1.716f, 2.514f, 3.235f,
            0.2788f, 839.09f, -350.09f, 181.127f, 1.15f, 0.1874f, 5.082f, 3.11f, -15.46f, 9.45f, 8.18f, 7.68f, 6.14f, 0.4096f, 0.384f, 0.2751f, 2.551f, 4.697f, 1.129f,
            0.2518f, 336.41f, -588.57f, 174.501f, 3.32f, 0.0889f, 3.629f, -6.85f, -10.11f, 8.24f, 9.95f, 5.26f, 6.01f, 0.4032f, 0.426f, 0.1813f, 2.939f, 2.412f, 3.456f,
            0.5038f, -46.63f, -218.85f, 196.927f, 4.87f, 0.1498f, 2.108f, 12.86f, 19.87f, -12.19f, 7.22f, 6.71f, 6.12f, 0.242f, 0.3617f, 0.1393f, 6.024f, 2.22f, 2.904f,
            0.4193f, 261.52f, -382.3f, 193.943f, 5.23f, 0.0942f, 0.03f, 22.76f, 1.93f, -17.98f, 5.28f, 6.56f, 3.31f, 0.4456f, 0.2254f, 0.1693f, 0.351f, 5.129f, 2.004f,
            0.2804f, 670.06f, -925.99f, 176.755f, 0.79f, 0.0923f, 1.779f, 10.15f, 13.58f, 10.14f, 6.98f, 8.07f, 3.72f, 0.1982f, 0.166f, 0.1607f, 4.064f, 3.847f, 1.005f,
            0.4696f, 1869.94f, -557.96f, 194.227f, 5.71f, 0.116f, 0.499f, -10.8f, -8.32f, -4.37f, 6.06f, 5.31f, 3.09f, 0.2755f, 0.1942f, 0.1146f, 5.192f, 4.802f, 2.655f,
            0.2698f, 1055.81f, 356.43f, 175.729f, 2.75f, 0.1645f, 3.948f, -15.46f, 18.42f, 14.64f, 8.16f, 6.87f, 4.09f, 0.3198f, 0.4166f, 0.2114f, 1.236f, 3.386f, 5.542f,
            0.2552f, 442.71f, -727.82f, 174.992f, 1.44f, 0.0994f, 1.446f, -16.88f, -12.68f, 0.97f, 7.48f, 8.52f, 3.9f, 0.4319f, 0.3019f, 0.216f, 1.369f, 6.118f, 1.83f,
            0.2507f, 656.4f, 21.29f, 177.151f, 3.04f, 0.1647f, 1.417f, -21.01f, -16.34f, -9.91f, 5.53f, 5.49f, 4.76f, 0.4307f, 0.2226f, 0.2852f, 5.214f, 0.83f, 5.216f,
            0.2623f, 592.1f, 288.83f, 177.174f, 1.45f, 0.1361f, 1.712f, -2.58f, -15.11f, -1.44f, 7.38f, 9.65f, 5.92f, 0.2354f, 0.1643f, 0.2865f, 2.779f, 2.086f, 2.77f,
            0.2543f, 1123.3f, 574.22f, 174.349f, 0.46f, 0.0893f, 2.85f, -13.95f, 7.97f, -13.47f, 5.93f, 8.42f, 6.31f, 0.1783f, 0.222f, 0.1071f, 2.066f, 0.489f, 4.359f,
            0.5032f, 398.02f, 1140.07f, 200.64f, 1.16f, 0.1094f, 5.899f, 23.04f, 22.58f, 1.54f, 9.22f, 6.63f, 4.82f, 0.3567f, 0.262f, 0.1129f, 5.11f, 5.869f, 5.237f,
            0.2547f, 1846.64f, 246.16f, 182.982f, 2.72f, 0.0801f, 2.102f, -0.39f, -5.95f, 0.76f, 5.15f, 8.83f, 4.71f, 0.1655f, 0.3454f, 0.2188f, 0.024f, 2.566f, 3.596f,
            0.2657f, 199.32f, 120.07f, 183.778f, 0.34f, 0.1208f, 0.873f, -19.04f, -20.62f, -3.96f, 7.58f, 8.56f, 4.06f, 0.226f, 0.1608f, 0.2095f, 4.705f, 3.445f, 2.293f,
            0.2992f, 1728.74f, -173.1f, 185.789f, 0.31f, 0.1866f, 6.01f, -24.85f, -0.89f, 1.5f, 5.29f, 7.03f, 5.17f, 0.3793f, 0.4121f, 0.2609f, 0.175f, 0.959f, 3.49f,
            0.4052f, 1033.65f, 809.09f, 189.592f, 5.47f, 0.1142f, 4.832f, -23.32f, 14.62f, -5.73f, 9.19f, 5.5f, 5.88f, 0.4357f, 0.3503f, 0.1225f, 1.741f, 1.305f, 1.931f,
            0.4526f, 849.79f, 366.91f, 195.559f, 2.88f, 0.185f, 3.749f, 2.77f, -11.08f, 1.19f, 8.62f, 8.62f, 4.16f, 0.3292f, 0.1898f, 0.1414f, 5.312f, 1.85f, 4.748f,
            0.7582f, 1028.1f, -1127.85f, 209.221f, 4.16f, 0.1335f, 2.345f, -9.42f, 12.49f, 19.3f, 7.46f, 5.35f, 5.15f, 0.2988f, 0.4157f, 0.1462f, 0.116f, 2.162f, 1.94f,
            0.4834f, 407.71f, -1017.51f, 198.452f, 4.34f, 0.1331f, 5.853f, 5.11f, 0.99f, 1.41f, 7.6f, 8.47f, 5.04f, 0.2281f, 0.4301f, 0.259f, 2.684f, 3.573f, 2.547f,
            0.3657f, 1644.7f, 387.87f, 181.472f, 4.11f, 0.1313f, 3.394f, 9.95f, -10f, 15.59f, 7.6f, 6.6f, 4.6f, 0.2627f, 0.2575f, 0.2924f, 2.104f, 2.859f, 2.294f,
            0.2683f, 1894.71f, -839.82f, 183.565f, 2.92f, 0.1949f, 5.061f, 14.65f, -17.81f, 11.65f, 9.91f, 7.09f, 3.61f, 0.259f, 0.2703f, 0.1077f, 2.204f, 0.216f, 5.447f,
            0.5094f, 436.15f, 506.01f, 198.416f, 6.18f, 0.0855f, 4.71f, 4.8f, 6.33f, -13.25f, 8.75f, 5.21f, 5.73f, 0.3217f, 0.2777f, 0.267f, 3.433f, 1.872f, 2.69f,
            0.2515f, 976.58f, -378.86f, 174.147f, 1.69f, 0.1844f, 6.046f, 17.85f, -8.12f, 2.68f, 9.55f, 5.54f, 6.35f, 0.2417f, 0.3796f, 0.1207f, 1.483f, 2.66f, 5.801f,
            0.2884f, 512.35f, -899.3f, 180.541f, 0.5f, 0.0913f, 2.347f, 14.51f, -11.04f, 3.53f, 5.39f, 7.33f, 3.43f, 0.2552f, 0.3246f, 0.1531f, 0.554f, 1.121f, 1.913f,
            0.2542f, 946.91f, 554.55f, 175.062f, 2.68f, 0.1867f, 4.482f, -6.43f, 18.2f, -6.81f, 9.17f, 6.01f, 4.76f, 0.2875f, 0.1732f, 0.2795f, 0.542f, 2.301f, 1.443f,
            0.2504f, 1343.05f, 28.61f, 182.832f, 2.21f, 0.0988f, 1.799f, 18.92f, 3.49f, 2.33f, 9.77f, 7.73f, 3.44f, 0.2424f, 0.3428f, 0.1985f, 1.283f, 3.262f, 1.824f,
            0.3368f, 1926.66f, 258.91f, 185.309f, 1.25f, 0.1407f, 2.36f, 15.31f, 21.31f, -13.93f, 8.16f, 5.16f, 3.02f, 0.1567f, 0.1817f, 0.2098f, 5.667f, 5.641f, 1.453f,
            0.2508f, 1351.04f, -424.38f, 178.452f, 0.98f, 0.1681f, 4.528f, -14.87f, -13.13f, -16.84f, 9.54f, 9.52f, 6.3f, 0.3125f, 0.2317f, 0.2895f, 5.203f, 0.696f, 2.896f,
            0.571f, 540.16f, 1108.38f, 205.768f, 4.31f, 0.0849f, 1.737f, 22.93f, 14f, 8.91f, 9.21f, 7.8f, 4.09f, 0.1681f, 0.3241f, 0.1932f, 1.147f, 4.722f, 1.312f,
            0.25f, 643.05f, -117.13f, 176.785f, 3.09f, 0.1021f, 5.815f, -11.72f, -1.14f, -5.34f, 6.15f, 8.04f, 3.1f, 0.3829f, 0.4048f, 0.2194f, 0.809f, 4.747f, 3.219f,
            0.2561f, 1849.84f, -621.04f, 177.888f, 2.03f, 0.0927f, 5.918f, -21.85f, -12.9f, -9.69f, 8.79f, 9.29f, 4.26f, 0.3536f, 0.2849f, 0.168f, 0.568f, 4.698f, 3.315f,
            0.2546f, 853.63f, -458.32f, 176.947f, 0.54f, 0.1397f, 3.391f, 18.75f, -12.96f, 18.91f, 7.25f, 5.61f, 4.51f, 0.1832f, 0.1535f, 0.2559f, 1.284f, 0.161f, 3.829f,
            0.3022f, 1943.6f, 1108.88f, 185.988f, 4.04f, 0.1301f, 5.529f, -23.74f, -12.76f, 1.47f, 5.99f, 8.45f, 4.05f, 0.1981f, 0.28f, 0.1882f, 3.632f, 2.749f, 3.201f,
            0.266f, 228.92f, 391.31f, 176.459f, 0.84f, 0.0992f, 1.644f, -9.51f, 17.38f, 0.15f, 5.03f, 5.26f, 5.41f, 0.4169f, 0.282f, 0.1195f, 3.418f, 1.437f, 2.326f,
            0.2502f, 1381.76f, -128.21f, 176.109f, 2.1f, 0.1649f, 1.668f, 8.84f, 11.58f, 4.13f, 6.66f, 9.02f, 4.58f, 0.4475f, 0.1627f, 0.29f, 4.51f, 0.701f, 1.017f,
            0.296f, 668.82f, -889.42f, 185.786f, 1.14f, 0.0967f, 6.124f, -7.8f, -19.13f, -5.68f, 8.24f, 6.79f, 6.47f, 0.4237f, 0.1728f, 0.2096f, 4.164f, 4.354f, 2.275f,
            0.42f, 489.26f, -43.66f, 186.881f, 1.02f, 0.1425f, 0.367f, 3.94f, 1.43f, 6.37f, 6.32f, 6.39f, 5.07f, 0.4013f, 0.406f, 0.1519f, 0.007f, 4.745f, 0.84f,
            0.5264f, 1190.29f, 1100.48f, 194.947f, 5.56f, 0.1674f, 3.372f, 12.59f, -22.72f, -6.13f, 8.37f, 5.05f, 6.29f, 0.2599f, 0.4147f, 0.1373f, 5.804f, 4.739f, 3.963f,
            0.2503f, 374.71f, 43.04f, 175.862f, 0.45f, 0.1203f, 5.759f, -2.79f, -20.9f, 0.05f, 9.22f, 5.32f, 4.4f, 0.2647f, 0.414f, 0.2272f, 5.262f, 4.054f, 4.268f,
            0.3791f, 585.73f, -1181.34f, 188.08f, 3.94f, 0.1218f, 4.246f, 5.5f, 9.8f, -18.91f, 8.83f, 6.8f, 5.25f, 0.4106f, 0.2355f, 0.2638f, 3.322f, 5.754f, 4.74f,
            0.2885f, 1634.87f, 283.34f, 181.12f, 0.41f, 0.1758f, 4.254f, -17.68f, -10.52f, -0.72f, 5.37f, 8.7f, 3.36f, 0.4023f, 0.3333f, 0.1471f, 3.051f, 0.298f, 1.023f,
            0.2508f, 349.44f, 1032.64f, 177.485f, 1.19f, 0.1401f, 4.025f, 11.4f, 1.76f, 17.18f, 9.74f, 8.13f, 4.98f, 0.1934f, 0.4108f, 0.2048f, 5.418f, 5.261f, 5.188f,
            0.7103f, 1544.14f, 486.28f, 205.041f, 1.86f, 0.1482f, 0.114f, -7.52f, -12.6f, 9.47f, 5.57f, 5.8f, 4.16f, 0.2894f, 0.1848f, 0.2818f, 0.335f, 1.641f, 3.542f,
            0.4044f, 166.69f, -223.64f, 188.809f, 3.2f, 0.1314f, 3.558f, 20.59f, -11.73f, 13.69f, 7.47f, 9.74f, 4.52f, 0.3958f, 0.1502f, 0.2208f, 0.612f, 3.441f, 1.282f,
            0.2734f, 1189.3f, 621.35f, 181.127f, 2.82f, 0.1289f, 5.428f, 23.74f, 16.55f, 10.52f, 9.76f, 6.06f, 5.69f, 0.2813f, 0.1688f, 0.2175f, 5.136f, 4.432f, 0.726f,
            0.2658f, 780.89f, 553.24f, 175.365f, 2.84f, 0.105f, 3.532f, 7.98f, -5.6f, 16.04f, 8.09f, 5.53f, 5.63f, 0.1724f, 0.2062f, 0.1299f, 2.5f, 4.111f, 2.727f,
            0.451f, 1365.06f, 405.3f, 190.514f, 4.23f, 0.1906f, 4.461f, -9.89f, -22.33f, 12.99f, 6.96f, 7.3f, 4.6f, 0.3685f, 0.2767f, 0.2361f, 4.864f, 4.177f, 4.944f,
            0.2521f, 145.32f, 846.24f, 174.361f, 2.34f, 0.1179f, 2.427f, -5.12f, -15.29f, -6.2f, 9.87f, 8.16f, 3.97f, 0.3482f, 0.3281f, 0.1978f, 0.588f, 1.331f, 0.772f,
            0.2536f, 1084.98f, 678.02f, 181.727f, 1.86f, 0.1039f, 4.737f, -9.03f, -24.68f, 10.6f, 7.12f, 8.95f, 3.67f, 0.3907f, 0.2642f, 0.1481f, 4.911f, 3.568f, 1.877f,
            0.2545f, 955.92f, 451.24f, 175.692f, 2.46f, 0.1181f, 3.945f, -9.08f, -20.64f, 10.57f, 7.6f, 5.93f, 5.83f, 0.3104f, 0.4375f, 0.1645f, 2.553f, 0.179f, 5.2f,
            0.3125f, 637.99f, 527.12f, 176.797f, 3.53f, 0.1864f, 1.393f, -7.12f, 23.22f, -11.03f, 7.1f, 6.3f, 6.95f, 0.2859f, 0.2315f, 0.1969f, 5.765f, 3.02f, 2.057f,
            0.3809f, 256.71f, -1023.31f, 185.863f, 5f, 0.1074f, 4.029f, 16.81f, -7.06f, -19.82f, 5.58f, 9.86f, 4.57f, 0.3901f, 0.1923f, 0.248f, 5.688f, 4.107f, 2.05f,
            0.25f, 994.79f, 994.92f, 182.441f, 1.94f, 0.1782f, 4.929f, -1.33f, -6.48f, -13.7f, 9.05f, 8.36f, 6.97f, 0.2606f, 0.1797f, 0.268f, 2.806f, 4.626f, 4.585f,
            0.28f, 800.92f, -131.97f, 176.365f, 2.78f, 0.1552f, 3.949f, -6.25f, -9.23f, 12.73f, 6.78f, 8.32f, 3.18f, 0.3712f, 0.2868f, 0.2979f, 4.22f, 0.761f, 0.58f,
            0.2526f, 1732.07f, -273.85f, 176.924f, 0.73f, 0.1712f, 5.661f, 14.72f, -1.11f, 6.46f, 9.97f, 5.48f, 5.68f, 0.4051f, 0.3965f, 0.1345f, 1.057f, 3.573f, 2.934f,
            0.3218f, 89.81f, -597.33f, 185.675f, 3.11f, 0.1722f, 0.915f, -12.62f, -4.89f, 5.9f, 9.91f, 7.83f, 4.83f, 0.3005f, 0.4026f, 0.2553f, 2.875f, 6.064f, 0.554f,
            0.2963f, 1430.3f, -463.57f, 179.922f, 4f, 0.1966f, 0.353f, -3.82f, 19.4f, -7f, 5.61f, 8.86f, 3.33f, 0.1674f, 0.2986f, 0.1653f, 2.142f, 4.643f, 3.189f,
            0.3076f, 63.14f, 712.91f, 181.189f, 3.07f, 0.1992f, 5.725f, 21.69f, 13.4f, 1.31f, 7.27f, 9.16f, 4.37f, 0.3804f, 0.4433f, 0.2092f, 1.496f, 4.749f, 5.133f,
            0.5105f, 1609.49f, -369.4f, 195.344f, 4.3f, 0.1868f, 0.494f, -2.45f, 11.22f, -12.7f, 8.57f, 8.02f, 3.62f, 0.2784f, 0.1991f, 0.2627f, 0.825f, 1.025f, 4.692f,
            0.2514f, 1270.03f, 80.64f, 177.666f, 2.88f, 0.1682f, 5.367f, 15.56f, -18.65f, -15.64f, 8.78f, 8.31f, 6.35f, 0.4445f, 0.2944f, 0.1699f, 3.677f, 4.785f, 1.772f,
            0.275f, 976.33f, 925.59f, 175.005f, 1.78f, 0.1347f, 2.863f, 15.85f, 13.01f, -1.01f, 7.93f, 9.48f, 5.49f, 0.2745f, 0.2155f, 0.157f, 1.446f, 5.039f, 4.702f,
            0.5085f, -20.65f, -344.54f, 191.583f, 3.63f, 0.1505f, 4.959f, 15.39f, 9f, 2.54f, 8.36f, 7.25f, 4.98f, 0.3954f, 0.4029f, 0.1789f, 0.768f, 3.693f, 1.023f,
            0.345f, 1353.45f, -840.92f, 186.818f, 1.85f, 0.1808f, 5.04f, -24.43f, -0.32f, 10.58f, 9.28f, 5.19f, 3.31f, 0.2657f, 0.1763f, 0.1513f, 5.347f, 1.178f, 0.156f,
            0.9822f, 1865.61f, -1355.11f, 224.763f, 7.38f, 0.0993f, 4.93f, 12.43f, 17.1f, 14.24f, 6.48f, 5.77f, 6.73f, 0.2328f, 0.4185f, 0.1588f, 5.048f, 2.738f, 1.706f,
            0.2516f, 47.62f, 375.65f, 178.51f, 1.1f, 0.1579f, 1.49f, -6.04f, 18.26f, 0.37f, 8.49f, 5.62f, 4.6f, 0.2965f, 0.3436f, 0.1549f, 1.499f, 2.935f, 0.631f,
            0.3485f, 469.25f, -1166.38f, 187.868f, 0.56f, 0.0882f, 4.995f, 23.17f, 8.94f, -8.6f, 8.33f, 9.99f, 6.53f, 0.4079f, 0.2695f, 0.1454f, 3.018f, 0.496f, 0.117f,
            0.2696f, 64.48f, 1001.48f, 178.118f, 2.03f, 0.1834f, 3.893f, 16.66f, -13.95f, -19.09f, 7.56f, 5.57f, 6.81f, 0.3334f, 0.2308f, 0.2078f, 5.492f, 1.087f, 0.293f,
            0.3104f, 716.72f, -1057.1f, 181.339f, 0.93f, 0.1428f, 0.94f, 12.61f, 19.94f, 3.6f, 5.33f, 8.61f, 6.91f, 0.2485f, 0.299f, 0.281f, 0.003f, 4.826f, 0.479f,
            0.4679f, 1520.31f, -266.94f, 195.468f, 2.53f, 0.1722f, 0.065f, 15.96f, 21.03f, -4.26f, 7.93f, 8.97f, 5.95f, 0.4335f, 0.3176f, 0.1269f, 6.033f, 6.042f, 0.779f,
            0.4246f, 641.14f, 108.28f, 185.879f, 2.63f, 0.1513f, 4.931f, -19.05f, -15.57f, -15.05f, 8.96f, 7.9f, 3.99f, 0.1589f, 0.3535f, 0.1315f, 0.277f, 2.655f, 4.961f,
            0.3281f, -2.77f, -871.47f, 180.742f, 3.65f, 0.1338f, 5.859f, 5.01f, -23.95f, 9.89f, 5.6f, 7.88f, 4.77f, 0.1659f, 0.1804f, 0.186f, 1.235f, 6.068f, 3.332f,
            0.3227f, 1075.85f, 437.92f, 182.493f, 2.57f, 0.1339f, 3.373f, 20.37f, -6.46f, 8.65f, 7.13f, 8.46f, 3.29f, 0.3095f, 0.3379f, 0.2361f, 0.875f, 4.715f, 4.726f,
            0.4189f, 1023.83f, 115.35f, 188.064f, 0.04f, 0.1995f, 4.247f, 14.29f, -2.73f, -8.66f, 9.73f, 5.67f, 5.25f, 0.4111f, 0.3702f, 0.2263f, 2.256f, 1.455f, 2.412f,
            0.5437f, 218.76f, -737.78f, 196.815f, 3.2f, 0.1246f, 6.251f, -16.39f, 11.77f, 15.2f, 7.09f, 6.5f, 4.76f, 0.1999f, 0.4128f, 0.2389f, 2.437f, 0.472f, 3.038f,
            0.254f, 1542.81f, 962.75f, 181.337f, 1.18f, 0.111f, 1.089f, 24.97f, 14.89f, -5.82f, 7.98f, 5.09f, 3.94f, 0.4325f, 0.4274f, 0.2702f, 0.1f, 2.212f, 6.031f,
            0.2501f, 1367.49f, 624.94f, 181.393f, 2.09f, 0.103f, 4.839f, -7.88f, 12.61f, -18.76f, 5.89f, 5.24f, 6.79f, 0.3463f, 0.1576f, 0.1749f, 0.151f, 2.408f, 3.578f,
            0.2703f, 904.21f, -166.43f, 173.875f, 1.17f, 0.1628f, 0.245f, -19.34f, 12.46f, -5.47f, 5.51f, 7.9f, 5.84f, 0.3941f, 0.1625f, 0.1883f, 5.135f, 3.573f, 5.93f,
            0.25f, 373.52f, 111.09f, 176.714f, 1.52f, 0.0986f, 0.988f, -4.44f, 23.2f, 5.81f, 5.13f, 5.93f, 6.07f, 0.1565f, 0.222f, 0.1977f, 2.882f, 0.869f, 1.744f,
            0.4892f, 680.7f, 348.6f, 193.159f, 3.97f, 0.1521f, 0.567f, 11.32f, -1.43f, 0.82f, 5.02f, 6.31f, 6.55f, 0.3735f, 0.3818f, 0.2304f, 0.259f, 1.478f, 5.538f,
            0.5921f, 79.25f, 1122.92f, 201.704f, 5.28f, 0.1209f, 0.074f, -9.06f, 7.37f, 5.89f, 5.97f, 9.21f, 4.51f, 0.3674f, 0.2003f, 0.285f, 1.013f, 4.691f, 4.555f,
            0.2759f, 362.55f, -754.57f, 175.504f, 2.12f, 0.1026f, 4.762f, -12.3f, -7.11f, 18.87f, 7.19f, 9.48f, 6.48f, 0.4073f, 0.3143f, 0.1083f, 4.993f, 3.882f, 0.061f,
            0.2523f, 146.14f, 917.22f, 172.834f, 2.83f, 0.183f, 4.013f, 0.33f, 3.53f, 3.76f, 7.42f, 9.12f, 3.63f, 0.2382f, 0.3946f, 0.2164f, 4.154f, 1.008f, 0.066f,
            0.2817f, 26.8f, -717.47f, 183.53f, 1.14f, 0.1433f, 0.631f, 4.1f, 21.39f, -12.79f, 7.04f, 9.53f, 4.98f, 0.2197f, 0.4359f, 0.2361f, 4.209f, 4.176f, 6.12f,
            0.3909f, 798.02f, -993.45f, 190.338f, 2.06f, 0.1357f, 5.352f, 6.29f, -2.01f, 14.18f, 9.01f, 5.47f, 4.59f, 0.2346f, 0.2965f, 0.2363f, 1.221f, 5.305f, 1.266f,
            0.2685f, 1754.86f, -382.93f, 178.722f, 2.37f, 0.1261f, 6.208f, 23.28f, 13.42f, 1.21f, 5.65f, 6.63f, 5.51f, 0.3956f, 0.1586f, 0.1231f, 6.254f, 2.463f, 3.208f,
            0.2514f, 452.86f, 1002.73f, 175.726f, 1.58f, 0.1659f, 5.404f, -2.18f, 1.97f, 9.08f, 7.54f, 5.31f, 6.1f, 0.3279f, 0.2135f, 0.2977f, 1.202f, 0.023f, 5.194f,
            0.2508f, 345.22f, -1019.56f, 177.464f, 1.01f, 0.1375f, 3.555f, 9.57f, 21.06f, 11.28f, 7.67f, 8.69f, 4.23f, 0.3617f, 0.3559f, 0.1717f, 5.874f, 1.609f, 0.222f,
            0.2559f, 327.92f, 254.52f, 173.198f, 1.48f, 0.1074f, 6.192f, 13.19f, -6.92f, 13.97f, 9.36f, 8.44f, 5.38f, 0.2365f, 0.1534f, 0.1588f, 5.207f, 2.565f, 3.398f,
            0.5708f, 238.5f, 1131.44f, 197.527f, 5.08f, 0.0921f, 1.746f, -5.94f, 13.25f, -18.3f, 7.97f, 7.18f, 5.7f, 0.4026f, 0.2339f, 0.162f, 3.065f, 3.694f, 3.208f,
            0.2599f, 986.18f, -66.37f, 173.341f, 2.73f, 0.1709f, 3.02f, 3.11f, 0f, -6.64f, 7.28f, 8.08f, 5.43f, 0.4034f, 0.325f, 0.2244f, 2.033f, 6.075f, 6.248f,
            0.2506f, 1833.36f, 962.18f, 177.54f, 0.61f, 0.1648f, 2.167f, -7.92f, 18.53f, 8.55f, 8.4f, 8.72f, 3.44f, 0.4015f, 0.3214f, 0.2959f, 2.786f, 4.95f, 1.559f,
            0.2813f, 1491.21f, -378.59f, 181.395f, 3.57f, 0.1362f, 4.186f, -13.67f, -24.16f, 7.79f, 6.24f, 7.59f, 6.37f, 0.396f, 0.3086f, 0.1131f, 0.19f, 2.213f, 0.547f,
            0.3298f, 751.74f, -507.93f, 183.395f, 4.13f, 0.1537f, 1.265f, 2.57f, 5.76f, 5.65f, 9.78f, 8.72f, 4.34f, 0.3575f, 0.406f, 0.108f, 3.614f, 0.984f, 3.137f,
            0.2734f, 950.25f, 678.44f, 184.087f, 1.88f, 0.1624f, 3.153f, -23.35f, 21.01f, 5.62f, 9.94f, 5.42f, 3.25f, 0.4165f, 0.2286f, 0.2092f, 2.658f, 1.13f, 5.973f,
            0.2809f, 510.52f, 369.52f, 176.21f, 2.73f, 0.1341f, 4.437f, 16.09f, -23.65f, 2.05f, 6.08f, 8.84f, 6.68f, 0.3765f, 0.3727f, 0.2023f, 1.051f, 0.527f, 3.71f,
            0.2508f, 349.63f, 389.51f, 181.531f, 3.06f, 0.1553f, 2.032f, 23.43f, 14.56f, -2.88f, 7.62f, 9.5f, 4.04f, 0.1527f, 0.2433f, 0.1676f, 3.888f, 1.832f, 1.701f,
            0.3603f, 164.61f, 730.45f, 187.631f, 0.08f, 0.1565f, 6.279f, -16.38f, -14.25f, -16.05f, 9.01f, 8.9f, 6.94f, 0.3194f, 0.3186f, 0.1272f, 1.961f, 6.242f, 0.128f,
            0.4265f, 304.54f, 898.53f, 187.221f, 0.4f, 0.0998f, 0.936f, 6.42f, 16.31f, -11.99f, 8.25f, 7.93f, 6.54f, 0.1888f, 0.1586f, 0.1985f, 4.146f, 4.143f, 3.024f,
            0.2507f, 1200.35f, -59.99f, 179.359f, 3.31f, 0.1214f, 5.254f, -12.67f, -8.7f, 19.48f, 7.11f, 8.07f, 4.43f, 0.3527f, 0.3515f, 0.2981f, 5.65f, 1.274f, 1.477f,
            0.4247f, 1967.19f, 461.91f, 185.314f, 5.17f, 0.1526f, 1.665f, -9.44f, 19.82f, -0.09f, 6.79f, 7.08f, 4.11f, 0.174f, 0.2967f, 0.2906f, 1.302f, 3.744f, 2.463f,
            0.2532f, -8.91f, 412.93f, 181.471f, 0.63f, 0.1017f, 3.76f, 11.28f, 5.83f, 3.39f, 7.22f, 8.71f, 5.46f, 0.2153f, 0.2626f, 0.2398f, 2.104f, 0.903f, 0.562f,
            0.4089f, -46.61f, 888.11f, 192.901f, 2.44f, 0.1599f, 2.036f, 6.7f, 1.11f, 18.49f, 5.07f, 7.95f, 5.96f, 0.1547f, 0.175f, 0.208f, 0.662f, 2.304f, 4.798f,
            0.2672f, 270.6f, 1009.78f, 177.227f, 1.92f, 0.1599f, 1.892f, -12.19f, -17.4f, 16.59f, 5.22f, 5.9f, 6.56f, 0.4379f, 0.3542f, 0.1246f, 0.884f, 0.594f, 3.496f,
            0.2877f, 1582.79f, -466.78f, 182.257f, 2.29f, 0.168f, 3.668f, 14.93f, 17.74f, 10.42f, 6.31f, 8.74f, 3.19f, 0.2262f, 0.2161f, 0.2113f, 1.843f, 0.682f, 0.976f,
            0.3411f, 508.79f, 930.89f, 186.727f, 3.44f, 0.1066f, 1.79f, 18.35f, -15.56f, 9.86f, 9.95f, 7.11f, 5.17f, 0.3122f, 0.2822f, 0.2943f, 3.137f, 2.748f, 4.085f,
            0.3788f, 704.9f, 1097.11f, 184.459f, 0.74f, 0.1407f, 4.468f, 3.4f, -6.65f, 4.98f, 6.77f, 9.1f, 4.23f, 0.2332f, 0.2613f, 0.1455f, 4.41f, 3.553f, 0.469f,
            0.2543f, 1783.08f, 717.69f, 174.156f, 0.69f, 0.0939f, 5.297f, 16.66f, -11.38f, 9.18f, 7.65f, 8.23f, 5.08f, 0.2036f, 0.3934f, 0.1539f, 2.458f, 2.207f, 3.706f,
            0.565f, 1788.13f, -1019.51f, 198.779f, 0.43f, 0.0967f, 2.794f, 14.51f, -7.61f, -7.28f, 6.22f, 6.92f, 5.02f, 0.2168f, 0.3991f, 0.14f, 5.817f, 1.949f, 3.603f,
            0.2537f, 652.8f, -432.01f, 175.618f, 0.48f, 0.1275f, 3.155f, -23.73f, -5.49f, -7.66f, 7.93f, 8.51f, 5.54f, 0.2835f, 0.1911f, 0.1806f, 4.387f, 3.136f, 2.3f,
            0.32f, 1217.55f, -837.72f, 186.716f, 2.34f, 0.1153f, 3.507f, -11.22f, -15.28f, 0.22f, 6.33f, 7.9f, 3.57f, 0.4452f, 0.2301f, 0.2541f, 1.038f, 2.271f, 5.323f,
            0.3638f, 1701.13f, -706.75f, 182.073f, 0.47f, 0.1175f, 0.037f, 21.34f, -20.7f, 16.76f, 9.28f, 7.59f, 4.61f, 0.2166f, 0.3398f, 0.2137f, 3.173f, 2.564f, 1.287f,
            0.3463f, 755.28f, 772.5f, 183.988f, 2.01f, 0.0956f, 2.832f, 23.51f, -9.22f, 13.28f, 8f, 7.02f, 4.22f, 0.1749f, 0.4133f, 0.2932f, 2.285f, 2.196f, 3.947f,
            0.2505f, 1150.63f, -701.67f, 179.385f, 2.09f, 0.1584f, 4.545f, -12.83f, -0.58f, 11.7f, 8.81f, 5.27f, 5.24f, 0.1555f, 0.3975f, 0.1154f, 2.809f, 3.691f, 4.12f,
            0.2625f, 1777.68f, 541.69f, 180.04f, 3.14f, 0.1833f, 3.933f, 8.42f, -5.22f, -18.58f, 8.98f, 9.15f, 3.66f, 0.3396f, 0.4433f, 0.2983f, 3.911f, 0.266f, 5.695f,
            0.2686f, 1198.72f, 417.01f, 180.196f, 0.15f, 0.0841f, 3.058f, -2.62f, 6.86f, -17.13f, 6.64f, 9.32f, 4.98f, 0.3977f, 0.2099f, 0.2674f, 4.79f, 1.62f, 6.067f,
            0.2618f, 560.89f, 660.74f, 177.133f, 3.27f, 0.1396f, 3.108f, -13.12f, 6.45f, 10.01f, 7.99f, 7.06f, 5.65f, 0.4303f, 0.4338f, 0.2459f, 5.2f, 6.214f, 3.512f,
            0.3759f, 1506.6f, 858.66f, 190.971f, 4.03f, 0.1992f, 5.507f, -10.78f, -24.61f, 6.36f, 9.17f, 8.34f, 5.14f, 0.2511f, 0.3983f, 0.2155f, 3.379f, 3.011f, 5.255f,
            0.2501f, 567.73f, -1008.99f, 178.736f, 2.21f, 0.1877f, 4.406f, 20.44f, 1.57f, 6.82f, 8.13f, 9.35f, 5.53f, 0.1992f, 0.1734f, 0.2136f, 5.422f, 1.303f, 0.956f,
            0.3033f, 133.22f, 640.18f, 186.666f, 0.49f, 0.1814f, 3.764f, 0.44f, -14.24f, -15.74f, 7.87f, 6.45f, 4.93f, 0.3318f, 0.2251f, 0.1017f, 4.549f, 1.8f, 0.655f,
            0.2515f, 899.9f, -885.01f, 175.719f, 0.15f, 0.1028f, 1.481f, 24.58f, -8.99f, 17.74f, 6.9f, 9.57f, 5.9f, 0.2102f, 0.2751f, 0.2268f, 2.327f, 0.086f, 0.972f,
            0.3362f, 767.93f, -403f, 180.768f, 3.9f, 0.1232f, 1.546f, -16.09f, 21.01f, -8.2f, 6.24f, 8.85f, 3.23f, 0.3906f, 0.4261f, 0.2f, 1.98f, 3.275f, 4.082f,
            0.2969f, 331.41f, -73.29f, 183.435f, 0.16f, 0.1477f, 5.163f, -0.72f, 10.84f, -3.17f, 5.62f, 8.4f, 6.84f, 0.4499f, 0.2489f, 0.2002f, 1.99f, 5.963f, 0.988f,
            0.382f, 1167.99f, -1102.13f, 181.963f, 0.07f, 0.1879f, 2.85f, 14.93f, -3.77f, -0.44f, 8.73f, 6.08f, 4.78f, 0.3138f, 0.4183f, 0.1702f, 2.221f, 4.243f, 4.699f,
            0.2511f, 755.63f, 629.21f, 176.793f, 1.04f, 0.1611f, 3.697f, 23.08f, -6.13f, -6.04f, 5.72f, 7.81f, 3.7f, 0.4137f, 0.1985f, 0.1141f, 2.501f, 0.699f, 3.846f,
            0.2562f, 1465.57f, -9f, 183.061f, 0.63f, 0.1986f, 4.976f, -16.03f, -12.19f, 5.85f, 9.67f, 7.79f, 5.61f, 0.2184f, 0.1605f, 0.2108f, 2.368f, 2.74f, 2.783f,
            0.2836f, 1938.29f, -597.16f, 180.011f, 0.52f, 0.134f, 5.524f, -10.78f, -16.98f, 10.85f, 9.1f, 6.21f, 4.86f, 0.1588f, 0.182f, 0.2718f, 2.225f, 0.776f, 3.465f,
            0.2519f, 558.79f, -662.56f, 176.386f, 2.07f, 0.1679f, 2.322f, 8.21f, -21.18f, 8.85f, 5.31f, 8.98f, 3.3f, 0.4149f, 0.3776f, 0.2964f, 1.786f, 1.778f, 5.32f,
            0.2605f, 1669.69f, -1055.29f, 182.222f, 3.3f, 0.1527f, 5.457f, -18.37f, -7.68f, 1.95f, 7.77f, 5.4f, 4.49f, 0.2751f, 0.1526f, 0.109f, 4.904f, 2.294f, 0.679f,
            0.288f, 936.76f, 790.09f, 177.546f, 0.7f, 0.1917f, 4.07f, 18.18f, 3.77f, -3.59f, 5.18f, 8.56f, 3.76f, 0.2395f, 0.2308f, 0.2077f, 6.005f, 2.266f, 4.508f,
            0.4245f, 852.78f, -1068.62f, 187.554f, 5.05f, 0.1564f, 1.03f, -5.27f, 12.65f, 7.46f, 6.96f, 5.14f, 4.99f, 0.3468f, 0.2677f, 0.1959f, 1.901f, 3.432f, 4.02f,
            0.2505f, 117.4f, -111.14f, 182.795f, 0.25f, 0.1089f, 3.602f, -2.57f, -15.35f, 17.35f, 6.31f, 7.47f, 3.05f, 0.1615f, 0.3467f, 0.1137f, 0.445f, 5.391f, 1.766f,
            0.2892f, 56.14f, -1094.88f, 176.882f, 1.75f, 0.1684f, 4.753f, -8.15f, 13.65f, -16.54f, 9.64f, 5.93f, 4.14f, 0.2288f, 0.214f, 0.2997f, 4.923f, 3.069f, 0.619f,
            0.2574f, 1878.32f, 1067.47f, 180.431f, 2.58f, 0.1016f, 3.657f, 7.22f, -18.73f, -0.37f, 6.59f, 5.57f, 5.74f, 0.3192f, 0.2086f, 0.2963f, 3.356f, 0.599f, 3.025f,
            0.2787f, 1050.29f, 1086.79f, 178.202f, 0.25f, 0.1689f, 1.67f, 15.6f, -19.8f, 3.13f, 8.92f, 5.18f, 3.67f, 0.4024f, 0.2371f, 0.2081f, 5.725f, 3.146f, 2.209f,
            0.2507f, 1334.35f, -173.7f, 173.156f, 1.25f, 0.1738f, 1.891f, -10.4f, 0.67f, -14.35f, 5.88f, 6.81f, 4.77f, 0.3255f, 0.369f, 0.2166f, 2.929f, 4.567f, 5.33f,
            0.3687f, -3.75f, -634.23f, 189.008f, 4.4f, 0.0936f, 1.521f, 14.74f, 1.69f, -19.06f, 5.52f, 5.25f, 5.4f, 0.3187f, 0.3678f, 0.1684f, 3.984f, 0.693f, 4.199f,
            0.2535f, 530.95f, -751.45f, 177.573f, 0.33f, 0.101f, 3.954f, -22.18f, -8.39f, 19.48f, 8.07f, 9.71f, 3.24f, 0.3684f, 0.2921f, 0.1469f, 3.5f, 5.822f, 6.053f,
            0.2506f, 495.68f, -1054.98f, 182.385f, 3.03f, 0.1631f, 1.902f, 1.46f, 20.91f, -2.32f, 6.21f, 9.49f, 6.32f, 0.2796f, 0.2976f, 0.2922f, 5.042f, 2.241f, 5.826f,
            0.2545f, 1011.6f, -489.68f, 176.018f, 2.03f, 0.0847f, 0.435f, 2.56f, 6.76f, -17.69f, 7.36f, 9.07f, 5.25f, 0.3214f, 0.3147f, 0.2732f, 5.979f, 3.028f, 2.443f,
            0.2712f, 669.25f, 753.16f, 180.111f, 0.15f, 0.1123f, 5.428f, -12.68f, -18.35f, -19.11f, 8.04f, 5.55f, 3.82f, 0.3177f, 0.3373f, 0.1608f, 3.891f, 3.976f, 6.048f,
            0.2839f, 1256.34f, -489.57f, 180.725f, 0.21f, 0.17f, 0.659f, 14.26f, 22.96f, -18.39f, 9.62f, 6.03f, 6.33f, 0.4193f, 0.2084f, 0.2798f, 4.869f, 3.663f, 5.494f,
            0.251f, 274.39f, 71.85f, 174.715f, 0.59f, 0.1005f, 0.466f, -17.76f, 16.93f, -19.74f, 6.89f, 5.72f, 4.67f, 0.2117f, 0.2f, 0.2638f, 1.916f, 0.107f, 4.597f,
            0.3191f, 113.23f, 290.7f, 179.915f, 1.31f, 0.0802f, 0.63f, -20.41f, -2.09f, -18.09f, 7.02f, 7.27f, 3.45f, 0.3413f, 0.2994f, 0.2525f, 5.564f, 5.869f, 3.8f,
            0.2503f, 1275.1f, 473.46f, 172.735f, 0.98f, 0.1402f, 5.791f, -21.67f, -10.12f, 5.24f, 9.46f, 7.98f, 4.69f, 0.2312f, 0.3234f, 0.2065f, 5.75f, 3.707f, 3.707f,
            0.3145f, 1526.43f, 1106.49f, 183.797f, 1.67f, 0.1152f, 1.512f, 22.18f, -22.64f, 16.3f, 7.96f, 7.93f, 5.18f, 0.2126f, 0.3322f, 0.128f, 4.893f, 2.21f, 5.91f,
            0.2531f, 1123.83f, 221.08f, 182.96f, 2.48f, 0.0897f, 0.65f, 0.23f, 12.66f, 10.71f, 6.15f, 6.43f, 5.61f, 0.2196f, 0.4281f, 0.2177f, 4.792f, 2.884f, 1.86f,
            0.4414f, 331.32f, -1181.16f, 187.797f, 0.08f, 0.1501f, 0.73f, -2.84f, 23.19f, -18.59f, 6.57f, 9.02f, 4.49f, 0.2942f, 0.2042f, 0.247f, 6.175f, 4.126f, 3.516f,
            0.2628f, 1354.54f, 227.7f, 177.386f, 0.94f, 0.136f, 1.275f, 11.78f, 24.52f, 5.96f, 6.88f, 7.01f, 4.03f, 0.2728f, 0.1922f, 0.2814f, 5.995f, 2.408f, 3.937f,
            0.5009f, -50.64f, 1058.58f, 199.407f, 1.89f, 0.1565f, 5.157f, -11.1f, -16.23f, 2.91f, 9.59f, 5.89f, 3.89f, 0.3707f, 0.4377f, 0.2134f, 4.509f, 4.672f, 5.877f,
        };

        /// <summary>
        /// Each keycap's letter, in the order of <see cref="layout"/>: the alphabet shuffled over and over.
        /// </summary>
        private const string keycap_letters = "XVOYDKLUFEHGQASMIPNJWBZTRCXDTOVYHGRIKAPQUMLWFZBSCJNEUWZRNQHJIVTFXALBPGSCMEDOYKGZQETYUSVNHPLDWFBXRMCJOKIANKYTVQHDLMWRUCSFZJPEOGBAIXOTZUNWQLMKBGYJECIFDVSPHXARWEZJNXFSDOCQVPLMHIGAUYBRTKPVTGXCQLUAJOSIFMBHNZERWYKDQYAOCPLFNRMH";
    }
}

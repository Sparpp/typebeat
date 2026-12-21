// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Rendering.Vertices;
using osu.Framework.Graphics.Shaders;
using osu.Framework.Graphics.Textures;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The 40% keyboard of the intro rework, drawn as flat polygons in three tones: key tops and the case rim white,
    /// key sides and the case walls grey, the sunken plate and its walls black. The model is the Blender one: a tray
    /// case and 41 blank keycaps on a 12-key grid, measured in millimetres.
    /// </summary>
    /// <remarks>
    /// The keyboard stands in front of a fixed camera. <see cref="Spin"/> turns it about the vertical axis
    /// (counterclockwise seen from above) and <see cref="Tilt"/> leans it about its own left-right axis, like the Z and X
    /// rotations of the Blender object, and <see cref="Elevation"/> is how far above it the camera looks down from.
    /// The point it turns about, the middle of the case's underside, is drawn at the centre of this drawable.
    /// The defaults are pose 2: the keyboard tilted 38.765 degrees, seen from 140.66 degrees round and 12.02 degrees up
    /// at 840 mm, as fitted to the Blender screenshot. <see cref="SpinIn"/> turns it there from pose 1.
    /// </remarks>
    public partial class IntroKeyboard : CompositeDrawable
    {
        public const float REST_SPIN = 50.66f;
        public const float REST_TILT = 38.765f;
        public const float REST_ELEVATION = 12.02f;
        public const float CAMERA_DISTANCE = 840;

        /// <summary>
        /// Pose 1, where <see cref="SpinIn"/> starts: the Blender screenshot of the keyboard seen from 13.21 degrees round
        /// and 3.65 degrees up, low and from behind its right end, so mostly its underside shows.
        /// </summary>
        public const float START_SPIN = -103.21f;

        /// <inheritdoc cref="START_SPIN"/>
        public const float START_ELEVATION = 3.65f;

        /// <summary>
        /// Frames 54 to 63.6 of the intro clock at 60 fps, 900 to 1060 ms.
        /// </summary>
        public const double SPIN_DURATION = 160;

        /// <summary>
        /// The focal length, in on-screen keyboard widths, at which the keyboard in pose 2 is exactly one keyboard width across.
        /// </summary>
        private const float focal_per_width = 3.931113f;

        private readonly KeyboardShape shape;

        public IntroKeyboard()
        {
            RelativeSizeAxes = Axes.Both;

            // Drawn at twice the resolution and scaled down, which smooths the polygon edges.
            InternalChild = new BufferedContainer
            {
                RelativeSizeAxes = Axes.Both,
                FrameBufferScale = new Vector2(2),
                Child = shape = new KeyboardShape { RelativeSizeAxes = Axes.Both },
            };
        }

        /// <summary>
        /// Degrees about the vertical axis, counterclockwise seen from above.
        /// </summary>
        public float Spin
        {
            get => shape.Spin;
            set => shape.Spin = value;
        }

        /// <summary>
        /// Degrees about the keyboard's own left-right axis. Positive raises the back edge.
        /// </summary>
        public float Tilt
        {
            get => shape.Tilt;
            set => shape.Tilt = value;
        }

        /// <summary>
        /// Degrees above the keyboard's horizon that the camera looks down from.
        /// </summary>
        public float Elevation
        {
            get => shape.Elevation;
            set => shape.Elevation = value;
        }

        /// <summary>
        /// How wide the keyboard is in pose 2, as a fraction of this drawable's width. Other poses keep the same camera.
        /// </summary>
        public float KeyboardWidth
        {
            get => shape.KeyboardWidth;
            set => shape.KeyboardWidth = value;
        }

        /// <summary>
        /// Puts the keyboard in pose 1 and turns it to pose 2: counterclockwise seen from above through 153.87 degrees
        /// while the view rises from 3.65 to 12.02 degrees, fast at first and slowing down.
        /// </summary>
        public void SpinIn(double duration = SPIN_DURATION)
        {
            Spin = START_SPIN;
            Elevation = START_ELEVATION;

            this.TransformTo(nameof(Spin), REST_SPIN, duration, Easing.OutCubic);
            this.TransformTo(nameof(Elevation), REST_ELEVATION, duration, Easing.OutCubic);
        }

        private partial class KeyboardShape : Drawable
        {
            private float spin = REST_SPIN;
            private float tilt = REST_TILT;
            private float elevation = REST_ELEVATION;
            private float keyboardWidth = 0.55f;

            public float Spin
            {
                get => spin;
                set
                {
                    spin = value;
                    facesValid = false;
                }
            }

            public float Tilt
            {
                get => tilt;
                set
                {
                    tilt = value;
                    facesValid = false;
                }
            }

            public float Elevation
            {
                get => elevation;
                set
                {
                    elevation = value;
                    facesValid = false;
                }
            }

            public float KeyboardWidth
            {
                get => keyboardWidth;
                set
                {
                    keyboardWidth = value;
                    facesValid = false;
                }
            }

            private readonly List<Geometry.Face> faces = new List<Geometry.Face>();
            private bool facesValid;
            private Vector2 facesSize;

            private IShader shader = null!;
            private Texture texture = null!;

            [BackgroundDependencyLoader]
            private void load(IRenderer renderer, ShaderManager shaders)
            {
                texture = renderer.WhitePixel;
                shader = shaders.Load(VertexShaderDescriptor.TEXTURE_2, FragmentShaderDescriptor.TEXTURE);
            }

            protected override void Update()
            {
                base.Update();

                if (facesValid && facesSize == DrawSize)
                    return;

                Geometry.Project(spin, tilt, elevation, CAMERA_DISTANCE, focal_per_width * keyboardWidth * DrawWidth, DrawSize / 2, faces);
                facesValid = true;
                facesSize = DrawSize;
                Invalidate(Invalidation.DrawNode);
            }

            protected override DrawNode CreateDrawNode() => new KeyboardDrawNode(this);

            private class KeyboardDrawNode : DrawNode
            {
                protected new KeyboardShape Source => (KeyboardShape)base.Source;

                private readonly List<Geometry.Face> faces = new List<Geometry.Face>();

                private IShader shader = null!;
                private Texture texture = null!;
                private IVertexBatch<TexturedVertex2D>? vertexBatch;

                public KeyboardDrawNode(KeyboardShape source)
                    : base(source)
                {
                }

                public override void ApplyState()
                {
                    base.ApplyState();

                    shader = Source.shader;
                    texture = Source.texture;
                    faces.Clear();
                    faces.AddRange(Source.faces);
                }

                protected override void Draw(IRenderer renderer)
                {
                    base.Draw(renderer);

                    if (faces.Count == 0)
                        return;

                    vertexBatch ??= renderer.CreateQuadBatch<TexturedVertex2D>(256, 2);

                    shader.Bind();

                    foreach (var face in faces)
                    {
                        ColourInfo colour = DrawColourInfo.Colour;
                        colour.ApplyChild(new Color4(face.Tone, face.Tone, face.Tone, 1));

                        // The face's corners run A, B, C, D around it; a quad's run top left, top right, bottom right, bottom left.
                        var quad = new Quad(
                            Vector2Extensions.Transform(face.A, DrawInfo.Matrix),
                            Vector2Extensions.Transform(face.B, DrawInfo.Matrix),
                            Vector2Extensions.Transform(face.D, DrawInfo.Matrix),
                            Vector2Extensions.Transform(face.C, DrawInfo.Matrix));

                        renderer.DrawQuad(texture, quad, colour, null, vertexBatch.AddAction);
                    }

                    shader.Unbind();
                }

                protected override void Dispose(bool isDisposing)
                {
                    base.Dispose(isDisposing);
                    vertexBatch?.Dispose();
                }
            }
        }

        /// <summary>
        /// The keyboard's solids and their projection. Every solid is convex and no two overlap, so drawing each one's
        /// camera-facing sides in a back-to-front order of solids is a correct hidden-surface removal.
        /// </summary>
        internal static class Geometry
        {
            private const float unit = 19.05f;
            private const float cap_gap = 1.05f;
            private const float cap_height = 8;
            private const float cap_top_inset = 1.5f;
            private const float case_margin = 0.32f * unit;
            private const float opening_clearance = 1;
            private const float case_height = 12;
            private const float recess_depth = 4;

            private const float white = 1;
            private const float grey = 0.5f;
            private const float black = 0;

            // Sides of a solid, in the order Solid stores them.
            private const int bottom = 0, top = 1, front = 2, right = 3, back = 4, left = 5;

            private static readonly (string name, float width)[][] layout =
            {
                new[] { ("Tab", 1f), ("Q", 1f), ("W", 1f), ("E", 1f), ("R", 1f), ("T", 1f), ("Y", 1f), ("U", 1f), ("I", 1f), ("O", 1f), ("P", 1f), ("Backspace", 1f) },
                new[] { ("Caps", 1.4f), ("A", 1f), ("S", 1f), ("D", 1f), ("F", 1f), ("G", 1f), ("H", 1f), ("J", 1f), ("K", 1f), ("L", 1f), ("Enter", 1.6f) },
                new[] { ("Left Shift", 1.6f), ("Z", 1f), ("X", 1f), ("C", 1f), ("V", 1f), ("B", 1f), ("N", 1f), ("M", 1f), ("Comma", 1f), ("Period", 1f), ("Right Shift", 1.4f) },
                new[] { ("Left Ctrl", 1f), ("Super", 1f), ("Left Alt", 1f), ("Space", 6f), ("Right Alt", 1f), ("Fn", 1f), ("Right Ctrl", 1f) },
            };

            private static readonly Solid[] solids = createSolids();

            /// <summary>
            /// One drawn side: its corners in screen space, in order around it, and its tone from 0 (black) to 1 (white).
            /// </summary>
            public readonly struct Face
            {
                public readonly Vector2 A, B, C, D;
                public readonly float Tone;

                public Face(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float tone)
                {
                    A = a;
                    B = b;
                    C = c;
                    D = d;
                    Tone = tone;
                }
            }

            /// <summary>
            /// Projects the keyboard and fills <paramref name="output"/> with its visible sides, back to front.
            /// </summary>
            /// <param name="spinDegrees">Rotation about the vertical axis, counterclockwise seen from above.</param>
            /// <param name="tiltDegrees">Rotation about the keyboard's left-right axis, positive raising the back edge.</param>
            /// <param name="elevationDegrees">How far above the horizon the camera looks down from.</param>
            /// <param name="distance">The camera's distance from the pivot, in millimetres.</param>
            /// <param name="focal">The focal length in output units.</param>
            /// <param name="centre">Where the pivot is drawn.</param>
            /// <param name="output">Cleared, then filled in drawing order.</param>
            public static void Project(float spinDegrees, float tiltDegrees, float elevationDegrees, float distance, float focal, Vector2 centre, List<Face> output)
            {
                output.Clear();

                float cs = MathF.Cos(float.DegreesToRadians(spinDegrees)), ss = MathF.Sin(float.DegreesToRadians(spinDegrees));
                float ct = MathF.Cos(float.DegreesToRadians(tiltDegrees)), st = MathF.Sin(float.DegreesToRadians(tiltDegrees));
                float ce = MathF.Cos(float.DegreesToRadians(elevationDegrees)), se = MathF.Sin(float.DegreesToRadians(elevationDegrees));

                // The model turns by Rz(spin) * Rx(tilt). The camera sits in front of it (towards -Y), raised by the elevation,
                // and looks at the pivot. Seen from the model, the camera is at the inverse rotation of that position.
                float cy = -distance * ce, cz = distance * se;
                var camera = new Vector3(ss * cy, cs * ct * cy + st * cz, -cs * st * cy + ct * cz);

                Vector2 project(Vector3 p)
                {
                    float wx = cs * p.X - ss * ct * p.Y + ss * st * p.Z;
                    float wy = ss * p.X + cs * ct * p.Y - cs * st * p.Z;
                    float wz = st * p.Y + ct * p.Z;
                    float depth = distance + wy * ce - wz * se;
                    return centre + new Vector2(wx, -(wy * se + wz * ce)) * (focal / depth);
                }

                var drawn = new List<DrawnSolid>(solids.Length);
                var corners = new List<Vector2>(solids.Length * 12);

                for (int i = 0; i < solids.Length; i++)
                {
                    var solid = solids[i];
                    var item = new DrawnSolid { Solid = i, FirstCorner = corners.Count, Min = new Vector2(float.MaxValue), Max = new Vector2(float.MinValue) };

                    for (int f = 0; f < 6; f++)
                    {
                        if (Vector3.Dot(solid.Centres[f] - camera, solid.Normals[f]) >= 0)
                            continue;

                        item.Sides |= 1 << f;

                        foreach (var corner in solid.Corners[f])
                        {
                            var p = project(corner);
                            corners.Add(p);
                            item.Min = Vector2.ComponentMin(item.Min, p);
                            item.Max = Vector2.ComponentMax(item.Max, p);
                        }
                    }

                    if (item.Sides == 0)
                        continue;

                    item.Depth = ((solid.Min + solid.Max) / 2 - camera).Length;
                    drawn.Add(item);
                }

                // A solid must be drawn before every solid that can hide part of it. Two boxes that are apart along an axis
                // have a plane between them, and the one on the camera's side of it can hide the other but never the reverse.
                // When two axes disagree, neither can hide the other and no order is needed between them.
                int n = drawn.Count;
                var after = new List<int>?[n];
                int[] waiting = new int[n];

                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        if (drawn[i].Max.X < drawn[j].Min.X || drawn[j].Max.X < drawn[i].Min.X || drawn[i].Max.Y < drawn[j].Min.Y || drawn[j].Max.Y < drawn[i].Min.Y)
                            continue;

                        var a = solids[drawn[i].Solid];
                        var b = solids[drawn[j].Solid];
                        int vote = 0;

                        for (int k = 0; k < 3; k++)
                        {
                            int side;

                            if (a.Max[k] <= b.Min[k] + 1e-4f)
                                side = camera[k] > (a.Max[k] + b.Min[k]) / 2 ? 1 : 2;
                            else if (b.Max[k] <= a.Min[k] + 1e-4f)
                                side = camera[k] > (b.Max[k] + a.Min[k]) / 2 ? 2 : 1;
                            else
                                continue;

                            vote |= side;
                        }

                        // 1: i is behind, so it goes first. 2: j goes first. 3: the axes disagree.
                        if (vote == 1)
                        {
                            (after[i] ??= new List<int>()).Add(j);
                            waiting[j]++;
                        }
                        else if (vote == 2)
                        {
                            (after[j] ??= new List<int>()).Add(i);
                            waiting[i]++;
                        }
                    }
                }

                bool[] placed = new bool[n];

                for (int count = 0; count < n; count++)
                {
                    // Farthest first among the solids nothing is waiting on; if a cycle leaves none, farthest overall.
                    int pick = -1;

                    for (int pass = 0; pass < 2 && pick < 0; pass++)
                    {
                        for (int i = 0; i < n; i++)
                        {
                            if (placed[i] || (pass == 0 && waiting[i] > 0))
                                continue;

                            if (pick < 0 || drawn[i].Depth > drawn[pick].Depth)
                                pick = i;
                        }
                    }

                    placed[pick] = true;

                    if (after[pick] != null)
                    {
                        foreach (int j in after[pick]!)
                            waiting[j]--;
                    }

                    var item = drawn[pick];
                    var solid = solids[item.Solid];
                    int c = item.FirstCorner;

                    for (int f = 0; f < 6; f++)
                    {
                        if ((item.Sides & (1 << f)) == 0)
                            continue;

                        output.Add(new Face(corners[c], corners[c + 1], corners[c + 2], corners[c + 3], solid.Tones[f]));
                        c += 4;
                    }
                }
            }

            private static Solid[] createSolids()
            {
                const float width = 12 * unit, depth = 4 * unit;
                const float case_x = width / 2 + case_margin, case_y = depth / 2 + case_margin;
                const float opening_x = width / 2 + opening_clearance, opening_y = depth / 2 + opening_clearance;
                const float plate = case_height - recess_depth;

                var list = new List<Solid>
                {
                    // The base, its top being the sunken plate.
                    new Solid(-case_x, case_x, -case_y, case_y, 0, plate, 0, grey, black, -1),
                    // The rim around the opening; each bar's side facing the keys is a wall of the recess.
                    new Solid(-case_x, case_x, -case_y, -opening_y, plate, case_height, 0, grey, white, back),
                    new Solid(-case_x, case_x, opening_y, case_y, plate, case_height, 0, grey, white, front),
                    new Solid(-case_x, -opening_x, -opening_y, opening_y, plate, case_height, 0, grey, white, right),
                    new Solid(opening_x, case_x, -opening_y, opening_y, plate, case_height, 0, grey, white, left),
                };

                for (int row = 0; row < layout.Length; row++)
                {
                    float y = depth / 2 - (row + 0.5f) * unit;
                    float x = -width / 2;

                    foreach (var (_, keyWidth) in layout[row])
                    {
                        list.Add(new Solid(x + cap_gap / 2, x + keyWidth * unit - cap_gap / 2, y - unit / 2 + cap_gap / 2, y + unit / 2 - cap_gap / 2,
                            case_height, case_height + cap_height, cap_top_inset, grey, white, -1));
                        x += keyWidth * unit;
                    }
                }

                return list.ToArray();
            }

            private struct DrawnSolid
            {
                public int Solid;
                public int Sides;
                public int FirstCorner;
                public Vector2 Min, Max;
                public float Depth;
            }

            /// <summary>
            /// A box whose top may be inset on all four sides: the case parts and the keycaps.
            /// </summary>
            private sealed class Solid
            {
                public readonly Vector3 Min, Max;
                public readonly Vector3[][] Corners = new Vector3[6][];
                public readonly Vector3[] Centres = new Vector3[6];
                public readonly Vector3[] Normals = new Vector3[6];
                public readonly float[] Tones = new float[6];

                /// <param name="x0">Left edge of the bottom.</param>
                /// <param name="x1">Right edge of the bottom.</param>
                /// <param name="y0">Front edge of the bottom.</param>
                /// <param name="y1">Back edge of the bottom.</param>
                /// <param name="z0">Height of the bottom.</param>
                /// <param name="z1">Height of the top.</param>
                /// <param name="inset">How much narrower the top is than the bottom, on each side.</param>
                /// <param name="sideTone">Tone of the bottom and the four sides.</param>
                /// <param name="topTone">Tone of the top.</param>
                /// <param name="recessSide">The side that is a wall of the recess and so black, or -1.</param>
                public Solid(float x0, float x1, float y0, float y1, float z0, float z1, float inset, float sideTone, float topTone, int recessSide)
                {
                    Min = new Vector3(x0, y0, z0);
                    Max = new Vector3(x1, y1, z1);

                    Vector3[] b = { new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x0, y1, z0) };
                    Vector3[] t = { new Vector3(x0 + inset, y0 + inset, z1), new Vector3(x1 - inset, y0 + inset, z1), new Vector3(x1 - inset, y1 - inset, z1), new Vector3(x0 + inset, y1 - inset, z1) };

                    // Counterclockwise seen from outside.
                    Corners[bottom] = new[] { b[3], b[2], b[1], b[0] };
                    Corners[top] = t;
                    Corners[front] = new[] { b[0], b[1], t[1], t[0] };
                    Corners[right] = new[] { b[1], b[2], t[2], t[1] };
                    Corners[back] = new[] { b[2], b[3], t[3], t[2] };
                    Corners[left] = new[] { b[3], b[0], t[0], t[3] };

                    for (int f = 0; f < 6; f++)
                    {
                        var c = Corners[f];
                        Centres[f] = (c[0] + c[1] + c[2] + c[3]) / 4;
                        Normals[f] = Vector3.Normalize(Vector3.Cross(c[1] - c[0], c[2] - c[0]));
                        Tones[f] = f == top ? topTone : f == recessSide ? black : sideTone;
                    }
                }
            }
        }
    }
}

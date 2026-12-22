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
    /// The 40% keyboard of the intro, drawn with flat polygons. By default it is an outline: white edges on black faces,
    /// hidden edges removed, with the case drawn as one plain slab. With <see cref="Outlined"/> off it is filled in three
    /// tones instead: key tops and the case rim white, key sides and the case walls grey, the sunken plate and its walls
    /// black. The model is the Blender one: a tray case and 41 blank keycaps on a 12-key grid, measured in millimetres.
    /// </summary>
    /// <remarks>
    /// The keyboard stands in front of a fixed camera. <see cref="Spin"/> turns it about the vertical axis
    /// (counterclockwise seen from above) and <see cref="Tilt"/> leans it about its own left-right axis, like the Z and X
    /// rotations of the Blender object, and <see cref="Elevation"/> is how far above it the camera looks down from.
    /// The point it turns about, the middle of the case's underside, is drawn at the centre of this drawable.
    /// The defaults are pose 2: the keyboard tilted 38.765 degrees, seen from 140.66 degrees round and 12.02 degrees up
    /// at 840 mm, as fitted to the Blender screenshot. <see cref="SpinIn"/> turns it there.
    /// </remarks>
    public partial class IntroKeyboard : CompositeDrawable
    {
        public const float REST_SPIN = 50.66f;
        public const float REST_TILT = 38.765f;
        public const float REST_ELEVATION = 12.02f;
        public const float CAMERA_DISTANCE = 840;

        /// <summary>
        /// Where <see cref="SpinIn"/> starts: seen from the front right and 6 degrees up, the owner's pick of the
        /// frames of an earlier, longer spin.
        /// </summary>
        public const float START_SPIN = -59.96f;

        /// <inheritdoc cref="START_SPIN"/>
        public const float START_ELEVATION = 6.0f;

        /// <summary>
        /// Frames 54 to 79.5 of the intro clock at 60 fps, 900 to 1325 ms.
        /// </summary>
        public const double SPIN_DURATION = 425;

        /// <summary>
        /// How wide the keyboard is until it starts to grow, as <see cref="KeyboardWidth"/>.
        /// </summary>
        public const float START_WIDTH = 0.1f;

        /// <summary>
        /// How wide it would grow by the reveal if it did not shrink again.
        /// </summary>
        private const float largest_width = 0.17f;

        /// <summary>
        /// How wide it has shrunk to at the reveal.
        /// </summary>
        private const float end_width = 0.01f;

        /// <summary>
        /// The power it grows by. The higher it is, the slower it starts and the faster it grows at the end.
        /// </summary>
        private const double growth = 1.5;

        /// <summary>
        /// The power it shrinks by. High enough that it only does in the last few frames.
        /// </summary>
        private const double shrink = 100;

        /// <summary>
        /// The focal length, in on-screen keyboard widths, at which the keyboard in pose 2 is exactly one keyboard width across.
        /// </summary>
        private const float focal_per_width = 3.931113f;

        /// <summary>
        /// Outline thickness, in on-screen keyboard widths.
        /// </summary>
        private const float line_per_width = 0.0052f;

        private readonly KeyboardShape shape;

        public IntroKeyboard()
        {
            RelativeSizeAxes = Axes.Both;

            // Drawn at twice the resolution and scaled down, which smooths the polygon edges.
            InternalChild = new BufferedContainer
            {
                RelativeSizeAxes = Axes.Both,
                FrameBufferScale = new Vector2(2),
                Children = new Drawable[]
                {
                    Lines = new IntroLines { RelativeSizeAxes = Axes.Both },
                    shape = new KeyboardShape { RelativeSizeAxes = Axes.Both },
                },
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
        /// Whether the keyboard is drawn as an outline (the default) or filled in three tones.
        /// </summary>
        public bool Outlined
        {
            get => shape.Outlined;
            set => shape.Outlined = value;
        }

        /// <summary>
        /// Where the keyboard is drawn, as fractions of this drawable's size: the middle by default. Every position gets
        /// an identical keyboard in the same pose, all drawn together.
        /// </summary>
        public IReadOnlyList<Vector2> Positions
        {
            get => shape.Positions;
            set => shape.Positions = value;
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
        /// How wide the keyboard is part of the way through growing, from 0 at the start to 1 at the end.
        /// </summary>
        public static float WidthAt(double progress)
        {
            progress = Math.Clamp(progress, 0, 1);

            double grown = START_WIDTH + (largest_width - START_WIDTH) * Math.Pow(progress, growth);
            return (float)(grown + (end_width - grown) * Math.Pow(progress, shrink));
        }

        /// <summary>
        /// Where the middle of every keycap is from the middle of the keyboard, in key widths (right and away from the typist):
        /// row by row from the back, each row left to right.
        /// </summary>
        public static readonly IReadOnlyList<Vector2> KeyPositions = Geometry.CreateKeyPositions();

        private static readonly float[] key_widths = Geometry.CreateKeyWidths();

        /// <summary>
        /// The space bar's place in <see cref="KeyPositions"/>.
        /// </summary>
        public static readonly int SPACE_BAR = Array.IndexOf(key_widths, key_widths.Max());

        private static readonly IReadOnlyList<Geometry.Face> rest_faces = Geometry.CreateRestFaces();

        /// <summary>
        /// How far from the middle of the screen the edge of the keyboard is in pose 2, in on-screen keyboard widths, on the side
        /// <paramref name="direction"/> is, in turns clockwise from the right.
        /// </summary>
        public static float EdgeAt(float direction)
        {
            var along = new Vector2(MathF.Cos(direction * MathF.Tau), MathF.Sin(direction * MathF.Tau));
            float furthest = 0;

            foreach (var face in rest_faces)
            {
                furthest = Math.Max(furthest, crossing(face.A, face.B));
                furthest = Math.Max(furthest, crossing(face.B, face.C));
                furthest = Math.Max(furthest, crossing(face.C, face.D));
                furthest = Math.Max(furthest, crossing(face.D, face.A));
            }

            return furthest;

            // How far out in that direction it crosses the side from one corner to the next, if it does.
            float crossing(Vector2 from, Vector2 to)
            {
                float a = along.X * from.Y - along.Y * from.X, b = along.X * to.Y - along.Y * to.X;

                return a * b > 0 || a == b ? 0 : Vector2.Dot(from + (to - from) * (a / (a - b)), along);
            }
        }

        /// <summary>
        /// Whether two keycaps, by their place in <see cref="KeyPositions"/>, are next to each other, corners included.
        /// </summary>
        public static bool KeysTouch(int a, int b)
        {
            var between = KeyPositions[a] - KeyPositions[b];
            return Math.Abs(between.Y) < 1.5f && Math.Abs(between.X) - (key_widths[a] + key_widths[b]) / 2 < 0.01f;
        }

        /// <summary>
        /// Which side the lines of every keycap come from, in turns clockwise from the right. They go round in the order the keycaps
        /// are in about the middle of the keyboard on screen in pose 2, but evenly spaced: few keycaps are above or below it.
        /// </summary>
        public static readonly IReadOnlyList<float> KeyDirections = Geometry.CreateKeyDirections();

        /// <summary>
        /// The lines the keycaps light up for, behind the keyboard.
        /// </summary>
        public IntroLines Lines { get; }

        /// <summary>
        /// The keycaps that are lit up, by their place in <see cref="KeyPositions"/>. In the outline a lit one is filled in, white on top
        /// and grey on its sides.
        /// </summary>
        public IReadOnlyCollection<int> LitKeys
        {
            get => shape.LitKeys;
            set => shape.LitKeys = value;
        }

        /// <summary>
        /// Puts the keyboard in its start pose and turns it to pose 2: counterclockwise seen from above through 110.62 degrees
        /// while the view rises from 6 to 12.02 degrees, fast at first and slowing down.
        /// </summary>
        public void SpinIn(double duration = SPIN_DURATION)
        {
            Spin = START_SPIN;
            Elevation = START_ELEVATION;

            this.TransformTo(nameof(Spin), REST_SPIN, duration, Easing.OutCubic);
            this.TransformTo(nameof(Elevation), REST_ELEVATION, duration, Easing.OutCubic);
        }

        private partial class KeyboardShape : IntroQuads
        {
            private float spin = REST_SPIN;
            private float tilt = REST_TILT;
            private float elevation = REST_ELEVATION;
            private float keyboardWidth = START_WIDTH;
            private bool outlined = true;
            private readonly List<Vector2> positions = new List<Vector2> { new Vector2(0.5f) };
            private readonly HashSet<int> litKeys = new HashSet<int>();

            public IReadOnlyCollection<int> LitKeys
            {
                get => litKeys;
                set
                {
                    if (litKeys.SetEquals(value))
                        return;

                    litKeys.Clear();
                    litKeys.UnionWith(value);
                    facesValid = false;
                }
            }

            public bool Outlined
            {
                get => outlined;
                set
                {
                    outlined = value;
                    facesValid = false;
                }
            }

            public IReadOnlyList<Vector2> Positions
            {
                get => positions;
                set
                {
                    positions.Clear();
                    positions.AddRange(value);
                    facesValid = false;
                }
            }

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

            private readonly List<Geometry.Face> projected = new List<Geometry.Face>();
            private bool facesValid;
            private Vector2 facesSize;

            protected override void Update()
            {
                base.Update();

                if (facesValid && facesSize == DrawSize)
                    return;

                Geometry.Project(spin, tilt, elevation, CAMERA_DISTANCE, focal_per_width * keyboardWidth * DrawWidth, Vector2.Zero, outlined, projected);

                float lineWidth = Math.Max(0.5f, line_per_width * keyboardWidth * DrawWidth);
                Quads.Clear();

                foreach (var position in positions)
                {
                    var offset = position * DrawSize;

                    foreach (var face in projected)
                    {
                        var moved = new FlatQuad(face.A + offset, face.B + offset, face.C + offset, face.D + offset, outlined && !litKeys.Contains(face.Key) ? 0 : face.Tone);
                        Quads.Add(moved);

                        if (!outlined)
                            continue;

                        // Each face hides what is behind it, then draws its own edges.
                        AddLine(moved.A, moved.B, lineWidth);
                        AddLine(moved.B, moved.C, lineWidth);
                        AddLine(moved.C, moved.D, lineWidth);
                        AddLine(moved.D, moved.A, lineWidth);
                    }
                }

                facesValid = true;
                facesSize = DrawSize;
                Invalidate(Invalidation.DrawNode);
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
            /// The outline's model: the same keys on a plain slab, with no rim, recess or seams to draw edges for.
            /// </summary>
            private static readonly Solid[] slab_solids = createSlabSolids();

            /// <summary>
            /// One drawn side: its corners in screen space, in order around it, its tone from 0 (black) to 1 (white), and the
            /// place in <see cref="KeyPositions"/> of the keycap it is on, or -1.
            /// </summary>
            public readonly struct Face
            {
                public readonly Vector2 A, B, C, D;
                public readonly float Tone;
                public readonly int Key;

                public Face(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float tone, int key)
                {
                    A = a;
                    B = b;
                    C = c;
                    D = d;
                    Tone = tone;
                    Key = key;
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
            /// <param name="plainBody">Draw the case as one plain slab, for the outline.</param>
            /// <param name="output">Cleared, then filled in drawing order.</param>
            public static void Project(float spinDegrees, float tiltDegrees, float elevationDegrees, float distance, float focal, Vector2 centre, bool plainBody, List<Face> output)
            {
                output.Clear();

                var set = plainBody ? slab_solids : solids;

                // The case comes first in either set, then the keycaps in order.
                int caseParts = set.Length - layout.Sum(row => row.Length);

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

                var drawn = new List<DrawnSolid>(set.Length);
                var corners = new List<Vector2>(set.Length * 12);

                for (int i = 0; i < set.Length; i++)
                {
                    var solid = set[i];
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

                        var a = set[drawn[i].Solid];
                        var b = set[drawn[j].Solid];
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
                    var solid = set[item.Solid];
                    int c = item.FirstCorner;

                    for (int f = 0; f < 6; f++)
                    {
                        if ((item.Sides & (1 << f)) == 0)
                            continue;

                        output.Add(new Face(corners[c], corners[c + 1], corners[c + 2], corners[c + 3], solid.Tones[f], Math.Max(-1, item.Solid - caseParts)));
                        c += 4;
                    }
                }
            }

            public static Vector2[] CreateKeyPositions()
            {
                var positions = new List<Vector2>();

                for (int row = 0; row < layout.Length; row++)
                {
                    float x = -6;

                    foreach (var (_, keyWidth) in layout[row])
                    {
                        positions.Add(new Vector2(x + keyWidth / 2, 1.5f - row));
                        x += keyWidth;
                    }
                }

                return positions.ToArray();
            }

            public static float[] CreateKeyWidths() => layout.SelectMany(row => row.Select(key => key.width)).ToArray();

            /// <summary>
            /// The outlined keyboard in pose 2 about the origin, one unit across.
            /// </summary>
            public static List<Face> CreateRestFaces()
            {
                var faces = new List<Face>();
                Project(REST_SPIN, REST_TILT, REST_ELEVATION, CAMERA_DISTANCE, focal_per_width, Vector2.Zero, true, faces);
                return faces;
            }

            public static float[] CreateKeyDirections()
            {
                var faces = CreateRestFaces();

                int count = layout.Sum(row => row.Length);
                float[] actual = new float[count];

                for (int key = 0; key < count; key++)
                {
                    var middle = faces.Where(f => f.Key == key).Aggregate(Vector2.Zero, (sum, f) => sum + f.A + f.B + f.C + f.D);
                    actual[key] = MathF.Atan2(middle.Y, middle.X) / MathF.Tau;
                }

                int[] order = Enumerable.Range(0, count).OrderBy(key => actual[key]).ToArray();
                float even(int place) => (place + 0.5f) / count;

                // Turned to where they are closest to the actual directions.
                var off = order.Select((key, place) => MathF.Tau * (actual[key] - even(place))).Aggregate(Vector2.Zero, (sum, angle) => sum + new Vector2(MathF.Cos(angle), MathF.Sin(angle)));
                float turn = MathF.Atan2(off.Y, off.X) / MathF.Tau;

                float[] directions = new float[count];
                for (int place = 0; place < count; place++)
                    directions[order[place]] = (even(place) + turn + 1) % 1;

                return directions;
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

            private static Solid[] createSlabSolids()
            {
                const float case_x = 6 * unit + case_margin, case_y = 2 * unit + case_margin;

                var list = new List<Solid> { new Solid(-case_x, case_x, -case_y, case_y, 0, case_height, 0, grey, white, -1) };
                list.AddRange(solids[5..]);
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

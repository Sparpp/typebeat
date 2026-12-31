// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The stars of the <see cref="MenuSky"/>: where each one is through the loop, and how space bends it there.
    /// </summary>
    /// <remarks>
    /// Lengths are pixels of a 1920 wide menu, from the middle of the area the stars go round, with Y down.
    /// Every star is an outline with straight edges, put in its place in a flat sky. The bend then moves each of its points on its own.
    /// It pushes everything out of an ellipse about the lyrics, and turns it further the closer it is, so what comes near is drawn out into a streak.
    /// </remarks>
    public class MenuSkyStars
    {
        /// <summary>
        /// How long the stars take to be back where they were, in seconds.
        /// </summary>
        public const double LOOP = 90;

        /// <summary>
        /// Half the size of the ellipse nothing comes into.
        /// </summary>
        private const float inner_width = 690, inner_height = 107;

        private readonly List<Star> stars = new List<Star>();

        // The stars that are caught in a whirl, and those that have fallen in one, which do not come back. Both are as of the same time around the loop.
        private HashSet<int> caught = new HashSet<int>(), fallen = new HashSet<int>();
        private int caughtIn;

        // Those of the ones that are caught that a whirl takes along, each with the time around the loop that it is from.
        private readonly List<(int Star, int Loop)> takenAlong = new List<(int, int)>();

        /// <param name="source">The shapes and ways of the stars, in the format its first lines tell.</param>
        public MenuSkyStars(TextReader source)
        {
            var shapes = new Dictionary<string, Vector2[]>();

            while (source.ReadLine() is string line)
            {
                string[] parts = line.Split(' ');

                switch (parts[0])
                {
                    case "shape":
                        shapes.Add(parts[1], pairs(parts, 2).Select(p => new Vector2((float)p.First, (float)p.Second)).ToArray());
                        break;

                    case "star":
                        stars.Add(new Star(parts[1], shapes[parts[1]], shapes[parts[2]], (float)number(parts[3]), number(parts[4]), number(parts[5]), pairs(parts, 6).ToArray()));
                        break;
                }
            }

            linkLoops();

            static double number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

            static IEnumerable<(double First, double Second)> pairs(string[] parts, int from)
            {
                for (int i = from; i + 1 < parts.Length; i += 2)
                    yield return (number(parts[i]), number(parts[i + 1]));
            }
        }

        /// <summary>
        /// Where the loop starts over, others are in the places of those it ends with. This finds out which.
        /// </summary>
        private void linkLoops()
        {
            var starting = stars.Where(s => s.From <= 0).Select(s => (Star: s, s.PlaceAt(0).Position)).ToArray();

            for (int i = 0; i < stars.Count; i++)
            {
                // Steps of the golden ratio, for any number of them to be spread evenly.
                stars[i].Lot = i * 0.618034f % 1;

                if (stars[i].To < LOOP)
                    continue;

                var end = stars[i].PlaceAt(LOOP).Position;
                var next = starting.MinBy(s => (s.Position - end).LengthSquared).Star;

                next.Before = i;
                stars[i].After = stars.IndexOf(next);
            }
        }

        /// <summary>
        /// Which star it was, when stars were last caught, that is this one now.
        /// </summary>
        /// <param name="star">The star.</param>
        /// <param name="loop">Which time around the loop it is now.</param>
        private int whenCaught(int star, int loop)
        {
            while (loop-- > caughtIn && stars[star].Before is int before)
                star = before;

            return star;
        }

        private bool isOneOf(HashSet<int> some, int star, int loop) => some.Count > 0 && some.Contains(whenCaught(star, loop));

        /// <summary>
        /// Chooses the stars that the next <see cref="Whirl"/> is for: those on the closest orbits.
        /// </summary>
        /// <param name="time">In seconds. The loop starts over as often as it has to.</param>
        /// <param name="share">How many of the stars that can be seen are caught, from 0 for none to 1 for all.</param>
        /// <param name="view">Half the size of what can be seen of the sky.</param>
        public void Catch(double time, float share, Vector2 view)
        {
            int loop = loopOf(time);

            fallen = Enumerable.Range(0, stars.Count).Where(i => isOneOf(fallen, i, loop)).ToHashSet();
            caughtIn = loop;
            time -= loop * LOOP;

            // What is not in the sky goes by where it comes into it, or where it has left it.
            var places = stars.Select(s => s.PlaceAt(time)).ToArray();
            float[] seen = places.Where((p, i) => time >= stars[i].From && time < stars[i].To && Math.Abs(p.Position.X) < view.X && Math.Abs(p.Position.Y) < view.Y)
                                 .Select(p => p.Orbit).Order().ToArray();

            int count = (int)MathF.Round(seen.Length * share);
            float furthest = share >= 1 ? float.PositiveInfinity : count > 0 ? seen[count - 1] : float.NegativeInfinity;

            caught = Enumerable.Range(0, stars.Count).Where(i => places[i].Orbit <= furthest).ToHashSet();

            takenAlong.Clear();

            foreach (int i in caught)
            {
                addIfThere(i, 0);

                // Where the loop starts over, some come in, and others only go on.
                if (stars[i].Before == null)
                    addIfThere(i, 1);
            }

            // Also those that come into the sky before a whirl is over, or before they are all back if it is stopped.
            void addIfThere(int star, int later)
            {
                if (stars[star].From + later * LOOP <= time + 2 * Whirl.DURATION && stars[star].To + later * LOOP > time)
                    takenAlong.Add((star, loop + later));
            }
        }

        private static int loopOf(double time) => (int)Math.Floor(time / LOOP);

        /// <summary>
        /// Gets the stars that are in the sky.
        /// </summary>
        /// <param name="time">In seconds. The loop starts over as often as it has to.</param>
        /// <param name="pixel">The size of a pixel of the screen.</param>
        /// <param name="moves">What each of them does around this time. Cleared first.</param>
        /// <param name="whirl">The whirl that those of the last <see cref="Catch"/> are in, if any.</param>
        public void GetMoves(double time, float pixel, List<Move> moves, Whirl? whirl = null)
        {
            moves.Clear();

            // Those that are not in the sky right now do not come into it later on either.
            if (whirl?.Time >= Whirl.DURATION)
            {
                fallen.UnionWith(caught);
                whirl = null;
            }

            int loop = loopOf(time);

            for (int i = 0; i < stars.Count; i++)
            {
                if (isOneOf(fallen, i, loop) || (whirl != null && isOneOf(caught, i, loop)))
                    continue;

                if (stars[i].GetMove(time - loop * LOOP, (double)i / stars.Count, pixel) is Move move)
                    moves.Add(move);
            }

            if (whirl == null)
                return;

            foreach (var (caughtAs, caughtLoop) in takenAlong)
            {
                if (fallen.Contains(caughtAs))
                    continue;

                int i = caughtAs;
                double starTime = time - caughtLoop * LOOP;

                while (starTime >= LOOP && stars[i].After is int after)
                {
                    i = after;
                    starTime -= LOOP;
                }

                // Those that come or go meanwhile wait where they do that, for none to do it where the whirl takes them.
                starTime = Math.Clamp(starTime, stars[i].From, stars[i].To - 0.001);
                stars[i].GetMove(starTime, (double)i / stars.Count, pixel);

                if (stars[i].GetMove(starTime, pixel, whirl.Value, stars[caughtAs].Lot) is Move move)
                    moves.Add(move);
                else
                    fallen.Add(caughtAs);
            }
        }

        /// <summary>
        /// Some of the stars go round faster and faster from how they already do, and fall into one place, which they do not come out of again. The others go on as they would without this.
        /// </summary>
        /// <param name="Time">The seconds since it began.</param>
        /// <param name="Place">What they fall into.</param>
        public readonly record struct Whirl(float Time, Vector2 Place)
        {
            /// <summary>
            /// When all of those that fall are there, in seconds.
            /// </summary>
            public const float DURATION = 1.95f;
        }

        /// <summary>
        /// A star over a moment that is short enough for each of its points to go straight.
        /// </summary>
        /// <param name="From">When it starts, in seconds of the loop.</param>
        /// <param name="To">When it ends, in seconds of the loop.</param>
        /// <param name="Dim">Whether it is in the darker colour.</param>
        /// <param name="Points">Its points.</param>
        /// <param name="Quads">The places in <paramref name="Points"/> of the corners of the quads it is made of, four at a time in order around it.</param>
        public record Move(double From, double To, bool Dim, MovePoint[] Points, int[] Quads);

        /// <summary>
        /// Where a point is at the start and at the end, and how opaque it is then.
        /// </summary>
        public readonly record struct MovePoint(Vector2 From, Vector2 To, float OpacityFrom, float OpacityTo);

        /// <summary>
        /// A place in the sky by the orbit it is on and how far round that it is.
        /// </summary>
        private readonly record struct Place(float Orbit, float Angle)
        {
            public Vector2 Position => new Vector2((inner_width + Orbit) * MathF.Cos(Angle), (inner_height + Orbit) * MathF.Sin(Angle));

            public Place To(Place other, float progress) => new Place(Orbit + (other.Orbit - Orbit) * progress, Angle + MathF.IEEERemainder(other.Angle - Angle, MathF.Tau) * progress);
        }

        /// <summary>
        /// Where a star is, and where the points of its outline are.
        /// </summary>
        private record Outline(Place Middle, Place[] Points)
        {
            public Point[] Soften(float pixel) => soften(Array.ConvertAll(Points, p => p.Position), pixel);
        }

        /// <summary>
        /// A point of an outline. The edge fades from <see cref="Inner"/>, where it is as opaque as <see cref="Opacity"/>, to nothing at <see cref="Outer"/>.
        /// </summary>
        private readonly record struct Point(Vector2 Position, Vector2 Inner, Vector2 Outer, float Opacity);

        private class Star
        {
            /// <summary>
            /// How often it is worked out where a star is, in times a second.
            /// </summary>
            private const int rate = 8;

            /// <summary>
            /// When it comes and goes, in seconds of the loop.
            /// </summary>
            public readonly double From, To;

            /// <summary>
            /// From 0 to 1, other for every star, for no two to fall quite the same way in a <see cref="Whirl"/>.
            /// </summary>
            public float Lot;

            /// <summary>
            /// The star that ends the loop where this one starts it, if this one does.
            /// </summary>
            public int? Before;

            /// <summary>
            /// The star that starts the loop where this one ends it, if this one does.
            /// </summary>
            public int? After;

            private readonly bool dim;

            private readonly Vector2[] first, last;
            private readonly (double Orbit, double Turns)[] way;

            public Star(string name, Vector2[] first, Vector2[] last, float turn, double from, double to, (double Orbit, double Turns)[] way)
            {
                From = from;
                To = to;
                this.way = way;
                dim = name == "grey";

                // The closer it comes, the longer a streak it is, and the more points it takes for that to look curved.
                int step = way.Min(w => w.Orbit) < 150 ? 1 : name is "white" or "grey" ? 3 : 2;

                this.first = prepare(first);
                this.last = prepare(last);

                Vector2[] prepare(Vector2[] shape)
                {
                    var points = shape.Where((_, i) => i % step == 0).ToArray();

                    // Larger where cutting corners made it smaller.
                    float scale = MathF.Sqrt(areaOf(shape) / areaOf(points));
                    float sin = scale * MathF.Sin(float.DegreesToRadians(turn)), cos = scale * MathF.Cos(float.DegreesToRadians(turn));

                    return points.Select(p => new Vector2(cos * p.X - sin * p.Y, sin * p.X + cos * p.Y)).ToArray();
                }
            }

            private static float areaOf(Vector2[] shape)
            {
                float area = 0;

                for (int i = 0; i < shape.Length; i++)
                    area += Vector2.PerpDot(shape[i], shape[(i + 1) % shape.Length]) / 2;

                return area;
            }

            private Move? move;
            private Outline outlineBefore = null!, outlineAfter = null!;
            private Point[]? moveEnd;
            private float movePixel;
            private int[]? insides;
            private int[] quads = Array.Empty<int>();

            /// <summary>
            /// What the star does around a time, or null if it is not there.
            /// </summary>
            /// <param name="time">In seconds of the loop.</param>
            /// <param name="turn">From 0 to 1, other for every star, for them not to be worked out all at once.</param>
            /// <param name="pixel">The size of a pixel of the screen.</param>
            public Move? GetMove(double time, double turn, float pixel)
            {
                if (time < From || time >= To)
                    return null;

                bool samePixel = Math.Abs(pixel - movePixel) < pixel * 0.01f;

                if (move != null && samePixel && time >= move.From && time < move.To)
                    return move;

                double step = Math.Floor(time * rate - turn);
                double start = Math.Max(From, (step + turn) / rate), end = Math.Min(To, (step + 1 + turn) / rate);

                // Mostly it goes on from where it was.
                bool goesOn = move != null && samePixel && start == move.To;

                outlineBefore = goesOn ? outlineAfter : outlineAt(start);
                outlineAfter = outlineAt(end);

                var before = goesOn ? moveEnd! : outlineBefore.Soften(pixel);
                var after = outlineAfter.Soften(pixel);

                moveEnd = after;
                movePixel = pixel;
                return move = createMove(start, end, before, after);
            }

            /// <summary>
            /// What the star does right now as it falls in a whirl, or null if it is there. Goes by what it would do without one.
            /// </summary>
            /// <param name="time">In seconds of the loop.</param>
            /// <param name="pixel">The size of a pixel of the screen.</param>
            /// <param name="whirl">The whirl.</param>
            /// <param name="lot">The <see cref="Lot"/> that it was caught with.</param>
            public Move? GetMove(double time, float pixel, Whirl whirl, float lot)
            {
                float progress = (float)((time - move!.From) / (move.To - move.From));
                var middle = outlineBefore.Middle.To(outlineAfter.Middle, progress);
                var way = new WhirledWay(whirl, lot, middle.Orbit);

                var places = new Place[outlineBefore.Points.Length];
                var outline = new Vector2[places.Length];

                for (int i = 0; i < places.Length; i++)
                {
                    places[i] = outlineBefore.Points[i].To(outlineAfter.Points[i], progress);
                    outline[i] = way.At(places[i], whirl.Time);
                }

                // Drawn out along its way: what is ahead of its middle is where it gets to in a moment, and what is behind where it was a moment ago.
                var here = way.At(middle, whirl.Time);
                var direction = way.At(middle, whirl.Time + 0.001f) - here;
                float length = 0;

                if (direction.LengthSquared > 0)
                {
                    direction.Normalize();

                    foreach (var point in outline)
                        length = Math.Max(length, Math.Abs(Vector2.Dot(point - here, direction)));
                }

                if (length > 0)
                {
                    for (int i = 0; i < outline.Length; i++)
                        outline[i] = way.At(places[i], whirl.Time + Vector2.Dot(outline[i] - here, direction) / length * WhirledWay.EXPOSURE / 2);
                }

                if (outline.All(point => (point - outline[0]).LengthSquared < pixel * pixel / 100))
                    return null;

                var points = soften(outline, pixel);
                return createMove(time, time + 1, points, points);
            }

            private Move createMove(double start, double end, Point[] before, Point[] after)
            {
                int count = before.Length;
                var points = new MovePoint[count * 2];

                for (int i = 0; i < count; i++)
                {
                    points[i * 2] = new MovePoint(before[i].Inner, after[i].Inner, before[i].Opacity, after[i].Opacity);
                    points[i * 2 + 1] = new MovePoint(before[i].Outer, after[i].Outer, 0, 0);
                }

                // The same ones do until one of them turns over.
                if (insides != null && areWithin(before, insides))
                    return new Move(start, end, dim, points, quads);

                insides = triangulate(before);
                quads = new int[insides.Length / 3 * 4 + count * 4];
                int added = 0;

                for (int i = 0; i < insides.Length; i += 3)
                    addQuad(insides[i] * 2, insides[i + 1] * 2, insides[i + 2] * 2, insides[i + 2] * 2);

                for (int i = 0; i < count; i++)
                {
                    int next = (i + 1) % count;
                    addQuad(i * 2, i * 2 + 1, next * 2 + 1, next * 2);
                }

                return new Move(start, end, dim, points, quads);

                void addQuad(int a, int b, int c, int d)
                {
                    quads[added++] = a;
                    quads[added++] = b;
                    quads[added++] = c;
                    quads[added++] = d;
                }
            }

            /// <summary>
            /// Where the middle of the star is.
            /// </summary>
            /// <param name="time">In seconds of the loop.</param>
            public Place PlaceAt(double time)
            {
                double progress = progressAt(time);
                float orbit = (float)along(progress, w => w.Orbit);

                return new Place(orbit, Orbits.AngleAt(orbit, along(progress, w => w.Turns)));
            }

            private Outline outlineAt(double time)
            {
                double progress = progressAt(time);
                var place = PlaceAt(time);
                var middle = flatAt(place.Orbit, place.Angle);

                float change = (float)(progress * progress * (3 - 2 * progress));
                var points = new Place[first.Length];

                for (int i = 0; i < points.Length; i++)
                    points[i] = bend(middle + Vector2.Lerp(first[i], last[i], change), place.Orbit);

                return new Outline(place, points);
            }

            private double progressAt(double time) => Math.Clamp((time - From) / (To - From), 0, 1);

            /// <summary>
            /// A smooth curve through what <see cref="way"/> has at even times.
            /// </summary>
            private double along(double progress, Func<(double Orbit, double Turns), double> value)
            {
                double place = progress * (way.Length - 1);
                int i = Math.Min((int)place, way.Length - 2);
                double t = place - i;

                double a = value(way[i]), b = value(way[i + 1]);
                double before = i > 0 ? value(way[i - 1]) : 3 * a - 3 * b + value(way[i + 2]);
                double after = i + 2 < way.Length ? value(way[i + 2]) : 3 * b - 3 * a + value(way[i - 1]);

                return a + t / 2 * (b - before + t * (2 * before - 5 * a + 4 * b - after + t * (3 * (a - b) + after - before)));
            }
        }

        /// <summary>
        /// Where a <see cref="Whirl"/> takes a star that falls.
        /// </summary>
        private readonly struct WhirledWay
        {
            /// <summary>
            /// The seconds of its way a star is drawn out over.
            /// </summary>
            public const float EXPOSURE = 0.05f;

            private readonly Whirl whirl;

            // When it starts to fall, and when it is there, in seconds.
            private readonly float start, end;

            public WhirledWay(Whirl whirl, float lot, float orbit)
            {
                this.whirl = whirl;

                // The ones further out come later, and none quite when another does.
                float distance = Math.Min(1, orbit / 600);
                float chance = lot * 7 % 1;

                start = Whirl.DURATION * (0.05f + 0.6f * distance + 0.1f * chance);
                end = Whirl.DURATION * (0.88f + 0.07f * distance + 0.05f * chance);
            }

            /// <param name="place">Where a point would be.</param>
            /// <param name="time">The seconds since the whirl began.</param>
            public Vector2 At(Place place, float time)
            {
                float passed = Math.Max(0, time / Whirl.DURATION);
                float progress = Math.Clamp((time - start) / (end - start), 0, 1);

                // How much is left of its distance, and of the ellipse, which turns into a circle on the way in.
                float distance = 1 - progress * progress * MathF.Sqrt(progress);
                float ellipse = 1 - progress * progress;

                float angle = place.Angle + MathF.Tau * (0.3f * MathF.Pow(passed, 8) + 0.35f * progress * progress);

                return Vector2.Lerp(whirl.Place, new Vector2((inner_width * ellipse + place.Orbit) * MathF.Cos(angle), (inner_height * ellipse + place.Orbit) * MathF.Sin(angle)), distance);
            }
        }

        private static float flatWidth(float orbit) => inner_width + orbit - 0.93f * inner_width * MathF.Exp(-orbit / 110);

        private static float flatHeight(float orbit) => inner_height + orbit - inner_height * MathF.Exp(-orbit / 90);

        private static float twist(float orbit) => 3.2f * MathF.Exp(-orbit / 90);

        /// <summary>
        /// Where a place on an orbit is before the bend.
        /// </summary>
        private static Vector2 flatAt(float orbit, float angle) => new Vector2(flatWidth(orbit) * MathF.Cos(angle - twist(orbit)), flatHeight(orbit) * MathF.Sin(angle - twist(orbit)));

        /// <summary>
        /// Bends a point of the flat sky.
        /// </summary>
        /// <param name="flat">The point.</param>
        /// <param name="near">An orbit about as far out as the point.</param>
        private static Place bend(Vector2 flat, float near)
        {
            // Finds the orbit it is on.
            float orbit = near;

            for (int i = 0; i < 12; i++)
            {
                float width = flatWidth(orbit), height = Math.Max(1e-3f, flatHeight(orbit));
                float x = flat.X / width, y = flat.Y / height;
                float growthX = (1 + 0.93f * inner_width / 110 * MathF.Exp(-orbit / 110)) / width, growthY = (1 + inner_height / 90 * MathF.Exp(-orbit / 90)) / height;

                // The square root, for being close to a straight line.
                float size = MathF.Sqrt(x * x + y * y);
                float next = Math.Max(0, orbit + (size - 1) * size / Math.Max(1e-9f, x * x * growthX + y * y * growthY));
                bool found = Math.Abs(next - orbit) < 1e-3f;

                orbit = next;

                if (found)
                    break;
            }

            return new Place(orbit, MathF.Atan2(flat.Y / Math.Max(1e-3f, flatHeight(orbit)), flat.X / flatWidth(orbit)) + twist(orbit));
        }

        /// <summary>
        /// Gives an outline an edge that fades over a pixel, half of it on either side. Where the outline is thinner than that it is less opaque instead.
        /// </summary>
        private static Point[] soften(Vector2[] outline, float pixel)
        {
            var points = new Point[outline.Length];

            // The edge from each point to the next.
            var lengths = new float[outline.Length];
            var directions = new Vector2[outline.Length];

            for (int i = 0; i < outline.Length; i++)
            {
                var along = outline[(i + 1) % outline.Length] - outline[i];

                lengths[i] = along.Length;
                directions[i] = lengths[i] > 1e-6f ? along / lengths[i] : Vector2.Zero;
            }

            for (int i = 0; i < outline.Length; i++)
            {
                var here = outline[i];
                var toLast = outline[(i + outline.Length - 1) % outline.Length] - here;
                var toNext = outline[(i + 1) % outline.Length] - here;

                // Into the outline, whose points go round clockwise.
                var inwards = perpendicular(directions[i]) + perpendicular(directions[(i + outline.Length - 1) % outline.Length]);
                inwards = inwards.LengthSquared > 0 ? inwards.Normalized() : Vector2.Zero;

                float thickness = thicknessAt(i, inwards);

                // At a tip nothing is across.
                if (Vector2.Dot(toLast, toNext) > 0)
                    thickness = Math.Min(thickness, (toNext - toLast).Length / 2);

                thickness /= pixel;

                points[i] = new Point(here, here + inwards * (Math.Min(1, thickness) / 2 * pixel), here - inwards * (pixel / 2), Math.Min(1, 2 * thickness / (thickness + 1)));
            }

            return points;

            // The size of the largest circle that touches a point from the inside and fits in the outline.
            float thicknessAt(int point, Vector2 inwards)
            {
                var here = outline[point];
                float size = float.MaxValue;

                for (int i = 0; i < outline.Length; i++)
                {
                    var start = outline[i] - here;
                    float depth = Vector2.Dot(start, inwards);

                    if (depth > 1e-6f)
                        size = Math.Min(size, start.LengthSquared / depth);

                    if (i == point || (i + 1) % outline.Length == point)
                        continue;

                    // The edge to the next one, where the circle touches it between the two.
                    var outwards = -perpendicular(directions[i]);
                    float distance = Vector2.Dot(start, outwards), slant = 1 + Vector2.Dot(inwards, outwards);

                    if (distance <= 0 || distance * 2 >= size * slant || slant < 1e-3f)
                        continue;

                    float radius = distance / slant;
                    float touch = Vector2.Dot(inwards * radius - start, directions[i]);

                    if (touch > 0 && touch < lengths[i])
                        size = radius * 2;
                }

                return size;
            }

            static Vector2 perpendicular(Vector2 v) => new Vector2(-v.Y, v.X);
        }

        private static bool areWithin(Point[] outline, int[] triangles)
        {
            for (int i = 0; i < triangles.Length; i += 3)
            {
                var a = outline[triangles[i]].Position;

                if (Vector2.PerpDot(outline[triangles[i + 1]].Position - a, outline[triangles[i + 2]].Position - a) <= 0)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Splits an outline into triangles that lie within it.
        /// </summary>
        /// <returns>The places in <paramref name="outline"/> of the corners of each, three at a time.</returns>
        private static int[] triangulate(Point[] outline)
        {
            int[] triangles = new int[(outline.Length - 2) * 3];
            int added = 0;

            // Cuts off one corner after another, the shortest cut first for the triangles not to become long.
            var left = new List<int>(Enumerable.Range(0, outline.Length));

            while (left.Count > 3)
            {
                int best = -1;
                float shortest = float.MaxValue;

                for (int i = 0; i < left.Count; i++)
                {
                    float cut = (at(i + 1) - at(i - 1)).LengthSquared;

                    if (cut < shortest && canCut(i))
                    {
                        best = i;
                        shortest = cut;
                    }
                }

                // Only where the outline crosses itself.
                if (best < 0)
                    break;

                add(best);
                left.RemoveAt(best);
            }

            add(1);
            return triangles[..added];

            void add(int corner)
            {
                triangles[added++] = left[(corner + left.Count - 1) % left.Count];
                triangles[added++] = left[corner];
                triangles[added++] = left[(corner + 1) % left.Count];
            }

            Vector2 at(int i) => outline[left[(i + left.Count) % left.Count]].Position;

            bool canCut(int corner)
            {
                Vector2 a = at(corner - 1), b = at(corner), c = at(corner + 1);

                if (Vector2.PerpDot(b - a, c - b) <= 0)
                    return false;

                for (int i = corner + 2; i < corner + left.Count - 1; i++)
                {
                    var p = at(i % left.Count);

                    if (Vector2.PerpDot(b - a, p - a) >= 0 && Vector2.PerpDot(c - b, p - b) >= 0 && Vector2.PerpDot(a - c, p - c) >= 0)
                        return false;
                }

                return true;
            }
        }

        /// <summary>
        /// Tells how far round an orbit a star is from how much of its length it has done, for it to go at an even speed.
        /// </summary>
        private static class Orbits
        {
            private const int furthest = 840;
            private const int spacing = 10;
            private const int steps = 256;

            // For every orbit, the angle after each step of the way through the first quarter. The others mirror it.
            private static readonly float[][] angles = Enumerable.Range(0, furthest / spacing + 1).Select(i => createAngles(i * spacing)).ToArray();

            public static float AngleAt(float orbit, double turns)
            {
                double quarters = (turns - Math.Floor(turns)) * 4;
                int quarter = Math.Min(3, (int)quarters);
                float part = (float)(quarters - quarter);

                float place = Math.Clamp(orbit / spacing, 0, angles.Length - 1.001f);
                int i = (int)place;

                return (quarter % 2 == 0 ? angleAt(part) : MathF.PI - angleAt(1 - part)) + quarter / 2 * MathF.PI;

                float angleAt(float p)
                {
                    p *= steps;
                    int j = Math.Min(steps - 1, (int)p);

                    float inner = angles[i][j] + (angles[i][j + 1] - angles[i][j]) * (p - j);
                    float outer = angles[i + 1][j] + (angles[i + 1][j + 1] - angles[i + 1][j]) * (p - j);
                    return inner + (outer - inner) * (place - i);
                }
            }

            private static float[] createAngles(float orbit)
            {
                const int parts = steps * 4;

                double[] lengths = new double[parts + 1];

                for (int i = 1; i <= parts; i++)
                {
                    double angle = (i - 0.5) / parts * Math.PI / 2;
                    lengths[i] = lengths[i - 1] + Math.Sqrt(Math.Pow((inner_width + orbit) * Math.Sin(angle), 2) + Math.Pow((inner_height + orbit) * Math.Cos(angle), 2));
                }

                float[] result = new float[steps + 1];
                int at = 0;

                for (int i = 0; i <= steps; i++)
                {
                    double length = lengths[^1] * i / steps;

                    while (at < parts - 1 && lengths[at + 1] < length)
                        at++;

                    result[i] = (float)((at + (length - lengths[at]) / (lengths[at + 1] - lengths[at])) / parts * Math.PI / 2);
                }

                return result;
            }
        }
    }
}

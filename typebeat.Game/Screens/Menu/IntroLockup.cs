// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// Lays out the intro's sung words as one interlocked block of large type round the keyboard: letters that fill the stage,
    /// stretched to fit, and never on the keyboard.
    /// </summary>
    /// <remarks>
    /// <para>How a layout is worked out:</para>
    /// <list type="number">
    /// <item>The stage is cut into four areas round the keyboard's box, in four different ways. Each way is tried.</item>
    /// <item>The words are dealt to the areas in order, and each area is cut into one cell per word. Every way of dealing and
    /// cutting is scored by how far it stretches the words out of shape, how much it leaves empty, how uneven it makes the
    /// words and whether it reads out of order; the lowest score wins.</item>
    /// <item>Each word's ink is stretched to fill its cell, never past a set limit: a word that would be too distorted keeps a
    /// smaller cell.</item>
    /// <item>Letters then grow taller, a few chosen ones first, until they come within the gap of another word's ink, touch a
    /// letter of their own word, or reach the keyboard's margin or the edge. This is what makes the block interlock and hug
    /// the keyboard's outline.</item>
    /// </list>
    /// <para>The intro scrubber page draws its preview from a JavaScript copy of these steps. Keep the two in step.</para>
    /// </remarks>
    public static class IntroLockup
    {
        /// <summary>
        /// The stage the layout is worked out on, in the game's own units at 16:9.
        /// </summary>
        public const float STAGE_WIDTH = 1366;

        public const float STAGE_HEIGHT = 768;

        /// <summary>
        /// The size, in pixels per em, that a <see cref="Glyph"/>'s measurements are taken at.
        /// </summary>
        public const float METRIC_EM = 200;

        /// <summary>
        /// More words than this and only the last ones, those nearest the drop, are laid out.
        /// </summary>
        private const int max_words = 16;

        private const double frame_margin = 12;

        /// <summary>
        /// A word in a cell lower than this is counted as too small to read.
        /// </summary>
        private const double min_height = 34;

        /// <summary>
        /// How close the ink of two words may come, and the space between two rows.
        /// </summary>
        private const double gap = 9;

        /// <summary>
        /// How close a letter may come to the keyboard.
        /// </summary>
        private const double keyboard_gap = gap + 5;

        private const double keyboard_box_margin = keyboard_gap + 3;

        /// <summary>
        /// 0 gives every word the same area, so short words are drawn large; 1 gives every letter about the same size.
        /// </summary>
        private const double evenness = 0.6;

        /// <summary>
        /// How far letters may grow into the space left round them, as a share of their height.
        /// </summary>
        private const double growth = 0.6;

        /// <summary>
        /// The space kept beside a word: this much of an em at the width its letters are drawn, so words stay apart however
        /// far they are stretched.
        /// </summary>
        private const double space_em = 0.3;

        /// <summary>
        /// A word is never drawn narrower or wider than this, against its natural width for its height.
        /// </summary>
        private const double stretch_min = 0.42;

        private const double stretch_max = 1.7;

        private const int group_max = 7;
        private const double empty_cost = 1.4;
        private const double proportion_cost = 0.9;
        private const double out_of_order_cost = 0.6;

        /// <summary>
        /// The size of a square of the grid that letters are tested on as they grow.
        /// </summary>
        private const double grid = 2.5;

        private static readonly int grid_width = (int)Math.Ceiling(STAGE_WIDTH / grid);
        private static readonly int grid_height = (int)Math.Ceiling(STAGE_HEIGHT / grid);

        /// <summary>
        /// One letter as the font draws it at <see cref="METRIC_EM"/>.
        /// </summary>
        public sealed class Glyph
        {
            public readonly char Character;

            /// <summary>
            /// How far the pen moves on after the letter.
            /// </summary>
            public readonly float Advance;

            /// <summary>
            /// The box round the letter's ink: across from the pen, down from the top of the line.
            /// </summary>
            public readonly float Left, Top, Right, Bottom;

            public readonly int MaskWidth, MaskHeight;

            /// <summary>
            /// Where the ink is within its box, row by row.
            /// </summary>
            public readonly bool[] Mask;

            public Glyph(char character, float advance, float left, float top, float right, float bottom, int maskWidth, int maskHeight, bool[] mask)
            {
                Character = character;
                Advance = advance;
                Left = left;
                Top = top;
                Right = right;
                Bottom = bottom;
                MaskWidth = maskWidth;
                MaskHeight = maskHeight;
                Mask = mask;
            }
        }

        /// <summary>
        /// One letter placed on the stage: the box its ink is stretched to.
        /// </summary>
        /// <param name="Word">Which of the words it belongs to.</param>
        /// <param name="Character">Its place in that word's text.</param>
        /// <param name="Glyph">Its shape.</param>
        /// <param name="X0">The left edge of its ink on the stage.</param>
        /// <param name="Y0">The top edge.</param>
        /// <param name="X1">The right edge.</param>
        /// <param name="Y1">The bottom edge.</param>
        public readonly record struct Letter(int Word, int Character, Glyph Glyph, float X0, float Y0, float X1, float Y1);

        /// <summary>
        /// Lays <paramref name="words"/> out round the keyboard.
        /// </summary>
        /// <param name="words">The words, in the order they are sung.</param>
        /// <param name="glyphs">The font: a letter's shape, or null for a character with nothing to draw.</param>
        /// <param name="keyboard">The keyboard's outline on the stage, a convex shape.</param>
        /// <param name="seed">Picks which letters grow first. The same seed gives the same layout.</param>
        public static IReadOnlyList<Letter> Layout(IReadOnlyList<string> words, Func<char, Glyph?> glyphs, IReadOnlyList<Vector2> keyboard, int seed)
        {
            var pieces = new List<Piece>();

            for (int i = Math.Max(0, words.Count - max_words); i < words.Count; i++)
            {
                var piece = Piece.From(words[i], i, 0, glyphs);
                if (piece != null)
                    pieces.Add(piece);
            }

            // One word alone is cut in two, so that it runs past the keyboard on both sides.
            bool halves = false;

            if (pieces.Count == 1 && pieces[0].Text.Length >= 4)
            {
                var whole = pieces[0];
                int middle = (whole.Text.Length + 1) / 2;
                var a = Piece.From(whole.Text[..middle], whole.Word, 0, glyphs);
                var b = Piece.From(whole.Text[middle..], whole.Word, middle, glyphs);

                if (a != null && b != null)
                {
                    pieces = new List<Piece> { a, b };
                    halves = true;
                }
            }

            if (pieces.Count == 0 || keyboard.Count < 3)
                return Array.Empty<Letter>();

            foreach (var piece in pieces)
                piece.Weight = Math.Pow(piece.Aspect, evenness);

            var frame = new Area(frame_margin, frame_margin, STAGE_WIDTH - 2 * frame_margin, STAGE_HEIGHT - 2 * frame_margin);
            double boxX0 = Math.Max(frame.X, keyboard.Min(p => p.X) - keyboard_box_margin);
            double boxY0 = Math.Max(frame.Y, keyboard.Min(p => p.Y) - keyboard_box_margin);
            double boxX1 = Math.Min(frame.Right, keyboard.Max(p => p.X) + keyboard_box_margin);
            double boxY1 = Math.Min(frame.Bottom, keyboard.Max(p => p.Y) + keyboard_box_margin);
            var box = new Area(boxX0, boxY0, boxX1 - boxX0, boxY1 - boxY0);

            List<Cell>? cells = null;

            if (halves)
            {
                var left = new Area(frame.X, frame.Y, box.X - frame.X, frame.H);
                var right = new Area(box.Right, frame.Y, frame.Right - box.Right, frame.H);
                var a = clampCell(new Cell(0, left.X + gap / 2, left.Y + gap / 2, left.W - gap, left.H - gap), pieces[0].Aspect);
                var b = clampCell(new Cell(1, right.X + gap / 2, right.Y + gap / 2, right.W - gap, right.H - gap), pieces[1].Aspect);

                // Both halves the same height.
                double h = Math.Min(a.H, b.H);
                a.Y += (a.H - h) / 2;
                a.H = h;
                b.Y += (b.H - h) / 2;
                b.H = h;
                cells = new List<Cell> { a, b };
            }
            else
            {
                double best = double.PositiveInfinity;

                foreach (var areas in arrangements(frame, box))
                {
                    if (areas.Count == 0)
                        continue;

                    var dealt = deal(pieces, areas);

                    if (dealt != null && dealt.Value.Cost < best)
                    {
                        best = dealt.Value.Cost;
                        cells = dealt.Value.Cells;
                    }
                }
            }

            if (cells == null)
                return Array.Empty<Letter>();

            var boxes = new List<Box>();

            foreach (var cell in cells)
            {
                var piece = pieces[cell.Piece];
                double sx = cell.W / (piece.X1 - piece.X0), sy = cell.H / (piece.Y1 - piece.Y0);

                for (int i = 0; i < piece.Inks.Count; i++)
                {
                    var ink = piece.Inks[i];

                    var placed = new Box(ink.Glyph, cell.Piece, piece.Word, ink.Character, ink.Mark)
                    {
                        X0 = cell.X + (ink.X0 - piece.X0) * sx,
                        X1 = cell.X + (ink.X1 - piece.X0) * sx,
                        Y0 = cell.Y + (ink.Y0 - piece.Y0) * sy,
                        Y1 = cell.Y + (ink.Y1 - piece.Y0) * sy,
                        First = i == 0,
                        Last = i == piece.Inks.Count - 1,
                    };

                    placed.BaseHeight = placed.Y1 - placed.Y0;
                    boxes.Add(placed);
                }
            }

            grow(boxes, frame, keyboard, seed);

            return boxes.Select(b => new Letter(b.Word, b.Character, b.Glyph, (float)b.X0, (float)b.Y0, (float)b.X1, (float)b.Y1)).ToList();
        }

        #region Words and cells

        private readonly record struct Area(double X, double Y, double W, double H)
        {
            public double Right => X + W;
            public double Bottom => Y + H;
        }

        private readonly record struct Ink(Glyph Glyph, int Character, double X0, double X1, double Y0, double Y1, bool Mark);

        /// <summary>
        /// What gets a cell: a word, or half of one.
        /// </summary>
        private sealed class Piece
        {
            public string Text = string.Empty;
            public int Word;
            public List<Ink> Inks = new List<Ink>();
            public double X0, X1, Y0, Y1;

            /// <summary>
            /// The ink's natural width for its height.
            /// </summary>
            public double Aspect;

            /// <summary>
            /// The ink's natural width in ems.
            /// </summary>
            public double Em;

            public double Weight = 1;

            public static Piece? From(string text, int word, int firstCharacter, Func<char, Glyph?> glyphs)
            {
                var piece = new Piece { Text = text, Word = word };
                double pen = 0;

                for (int i = 0; i < text.Length; i++)
                {
                    var glyph = glyphs(text[i]);

                    if (glyph == null)
                        continue;

                    piece.Inks.Add(new Ink(glyph, firstCharacter + i, pen + glyph.Left, pen + glyph.Right, glyph.Top, glyph.Bottom, !char.IsLetterOrDigit(text[i])));
                    pen += glyph.Advance;
                }

                if (piece.Inks.All(i => i.Mark))
                    return null;

                piece.X0 = piece.Inks.Min(i => i.X0);
                piece.X1 = piece.Inks.Max(i => i.X1);
                piece.Y0 = piece.Inks.Min(i => i.Y0);
                piece.Y1 = piece.Inks.Max(i => i.Y1);
                piece.Aspect = (piece.X1 - piece.X0) / (piece.Y1 - piece.Y0);
                piece.Em = (piece.X1 - piece.X0) / METRIC_EM;
                return piece;
            }
        }

        private sealed class Cell
        {
            public readonly int Piece;
            public double X, Y, W, H;

            public Cell(int piece, double x, double y, double w, double h)
            {
                Piece = piece;
                X = x;
                Y = y;
                W = w;
                H = h;
            }
        }

        /// <summary>
        /// The areas round the keyboard's box, each list in reading order: rows above and below, a pinwheel, its mirror image,
        /// and columns left and right. An area too small to hold a word is left out.
        /// </summary>
        private static IEnumerable<List<Area>> arrangements(Area f, Area o)
        {
            static Area a(double x0, double y0, double x1, double y1) => new Area(x0, y0, x1 - x0, y1 - y0);

            var all = new[]
            {
                new[] { a(f.X, f.Y, f.Right, o.Y), a(f.X, o.Y, o.X, o.Bottom), a(o.Right, o.Y, f.Right, o.Bottom), a(f.X, o.Bottom, f.Right, f.Bottom) },
                new[] { a(f.X, f.Y, o.Right, o.Y), a(o.Right, f.Y, f.Right, o.Bottom), a(f.X, o.Y, o.X, f.Bottom), a(o.X, o.Bottom, f.Right, f.Bottom) },
                new[] { a(f.X, f.Y, o.X, o.Bottom), a(o.X, f.Y, f.Right, o.Y), a(f.X, o.Bottom, o.Right, f.Bottom), a(o.Right, o.Y, f.Right, f.Bottom) },
                new[] { a(f.X, f.Y, o.X, f.Bottom), a(o.X, f.Y, o.Right, o.Y), a(o.X, o.Bottom, o.Right, f.Bottom), a(o.Right, f.Y, f.Right, f.Bottom) },
            };

            return all.Select(areas => areas.Where(q => q.W >= 50 && q.H >= 40).ToList());
        }

        /// <summary>
        /// What it costs to draw a word of <paramref name="aspect"/> in a cell of this size.
        /// </summary>
        private static double stretchCost(double aspect, double w, double h)
        {
            if (w < 8 || h < 8)
                return 1e3;

            double d = Math.Log(w / h / aspect), a = Math.Abs(d);

            // Tall and narrow reads better than short and wide.
            double c = d < 0 ? d * d : 3 * d * d;

            if (d > 0.5)
                c += (d - 0.5) * 8;
            if (a > 1.15)
                c += (a - 1.15) * 6;
            if (h < min_height)
                c += 4 * (min_height - h) / min_height;

            return c;
        }

        private static double wordSpace(double w, double em) => Math.Max(3 * gap, w * space_em / (em + space_em));

        /// <summary>
        /// Shrinks a cell round its middle until its word is within the stretch limits.
        /// </summary>
        private static Cell clampCell(Cell c, double aspect)
        {
            double stretch = c.W / c.H / aspect;

            if (stretch < stretch_min)
            {
                double h = c.W / (aspect * stretch_min);
                c.Y += (c.H - h) / 2;
                c.H = h;
            }
            else if (stretch > stretch_max)
            {
                double w = c.H * aspect * stretch_max;
                c.X += (c.W - w) / 2;
                c.W = w;
            }

            return c;
        }

        /// <summary>
        /// Cuts an area into one cell per word, by every sequence of straight cuts across or down, each cut sharing the space
        /// by the words' weights.
        /// </summary>
        private sealed class Cutter
        {
            private readonly IReadOnlyList<Piece> pieces;
            private readonly double[] sums;

            public Cutter(IReadOnlyList<Piece> pieces, double[] sums)
            {
                this.pieces = pieces;
                this.sums = sums;
            }

            private double leaf(int i, double w, double h) => stretchCost(pieces[i].Aspect, w - wordSpace(w, pieces[i].Em), h - gap) * w * h;

            private Cell cell(int i, double x, double y, double w, double h)
            {
                double space = wordSpace(w, pieces[i].Em);
                return clampCell(new Cell(i, x + space / 2, y + gap / 2, w - space, h - gap), pieces[i].Aspect);
            }

            public double Cost(int i, int j, double w, double h)
            {
                if (j - i == 1)
                    return leaf(i, w, h);

                double total = sums[j] - sums[i], best = double.PositiveInfinity;

                for (int k = i + 1; k < j; k++)
                {
                    double f = (sums[k] - sums[i]) / total;

                    double c = Cost(i, k, w * f, h) + Cost(k, j, w * (1 - f), h);
                    if (c < best)
                        best = c;

                    c = Cost(i, k, w, h * f) + Cost(k, j, w, h * (1 - f));
                    if (c < best)
                        best = c;
                }

                return best;
            }

            public (double Cost, List<Cell> Cells) Cells(int i, int j, double x, double y, double w, double h)
            {
                if (j - i == 1)
                    return (leaf(i, w, h), new List<Cell> { cell(i, x, y, w, h) });

                double total = sums[j] - sums[i];
                (double Cost, List<Cell> Cells)? best = null;

                for (int k = i + 1; k < j; k++)
                {
                    double f = (sums[k] - sums[i]) / total;

                    for (int stacked = 0; stacked < 2; stacked++)
                    {
                        var a = stacked == 1 ? Cells(i, k, x, y, w, h * f) : Cells(i, k, x, y, w * f, h);
                        var b = stacked == 1 ? Cells(k, j, x, y + h * f, w, h * (1 - f)) : Cells(k, j, x + w * f, y, w * (1 - f), h);

                        if (best == null || a.Cost + b.Cost < best.Value.Cost)
                            best = (a.Cost + b.Cost, a.Cells.Concat(b.Cells).ToList());
                    }
                }

                return best!.Value;
            }

            /// <summary>
            /// The words side by side in one row.
            /// </summary>
            public double RowCost(int i, int j, double w, double h)
            {
                double total = sums[j] - sums[i], c = 0;

                for (int k = i; k < j; k++)
                    c += leaf(k, w * (sums[k + 1] - sums[k]) / total, h);

                return c;
            }

            public (double Cost, List<Cell> Cells) RowCells(int i, int j, double x, double y, double w, double h)
            {
                double total = sums[j] - sums[i], c = 0;
                var list = new List<Cell>();

                for (int k = i; k < j; k++)
                {
                    double f = (sums[k + 1] - sums[k]) / total;
                    c += leaf(k, w * f, h);
                    list.Add(cell(k, x + w * (sums[k] - sums[i]) / total, y, w * f, h));
                }

                return (c, list);
            }
        }

        /// <summary>
        /// How many words a reader going row by row, left to right, would meet out of order.
        /// </summary>
        private static int outOfOrder(List<Cell> cells)
        {
            var left = Enumerable.Range(0, cells.Count).ToList();
            int wrong = 0;

            for (int place = 0; left.Count > 0; place++)
            {
                double top = left.Min(i => cells[i].Y);
                int next = -1;

                foreach (int i in left)
                {
                    if (cells[i].Y <= top + 0.4 * cells[i].H && (next < 0 || cells[i].X < cells[next].X))
                        next = i;
                }

                if (next != place)
                    wrong++;

                left.Remove(next);
            }

            return wrong;
        }

        /// <summary>
        /// Deals the words to <paramref name="areas"/> in order and cuts each area into cells, at the lowest cost.
        /// </summary>
        private static (double Cost, List<Cell> Cells)? deal(List<Piece> pieces, List<Area> areas)
        {
            int n = pieces.Count, count = areas.Count;
            double[] sums = new double[n + 1];

            for (int i = 0; i < n; i++)
                sums[i + 1] = sums[i] + pieces[i].Weight;

            double free = areas.Sum(q => q.W * q.H);
            var cutter = new Cutter(pieces, sums);
            var memo = new Dictionary<(int Area, int Row, int From, int To), double>();

            double cost(int r, int i, int j, int oneRow)
            {
                var q = areas[r];
                double area = q.W * q.H;

                if (i == j)
                    return empty_cost * area;
                if (j - i > group_max)
                    return double.PositiveInfinity;

                if (!memo.TryGetValue((r, oneRow, i, j), out double v))
                {
                    double rho = Math.Log(area / (sums[j] - sums[i]) / (free / sums[n]));
                    v = (oneRow == 1 ? cutter.RowCost(i, j, q.W, q.H) : cutter.Cost(i, j, q.W, q.H)) + proportion_cost * rho * rho * area;
                    memo[(r, oneRow, i, j)] = v;
                }

                return v;
            }

            (double Cost, List<Cell> Cells)? pick = null;

            // Every choice of which areas must keep their words in one row: stacked words in an area beside another are what
            // gets read out of order.
            for (int flags = 0; flags < 1 << count; flags++)
            {
                double[] best = Enumerable.Repeat(double.PositiveInfinity, n + 1).ToArray();
                best[0] = 0;
                var from = new List<int[]>();

                for (int r = 0; r < count; r++)
                {
                    int oneRow = flags >> r & 1;
                    double[] next = Enumerable.Repeat(double.PositiveInfinity, n + 1).ToArray();
                    int[] cameFrom = Enumerable.Repeat(-1, n + 1).ToArray();

                    for (int j = 0; j <= n; j++)
                    {
                        for (int i = 0; i <= j; i++)
                        {
                            if (double.IsPositiveInfinity(best[i]))
                                continue;

                            double c = best[i] + cost(r, i, j, oneRow);

                            if (c < next[j])
                            {
                                next[j] = c;
                                cameFrom[j] = i;
                            }
                        }
                    }

                    best = next;
                    from.Add(cameFrom);
                }

                if (double.IsInfinity(best[n]) || double.IsNaN(best[n]))
                    continue;
                if (pick != null && best[n] / free >= pick.Value.Cost)
                    continue;

                int[] cut = new int[count + 1];
                cut[count] = n;
                for (int r = count - 1; r >= 0; r--)
                    cut[r] = from[r][cut[r + 1]];

                var cells = new List<Cell>();

                for (int r = 0; r < count; r++)
                {
                    if (cut[r + 1] <= cut[r])
                        continue;

                    var q = areas[r];
                    cells.AddRange((flags >> r & 1) == 1
                        ? cutter.RowCells(cut[r], cut[r + 1], q.X, q.Y, q.W, q.H).Cells
                        : cutter.Cells(cut[r], cut[r + 1], q.X, q.Y, q.W, q.H).Cells);
                }

                double total = best[n] / free + out_of_order_cost * outOfOrder(cells);

                if (pick == null || total < pick.Value.Cost)
                    pick = (total, cells);
            }

            return pick;
        }

        #endregion

        #region Letters growing into the space left over

        private sealed class Box
        {
            public readonly Glyph Glyph;
            public readonly int Piece;
            public readonly int Word;
            public readonly int Character;

            /// <summary>
            /// A punctuation mark, which keeps its size.
            /// </summary>
            public readonly bool Mark;

            public double X0, X1, Y0, Y1;
            public double BaseHeight;
            public bool First, Last;

            public Box(Glyph glyph, int piece, int word, int character, bool mark)
            {
                Glyph = glyph;
                Piece = piece;
                Word = word;
                Character = character;
                Mark = mark;
            }

            /// <summary>
            /// A letter with a mark of its own (i, j, an accent) is left alone: stretched, its dot would drift away from it.
            /// </summary>
            public bool Grows => !Mark && Glyph.Character != 'i' && Glyph.Character != 'j' && Glyph.Character.ToString().Normalize(NormalizationForm.FormD).Length == 1;
        }

        /// <summary>
        /// The squares of the grid one letter may not grow into, over the part of the grid it could reach.
        /// </summary>
        private sealed class Blocked
        {
            public int X0, Y0, Width, Height;
            public bool[] Cells = Array.Empty<bool>();

            public bool At(int x, int y) => x >= X0 && y >= Y0 && x < X0 + Width && y < Y0 + Height && Cells[(y - Y0) * Width + (x - X0)];
        }

        /// <summary>
        /// Marks the squares whose middle is on the letter's ink.
        /// </summary>
        private static void stamp(Box box, bool[] cells, int x0, int y0, int width, int height)
        {
            var glyph = box.Glyph;
            int gx0 = Math.Max(x0, (int)Math.Floor(box.X0 / grid)), gx1 = Math.Min(x0 + width - 1, (int)Math.Floor(box.X1 / grid));
            int gy0 = Math.Max(y0, (int)Math.Floor(box.Y0 / grid)), gy1 = Math.Min(y0 + height - 1, (int)Math.Floor(box.Y1 / grid));
            double iw = 1 / (box.X1 - box.X0), ih = 1 / (box.Y1 - box.Y0);

            for (int gy = gy0; gy <= gy1; gy++)
            {
                double v = ((gy + 0.5) * grid - box.Y0) * ih;

                if (v < 0 || v >= 1)
                    continue;

                int row = (int)Math.Floor(v * glyph.MaskHeight) * glyph.MaskWidth;

                for (int gx = gx0; gx <= gx1; gx++)
                {
                    double u = ((gx + 0.5) * grid - box.X0) * iw;

                    if (u < 0 || u >= 1)
                        continue;

                    if (glyph.Mask[row + (int)Math.Floor(u * glyph.MaskWidth)])
                        cells[(gy - y0) * width + (gx - x0)] = true;
                }
            }
        }

        /// <summary>
        /// Where <paramref name="box"/> may not go as it grows by up to <paramref name="room"/> up or down: within the gap of
        /// a letter of another word (further sideways than up and down, so words stay apart), on a letter of its own word, or
        /// within the keyboard's margin.
        /// </summary>
        private static Blocked blockedFor(Box box, double room, List<Box> boxes, bool[] keyboard)
        {
            double r = Math.Max(1, (gap - grid * 0.8) / grid), rx = 2.2 * r;
            int ry = (int)Math.Floor(r), rxWhole = (int)Math.Floor(rx);

            int wx0 = Math.Clamp((int)Math.Floor(box.X0 / grid), 0, grid_width - 1), wx1 = Math.Clamp((int)Math.Floor(box.X1 / grid), 0, grid_width - 1);
            int wy0 = Math.Clamp((int)Math.Floor((box.Y0 - room) / grid), 0, grid_height - 1), wy1 = Math.Clamp((int)Math.Floor((box.Y1 + room) / grid), 0, grid_height - 1);

            // The other words' ink, over a little more than the letter can reach, since their margin reaches in from outside.
            int ex0 = Math.Max(0, wx0 - rxWhole), ex1 = Math.Min(grid_width - 1, wx1 + rxWhole);
            int ey0 = Math.Max(0, wy0 - ry), ey1 = Math.Min(grid_height - 1, wy1 + ry);
            int ew = ex1 - ex0 + 1, eh = ey1 - ey0 + 1;
            bool[] others = new bool[ew * eh];

            foreach (var other in boxes)
            {
                if (other.Piece != box.Piece)
                    stamp(other, others, ex0, ey0, ew, eh);
            }

            // For each row, how many squares of ink lie to the left of each square.
            int[] before = new int[(ew + 1) * eh];

            for (int y = 0; y < eh; y++)
            {
                for (int x = 0; x < ew; x++)
                    before[y * (ew + 1) + x + 1] = before[y * (ew + 1) + x] + (others[y * ew + x] ? 1 : 0);
            }

            var blocked = new Blocked { X0 = wx0, Y0 = wy0, Width = wx1 - wx0 + 1, Height = wy1 - wy0 + 1 };
            blocked.Cells = new bool[blocked.Width * blocked.Height];

            for (int y = wy0; y <= wy1; y++)
            {
                for (int x = wx0; x <= wx1; x++)
                {
                    bool hit = keyboard[y * grid_width + x];

                    for (int dy = -ry; dy <= ry && !hit; dy++)
                    {
                        int yy = y + dy;

                        if (yy < ey0 || yy > ey1)
                            continue;

                        int reach = (int)Math.Floor(rx * Math.Sqrt(1 - dy / r * (dy / r)));
                        int xa = Math.Max(ex0, x - reach), xb = Math.Min(ex1, x + reach);
                        int row = (yy - ey0) * (ew + 1);
                        hit = before[row + xb - ex0 + 1] - before[row + xa - ex0] > 0;
                    }

                    blocked.Cells[(y - wy0) * blocked.Width + (x - wx0)] = hit;
                }
            }

            foreach (var other in boxes)
            {
                if (other.Piece == box.Piece && other != box)
                    stamp(other, blocked.Cells, blocked.X0, blocked.Y0, blocked.Width, blocked.Height);
            }

            return blocked;
        }

        /// <summary>
        /// Whether the letter, stretched to this box, would leave the frame or put ink on a blocked square.
        /// </summary>
        private static bool hits(Box box, double x0, double y0, double x1, double y1, Blocked blocked, Area frame)
        {
            if (x0 < frame.X - 0.01 || y0 < frame.Y - 0.01 || x1 > frame.Right + 0.01 || y1 > frame.Bottom + 0.01)
                return true;

            var glyph = box.Glyph;
            int gx0 = Math.Max(0, (int)Math.Floor(x0 / grid)), gx1 = Math.Min(grid_width - 1, (int)Math.Floor(x1 / grid));
            int gy0 = Math.Max(0, (int)Math.Floor(y0 / grid)), gy1 = Math.Min(grid_height - 1, (int)Math.Floor(y1 / grid));
            double iw = 1 / (x1 - x0), ih = 1 / (y1 - y0);

            for (int gy = gy0; gy <= gy1; gy++)
            {
                double v = ((gy + 0.5) * grid - y0) * ih;

                if (v < 0 || v >= 1)
                    continue;

                int row = (int)Math.Floor(v * glyph.MaskHeight) * glyph.MaskWidth;

                for (int gx = gx0; gx <= gx1; gx++)
                {
                    if (!blocked.At(gx, gy))
                        continue;

                    double u = ((gx + 0.5) * grid - x0) * iw;

                    if (u < 0 || u >= 1)
                        continue;

                    if (glyph.Mask[row + (int)Math.Floor(u * glyph.MaskWidth)])
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The furthest of 0 to <paramref name="max"/> that is not <paramref name="bad"/>, found by halving.
        /// </summary>
        private static double furthest(Func<double, bool> bad, double max)
        {
            if (max <= 0.5)
                return 0;
            if (!bad(max))
                return max;

            double lo = 0, hi = max;

            for (int i = 0; i < 7; i++)
            {
                double mid = (lo + hi) / 2;

                if (bad(mid))
                    hi = mid;
                else
                    lo = mid;
            }

            return lo;
        }

        /// <summary>
        /// A small seeded random number generator (mulberry32), the same one the scrubber page uses, so a seed means the same
        /// thing in both.
        /// </summary>
        private static Func<double> random(int seed)
        {
            uint a = unchecked((uint)seed);

            return () =>
            {
                unchecked
                {
                    a += 0x6D2B79F5;
                    uint t = (a ^ (a >> 15)) * (1 | a);
                    t = (t + (t ^ (t >> 7)) * (61 | t)) ^ t;
                    return (t ^ (t >> 14)) / 4294967296.0;
                }
            };
        }

        private static double distanceToOutline(double x, double y, IReadOnlyList<Vector2> outline)
        {
            bool inside = true;
            double sign = 0, nearest = double.PositiveInfinity;

            for (int i = 0; i < outline.Count; i++)
            {
                double ax = outline[i].X, ay = outline[i].Y, bx = outline[(i + 1) % outline.Count].X, by = outline[(i + 1) % outline.Count].Y;
                double ex = bx - ax, ey = by - ay, px = x - ax, py = y - ay;
                double cross = ex * py - ey * px;

                if (cross != 0)
                {
                    if (sign == 0)
                        sign = Math.Sign(cross);
                    else if (Math.Sign(cross) != sign)
                        inside = false;
                }

                double along = Math.Clamp((px * ex + py * ey) / Math.Max(1e-9, ex * ex + ey * ey), 0, 1);
                double dx = px - along * ex, dy = py - along * ey;
                nearest = Math.Min(nearest, Math.Sqrt(dx * dx + dy * dy));
            }

            return inside ? 0 : nearest;
        }

        private static void grow(List<Box> boxes, Area frame, IReadOnlyList<Vector2> outline, int seed)
        {
            bool[] keyboard = new bool[grid_width * grid_height];

            for (int y = 0; y < grid_height; y++)
            {
                for (int x = 0; x < grid_width; x++)
                    keyboard[y * grid_width + x] = distanceToOutline((x + 0.5) * grid, (y + 0.5) * grid, outline) <= keyboard_gap;
            }

            var rnd = random(unchecked(seed * 7919 + boxes.Count));

            // A quarter of the letters, first and last letters of words more often than the rest, grow first and furthest.
            var order = boxes.Where(b => b.Grows)
                             .Select(b => (Box: b, Priority: rnd() + (b.First ? 0.35 : 0) + (b.Last ? 0.12 : 0)))
                             .OrderByDescending(o => o.Priority)
                             .Select(o => o.Box)
                             .ToList();

            int heroes = Math.Max(1, (int)Math.Floor(order.Count * 0.25 + 0.5));

            for (int round = 0; round < 2; round++)
            {
                for (int i = 0; i < order.Count; i++)
                {
                    var box = order[i];
                    double limit = growth * (i < heroes ? 1.25 : 0.8) * (round == 1 ? 1 : 0.5);
                    double maxHeight = box.BaseHeight * (1 + limit);
                    double room = maxHeight - (box.Y1 - box.Y0);

                    if (room <= 0.5)
                        continue;

                    var blocked = blockedFor(box, room, boxes, keyboard);

                    if (hits(box, box.X0, box.Y0, box.X1, box.Y1, blocked, frame))
                        continue;

                    void up() => box.Y0 -= furthest(e => hits(box, box.X0, box.Y0 - e, box.X1, box.Y1, blocked, frame), maxHeight - (box.Y1 - box.Y0));
                    void down() => box.Y1 += furthest(e => hits(box, box.X0, box.Y0, box.X1, box.Y1 + e, blocked, frame), maxHeight - (box.Y1 - box.Y0));

                    if (rnd() < 0.5)
                    {
                        up();
                        down();
                    }
                    else
                    {
                        down();
                        up();
                    }
                }
            }
        }

        #endregion
    }
}

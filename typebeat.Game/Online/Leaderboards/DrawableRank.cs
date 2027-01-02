// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Backgrounds;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Online.Leaderboards
{
    public partial class DrawableRank : CompositeDrawable
    {
        private readonly ScoreRank rank;
        private readonly Box background;
        private readonly Triangles pattern;
        private readonly OsuSpriteText letter;
        private readonly OsuSpriteText[] strokes;

        public DrawableRank(ScoreRank rank)
        {
            RelativeSizeAxes = Axes.Both;
            FillMode = FillMode.Fit;
            FillAspectRatio = 2;

            this.rank = rank;
            letter = new OsuSpriteText
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Colour = GetRankLetterColour(rank),
                Alpha = rank == ScoreRank.EX ? 0 : 1,
                ShadowColour = Color4.Black.Opacity(0.3f),
                ShadowOffset = new Vector2(0, 0.08f),
                Shadow = true,
            };
            var label = WithRankOutline(rank, letter, out strokes);
            InternalChild = new DrawSizePreservingFillContainer
            {
                TargetDrawSize = new Vector2(64, 32),
                Strategy = DrawSizePreservationStrategy.Minimum,
                Child = new CircularContainer
                {
                    Masking = true,
                    RelativeSizeAxes = Axes.Both,
                    Children = new Drawable[]
                    {
                        background = new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                        },
                        new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            Alpha = rank == ScoreRank.EX ? 1 : 0,
                            Child = rank == ScoreRank.EX ? new RainbowRankBackground() : new Container(),
                        },
                        pattern = new Triangles
                        {
                            RelativeSizeAxes = Axes.Both,
                            Velocity = 0.25f,
                        },
                        label,
                        rank == ScoreRank.EX ? CreateAnimatedX(25, true, false) : new Container { Alpha = 0 },
                    }
                }
            };

            SetLetters(GetRankLetter(rank));
        }

        internal static Drawable CreateLeaderboardBackground(ScoreRank rank, Colour4 backgroundColour, float gradeWidth, bool sheared)
        {
            // The row owns the rounded outer mask for every rank.
            var layer = new Container { RelativeSizeAxes = Axes.Both };
            var triangles = new TrianglesV2
            {
                Shear = sheared ? -OsuGame.SHEAR : Vector2.Zero,
                RelativeSizeAxes = Axes.Both,
                Anchor = Anchor.TopRight,
                Origin = Anchor.TopRight,
                SpawnRatio = 2,
                Velocity = 0.7f,
                Colour = GetLeaderboardTriangleColour(rank, backgroundColour),
            };

            layer.Add(new Container
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding { Right = gradeWidth },
                Child = CreateScoreFade(rank, backgroundColour, 1),
            });

            var badge = new Container
            {
                RelativeSizeAxes = Axes.Y,
                Width = gradeWidth,
                Anchor = Anchor.TopRight,
                Origin = Anchor.TopRight,
            };
            layer.Add(badge);
            if (rank == ScoreRank.EX)
                badge.Add(new RainbowRankBackground(RainbowRankBackground.Section.Badge));
            else
                badge.Add(new Box { RelativeSizeAxes = Axes.Both, Colour = GetRankBackgroundColour(rank) });

            layer.Add(triangles);
            return layer;
        }

        internal static Drawable CreateAnimatedX(float size, bool fullHeight, bool fixedWidth) =>
            new CompletionLettering("X", OsuFont.Numeric.With(size: size, fixedWidth: fixedWidth), fullHeight)
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
            };

        internal static ColourInfo PerfectGradient => ColourInfo.GradientVertical(
            Color4Extensions.FromHex("#66FFCC"), Color4Extensions.FromHex("#FF9AD7"));

        internal static ColourInfo JusticeGradient => ColourInfo.GradientVertical(
            Color4Extensions.FromHex("#FFF36A"), Color4Extensions.FromHex("#FF8A19"));

        // Keep the stroke behind the entire word so neighbouring letters never cover one another.
        internal static Drawable WithRankOutline(ScoreRank rank, OsuSpriteText face)
            => WithRankOutline(rank, face, out _);

        private static Drawable WithRankOutline(ScoreRank rank, OsuSpriteText face, out OsuSpriteText[] outline)
        {
            outline = Array.Empty<OsuSpriteText>();
            if (rank != ScoreRank.SSS)
                return face;

            var group = new Container { RelativeSizeAxes = Axes.Both };
            face.Shadow = false;
            outline = new OsuSpriteText[8];
            for (int i = 0; i < outline.Length; i++)
            {
                double angle = Math.PI * i / 4;
                float radius = face.UseFullGlyphHeight ? 0.85f : 0.55f;
                var stroke = new OsuSpriteText
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Position = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle)) * radius,
                    Colour = Color4Extensions.FromHex("#24173F"),
                    Shadow = false,
                    UseFullGlyphHeight = face.UseFullGlyphHeight,
                    Spacing = face.Spacing,
                    Padding = face.Padding,
                    Font = face.Font,
                    Text = face.Text,
                };
                outline[i] = stroke;
                group.Add(stroke);
            }

            group.Add(face);
            return group;
        }

        public static ColourInfo GetRankBackgroundColour(ScoreRank rank)
        {
            var c = OsuColour.ForRank(rank);
            return ColourInfo.GradientVertical(
                new Color4(c.R * 0.95f + 0.05f, c.G * 0.95f + 0.05f, c.B * 0.95f + 0.05f, 1f),
                new Color4(c.R * 0.85f, c.G * 0.85f, c.B * 0.85f, 1f));
        }

        public static ColourInfo GetLeaderboardTriangleColour(ScoreRank rank, Colour4 backgroundColour) =>
            rank is ScoreRank.EX or ScoreRank.SSS
                ? ColourInfo.GradientHorizontal(Color4.White.Opacity(0), Color4.White.Opacity(0.32f))
                : ColourInfo.GradientHorizontal(backgroundColour.Opacity(0), OsuColour.ForRank(rank).Darken(0.2f));

        internal static Drawable CreateScoreFade(ScoreRank rank, Colour4 backgroundColour, float opacity)
        {
            if (rank == ScoreRank.EX)
                return new RainbowRankBackground(RainbowRankBackground.Section.Score, opacity);

            return new Box
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = opacity,
                Colour = GetLeaderboardTransitionColour(rank, backgroundColour),
            };
        }

        public static ColourInfo GetLeaderboardTransitionColour(ScoreRank rank, Colour4 backgroundColour)
        {
            var badge = GetRankBackgroundColour(rank);
            var colour = ColourInfo.GradientHorizontal(backgroundColour.Opacity(0), OsuColour.ForRank(rank));
            colour.TopRight = badge.TopRight;
            colour.BottomRight = badge.BottomRight;
            return colour;
        }

        internal void SetLetters(string text)
        {
            var rankColour = OsuColour.ForRank(rank);
            background.Colour = GetRankBackgroundColour(rank);
            // Use neutral, translucent triangles over the precision-rank gradients.
            // The normal rank pattern retains its original colours.
            bool precisionRank = rank is ScoreRank.EX or ScoreRank.SSS;
            pattern.Alpha = precisionRank ? 0.28f : 0.38f;
            pattern.HideAlphaDiscrepancies = false;
            pattern.ColourDark = precisionRank ? Color4.Black : rankColour.Darken(0.1f);
            pattern.ColourLight = precisionRank ? Color4.White : rankColour.Lighten(0.1f);

            bool triple = text.Length == 3;
            letter.Spacing = new Vector2(triple ? -2 : -3, 0);
            letter.Padding = new MarginPadding { Top = triple ? 3 : 5 };
            letter.Font = OsuFont.Numeric.With(size: triple ? 18 : 25);
            letter.Text = text;
            foreach (var stroke in strokes)
            {
                stroke.Spacing = letter.Spacing;
                stroke.Padding = letter.Padding;
                stroke.Font = letter.Font;
                stroke.Text = text;
            }
        }

        /// <summary>
        /// Returns letters to be shown in places where ranks are shown on a badge or similar to the user.
        /// </summary>
        public static string GetRankLetter(ScoreRank rank)
        {
            switch (rank)
            {
                case ScoreRank.EX:
                    return @"X";

                case ScoreRank.SH:
                    return @"S";

                case ScoreRank.X:
                case ScoreRank.XH:
                    return @"SS";

                default:
                    return rank.ToString();
            }
        }

        /// <summary>
        ///  Retrieves the grade text colour.
        /// </summary>
        public static ColourInfo GetRankLetterColour(ScoreRank rank)
        {
            switch (rank)
            {
                case ScoreRank.EX:
                    // Two-stop fallback for consumers limited to ColourInfo.
                    return ColourInfo.GradientHorizontal(Color4Extensions.FromHex("#FFE66C"), Color4Extensions.FromHex("#83ED9B"));

                case ScoreRank.SSS:
                    return PerfectGradient;

                case ScoreRank.XH:
                case ScoreRank.SH:
                case ScoreRank.X:
                case ScoreRank.S:
                    return JusticeGradient;

                case ScoreRank.A:
                    return Color4Extensions.FromHex(@"275227");

                case ScoreRank.B:
                    return Color4Extensions.FromHex(@"553a2b");

                case ScoreRank.C:
                    return Color4Extensions.FromHex(@"473625");

                case ScoreRank.D:
                    return Color4Extensions.FromHex(@"512525");

                case ScoreRank.F:
                default:
                    return Color4Extensions.FromHex(@"CC3333");
            }
        }

        public static string GetLegacyRankTextureName(ScoreRank rank)
        {
            switch (rank)
            {
                case ScoreRank.XH:
                    return "ranking-XH";

                case ScoreRank.SH:
                    return "ranking-SH";

                case ScoreRank.EX:
                case ScoreRank.SSS:
                case ScoreRank.X:
                    return "ranking-X";

                case ScoreRank.S:
                    return "ranking-S";

                case ScoreRank.A:
                    return "ranking-A";

                case ScoreRank.B:
                    return "ranking-B";

                case ScoreRank.C:
                    return "ranking-C";

                default:
                case ScoreRank.D:
                    return "ranking-D";
            }
        }
    }
}

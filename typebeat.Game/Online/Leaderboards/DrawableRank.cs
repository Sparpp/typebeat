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

        public DrawableRank(ScoreRank rank)
        {
            RelativeSizeAxes = Axes.Both;
            FillMode = FillMode.Fit;
            FillAspectRatio = 2;

            this.rank = rank;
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
                        letter = new OsuSpriteText
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            Colour = GetRankLetterColour(rank),
                            Alpha = rank == ScoreRank.EX ? 0 : 1,
                            ShadowColour = Color4.Black.Opacity(rank == ScoreRank.SSS ? 0.8f : 0.3f),
                            ShadowOffset = new Vector2(0, 0.08f),
                            Shadow = true,
                        },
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
                Child = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = GetLeaderboardTransitionColour(rank, backgroundColour),
                },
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
                badge.Add(new RainbowRankBackground());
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

        public static ColourInfo GetRankBackgroundColour(ScoreRank rank)
        {
            var c = OsuColour.ForRank(rank);
            if (rank != ScoreRank.SSS)
                return (ColourInfo)c;

            // The original SSS badge uses the rank's purple with a brighter top.
            return ColourInfo.GradientVertical(
                new Color4(c.R + (1 - c.R) * 0.1f, c.G + (1 - c.G) * 0.1f, c.B + (1 - c.B) * 0.1f, 1f),
                new Color4(c.R * 0.75f, c.G * 0.75f, c.B * 0.75f, 1f));
        }

        public static ColourInfo GetLeaderboardTriangleColour(ScoreRank rank, Colour4 backgroundColour) =>
            rank is ScoreRank.EX or ScoreRank.SSS
                ? ColourInfo.GradientHorizontal(Color4.White.Opacity(0), Color4.White.Opacity(0.32f))
                : ColourInfo.GradientHorizontal(backgroundColour.Opacity(0), OsuColour.ForRank(rank).Darken(0.2f));

        internal static ColourInfo GetLeaderboardScoreTint(ScoreRank rank, Colour4 backgroundColour)
        {
            // Match the adjoining edge of the badge, including X's vertical shading.
            if (rank == ScoreRank.EX)
                return xFade(backgroundColour, 0.5f);

            return ColourInfo.GradientHorizontal(backgroundColour.Opacity(0), OsuColour.ForRank(rank).Opacity(0.5f));
        }

        private static ColourInfo xFade(Colour4 backgroundColour, float opacity)
        {
            var edge = CompletionLettering.PerfectStop(0);
            var bottom = new Color4(edge.R * 0.65f, edge.G * 0.65f, edge.B * 0.65f, opacity);
            var fade = ColourInfo.GradientHorizontal(backgroundColour.Opacity(0), edge.Opacity(opacity));
            fade.BottomRight = bottom;
            return fade;
        }

        public static ColourInfo GetLeaderboardTransitionColour(ScoreRank rank, Colour4 backgroundColour)
        {
            if (rank == ScoreRank.EX)
                return xFade(backgroundColour, 1);

            if (rank != ScoreRank.SSS)
                return ColourInfo.GradientHorizontal(backgroundColour.Opacity(0), OsuColour.ForRank(rank));

            var badge = GetRankBackgroundColour(rank);
            var colour = ColourInfo.GradientHorizontal(backgroundColour.Opacity(0), OsuColour.ForRank(rank));
            colour.TopRight = badge.TopRight;
            colour.BottomRight = badge.BottomRight;
            return colour;
        }

        internal void SetLetters(string text)
        {
            var rankColour = OsuColour.ForRank(rank);
            background.Colour = rank == ScoreRank.SSS
                ? GetRankBackgroundColour(rank)
                : (ColourInfo)rankColour;
            // Use neutral, translucent triangles over the precision-rank gradients.
            // The normal rank pattern retains its original colours.
            bool precisionRank = rank is ScoreRank.EX or ScoreRank.SSS;
            pattern.Alpha = precisionRank ? 0.28f : 1;
            pattern.HideAlphaDiscrepancies = !precisionRank;
            pattern.ColourDark = precisionRank ? Color4.Black : rankColour.Darken(0.1f);
            pattern.ColourLight = precisionRank ? Color4.White : rankColour.Lighten(0.1f);

            bool triple = text.Length == 3;
            letter.Spacing = new Vector2(triple ? -2 : -3, 0);
            letter.Padding = new MarginPadding { Top = triple ? 3 : 5 };
            letter.Font = OsuFont.Numeric.With(size: triple ? 18 : 25);
            letter.Text = text;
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
                    return ColourInfo.GradientVertical(Color4Extensions.FromHex("#D6FAFF"), Color4Extensions.FromHex("#0074E8"));

                case ScoreRank.XH:
                case ScoreRank.SH:
                    return ColourInfo.GradientVertical(Color4.White, Color4Extensions.FromHex("afdff0"));

                case ScoreRank.X:
                case ScoreRank.S:
                    return ColourInfo.GradientVertical(Color4Extensions.FromHex(@"ffe7a8"), Color4Extensions.FromHex(@"ffb800"));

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

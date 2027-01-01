// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Runtime.CompilerServices;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Textures;
using SixLabors.ImageSharp.PixelFormats;
using typebeat.Game.Screens.Play;
using osuTK.Graphics;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.UserInterface;
using typebeat.Game.Graphics;
using typebeat.Game.Scoring;

namespace typebeat.Game.Screens.Ranking.Expanded.Accuracy
{
    public partial class GradedCircles : CompositeDrawable
    {
        private double progress;

        public double Progress
        {
            get => progress;
            set
            {
                progress = value;

                foreach (var circle in circles)
                    circle.RevealProgress = value;
            }
        }

        private readonly GradedCircle[] circles;
        public GradedCircles(double accuracyC, double accuracyB, double accuracyA, double accuracyS, double accuracyX)
        {
            circles = new[]
            {
                new GradedCircle(ScoreRank.D),
                new GradedCircle(ScoreRank.C),
                new GradedCircle(ScoreRank.B),
                new GradedCircle(ScoreRank.A),
                new GradedCircle(ScoreRank.S),
                new GradedCircle(ScoreRank.X), // SS
                new GradedCircle(ScoreRank.SSS),
                new GradedCircle(ScoreRank.EX), // X
            };

            InternalChildren = circles;
            SetBoundaries(accuracyC, accuracyB, accuracyA, accuracyS, accuracyX - AccuracyCircle.VIRTUAL_SS_PERCENTAGE, 1, 1);
        }

        // Recolour the existing SS arc so the lower boundaries stay in place.
        internal void ReplaceSSWithSSS(double duration)
            => circles[5].FadeColour(OsuColour.ForRank(ScoreRank.SSS), duration, Easing.OutQuint);

        // Visual boundaries only. The scoring cutoffs stay fixed.
        internal void SetBoundaries(double c, double b, double a, double s, double ss, double sss, double x)
        {
            circles[0].SetRange(0, c, progress);
            circles[1].SetRange(c, b, progress);
            circles[2].SetRange(b, a, progress);
            circles[3].SetRange(a, s, progress);
            circles[4].SetRange(s, ss, progress);
            circles[5].SetRange(ss, sss, progress);
            circles[6].SetRange(sss, x, progress);
            circles[7].SetRange(x, 1, progress);
        }

        private partial class GradedCircle : CircularProgress
        {
            private readonly bool isX;
            private static readonly ConditionalWeakTable<IRenderer, Texture> perfectTextures = new ConditionalWeakTable<IRenderer, Texture>();

            // The texture is sampled in wheel coordinates. Keep the five AP stops across the diameter.
            private static Texture createPerfectTexture(IRenderer renderer)
            {
                const int size = 257;
                var image = new SixLabors.ImageSharp.Image<Rgba32>(size, size);
                for (int x = 0; x < size; x++)
                {
                    int segment = Math.Min(3, x / 64);
                    float t = (x - segment * 64) / 64f;
                    Color4 a = CompletionLettering.PerfectStop(segment);
                    Color4 b = CompletionLettering.PerfectStop(segment + 1);
                    byte blend(float from, float to) => (byte)Math.Round(255 * (from + (to - from) * t));
                    var pixel = new Rgba32(blend(a.R, b.R), blend(a.G, b.G), blend(a.B, b.B), 255);
                    for (int y = 0; y < size; y++)
                        image[x, y] = pixel;
                }
                var texture = renderer.CreateTexture(size, size);
                texture.SetData(new TextureUpload(image));
                return texture;
            }

            [BackgroundDependencyLoader]
            private void load(IRenderer renderer)
            {
                if (isX)
                    Texture = perfectTextures.GetValue(renderer, createPerfectTexture);
            }

            protected override void Update()
            {
                base.Update();
                if (!isX || Progress <= 0)
                    return;

                // A soft diagonal glint travels around the ring without moving the colour stops.
                double phase = Clock.CurrentTime * Math.Tau / 2400;
                Color4 shine(double angle)
                {
                    float level = 0.72f + 0.28f * (float)Math.Pow((1 + Math.Cos(phase - angle)) / 2, 3);
                    return new Color4(level, level, level, 1f);
                }

                var tint = osu.Framework.Graphics.Colour.ColourInfo.GradientHorizontal(shine(0), shine(Math.PI / 2));
                tint.BottomRight = shine(Math.PI);
                tint.BottomLeft = shine(3 * Math.PI / 2);
                Colour = tint;
            }

            private double startProgress;
            private double endProgress;

            public double RevealProgress
            {
                set => Progress = Math.Clamp(value, startProgress, endProgress) - startProgress;
            }

            public GradedCircle(ScoreRank rank)
            {
                isX = rank == ScoreRank.EX;
                Name = isX ? "X inner ring" : rank.ToString();
                Colour = isX ? Color4.White : OsuColour.ForRank(rank);
                Anchor = Anchor.Centre;
                Origin = Anchor.Centre;
                RelativeSizeAxes = Axes.Both;
                InnerRadius = AccuracyCircle.RANK_CIRCLE_RADIUS;
            }

            public void SetRange(double start, double end, double reveal)
            {
                if (isX && start <= 0 && end >= 1)
                {
                    // A full circle has no neighbouring segment and needs no divider at twelve.
                    startProgress = 0;
                    endProgress = 1;
                    Rotation = 0;
                    RevealProgress = reveal;
                    return;
                }

                // Collapse a new segment until it is wide enough for the two half-gaps.
                const double half_gap = AccuracyCircle.GRADE_SPACING_PERCENTAGE * 0.5;
                startProgress = Math.Min(1, start + half_gap);
                endProgress = Math.Max(startProgress, end - half_gap);
                Rotation = (float)startProgress * 360;
                RevealProgress = reveal;
            }
        }
    }
}

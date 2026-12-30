// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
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
            private double startProgress;
            private double endProgress;

            public double RevealProgress
            {
                set => Progress = Math.Clamp(value, startProgress, endProgress) - startProgress;
            }

            public GradedCircle(ScoreRank rank)
            {
                Colour = OsuColour.ForRank(rank);
                Anchor = Anchor.Centre;
                Origin = Anchor.Centre;
                RelativeSizeAxes = Axes.Both;
                InnerRadius = AccuracyCircle.RANK_CIRCLE_RADIUS;
            }

            public void SetRange(double start, double end, double reveal)
            {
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

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using typebeat.Game.Scoring;

namespace typebeat.Game.Screens.Ranking.Expanded.Accuracy
{
    /// <summary>
    /// Presentation only. The ruleset chooses the last grade, including any miss cap.
    /// SS is ScoreRank.X internally.
    /// </summary>
    internal static class PassingRankCycle
    {
        internal readonly record struct Step(ScoreRank Rank, string Letters, double Time = 0);

        private static readonly Step[] steps =
        {
            new Step(ScoreRank.D, "D"),
            new Step(ScoreRank.C, "C"),
            new Step(ScoreRank.B, "B"),
            new Step(ScoreRank.A, "A"),
            new Step(ScoreRank.S, "S"),
            new Step(ScoreRank.X, "SS"),
        };

        internal static double BadgeTime(Step[] cycle, ScoreRank rank)
            => cycle.First(step => step.Rank == baseRank(rank)).Time;

        internal static Step[] Steps(ScoreRank earned, double? firstLapDuration = null)
        {
            // Failed plays have no passing grade. The earned rank also caps plays with misses.
            ScoreRank limit = baseRank(earned);
            var result = steps.Where(step => step.Rank <= limit).ToArray();

            // D occupies two slots. C, B, A, S and SS get one each.
            double slot = firstLapDuration / 7 ?? 150;
            double deadline = 2 * slot;

            for (int start = 1; start < result.Length;)
            {
                int end = start + 1;
                while (end < result.Length && result[end].Rank == result[start].Rank)
                    end++;

                for (int i = start; i < end; i++)
                    result[i] = result[i] with { Time = deadline - slot * (end - 1 - i) / (end - start) };

                start = end;
                deadline += slot;
            }

            return result;
        }

        // The existing SSS and X takeovers pick up from SS, including with silver grades.
        private static ScoreRank baseRank(ScoreRank rank) => rank switch
        {
            ScoreRank.SH => ScoreRank.S,
            ScoreRank.XH or ScoreRank.SSS or ScoreRank.EX => ScoreRank.X,
            _ => rank,
        };
    }
}

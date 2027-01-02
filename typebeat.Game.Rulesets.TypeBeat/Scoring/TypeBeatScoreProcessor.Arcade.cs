// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Scoring;

namespace typebeat.Game.Rulesets.TypeBeat.Scoring
{
    public partial class TypeBeatScoreProcessor
    {
        // Only the HUD uses this scratch dictionary. Never write predicted awards into the real score.
        private readonly Dictionary<HitResult, int> arcadeResults = new Dictionary<HitResult, int>(8);

        internal enum ArcadeStreak
        {
            None,
            FullCombo,
            AllPerfect,
            AllJustice,
        }

        internal readonly record struct ArcadeProjection(double Accuracy, double Limit, ScoreRank Rank, bool Precision,
                                                         double Minimum, ArcadeStreak Streak);

        internal ArcadeProjection ProjectArcadeFinish()
        {
            var result = ProjectArcadeFinish(ScoreResultCounts, MaximumResultCounts);
            if (Rank.Value == ScoreRank.F)
                return result with { Rank = ScoreRank.F, Streak = ArcadeStreak.None };

            var mods = Mods.Value;
            for (int i = 0; i < mods.Count; i++)
            {
                if (mods[i] is IApplicableToScoreProcessor adjustment)
                    result = result with { Rank = adjustment.AdjustRank(result.Rank, result.Accuracy) };
            }

            return result;
        }

        // Use the current simulated maxima, including extra romaji inputs. Rebuilding from counts
        // makes a replay seek or an improved retyped cell reversible without tracking a second score.
        internal ArcadeProjection ProjectArcadeFinish(IReadOnlyDictionary<HitResult, int> actual, IReadOnlyDictionary<HitResult, int> maxima)
        {
            int notes = PerformancePoints.CountNotes(maxima).Notes;
            int remaining = notes;
            double earned = 0;
            var best = PerfectJudgements ? HitResult.Perfect : HitResult.Great;

            for (int i = 0; i < PerformancePoints.NOTE_RESULTS.Count; i++)
            {
                var type = PerformancePoints.NOTE_RESULTS[i];
                int count = actual.GetValueOrDefault(type);
                arcadeResults[type] = count;
                remaining -= count;
                earned += (double)count * GetBaseScoreForResult(type);
            }

            double banked = earned;
            remaining = Math.Max(0, remaining);
            arcadeResults[best] += remaining;
            earned += (double)remaining * GetBaseScoreForResult(best);

            // Hold ticks cannot earn the PF bonus. A lost tick costs its actual point weight,
            // but it never increases the note count used for the S miss limit.
            double ticks = (double)maxima.GetValueOrDefault(HitResult.LargeTickHit) * GetBaseScoreForResult(HitResult.LargeTickHit)
                           + (double)maxima.GetValueOrDefault(HitResult.SmallTickHit) * GetBaseScoreForResult(HitResult.SmallTickHit);
            double lost = (double)actual.GetValueOrDefault(HitResult.LargeTickMiss) * GetBaseScoreForResult(HitResult.LargeTickHit)
                          + (double)actual.GetValueOrDefault(HitResult.SmallTickMiss) * GetBaseScoreForResult(HitResult.SmallTickHit);
            double total = (double)notes * GetBaseScoreForResult(HitResult.Great) + ticks;
            if (total <= 0)
                return new ArcadeProjection(0, 0, ScoreRank.D, PerfectJudgements, 0, ArcadeStreak.None);

            double limit = (notes * (double)GetBaseScoreForResult(best) + ticks) / total;
            double accuracy = Math.Clamp((earned + ticks - lost) / total, 0, limit);
            // Only already awarded ticks count towards the floor. Remaining hits earn zero.
            banked += (double)actual.GetValueOrDefault(HitResult.LargeTickHit) * GetBaseScoreForResult(HitResult.LargeTickHit)
                      + (double)actual.GetValueOrDefault(HitResult.SmallTickHit) * GetBaseScoreForResult(HitResult.SmallTickHit);
            double minimum = Math.Clamp(banked / total, 0, accuracy);

            // Use the same judgement gates as CompletionAnnouncement. AJ remains possible before the first note.
            var streak = ArcadeStreak.None;
            if (notes > 0 && lost == 0 && actual.GetValueOrDefault(MISTYPE_RESULT) == 0
                && actual.GetValueOrDefault(HitResult.Miss) == 0 && actual.GetValueOrDefault(HitResult.Good) == 0)
            {
                if (actual.GetValueOrDefault(HitResult.Ok) > 0 || actual.GetValueOrDefault(HitResult.Meh) > 0)
                    streak = ArcadeStreak.FullCombo;
                else if (PerfectJudgements && actual.GetValueOrDefault(HitResult.Great) == 0)
                    streak = ArcadeStreak.AllJustice;
                else if (notes > remaining)
                    streak = ArcadeStreak.AllPerfect;
            }

            return new ArcadeProjection(accuracy, limit, RankFromScore(accuracy, arcadeResults), PerfectJudgements, minimum, streak);
        }
    }
}

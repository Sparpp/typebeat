// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using System.Collections.Generic;
using typebeat.Game.Rulesets.Scoring;

namespace typebeat.Game.Scoring
{
    public static class CompletionAnnouncement
    {
        public static string ForScore(ScoreInfo score)
        {
            if (!score.Passed || score.Ruleset.ShortName != "typebeat")
                return string.Empty;

            var stats = score.Statistics;
            int perfect = stats.GetValueOrDefault(HitResult.Perfect);
            int great = stats.GetValueOrDefault(HitResult.Great);
            int ok = stats.GetValueOrDefault(HitResult.Ok);
            int meh = stats.GetValueOrDefault(HitResult.Meh);
            int wrong = stats.GetValueOrDefault(HitResult.Good);
            if (perfect + great + ok + meh + wrong == 0 || stats.GetValueOrDefault(HitResult.Miss) > 0
                || stats.GetValueOrDefault(HitResult.SmallTickMiss) > 0 || stats.GetValueOrDefault(HitResult.LargeTickMiss) > 0)
                return "LIVE CLEAR";

            // Missing historical mistype data is not evidence of a clean run.
            if (wrong > 0 || !stats.TryGetValue(HitResult.ComboBreak, out int typos) || typos != 0)
                return "ALL CLEAR";
            if (ok > 0 || meh > 0)
                return "FULL COMBO";
            if (great == 0 && perfect > 0 && score.Mods.Any(m => m.Acronym == "PF"))
                return "ALL JUSTICE";
            return "ALL PERFECT";
        }
    }
}

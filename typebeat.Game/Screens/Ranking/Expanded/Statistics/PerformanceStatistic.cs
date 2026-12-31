// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Resources.Localisation.Web;
using typebeat.Game.Scoring;
using typebeat.Game.Localisation;

namespace typebeat.Game.Screens.Ranking.Expanded.Statistics
{
    /// <summary>
    /// The pp of a score on the results screen.
    ///
    /// <para>
    /// A play can be worth a number, which can be 0, or it can be ineligible, as no pp were ever on offer for it. An ineligible
    /// play shows <see cref="INELIGIBLE_TEXT"/>, and the tooltip says why.
    /// </para>
    ///
    /// <para>
    /// The number is what the play is worth now: one that the client can price is priced against the map as it is on disk and the
    /// formula as it is now. The number that is stored with the score shows until then. It is also for the plays that cannot be priced
    /// here, such as those without a local copy of their map, and for these it is the only one there is.
    /// </para>
    /// </summary>
    public partial class PerformanceStatistic : StatisticDisplay, IHasTooltip
    {
        /// <summary>Shown for a play that can never earn pp. Deliberately not a number.</summary>
        public const string INELIGIBLE_TEXT = "-";

        public LocalisableString TooltipText { get; private set; }

        private readonly ScoreInfo score;

        public PerformanceStatistic(ScoreInfo score)
            : base(BeatmapsetsStrings.ShowScoreboardHeaderspp)
        {
            this.score = score;

            if (!ScoreEarnsPerformancePoints(score))
            {
                showIneligible(score.BeatmapInfo?.Status.GrantsPerformancePoints() != true
                    ? ResultsScreenStrings.NoPPForUnrankedBeatmaps
                    : score.Rank == ScoreRank.F || !score.Passed
                        ? ResultsScreenStrings.NoPPForFailedScores
                        : ResultsScreenStrings.NoPPForUnrankedMods);
            }
            else if (score.PP is double stored)
                show(stored);
        }

        /// <summary>
        /// Whether a number may be shown for this score at all: a server-supplied price, or the
        /// ruleset's own eligibility rule (<see cref="Rulesets.Ruleset.ScoreEarnsPerformancePoints"/>,
        /// which is the single authority so this and the ruleset's own statistics table cannot
        /// gate differently). Public so a test can pin the two surfaces against the same call.
        /// </summary>
        public static bool ScoreEarnsPerformancePoints(ScoreInfo score)
            // The null-conditional covers a hand-built score carrying no ruleset reference, which
            // degrades to the dash. Showing nothing for a score we cannot ask about is the safe
            // direction; the old fallback was a hardcoded 0, which asserted something false.
            => score.Ruleset?.CreateInstance().ScoreSupportsPerformancePoints(score) != false
               && (score.PP.HasValue || score.Ruleset?.CreateInstance().ScoreCanDisplayPerformancePoints(score) == true);

        [BackgroundDependencyLoader]
        private void load(BeatmapDifficultyCache difficultyCache, CancellationToken? cancellationToken)
        {
            // The ruleset's own gate is asked rather than ScoreEarnsPerformancePoints, because a stored value makes that
            // true even for a play the local gates refuse, and those are exactly the plays whose stored number has to stay.
            if (!ScoreEarnsPerformancePoints(score) || score.Ruleset?.CreateInstance().ScoreCanDisplayPerformancePoints(score) != true)
                return;

            Task.Run(async () =>
            {
                var attributes = await difficultyCache.GetDifficultyAsync(score.BeatmapInfo!, score.Ruleset, score.Mods, cancellationToken ?? CancellationToken.None).ConfigureAwait(false);
                var performanceCalculator = score.Ruleset.CreateInstance().CreatePerformanceCalculator();

                // Performance calculation requires the beatmap and ruleset to be locally available.
                // Without them, the stored number is all that is left.
                if (attributes?.DifficultyAttributes == null || performanceCalculator == null)
                    return;

                if (!attributes.Value.DifficultyAttributes.CanCalculatePerformance)
                {
                    Schedule(() => showIneligible("Performance calculation is not supported for this original script"));
                    return;
                }

                var result = await performanceCalculator.CalculateAsync(score, attributes.Value.DifficultyAttributes, cancellationToken ?? CancellationToken.None).ConfigureAwait(false);

                Schedule(() => show(result.Total));
            }, cancellationToken ?? CancellationToken.None);
        }

        private void show(double pp) => Value = ((int)Math.Round(pp, MidpointRounding.AwayFromZero)).ToString();

        private void showIneligible(LocalisableString reason)
        {
            Value = INELIGIBLE_TEXT;
            TooltipText = reason;
            InternalChild.Alpha = 0.5f;
        }
    }
}

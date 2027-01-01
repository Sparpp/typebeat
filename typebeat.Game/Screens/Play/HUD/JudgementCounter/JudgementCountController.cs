// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using typebeat.Game.Graphics;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Scoring;

namespace typebeat.Game.Screens.Play.HUD.JudgementCounter
{
    /// <summary>
    /// Keeps track of judgements for a current play session, exposing bindable counts which can
    /// be used for display purposes.
    /// </summary>
    public partial class JudgementCountController : Component
    {
        [Resolved]
        private ScoreProcessor scoreProcessor { get; set; } = null!;

        public IEnumerable<JudgementCount> Counters => counters;

        private readonly List<JudgementCount> counters = new List<JudgementCount>();

        private Ruleset rulesetInstance = null!;

        [BackgroundDependencyLoader]
        private void load(IBindable<RulesetInfo> ruleset, OsuColour colours)
        {
            rulesetInstance = ruleset.Value.CreateInstance();

            // Due to weirdness in judgements, some results have the same name and should be aggregated for display purposes.
            // There's only one case of this right now ("slider end").
            foreach (var group in rulesetInstance.GetHitResultsForDisplay(scoreProcessor.Mods.Value).GroupBy(r => r.displayName))
            {
                var judgementCount = new JudgementCount
                {
                    DisplayName = colours.HitResultLabel(group.First().result, group.Key),
                    Types = group.Select(r => r.result).ToArray(),
                    ResultCount = new BindableInt()
                };

                counters.Add(judgementCount);
            }
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            scoreProcessor.OnResetFromReplayFrame += updateAllCountsFromReplayFrame;
            scoreProcessor.ResultsUpdated += updateAllCounts;

            // Read from the score rather than counted here: one judgement can add several results (a
            // Japanese character adds one for each key it was typed with).
            scoreProcessor.NewJudgement += _ => updateAllCounts();
            scoreProcessor.JudgementReverted += _ => updateAllCounts();
        }

        private bool hasUpdatedCountsFromReplayFrame;

        private void updateAllCountsFromReplayFrame()
        {
            if (hasUpdatedCountsFromReplayFrame)
                return;

            updateAllCounts();
            hasUpdatedCountsFromReplayFrame = true;
        }

        private void updateAllCounts()
        {
            // Accumulated because a ruleset may fold several stored results into one displayed counter
            // (Ruleset.GetDisplayResultFor).
            foreach (var counter in counters)
            {
                int total = 0;

                foreach (var kvp in scoreProcessor.Statistics)
                {
                    if (counter.Types.Contains(rulesetInstance.GetDisplayResultFor(kvp.Key)))
                        total += kvp.Value;
                }

                counter.ResultCount.Value = total;
            }
        }
    }
}

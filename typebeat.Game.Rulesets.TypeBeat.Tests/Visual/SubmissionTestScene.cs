// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Screens.Edit.Submission;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A scene that submits a new map through the submission screen.
    /// </summary>
    public abstract partial class SubmissionTestScene : ScreenTestScene
    {
        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        private Guid mapId;

        protected void SubmitNewMap()
        {
            AddStep("a set that is not online", () =>
            {
                var ruleset = realm.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
                var map = beatmaps.CreateNew(ruleset, API.LocalUser.Value);
                beatmaps.Save(map.BeatmapInfo, new TypeBeatBeatmap { BeatmapInfo = map.BeatmapInfo });

                mapId = map.BeatmapInfo.ID;
                Beatmap.Value = beatmaps.GetWorkingBeatmap(map.BeatmapInfo, true);
            });

            AddStep("submit", () => LoadScreen(new BeatmapSubmissionScreen()));

            // The content permissions, then the settings.
            for (int i = 0; i < 2; i++)
            {
                AddUntilStep("the next step can be confirmed", () => wizard()?.CurrentScreen?.IsLoaded == true && wizard()!.NextButton?.Enabled.Value == true);
                AddStep("confirm", () => wizard()!.NextButton!.TriggerClick());
            }
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();

            AddStep("delete the map", () => realm.Write(r =>
            {
                if (r.Find<BeatmapInfo>(mapId)?.BeatmapSet is BeatmapSetInfo set)
                    set.DeletePending = true;
            }));
        }

        private BeatmapSubmissionOverlay? wizard()
            => Stack.CurrentScreen is BeatmapSubmissionScreen { IsLoaded: true } current ? current.ChildrenOfType<BeatmapSubmissionOverlay>().Single() : null;
    }
}

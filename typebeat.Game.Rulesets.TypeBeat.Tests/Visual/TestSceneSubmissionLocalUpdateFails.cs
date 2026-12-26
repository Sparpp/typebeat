// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Screens.Edit.Submission;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The last step of a submission replaces the local set with the uploaded package, which has the new online IDs. When that
    /// step fails (a full disk) the local difficulties need the IDs all the same: the next submission would otherwise create new
    /// difficulties and take the uploaded ones offline.
    /// </summary>
    public partial class TestSceneSubmissionLocalUpdateFails : ScreenTestScene
    {
        private const int set_id = 918_300_001;
        private const int first_id = 918_300_011;
        private const int second_id = 918_300_012;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        private DummyAPIAccess dummy => (DummyAPIAccess)API;

        private BeatmapSubmissionScreen screen => (BeatmapSubmissionScreen)Stack.CurrentScreen;

        [Test]
        public void TestTheDifficultiesHaveTheirOnlineIds()
        {
            Guid[] ids = Array.Empty<Guid>();
            bool uploaded = false;

            AddStep("a set that is not online", () =>
            {
                var ruleset = realm.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
                var first = beatmaps.CreateNew(ruleset, API.LocalUser.Value);
                beatmaps.Save(first.BeatmapInfo, new TypeBeatBeatmap { BeatmapInfo = first.BeatmapInfo });
                first = beatmaps.GetWorkingBeatmap(first.BeatmapInfo, true);
                var second = beatmaps.CopyExistingDifficulty(first.BeatmapSetInfo, first);

                ids = new[] { first.BeatmapInfo.ID, second.BeatmapInfo.ID };
                Beatmap.Value = beatmaps.GetWorkingBeatmap(second.BeatmapInfo, true);
            });

            AddStep("a server that takes it", () =>
            {
                dummy.Endpoints.BeatmapSubmissionServiceUrl = "http://localhost/bss";
                dummy.SetState(APIState.Online);
                dummy.HandleRequest = request =>
                {
                    switch (request)
                    {
                        case PutBeatmapSetRequest put:
                            put.TriggerSuccess(new PutBeatmapSetResponse { BeatmapSetId = set_id, BeatmapIds = new uint[] { first_id, second_id } });
                            return true;

                        case ReplaceBeatmapPackageRequest replace:
                            // The package is sent. What the local update reads from here on is not one.
                            typeof(BeatmapSubmissionScreen).GetField("beatmapPackageStream", BindingFlags.Instance | BindingFlags.NonPublic)!
                                                           .SetValue(screen, new MemoryStream(new byte[] { 1, 2, 3 }));
                            uploaded = true;
                            replace.TriggerSuccess();
                            return true;

                        default:
                            return false;
                    }
                };
            });

            AddStep("submit", () => LoadScreen(new BeatmapSubmissionScreen()));

            // The content permissions, then the settings.
            for (int i = 0; i < 2; i++)
            {
                AddUntilStep("the next step can be confirmed", () => wizard()?.CurrentScreen?.IsLoaded == true && wizard()!.NextButton?.Enabled.Value == true);
                AddStep("confirm", () => wizard()!.NextButton!.TriggerClick());
            }

            AddUntilStep("uploaded", () => uploaded);
            AddUntilStep("the difficulties have the IDs of the uploaded ones", () => ids.Select(id => realm.Run(r => r.Find<BeatmapInfo>(id)?.OnlineID ?? 0)),
                () => Is.EquivalentTo(new[] { first_id, second_id }));
            AddUntilStep("and the screen can be left", () => screen.BackButtonVisibility.Value);
            AddAssert("in the set they were uploaded in", () => realm.Run(r => r.Find<BeatmapInfo>(ids[0])!.BeatmapSet!.OnlineID), () => Is.EqualTo(set_id));

            AddUntilStep("the upload is shown as done, the last step as failed", () => screen.ChildrenOfType<SubmissionStageProgress>().OrderBy(s => s.StageIndex)
                                                                                            .Select(s => s.ChildrenOfType<SpriteIcon>().Single().Icon),
                () => Is.EqualTo(new[] { FontAwesome.Solid.CheckCircle, FontAwesome.Solid.CheckCircle, FontAwesome.Solid.CheckCircle, FontAwesome.Solid.ExclamationCircle }));
            AddAssert("without a text", () => screen.ChildrenOfType<SubmissionStageProgress>().Single(s => s.StageIndex == 3)
                                                    .ChildrenOfType<OsuTextFlowContainer>().Single().ChildrenOfType<SpriteText>(), () => Is.Empty);

            AddStep("clean up", () =>
            {
                dummy.HandleRequest = null;
                realm.Write(r => r.Find<BeatmapInfo>(ids[0])!.BeatmapSet!.DeletePending = true);
            });
        }

        private BeatmapSubmissionOverlay? wizard()
            => Stack.CurrentScreen is BeatmapSubmissionScreen { IsLoaded: true } current ? current.ChildrenOfType<BeatmapSubmissionOverlay>().Single() : null;
    }
}

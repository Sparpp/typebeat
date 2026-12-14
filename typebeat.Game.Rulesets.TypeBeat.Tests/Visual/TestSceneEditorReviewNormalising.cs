// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Opening an older map rewrites it (the original-script reconciliation), which leaves it unsaved, so it can only be
    /// reviewed as uploaded. Dropping that change to review brings the map back exactly as uploaded and keeps it so: the
    /// reloaded compose screen is read-only from the start and does not rewrite it again.
    /// </summary>
    public partial class TestSceneEditorReviewNormalising : EditorTestScene
    {
        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        [Resolved]
        private Storage storage { get; set; } = null!;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap
            {
                HitObjects = new List<Rulesets.Objects.HitObject>(),
            };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Older map";
            beatmap.BeatmapInfo.Metadata.Language = BeatmapLanguage.Japanese;

            // The line's original script was never matched to its word, as an older editor left it: opening the
            // compose screen matches them.
            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = 1000,
                LineIndex = 0,
                Granularity = TimingGranularity.Syllable,
                Line = new LyricLine
                {
                    RawText = "shika",
                    Original = "しか",
                    StartTime = 1000,
                    EndTime = 4000,
                    SingEndTime = 3000,
                    Units = new[]
                    {
                        new TimedUnit
                        {
                            Text = "shika", StartTime = 1000, EndTime = 3000, Source = TimingSource.Explicit,
                            SyllableSplits = new[] { 1, 3 }, SyllableBoundaries = new[] { 1300d, 1900d },
                        },
                    },
                },
            });

            ReviewTestSetup.Stamp(beatmap.BeatmapInfo);

            return beatmap;
        }

        public override void SetUpSteps()
        {
            AddStep("serve reviews as a reviewer gets them", () =>
            {
                dummyApi.SetState(APIState.Online);
                dummyApi.LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = @"Local user" };
                new ReviewTestSetup().Install(dummyApi);
                ReviewTestSetup.ClearReviewFiles(storage);
            });

            base.SetUpSteps();

            AddUntilStep("reviews read", () => ReviewSession.FetchState.Value, () => Is.EqualTo(ReviewFetchState.Loaded));
        }

        [Test]
        public void TestDiscardChangesAndReviewKeepsTheMapAsUploaded()
        {
            TestEditor? first = null;
            int revision = 0;

            AddUntilStep("compose rewrote the map", () => Editor.HasUnsavedChanges && lineAt(0).Line.Units[0].Original != null);
            AddAssert("which leaves the copy with unsaved changes", () => ReviewSession.LocalCopy, () => Is.EqualTo(ReviewLocalCopy.UnsavedChanges));

            AddStep("discard changes and review", () =>
            {
                first = Editor;
                ReviewSession.DiscardChangesAndPlace();
            });
            AddUntilStep("asked first", () => DialogOverlay.CurrentDialog is DiscardUnsavedChangesDialog);
            AddStep("forget the changes", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());

            AddUntilStep("a new editor is up", () => Editor != first && Editor.ReadyForUse);
            AddUntilStep("its compose screen is up", () => Editor.ChildrenOfType<LyricComposeScreen>().SingleOrDefault()?.IsLoaded == true);
            AddAssert("placing", () => ReviewSession.Mode.Value, () => Is.EqualTo(ReviewSessionMode.Placing));
            AddAssert("read-only", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState.ReadOnly.Value);

            AddStep("note the line snapshot", () => revision = EditorLineSnapshot.For(EditorBeatmap).Revision);
            AddWaitStep("let the screen settle", 5);

            AddAssert("nothing unsaved", () => !Editor.HasUnsavedChanges);
            AddAssert("the map was not rewritten", () => lineAt(0).Line.Units[0].Original, () => Is.Null);
            AddAssert("the line snapshot never moved", () => EditorLineSnapshot.For(EditorBeatmap).Revision, () => Is.EqualTo(revision));
            AddAssert("placing may carry on", () => ReviewSession.PlacingBlocker, () => Is.Null);
        }

        private TypeBeatHitObject lineAt(int index) => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[index];
    }
}

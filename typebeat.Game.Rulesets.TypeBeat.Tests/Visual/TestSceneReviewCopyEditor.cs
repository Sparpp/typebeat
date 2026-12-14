// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Platform;
using osu.Framework.Screens;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;
using static typebeat.Game.Rulesets.TypeBeat.Tests.ReviewCopyTestPackages;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The editor loader opens an editor on a review copy, which was never imported, and a difficulty switch stays inside
    /// the copy. The switching between the reviewer's own copy and the review copy is the review session's, and is
    /// covered with it.
    /// </summary>
    public partial class TestSceneReviewCopyEditor : EditorTestScene
    {
        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess database { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        [Resolved]
        private RulesetStore rulesets { get; set; } = null!;

        private ReviewCopy copy = null!;
        private int setsBefore;

        protected override bool IsolateSavingFromDatabase => false;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            setsBefore = database.Run(r => r.All<BeatmapSetInfo>().Count());

            string normal = Chart(NORMAL_ID, @"Normal", @"hullo");
            string hard = Chart(HARD_ID, @"Hard", @"goodbye");
            string directory = Path.Combine(Path.GetTempPath(), "typebeat-review-copy-editor-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            string package = Package(Path.Combine(directory, @"download.osz"), Media().Concat(new[] { (NORMAL_FILE, Bytes(normal)), (HARD_FILE, Bytes(hard)) }));
            var builder = new ReviewCopyBuilder(database, storage, rulesets.GetRuleset);

            using (var fetch = PackageReviewCopyFetcher.OpenPackage(package))
            {
                var charts = fetch.Files.Where(f => f.Filename.EndsWith(@".osu", StringComparison.Ordinal)).Select(f =>
                {
                    using (var stream = f.OpenRead()!)
                        return builder.ReadChart(f.Filename, stream.ReadAllBytesToArray());
                }).ToList();

                copy = builder.Build(Listing(2, (NORMAL_ID, normal), (HARD_ID, hard)), charts,
                    fetch.Files.Where(f => !f.Filename.EndsWith(@".osu", StringComparison.Ordinal)).ToList(), CancellationToken.None);
            }

            try { Directory.Delete(directory, true); } catch { }

            return beatmaps.GetWorkingBeatmap(copy.Difficulties[0].BeatmapInfo);
        }

        [Test]
        public void TestTheEditorOpensOnTheCopyAndSwitchesWithinIt()
        {
            // The editor's own beatmap info is what the review session reads its identity from.
            AddAssert("the editor is on the copy", () => copy.Holds(Beatmap.Value.BeatmapInfo) && copy.Holds(EditorBeatmap.BeatmapInfo));
            AddAssert("with the upload's identity", () => (EditorBeatmap.BeatmapInfo.OnlineID, EditorBeatmap.BeatmapInfo.MD5Hash, Beatmap.Value.BeatmapSetInfo.OnlineID),
                () => Is.EqualTo(((int)NORMAL_ID, copy.Difficulties[0].MD5, (int)SET_ID)));
            AddAssert("with its lyrics", () => EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Single().Line.RawText, () => Is.EqualTo(@"hullo world"));

            AddStep("switch to the copy's other difficulty", () => Editor.SwitchToDifficulty(copy.Difficulties[1].BeatmapInfo));
            AddUntilStep("its editor is up", () => Editor.ReadyForUse && Editor.IsCurrentScreen() && Beatmap.Value.BeatmapInfo.ID == copy.Difficulties[1].LocalId);
            AddAssert("still on the copy", () => copy.Holds(EditorBeatmap.BeatmapInfo));
            AddAssert("with that difficulty's lyrics", () => EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Single().Line.RawText, () => Is.EqualTo(@"goodbye world"));

            AddStep("leave the editor", () => Editor.Exit());
            AddUntilStep("it is gone", () => !Editor.IsCurrentScreen());
            AddAssert("nothing was added to realm", () => database.Run(r => r.All<BeatmapSetInfo>().Count()), () => Is.EqualTo(setsBefore));
        }
    }
}

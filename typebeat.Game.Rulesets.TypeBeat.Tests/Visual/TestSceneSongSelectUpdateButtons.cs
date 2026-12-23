// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The update button in song select's hand: when a mapset has an update, the card of each of its difficulties has the button as the
    /// mapset's own card does, and pressing any of them updates the mapset, which all of them show.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectUpdateButtons : ScreenTestScene
    {
        /// <summary>
        /// Where in <see cref="ourSets"/> the mapset with an update is, the one without, and another with one.
        /// </summary>
        private const int outdated = 0;

        private const int up_to_date = 1;
        private const int other_outdated = 2;

        private const int first_online_id = 5000;
        private const int difficulties = 3;

        private const string local_md5 = "0123456789abcdef0123456789abcdef";
        private const string new_md5 = "fedcba9876543210fedcba9876543210";

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        // OsuGame provides this to song select's carousel; the test browser's game base does not.
        [Cached(typeof(BeatmapStore))]
        private readonly RealmDetachedBeatmapStore beatmapStore = new RealmDetachedBeatmapStore();

        private SoloSongSelect songSelect = null!;

        private BeatmapCarousel carousel => songSelect.ChildrenOfType<BeatmapCarousel>().Single();

        private readonly List<Guid> ourSets = new List<Guid>();

        private readonly List<DownloadBeatmapSetRequest> downloads = new List<DownloadBeatmapSetRequest>();

        [BackgroundDependencyLoader]
        private void load()
        {
            // One on this scene's API, for its downloads to be played out here.
            Dependencies.Cache(new BeatmapModelDownloader(beatmaps, API));
            Add(beatmapStore);
        }

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("keep downloads going", () =>
            {
                downloads.Clear();

                ((DummyAPIAccess)API).HandleRequest = request =>
                {
                    if (request is not DownloadBeatmapSetRequest download)
                        return false;

                    downloads.Add(download);
                    return true;
                };
            });

            AddStep("add mapsets", () =>
            {
                if (ourSets.Count > 0)
                    return;

                realm.Write(r =>
                {
                    var ruleset = r.Find<RulesetInfo>("typebeat")!;

                    for (int s = 0; s < 3; s++)
                    {
                        var set = new BeatmapSetInfo { OnlineID = first_online_id + s, Status = BeatmapOnlineStatus.Ranked };

                        for (int i = 0; i < difficulties; i++)
                        {
                            // An update to one difficulty is one to the mapset.
                            bool changed = s != up_to_date && i == 1;

                            set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"update {s}", Artist = "test", Author = { Username = "mapper" } })
                            {
                                DifficultyName = $"{i}",
                                OnlineID = (first_online_id + s) * 10 + i,
                                LastOnlineUpdate = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero),
                                MD5Hash = local_md5,
                                OnlineMD5Hash = changed ? new_md5 : local_md5,
                                BeatmapSet = set,
                            });
                        }

                        r.Add(set);
                        ourSets.Add(set.ID);
                    }
                });
            });

            AddStep("cards in a row", () => config.SetValue(OsuSetting.SongSelectRing, false));
            AddStep("load song select", () => LoadScreen(songSelect = new SoloSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null);
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("stop the downloads", () =>
            {
                foreach (var download in downloads)
                    download.Cancel();

                ((DummyAPIAccess)API).HandleRequest = null;
            });
        }

        [Test]
        public void TestEveryDifficultyHasTheButton()
        {
            selectSet(outdated);
            AddUntilStep("a button on every card", () => buttons().Length, () => Is.EqualTo(difficulties));

            selectSet(up_to_date);
            AddAssert("no button on any card", () => buttons(), () => Is.Empty);
        }

        [Test]
        public void TestAnyOfThemUpdatesTheMapset([Range(0, difficulties - 1)] int pressed)
        {
            BeatmapInfo? selected = null;

            selectSet(outdated);
            AddUntilStep("a button on every card", () => buttons().Length, () => Is.EqualTo(difficulties));
            AddUntilStep("the cards come to rest", isStill);

            AddStep("press one", () =>
            {
                selected = carousel.CurrentBeatmap;
                InputManager.MoveMouseTo(buttons()[pressed]);
                InputManager.Click(MouseButton.Left);
            });

            AddUntilStep("the mapset downloads", () => downloads.Select(d => d.Model.OnlineID), () => Is.EqualTo(new[] { first_online_id + outdated }));
            AddUntilStep("no button can be pressed", () => buttons().Length == difficulties && buttons().All(b => !b.Enabled.Value));
            AddAssert("the selection is as it was", () => carousel.CurrentBeatmap, () => Is.EqualTo(selected));

            AddStep("press another", () =>
            {
                InputManager.MoveMouseTo(buttons()[(pressed + 1) % difficulties]);
                InputManager.Click(MouseButton.Left);
            });
            AddAssert("still one download", () => downloads.Count, () => Is.EqualTo(1));

            selectSet(other_outdated);
            AddUntilStep("its buttons can be pressed", () => buttons().Length == difficulties && buttons().All(b => b.Enabled.Value));
            AddUntilStep("the card of the first mapset has its button, as busy", () => mapsetButton(outdated) is { Alpha: 1, Enabled.Value: false });

            AddStep("cancel the download", () => downloads.Single().Cancel());
            AddUntilStep("the mapset can be updated again", () => mapsetButton(outdated)!.Enabled.Value);

            selectSet(outdated);
            AddUntilStep("from every card", () => buttons().Length == difficulties && buttons().All(b => b.Enabled.Value));
        }

        private void selectSet(int index)
        {
            AddStep($"select mapset {index}", () =>
            {
                var beatmap = realm.Run(r => r.Find<BeatmapSetInfo>(ourSets[index])!.Beatmaps.First().Detach());
                Beatmap.Value = beatmaps.GetWorkingBeatmap(beatmap);
            });
            AddUntilStep("its difficulties are spread out", () => spread().Length == difficulties && spread().All(c => beatmapOf(c).BeatmapSet!.ID == ourSets[index]));
        }

        private float lastX;

        private bool isStill()
        {
            bool still = Math.Abs(spread()[0].X - lastX) < 0.01f;
            lastX = spread()[0].X;
            return still;
        }

        private static BeatmapInfo beatmapOf(HandCardDifficulty card) => ((GroupedBeatmap)card.Item!.Model).Beatmap;

        /// <summary>
        /// The difficulties spread out in the hand, from left to right.
        /// </summary>
        private HandCardDifficulty[] spread() => carousel.ChildrenOfType<HandCardDifficulty>().Where(c => c.Item != null).OrderBy(c => c.Item!.CarouselYPosition).ToArray();

        /// <summary>
        /// The update buttons that show on those.
        /// </summary>
        private PanelUpdateBeatmapButton[] buttons() => spread().SelectMany(c => c.ChildrenOfType<PanelUpdateBeatmapButton>()).Where(b => b.Alpha == 1).ToArray();

        private PanelUpdateBeatmapButton? mapsetButton(int index) => carousel.ChildrenOfType<HandCardMapset>()
                                                                             .SingleOrDefault(c => c.Item?.Model is GroupedBeatmapSet set && set.BeatmapSet.ID == ourSets[index])?
                                                                             .ChildrenOfType<PanelUpdateBeatmapButton>().Single();
    }
}

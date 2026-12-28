// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Extensions.PolygonExtensions;
using osu.Framework.Graphics;
using osu.Framework.Platform;
using osu.Framework.Testing;
using osuTK;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Models;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Pictures of the cards on their way out of song select's hand (<see cref="PanelSetBackground.DropLoadOutOfView"/>): one out of view
    /// drops a load still waiting for a load thread, one in view keeps loading, and none loses a picture it shows. The load threads are held
    /// while it matters, so that no load of the hand's can begin until the test lets them go.
    /// </summary>
    public abstract partial class LeavingPicturesTestScene : ScreenTestScene
    {
        private const int set_count = 60;

        /// <summary>
        /// Every fifth mapset is a stack of three difficulties, the others one map each.
        /// </summary>
        protected static int DifficultiesOf(int set) => set % 5 == 0 ? 3 : 1;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        // OsuGame provides this to song select's carousel; the test browser's game base does not.
        [Cached(typeof(BeatmapStore))]
        private readonly RealmDetachedBeatmapStore beatmapStore = new RealmDetachedBeatmapStore();

        private SoloSongSelect songSelect = null!;

        private BeatmapCarousel carousel => songSelect.ChildrenOfType<BeatmapCarousel>().Single();

        private readonly List<Guid> ourSets = new List<Guid>();

        [BackgroundDependencyLoader]
        private void load() => Add(beatmapStore);

        protected abstract bool Ring { get; }

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("add mapsets, each with a picture of its own", () =>
            {
                if (ourSets.Count > 0)
                    return;

                realm.Write(r =>
                {
                    var ruleset = r.Find<RulesetInfo>("typebeat")!;
                    var files = new RealmFileStore(realm, storage);

                    for (int s = 0; s < set_count; s++)
                    {
                        using var pictureData = new MemoryStream();

                        // A colour of its own, so that no two mapsets share a picture (and a texture).
                        using (var image = new Image<Rgba32>(8, 8, new Rgba32((byte)(s * 4), (byte)(255 - s * 4), (byte)(s * 17))))
                            image.SaveAsPng(pictureData);

                        pictureData.Position = 0;

                        var set = new BeatmapSetInfo();
                        set.Files.Add(new RealmNamedFileUsage(files.Add(pictureData, r), "background.png"));

                        for (int i = 0; i < DifficultiesOf(s); i++)
                        {
                            set.Beatmaps.Add(new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata { Title = $"leaving {s:00}", Artist = "test", BackgroundFile = "background.png" })
                            {
                                DifficultyName = $"{i}",
                                BeatmapSet = set,
                            });
                        }

                        r.Add(set);
                        ourSets.Add(set.ID);
                    }
                });
            });

            AddStep("cards in a ring or a row", () => config.SetValue(OsuSetting.SongSelectRing, Ring));
            AddStep("load song select", () => LoadScreen(songSelect = new SoloSongSelect()));
            AddUntilStep("song select loaded", () => songSelect.IsLoaded);
            AddUntilStep("hand dealt with a selection", () => carousel.CurrentBeatmap != null && LiveCards().Length > 5);

            AddStep("select mapset 12", () => SelectSet(12));
            AddUntilStep("every card in view has its picture", () => CardsInView().All(c => c.Pictures.All(HasPicture)));
            WaitForStill();
        }

        public override void TearDownSteps()
        {
            AddStep("let the load threads go", ReleaseLoadThreads);
            AddStep("stop watching", () => Watching = null);

            base.TearDownSteps();
            AddStep("cards in a row", () => config.SetValue(OsuSetting.SongSelectRing, false));
        }

        [TearDown]
        public void LetLoadThreadsGo() => ReleaseLoadThreads();

        /// <summary>
        /// A random spin or a fast turn of the hand sends a stream of cards past. Those that queued a load and are turned out of view
        /// before a load thread got to it drop it, while those in view and the cards that stay keep theirs, and get their pictures once
        /// the threads are free.
        /// </summary>
        [Test]
        public void TestCardsTurnedOutOfViewDropTheirWaitingLoads()
        {
            HoldLoadThreads();

            AddStep("watch the cards on their way out", () => Watching = new Watch());
            AddStep("turn the hand by 30 mapsets", () => SelectSet(42));
            WaitForStill();

            if (Ring)
            {
                // The ring shows every card it holds, and the ones that leave it go to its back, in view.
                AddAssert("cards left in view while loading", () => Watching!.LeftInViewLoading, () => Is.Not.Empty);
            }
            else
                AddAssert("cards that left out of view while loading dropped their loads", () => Watching!.Dropped, () => Is.GreaterThan(0));

            AddAssert("none out of view kept one", () => Watching!.KeptOutOfView, () => Is.Empty);
            AddAssert("none in view dropped one", () => Watching!.DroppedInView, () => Is.Empty);
            AddAssert("the cards in view still wait for theirs", () => CardsInView().Where(c => !c.Pictures.All(HasPicture)).All(c => c.Pictures.Where(p => !HasPicture(p)).All(p => p.IsLoading)));
            AddAssert("some do", () => CardsInView().Count(c => !c.Pictures.All(HasPicture)), () => Is.GreaterThan(0));

            AddStep("let the load threads go", ReleaseLoadThreads);
            AddUntilStep("every card in view gets its picture", () => CardsInView().All(c => c.Pictures.All(HasPicture)));
            AddAssert("a dropped one never loaded out of view", () => Watching!.PictureOutOfViewAfterDrop, () => Is.Empty);
        }

        #region Watching the cards on their way out

        protected Watch? Watching { get; set; }

        /// <summary>
        /// What became of the pictures of the cards on their way out, checked every frame. A card on its way out sees to its pictures in its
        /// own update, from where the carousel laid it out the frame before, so a picture is judged by where the check saw it then.
        /// </summary>
        protected class Watch
        {
            public int Dropped;
            public int LeftWithPicture;
            public readonly HashSet<PanelSetBackground> KeptOutOfView = new HashSet<PanelSetBackground>();
            public readonly HashSet<PanelSetBackground> DroppedInView = new HashSet<PanelSetBackground>();
            public readonly HashSet<PanelSetBackground> LeftInViewLoading = new HashSet<PanelSetBackground>();
            public readonly HashSet<PanelSetBackground> LostPicture = new HashSet<PanelSetBackground>();
            public readonly HashSet<PanelSetBackground> PictureOutOfViewAfterDrop = new HashSet<PanelSetBackground>();

            private readonly Dictionary<PanelSetBackground, (bool InView, bool Loading, bool Picture, int Queued)> last = new Dictionary<PanelSetBackground, (bool, bool, bool, int)>();
            private readonly HashSet<PanelSetBackground> dropped = new HashSet<PanelSetBackground>();
            private readonly HashSet<PanelSetBackground> withPicture = new HashSet<PanelSetBackground>();

            public void Check(BeatmapCarousel carousel)
            {
                var bounds = carousel.ScreenSpaceDrawQuad;
                var seen = new Dictionary<PanelSetBackground, (bool, bool, bool, int)>();

                foreach (var card in carousel.ChildrenOfType<HandCard>().Where(c => c.IsInUse))
                {
                    bool leaving = card.Item == null;

                    foreach (var picture in card.Pictures)
                    {
                        var now = (InView: bounds.Intersects(picture.ScreenSpaceDrawQuad), Loading: picture.IsLoading, Picture: HasPicture(picture), Queued: picture.LoadsQueued);
                        seen[picture] = now;

                        if (!leaving)
                            continue;

                        if (now.Picture && withPicture.Add(picture))
                            LeftWithPicture++;

                        if (!last.TryGetValue(picture, out var before))
                            continue;

                        if (before.Picture && !now.Picture)
                            LostPicture.Add(picture);

                        if (!before.Loading)
                        {
                            if (dropped.Contains(picture) && now.Picture && !before.InView)
                                PictureOutOfViewAfterDrop.Add(picture);

                            continue;
                        }

                        // It was loading the frame before (with no load thread free to have begun it), and its card is on its way out
                        // now, which it already was in its own update if it left in the carousel's this frame.
                        if (before.InView)
                        {
                            LeftInViewLoading.Add(picture);

                            // Dropped, or dropped and queued again behind every load queued since.
                            if ((!now.Loading && !now.Picture) || now.Queued != before.Queued)
                                DroppedInView.Add(picture);
                        }
                        else if (now.Loading)
                            KeptOutOfView.Add(picture);
                        else if (dropped.Add(picture))
                            Dropped++;
                    }
                }

                last.Clear();

                foreach (var (picture, state) in seen)
                    last[picture] = state;
            }
        }

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            // After the carousel has laid its cards out for this frame.
            if (Watching != null && songSelect.IsLoaded)
                Watching.Check(carousel);
        }

        #endregion

        #region Holding the load threads

        /// <summary>
        /// How many loads the framework runs at once (`CompositeDrawable.SCHEDULER_STANDARD`).
        /// </summary>
        private const int load_threads = 4;

        private readonly ManualResetEventSlim loadThreadsFree = new ManualResetEventSlim(true);

        private int holding;

        protected void HoldLoadThreads()
        {
            AddStep("hold the load threads", () =>
            {
                loadThreadsFree.Reset();

                for (int i = 0; i < load_threads; i++)
                    LoadComponentAsync(new LoadThreadHolder(loadThreadsFree, () => Interlocked.Increment(ref holding), () => Interlocked.Decrement(ref holding)));
            });

            AddUntilStep("all of them are held", () => holding, () => Is.EqualTo(load_threads));
        }

        protected void ReleaseLoadThreads() => loadThreadsFree.Set();

        private partial class LoadThreadHolder : Drawable
        {
            private readonly ManualResetEventSlim free;
            private readonly Action held;
            private readonly Action released;

            public LoadThreadHolder(ManualResetEventSlim free, Action held, Action released)
            {
                this.free = free;
                this.held = held;
                this.released = released;
            }

            [BackgroundDependencyLoader]
            private void load()
            {
                held();

                // Let go in the end all the same, should a test fail before it lets them go itself.
                free.Wait(TimeSpan.FromSeconds(30));
                released();
            }
        }

        #endregion

        protected void SelectSet(int index)
        {
            var beatmap = realm.Run(r => r.Find<BeatmapSetInfo>(ourSets[index])!.Beatmaps.First().Detach());
            Beatmap.Value = beatmaps.GetWorkingBeatmap(beatmap);
        }

        protected void WaitForStill()
        {
            Dictionary<HandCard, Vector2> last = new Dictionary<HandCard, Vector2>();

            AddUntilStep("the hand is still", () =>
            {
                var now = carousel.ChildrenOfType<HandCard>().Where(c => c.IsPresent && c.IsInUse).ToDictionary(c => c, c => c.ScreenSpaceDrawQuad.Centre);
                bool still = now.Count == last.Count && now.All(n => last.TryGetValue(n.Key, out var at) && Vector2.Distance(at, n.Value) < 0.01f);
                last = now;
                return still;
            });
        }

        protected HandCard[] LiveCards() => carousel.ChildrenOfType<HandCard>().Where(c => c.Item != null && c is not HandCardGroup).ToArray();

        protected HandCard[] CardsInView() => LiveCards().Where(c => carousel.ScreenSpaceDrawQuad.Intersects(c.ScreenSpaceDrawQuad)).ToArray();

        protected HandCardDifficulty[] Spread() => carousel.ChildrenOfType<HandCardDifficulty>().Where(c => c.Item != null).ToArray();

        protected HandCardMapset? StackOf(int index) => carousel.ChildrenOfType<HandCardMapset>()
                                                             .FirstOrDefault(c => c.Item?.Model is GroupedBeatmapSet set && set.BeatmapSet.ID == ourSets[index]);

        protected static bool HasPicture(PanelSetBackground background) => background.ChildrenOfType<PanelSetBackground.PanelBeatmapBackground>().Any(s => s.Texture != null);
    }
}

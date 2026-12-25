// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.IO.Stores;
using osu.Framework.Testing;
using osuTK;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Tests.Visual;
using CardPlayButton = typebeat.Game.Beatmaps.Drawables.Cards.Buttons.PlayButton;
using PagePlayButton = typebeat.Game.Overlays.BeatmapSet.Buttons.PlayButton;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A song's preview that could not be loaded is asked for again by the next press of its play button.
    /// </summary>
    [HeadlessTest]
    public partial class TestScenePreviewRetry : OsuTestScene
    {
        private TestPreviewTrackManager previews = null!;

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
        {
            var dependencies = new DependencyContainer(base.CreateChildDependencies(parent));
            dependencies.CacheAs<PreviewTrackManager>(previews = new TestPreviewTrackManager());
            return dependencies;
        }

        [BackgroundDependencyLoader]
        private void load() => Add(previews);

        [Test]
        public void TestCard() => pressTwice(() =>
        {
            var button = new CardPlayButton(new APIBeatmapSet { OnlineID = 1 }) { Size = new Vector2(50) };
            return (button, button.Playing);
        });

        [Test]
        public void TestMapPage() => pressTwice(() =>
        {
            var button = new PagePlayButton(new APIBeatmapSet { OnlineID = 1 }) { Size = new Vector2(50) };
            return (button, button.Playing);
        });

        /// <summary>A player who cannot reach the website's own host is moved to another one, which has the previews too.</summary>
        [Test]
        public void TestPreviewsFollowTheHost()
        {
            var store = new RecordingStore();
            var endpoints = new EndpointConfiguration { APIUrl = "https://first.invalid", WebsiteUrl = "https://first.invalid" };

            AddStep("load a preview after the move", () =>
            {
                endpoints.APIUrl = "https://second.invalid";
                LoadComponentAsync(new PreviewTrackManager.TrackManagerPreviewTrack(new APIBeatmapSet { OnlineID = 7 }, audio.GetTrackStore(store), endpoints), Add);
            });
            AddUntilStep("asked of the new host", () => store.Asked, () => Is.EqualTo("https://second.invalid/previews/7.mp3"));
        }

        [Resolved]
        private AudioManager audio { get; set; } = null!;

        private class RecordingStore : IResourceStore<byte[]>
        {
            public string? Asked { get; private set; }

            public byte[] Get(string name) => null!;
            public Task<byte[]> GetAsync(string name, CancellationToken cancellationToken = default) => Task.FromResult<byte[]>(null!);

            public Stream GetStream(string name)
            {
                Asked ??= name;
                return null!;
            }

            public IEnumerable<string> GetAvailableResources() => Array.Empty<string>();

            public void Dispose()
            {
            }
        }

        private void pressTwice(Func<(Drawable, IBindable<bool>)> create)
        {
            Drawable button = null!;
            IBindable<bool> playing = null!;

            AddStep("show a play button", () =>
            {
                previews.Reset();
                (button, playing) = create();
                Add(button);
            });

            AddStep("press while the site is away", () =>
            {
                previews.Away = true;
                button.TriggerClick();
            });
            AddUntilStep("asked, and back to play", () => previews.Requests == 1 && !playing.Value);

            AddStep("press again once it is back", () =>
            {
                previews.Away = false;
                button.TriggerClick();
            });
            AddUntilStep("the preview plays", () => previews.IsPlayingPreview.Value && playing.Value);
            AddAssert("asked again", () => previews.Requests, () => Is.EqualTo(2));

            AddStep("stop", () => button.TriggerClick());
            AddUntilStep("stopped", () => !previews.IsPlayingPreview.Value && !playing.Value);
            AddStep("press once more", () => button.TriggerClick());
            AddUntilStep("the preview plays", () => previews.IsPlayingPreview.Value && playing.Value);
            AddAssert("a loaded preview is kept", () => previews.Requests, () => Is.EqualTo(2));

            AddStep("stop", () => button.TriggerClick());
            AddUntilStep("stopped", () => !previews.IsPlayingPreview.Value);
            AddStep("remove the button", () => Remove(button, true));
        }

        private partial class TestPreviewTrackManager : PreviewTrackManager
        {
            public bool Away;
            public int Requests;

            public void Reset() => Requests = 0;

            public TestPreviewTrackManager()
                : base(new AudioAdjustments())
            {
            }

            protected override TrackManagerPreviewTrack CreatePreviewTrack(IBeatmapSetInfo beatmapSetInfo, ITrackStore trackStore) => new TestPreviewTrack(this, beatmapSetInfo, trackStore);

            private partial class TestPreviewTrack : TrackManagerPreviewTrack
            {
                private readonly TestPreviewTrackManager manager;
                private readonly ITrackStore trackStore;

                public TestPreviewTrack(TestPreviewTrackManager manager, IBeatmapSetInfo beatmapSetInfo, ITrackStore trackStore)
                    : base(beatmapSetInfo, trackStore, new EndpointConfiguration())
                {
                    this.manager = manager;
                    this.trackStore = trackStore;
                }

                protected override Track GetTrack()
                {
                    manager.Requests++;
                    return manager.Away ? null! : trackStore.GetVirtual(100000);
                }
            }
        }
    }
}

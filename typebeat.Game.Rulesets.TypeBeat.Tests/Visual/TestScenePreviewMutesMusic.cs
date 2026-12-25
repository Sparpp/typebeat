// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.Extensions;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Models;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Playing a song's preview (the beatmap listing's play buttons) silences the music playing underneath, whatever
    /// volume that music's map asks for (see <see cref="BeatmapMetadata.AudioGain"/>).
    /// </summary>
    [HeadlessTest]
    public partial class TestScenePreviewMutesMusic : OsuTestScene
    {
        private BeatmapManager beatmaps = null!;
        private TestPreviewTrackManager previews = null!;
        private PreviewTrack preview = null!;
        private Track music = null!;

        protected override bool UseFreshStoragePerRun => true;

        [BackgroundDependencyLoader]
        private void load(GameHost host, AudioManager audio)
        {
            beatmaps = new BeatmapManager(LocalStorage, Realm, API, audio, Resources, host, Beatmap.Default);
            Add(previews = new TestPreviewTrackManager(beatmaps.BeatmapTrackStore));
        }

        [TestCase(BeatmapMetadata.DEFAULT_AUDIO_GAIN)]
        [TestCase(0.5)]
        public void TestPreviewSilencesTheMusicUntilItStops(double gain)
        {
            AddStep("play a map's music", () =>
            {
                music = beatmaps.GetWorkingBeatmap(addMap(gain)).LoadTrack();
                music.Start();
            });
            AddUntilStep("heard", () => music.AggregateVolume.Value > 0);

            AddStep("play another song's preview", () =>
                LoadComponentAsync(preview = previews.Get(new APIBeatmapSet { OnlineID = 1 }), loaded =>
                {
                    Add(loaded);
                    loaded.Start();
                }));
            AddUntilStep("preview playing", () => previews.IsPlayingPreview.Value);
            AddUntilStep("the music is silent", () => music.AggregateVolume.Value, () => Is.Zero);

            AddStep("stop the preview", () => preview.Stop());
            AddUntilStep("the music is back", () => music.AggregateVolume.Value > 0);
            AddStep("stop the music", () => music.Dispose());
        }

        /// <summary>A map in the database whose audio is a second of silence, at <paramref name="gain"/>.</summary>
        private BeatmapInfo addMap(double gain)
        {
            var info = new BeatmapInfo(metadata: new BeatmapMetadata { AudioFile = "audio.wav", AudioGain = gain }) { DifficultyName = "Test" };
            var set = new BeatmapSetInfo(new[] { info });
            info.BeatmapSet = set;

            Realm.Write(r =>
            {
                info.Ruleset = r.Find<RulesetInfo>(info.Ruleset.ShortName) ?? info.Ruleset;
                set.Files.Add(new RealmNamedFileUsage(new RealmFileStore(Realm, LocalStorage).Add(new MemoryStream(silence()), r), "audio.wav"));
                r.Add(set);
            });

            return Realm.Run(r => r.Find<BeatmapInfo>(info.ID)!.Detach());
        }

        private static byte[] silence()
        {
            const int bytes = 44100 * 2;

            using var wav = new MemoryStream();
            using var writer = new BinaryWriter(wav);

            writer.Write("RIFF".ToCharArray());
            writer.Write(36 + bytes);
            writer.Write("WAVEfmt ".ToCharArray());
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(44100);
            writer.Write(44100 * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data".ToCharArray());
            writer.Write(bytes);
            writer.Write(new byte[bytes]);
            writer.Flush();

            return wav.ToArray();
        }

        private partial class TestPreviewTrackManager : PreviewTrackManager
        {
            public TestPreviewTrackManager(IAdjustableAudioComponent mainTrackAdjustments)
                : base(mainTrackAdjustments)
            {
            }

            protected override TrackManagerPreviewTrack CreatePreviewTrack(IBeatmapSetInfo beatmapSetInfo, ITrackStore trackStore) => new LocalPreviewTrack(beatmapSetInfo, trackStore);

            private partial class LocalPreviewTrack : TrackManagerPreviewTrack
            {
                private readonly ITrackStore trackStore;

                public LocalPreviewTrack(IBeatmapSetInfo beatmapSetInfo, ITrackStore trackStore)
                    : base(beatmapSetInfo, trackStore, new EndpointConfiguration())
                {
                    this.trackStore = trackStore;
                }

                protected override Track GetTrack() => trackStore.GetVirtual(100000);
            }
        }
    }
}

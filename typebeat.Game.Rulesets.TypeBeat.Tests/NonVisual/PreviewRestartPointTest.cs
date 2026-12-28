// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Audio.Track;
using osu.Framework.Graphics.Textures;
using typebeat.Game.Beatmaps;
using typebeat.Game.Overlays;
using typebeat.Game.Skinning;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// <see cref="WorkingBeatmap.PrepareTrackForPreview"/> on a track that has not loaded yet, which is
    /// every committed song change in song select: it must not wait for the audio thread, and the
    /// restart point must still come out as the preview rule says once the track knows its length.
    ///
    /// <para>The track here completes its queued seek when the test says it has loaded, inline, the way
    /// the audio thread completes a queued action, so every step is deterministic.</para>
    /// </summary>
    [TestFixture]
    public class PreviewRestartPointTest
    {
        private const double length = 240_000;
        private const double offset = -MusicController.DELAY_BEFORE_FADE;

        [Test]
        public void AnUnloadedTrackIsNeverSeekedSynchronously()
        {
            var track = new LoadingTrack();
            var working = new PreviewWorking(60_000, track);

            working.LoadTrack();
            working.PrepareTrackForPreview(true);

            Assert.Multiple(() =>
            {
                Assert.That(track.BlockingSeeks, Is.Zero, "a blocking seek waits out the whole track build on the audio thread");
                Assert.That(track.QueuedSeeks, Is.EqualTo(1), "one no-op seek queued behind the build instead");
                Assert.That(track.Looping, Is.True, "looping is applied straight away");
                Assert.That(track.RestartPoint, Is.EqualTo(60_000 + offset), "with the offset preview point as the provisional restart point");
            });

            track.Load(length);

            Assert.That(track.RestartPoint, Is.EqualTo(60_000 + offset), "and the same point once the length confirms it");
        }

        [TestCase(-1, TestName = "No preview point")]
        [TestCase(300_000, TestName = "A preview point past the end")]
        public void ThePreviewRuleIsAppliedOnceTheLengthIsKnown(int previewTime)
        {
            var track = new LoadingTrack();
            var working = new PreviewWorking(previewTime, track);

            working.LoadTrack();
            working.PrepareTrackForPreview(true);

            track.Load(length);

            Assert.That(track.RestartPoint, Is.EqualTo(0.4f * length + offset).Within(0.001), "40% of the song, which needs the length the track did not have when asked");
        }

        [Test]
        public void TheRuleIsTheSameWhetherTheTrackHadLoadedOrNot()
        {
            foreach (int previewTime in new[] { -1, 0, 10, 60_000, 239_990, 300_000 })
            {
                foreach (double? requested in new double?[] { null, -2600, 500 })
                {
                    var pending = new LoadingTrack();
                    var loaded = new LoadingTrack();
                    loaded.Load(length);

                    var late = new PreviewWorking(previewTime, pending);
                    var early = new PreviewWorking(previewTime, loaded);

                    late.LoadTrack();
                    early.LoadTrack();

                    late.PrepareTrackForPreview(false, requested);
                    early.PrepareTrackForPreview(false, requested);
                    pending.Load(length);

                    // The rule as it always read, before the track's length stopped being waited for.
                    double expected = previewTime;
                    if (expected < 0 || expected > length)
                        expected = 0.4f * length;
                    expected = Math.Clamp(expected + (requested ?? offset), 0, length);

                    Assert.That(loaded.RestartPoint, Is.EqualTo(expected), $"loaded: preview {previewTime}, offset {requested}");
                    Assert.That(pending.RestartPoint, Is.EqualTo(expected), $"unloaded: preview {previewTime}, offset {requested}");
                    Assert.That(loaded.QueuedSeeks + loaded.BlockingSeeks, Is.Zero, "a loaded track needs no seek at all");
                }
            }
        }

        [Test]
        public void ALaterCallOnTheSameUnloadedTrackIsTheOneThatStays()
        {
            var track = new LoadingTrack();
            var working = new PreviewWorking(60_000, track);

            working.LoadTrack();
            working.PrepareTrackForPreview(true, -2600);
            working.PrepareTrackForPreview(true, -500);

            Assert.That(track.QueuedSeeks, Is.EqualTo(1), "the second call chains onto the first seek rather than queueing another");

            track.Load(length);

            Assert.That(track.RestartPoint, Is.EqualTo(59_500));
        }

        [Test]
        public void ACallAfterTheTrackLoadedSupersedesOneStillWaiting()
        {
            // The track can be loaded before its queued seek runs (the build and the seek are two
            // actions in the audio thread's queue): the later call must not be undone by the earlier.
            var track = new LoadingTrack();
            var working = new PreviewWorking(60_000, track);

            working.LoadTrack();
            working.PrepareTrackForPreview(true, -2600);

            track.Loaded = true;
            track.Length = length;
            working.PrepareTrackForPreview(true, -500);

            track.CompleteSeek();

            Assert.That(track.RestartPoint, Is.EqualTo(59_500));
        }

        [Test]
        public void AReloadedTrackDropsWhatTheOldOneWasWaitingFor()
        {
            var first = new LoadingTrack();
            var second = new LoadingTrack();
            var working = new PreviewWorking(60_000, first, second);

            working.LoadTrack();
            working.PrepareTrackForPreview(true);

            working.LoadTrack();
            first.RestartPoint = 1234;
            first.Load(length);

            Assert.That(first.RestartPoint, Is.EqualTo(1234), "the superseded track's late seek no longer applies anything");

            working.PrepareTrackForPreview(true);
            second.Load(length);

            Assert.That(second.RestartPoint, Is.EqualTo(60_000 + offset));
        }

        /// <summary>
        /// A track that loads when the test says so, completing its one queued seek inline as it does,
        /// as the audio thread runs a queued seek right after the build that loads the track.
        /// </summary>
        private class LoadingTrack : Track
        {
            private readonly TaskCompletionSource<bool> seek = new TaskCompletionSource<bool>();

            public bool Loaded;
            public int BlockingSeeks;
            public int QueuedSeeks;

            public LoadingTrack()
                : base("loading")
            {
            }

            public override bool IsLoaded => Loaded;

            public void Load(double trackLength)
            {
                Length = trackLength;
                Loaded = true;
                CompleteSeek();
            }

            public void CompleteSeek() => seek.TrySetResult(true);

            public override bool Seek(double position)
            {
                BlockingSeeks++;
                return true;
            }

            public override Task<bool> SeekAsync(double position)
            {
                QueuedSeeks++;
                return seek.Task;
            }

            public override double CurrentTime => 0;

            public override bool IsRunning => false;

            public override Task StartAsync() => Task.CompletedTask;

            public override void Start()
            {
            }

            public override Task StopAsync() => Task.CompletedTask;

            public override void Stop()
            {
            }
        }

        private class PreviewWorking : WorkingBeatmap
        {
            private readonly Track[] tracks;
            private int loads;

            public PreviewWorking(int previewTime, params Track[] tracks)
                : base(new BeatmapInfo { Metadata = new BeatmapMetadata { PreviewTime = previewTime } }, null!)
            {
                this.tracks = tracks;
            }

            protected override Track GetBeatmapTrack() => tracks[loads++];

            protected override IBeatmap GetBeatmap() => new Beatmap();

            public override Texture GetBackground() => null!;

            protected internal override ISkin GetSkin() => null!;

            public override Stream GetStream(string storagePath) => null!;
        }
    }
}

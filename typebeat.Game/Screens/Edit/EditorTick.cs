// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using typebeat.Game.Configuration;

namespace typebeat.Game.Screens.Edit
{
    /// <summary>
    /// The click the editor marks the timing of the song with. It stands for a key of the play, so the hitsound volume applies to it
    /// and the effect volume does not.
    /// </summary>
    public partial class EditorTick : Component
    {
        private Bindable<double> hitsoundVolume = null!;
        private Sample? sample;

        /// <summary>The store the click is read from (test support).</summary>
        internal ISampleStore? SampleStore { get; private set; }

        [BackgroundDependencyLoader]
        private void load(AudioManager audio, OsuConfigManager config)
        {
            hitsoundVolume = config.GetBindable<double>(OsuSetting.HitsoundVolume);

            SampleStore = audio.GetSampleStore(applyGlobalAdjustments: false);
            SampleStore.PlaybackConcurrency = OsuGameBase.SAMPLE_CONCURRENCY;
            SampleStore.AddAdjustment(AdjustableProperty.Volume, hitsoundVolume);
            sample = SampleStore.Get(@"UI/metronome-tick");
        }

        public void Play(double volume = 1)
        {
            if (sample?.GetChannel() is not SampleChannel channel)
                return;

            channel.Volume.Value = volume;
            channel.Play();
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);
            SampleStore?.Dispose();
        }
    }
}

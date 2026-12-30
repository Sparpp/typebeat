// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.Tutorial
{
    /// <summary>
    /// Speaks what the tutorial says, one caption at a time.
    /// </summary>
    internal partial class TutorialVoice : Component
    {
        // Cut off at once, it would click.
        private const double fade_duration = 80;

        private readonly Dictionary<TutorialCaption, Sample> clips = new Dictionary<TutorialCaption, Sample>();

        private SampleChannel? channel;
        private BindableDouble volume = new BindableDouble(1);

        private bool held;

        // Whether there is more to say once it isn't held.
        private bool goesOn;

        /// <summary>
        /// Whether it waits, to go on from where it was after that.
        /// </summary>
        public bool Held
        {
            get => held;
            set
            {
                if (held == value)
                    return;

                held = value;

                if (channel == null)
                    return;

                if (held)
                {
                    goesOn = channel.Playing;
                    channel.Stop();
                }
                else if (goesOn)
                    channel.Play();
            }
        }

        /// <summary>
        /// Whether something is being said.
        /// </summary>
        public bool Speaking => channel?.Playing == true;

        [BackgroundDependencyLoader]
        private void load(AudioManager audio)
        {
            foreach (var caption in TutorialScript.Sections.SelectMany(s => s.Captions))
            {
                if (audio.Samples.Get($@"Tutorial/{caption.Voice}") is Sample clip)
                    clips[caption] = clip;
            }
        }

        /// <summary>
        /// How long a caption takes to say (ms). 0 if there is no clip of it.
        /// </summary>
        public double LengthOf(TutorialCaption caption) => clips.TryGetValue(caption, out var clip) ? clip.Length : 0;

        /// <summary>
        /// Says a caption, in place of what is being said.
        /// </summary>
        public void Say(TutorialCaption caption)
        {
            Silence();

            if (!clips.TryGetValue(caption, out var clip))
                return;

            channel = clip.GetChannel();
            // Or it would be gone once held.
            channel.ManualFree = true;
            channel.AddAdjustment(AdjustableProperty.Volume, volume = new BindableDouble(1));

            if (held)
                goesOn = true;
            else
                channel.Play();
        }

        /// <summary>
        /// Stops saying anything.
        /// </summary>
        public void Silence()
        {
            if (channel == null)
                return;

            var last = channel;
            channel = null;

            last.ManualFree = false;
            this.TransformBindableTo(volume, 0, fade_duration).OnComplete(_ => last.Stop());
        }

        protected override void Dispose(bool isDisposing)
        {
            channel?.Dispose();

            base.Dispose(isDisposing);
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Mixing;
using osu.Framework.Audio.Sample;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using typebeat.Game.Graphics.Sprites;
using osuTK.Graphics;

namespace typebeat.Game.Graphics.UserInterface
{
    /// <summary>
    /// For testing the new sounds, in development and Tactile builds only: a label that always shows the name of the last
    /// sound effect the game played, so each sound can be matched to what triggered it.
    /// </summary>
    /// <remarks>
    /// Every played sample channel sits in its mixer's active channel list until it is freed, whichever code path
    /// played it (a skin, a drawable sample, a direct <see cref="Sample.Play"/>). The framework keeps that list private,
    /// (as is the manager's mixer list), so both are read by reflection once per frame; the channel list is only copied,
    /// never enumerated, because the audio thread edits it.
    /// </remarks>
    public partial class LastSoundPlayedDisplay : CompositeDrawable
    {
        [Resolved]
        private AudioManager audio { get; set; } = null!;

        private readonly HashSet<SampleChannel> reported = new HashSet<SampleChannel>();
        private readonly List<SampleChannel> current = new List<SampleChannel>();
        private readonly Dictionary<Type, FieldInfo?> channelFields = new Dictionary<Type, FieldInfo?>();

        private OsuSpriteText text = null!;
        private int plays;

        /// <summary>The name of the last sample played, or null before any has played.</summary>
        public string? LastName { get; private set; }

        public LastSoundPlayedDisplay()
        {
            AutoSizeAxes = Axes.Both;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            InternalChild = new Container
            {
                AutoSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = 5,
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Color4.Black,
                        Alpha = 0.6f,
                    },
                    text = new OsuSpriteText
                    {
                        Margin = new MarginPadding { Horizontal = 8, Vertical = 4 },
                        Font = OsuFont.Default.With(fixedWidth: true, size: 14, weight: FontWeight.SemiBold),
                        Text = "Last sound: none yet",
                    },
                },
            };
        }

        protected override void Update()
        {
            base.Update();

            current.Clear();
            foreach (var mixer in mixers())
                collect(mixer);

            string? newest = null;

            foreach (var channel in current)
            {
                if (channel.Played && reported.Add(channel))
                {
                    plays++;
                    newest = channel.Name;
                }
            }

            // Forget channels that have been freed, so the set only ever holds what is still playing.
            reported.IntersectWith(current);

            if (newest != null)
            {
                LastName = newest;
                text.Text = $"Last sound #{plays}: {newest}";
            }
        }

        private static readonly FieldInfo? active_mixers = typeof(AudioManager).GetField("activeMixers", BindingFlags.Instance | BindingFlags.NonPublic);

        private IEnumerable<AudioMixer> mixers()
        {
            AudioMixer[] active;

            try
            {
                active = (active_mixers?.GetValue(audio) as IEnumerable<AudioMixer>)?.ToArray() ?? Array.Empty<AudioMixer>();
            }
            catch (InvalidOperationException)
            {
                active = Array.Empty<AudioMixer>();
            }

            return active.Append(audio.SampleMixer).Distinct();
        }

        private void collect(AudioMixer mixer)
        {
            var type = mixer.GetType();

            if (!channelFields.TryGetValue(type, out var field))
                channelFields[type] = field = type.GetField("activeChannels", BindingFlags.Instance | BindingFlags.NonPublic);

            if (field?.GetValue(mixer) is not IList list)
                return;

            object?[] copy = new object?[list.Count + 16];

            try
            {
                list.CopyTo(copy, 0);
            }
            catch (ArgumentException)
            {
                // The audio thread grew the list mid-copy; the next frame picks the channel up.
                return;
            }

            foreach (object? item in copy)
            {
                if (item is SampleChannel channel)
                    current.Add(channel);
            }
        }
    }
}

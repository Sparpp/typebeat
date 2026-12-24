// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Graphics.Audio;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Audio;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    /// <summary>
    /// KEYBOARD HITSOUNDS: a keyboard click once per syllable (on the key that types its first character)
    /// or on every character typed, as the "Keyboard hitsounds" setting chooses (off by default), and on
    /// every hold tick held through under either (<see cref="KeyboardHitsoundCues"/>), live and in replays.
    ///
    /// <para>Each key has its one sample (<see cref="SampleFor"/>), chosen by where the key sits on a
    /// keyboard: the letter rows a different click each, the number row the thinnest, punctuation the
    /// snappy accent, the space bar the deep thunk, Backspace the soft thud and Enter the soft tick.
    /// <c>key-invalid</c> is the one sample of the set no key uses.</para>
    ///
    /// <para>One gesture can be several keys at once (Ctrl+Backspace erases a word one Backspace at a
    /// time; an IME commit types several characters), so a sample already started within
    /// <see cref="REPEAT_GAP_MS"/> is not started again: it would only stack into one loud click.</para>
    ///
    /// <para>A replay seek is silent. Jumping ahead walks the frame-stable clock forward one sub-step at
    /// a time, often many per frame, and every key it crosses is replayed live, so they would all
    /// sound at once. Nothing plays while sample playback is disabled
    /// (<see cref="ISamplePlaybackDisabler"/>): the player sets it while the clock is catching up by
    /// more than a moment, while paused and during a skip, exactly when every other gameplay sample
    /// is held. NOT <see cref="typebeat.Game.Rulesets.UI.IFrameStableClock.CatchUpPending"/>: ordinary replay playback steps the
    /// clock onto each recorded key's own time, so that flag is set for nearly every replayed key.</para>
    ///
    /// <para>The clicks are the gameplay samples of this ruleset, so they are on the HITSOUND volume and
    /// not the effect volume. A ruleset's playfield sits in a gameplay audio mixer that carries the
    /// hitsound volume (<see cref="typebeat.Game.Rulesets.UI.DrawableRuleset{TObject}"/>), and a sample comes under it only
    /// when it is played from inside that mixer, so each click is a <see cref="DrawableSample"/> child of
    /// this component, from a store the effect volume is not applied to (it would count twice).</para>
    /// </summary>
    public partial class KeyboardHitsounds : CompositeDrawable
    {
        /// <summary>
        /// The shortest gap between two starts of the same sample, in real time: a song that Conductor has slowed down
        /// takes much longer for the same distance.
        /// </summary>
        public const double REPEAT_GAP_MS = 25;

        private const string top_row = "qwertyuiop";
        private const string home_row = "asdfghjkl";
        private const string bottom_row = "zxcvbnm";

        private readonly KeyboardHitsoundCues cues;
        private readonly Bindable<KeyboardHitsoundMode> mode = new Bindable<KeyboardHitsoundMode>();
        private readonly Dictionary<string, DrawableSample?> samples = new Dictionary<string, DrawableSample?>();
        private readonly Dictionary<string, double> lastStarted = new Dictionary<string, double>();
        private readonly Stopwatch realTime = Stopwatch.StartNew();

        /// <summary>The sample last started (test support).</summary>
        internal string? LastPlayed { get; private set; }

        /// <summary>How many samples this has started (test support).</summary>
        internal int PlayCount { get; private set; }

        /// <summary>The store the clicks are read from, which the effect volume is not applied to (test support).</summary>
        internal ISampleStore? SampleStore { get; private set; }

        [Resolved]
        private ISamplePlaybackDisabler? samplePlaybackDisabler { get; set; }

        public KeyboardHitsounds(TypingEngine engine)
        {
            cues = new KeyboardHitsoundCues(engine, KeyboardHitsoundMode.Off);
        }

        /// <summary>The sample a gameplay key plays, by where the key sits on a keyboard. Pure.</summary>
        public static string SampleFor(TypedKey key)
        {
            switch (key.Kind)
            {
                case TypedKeyKind.Backspace:
                    return "Keyboard/key-delete";

                case TypedKeyKind.Enter:
                    return "Keyboard/key-movement";
            }

            char c = char.ToLowerInvariant(key.Character);

            if (c == ' ')
                return "Keyboard/key-confirm";

            if (top_row.Contains(c))
                return "Keyboard/key-press-1";

            if (home_row.Contains(c))
                return "Keyboard/key-press-2";

            if (bottom_row.Contains(c))
                return "Keyboard/key-press-3";

            if (c >= '0' && c <= '9')
                return "Keyboard/key-press-4";

            // A letter off the QWERTY rows (a Polyglot key such as a hangul jamo) clicks like a plain
            // letter; everything else is punctuation or a symbol.
            return char.IsLetter(c) ? "Keyboard/key-press-1" : "Keyboard/key-caps";
        }

        [BackgroundDependencyLoader(true)]
        private void load(AudioManager? audio, TypeBeatRulesetConfigManager? config)
        {
            config?.BindWith(TypeBeatRulesetSetting.KeyboardHitsoundMode, mode);

            if (audio == null)
                return;

            SampleStore = audio.GetSampleStore(applyGlobalAdjustments: false);
            SampleStore.PlaybackConcurrency = OsuGameBase.SAMPLE_CONCURRENCY;

            foreach (string name in new[]
                     {
                         "Keyboard/key-press-1", "Keyboard/key-press-2", "Keyboard/key-press-3", "Keyboard/key-press-4",
                         "Keyboard/key-caps", "Keyboard/key-confirm", "Keyboard/key-delete", "Keyboard/key-movement",
                     })
            {
                var sample = SampleStore.Get(name);

                if (sample == null)
                {
                    samples[name] = null;
                    continue;
                }

                var drawable = new DrawableSample(sample);
                AddInternal(drawable);
                samples[name] = drawable;
            }
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            mode.BindValueChanged(m => cues.Mode = m.NewValue, true);
            cues.Cued += onCued;
        }

        private void onCued(string name)
        {
            if (samplePlaybackDisabler?.SamplePlaybackDisabled.Value == true)
                return;

            double now = realTime.Elapsed.TotalMilliseconds;

            if (lastStarted.TryGetValue(name, out double last) && now - last < REPEAT_GAP_MS)
                return;

            lastStarted[name] = now;
            LastPlayed = name;
            PlayCount++;

            if (samples.TryGetValue(name, out var sample))
                sample?.Play();
        }

        protected override void Dispose(bool isDisposing)
        {
            cues.Dispose();
            base.Dispose(isDisposing);
            SampleStore?.Dispose();
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Beatmaps;
using typebeat.Game.Replays;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Replays;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;

namespace typebeat.Game.Rulesets.TypeBeat.Scoring
{
    /// <summary>
    /// Turns a WALL-CLOCK stamped replay (the Puppeteer era, CONFIG frame bit 9, backlog 256) back
    /// into ordinary TRACK-TIME frames, by re-running the tape model the run was played on.
    /// Everything downstream of this, the headless scorer and the watch path alike, then sees a
    /// perfectly ordinary replay and needs no knowledge of the mod at all.
    ///
    /// <para><b>Why the axis had to change.</b> Every other replay in this ruleset stores lyric
    /// times, which works because the song's position is an input the player reacts to. Under
    /// Puppeteer it is the other way round: the song's position is a FUNCTION of the typing, so a
    /// keystroke's lyric time is an OUTPUT of the model. Storing only outputs makes a run
    /// unreproducible, because the tape it was played on cannot be recovered from them. So a
    /// Puppeteer run stores the input axis, WALL time, and the tape is recovered by re-running the
    /// model rather than by being recorded.</para>
    ///
    /// <para><b>THE ANCHOR, and why it is one number.</b> Re-derivation needs the position the tape
    /// STARTED at, and it has to come out of the .osr, the beatmap and the mods alone. It is carried
    /// in the one field a CONFIG frame already has and never uses for anything else: its own
    /// <see cref="ReplayFrame.Time"/>. Under bit 9 that time is the ANCHOR, the rounded track
    /// position the tape was started at, and every other frame in the run is stamped
    /// <c>anchor + model ticks</c> (see <see cref="TypeBeatModPuppeteer.WallStampMs"/>). One number
    /// is therefore doing both jobs, the origin of the wall axis and the starting position of the
    /// tape, which is exactly what makes the recorder and this transform provably agree: the
    /// recorder writes it, this reads it, and there is no second quantity to drift.</para>
    ///
    /// <para>Three properties fall out of that choice and are worth naming. The stored frames stay
    /// SORTED, because the anchor is the first frame's time and the tick count only ever grows, so
    /// the legacy encoder's integral deltas are non-negative after the first and no consumer's
    /// re-sort can move anything. The stored times stay INTEGRAL, because the anchor is rounded once
    /// and ticks are whole. And the transform is IDEMPOTENT, because the derived CONFIG frame
    /// carries bit 9 CLEAR: a derived stream describes itself as what it now is, ordinary track
    /// time.</para>
    ///
    /// <para><b>THE CANONICAL CO-SIMULATION.</b> This is a contract, not an implementation detail:
    /// it and the constants in the preset the run was played under (see
    /// <see cref="PuppeteerTuning.For"/>, selected here by
    /// <see cref="TypeBeatModPuppeteer.TuningFor"/> off the stored mod list) are what a stored run
    /// MEANS. One wall millisecond at a time, from the anchor, and in this order:</para>
    /// <list type="number">
    /// <item><c>engine.Update(P)</c>, the scratch engine advanced to the tape's current position.</item>
    /// <item><c>arm = TypeBeatModPuppeteer.ArmFor(engine, P)</c>, read at every single tick. The
    /// cadence is the model's own unit deliberately: any coarser sampling would be a second constant
    /// to remember and would make the answer depend on it.</item>
    /// <item><c>PuppeteerClock.Step</c>, exactly one canonical tick, advancing P.</item>
    /// <item>The wall cursor advances by one, and every frame stamped there is emitted at
    /// <c>Math.Round(P)</c> and applied to the scratch engine at that same time, through
    /// <see cref="ReplayEngineFeed.Apply"/>, which is the call sequence live play makes.</item>
    /// </list>
    ///
    /// <para>The derived times are MONOTONIC because the model's position is (the tape never
    /// rewinds, see <see cref="PuppeteerClock"/>), so the derived stream is a legal replay by
    /// construction rather than by a sort.</para>
    ///
    /// <para><b>The recorded limitation.</b> The live run judged its keystrokes at the GAMEPLAY
    /// CLOCK's time, while this judges them at the model's position P. The two are not the same
    /// number: the live clock lags the model by the bounded correction transient
    /// (<see cref="TypeBeatModPuppeteer.T_CORRECT_MS"/>), the audio hardware lags the clock by up to
    /// a playback buffer, and the live driver samples its arm once per display frame where this
    /// samples every millisecond. For GRADES that difference is invisible, because Puppeteer
    /// forgives timing outright (<see cref="TypeBeatModPuppeteer.WINDOW_SCALE"/>). It is NOT
    /// invisible at a line's SEAL, which is derived from the clock and not from the windows: a
    /// keystroke the live run landed a few milliseconds inside a seal deadline can re-derive a few
    /// milliseconds outside it, and then its cell takes a Miss the live run did not. So a Puppeteer
    /// replay reproduces its run's statistics exactly except for presses sitting on a seal boundary,
    /// where it may differ by a cell. That is a recorded limitation of the era and not a bug to be
    /// hunted: closing it would mean storing the clock as well as the wall axis, which is storing
    /// the output this design exists to avoid trusting.</para>
    /// </summary>
    public static class PuppeteerReplayTransform
    {
        /// <summary>
        /// Whether <paramref name="replay"/> is stored on the wall axis and needs deriving. Keyed on
        /// the BIT and never on the mod list: the frames are self-describing, which is the whole
        /// point of a CONFIG frame, and it means a stored run cannot be mis-read because its mod
        /// list was lost, trimmed or resolved to <c>UnknownMod</c>.
        /// </summary>
        public static bool IsWallClockStamped(Replay replay)
        {
            ArgumentNullException.ThrowIfNull(replay);

            foreach (var frame in replay.Frames)
            {
                if (frame is TypeBeatReplayFrame typeBeatFrame && typeBeatFrame.IsConfig)
                    return typeBeatFrame.WallClockFrames;
            }

            return false;
        }

        /// <summary>
        /// The replay every consumer should actually run: <paramref name="replay"/> itself when it
        /// is already on the track axis (which is every replay but a Puppeteer one, so the ordinary
        /// path allocates nothing and is bit-identical to not calling this at all), and a NEW replay
        /// of derived track-time frames when it is not.
        ///
        /// <para>A new object rather than a rewrite in place: the caller's replay may be the one
        /// attached to a stored score, and re-encoding that after a rewrite would write derived
        /// times under a bit that says they are wall stamps.</para>
        /// </summary>
        public static Replay Derived(IBeatmap playable, IReadOnlyList<Mod> mods, Replay replay)
        {
            ArgumentNullException.ThrowIfNull(replay);

            if (!IsWallClockStamped(replay))
                return replay;

            return new Replay
            {
                HasReceivedAllFrames = replay.HasReceivedAllFrames,
                Frames = Derive(playable, mods, replay).Cast<ReplayFrame>().ToList(),
            };
        }

        /// <summary>
        /// The most wall ticks one derivation runs: 24 hours of unpaused play, which no run reaches.
        /// The co-simulation costs one pass per tick up to the next frame's stamp, and the stamps come
        /// from a score file or from another player's stream. Unbounded, one frame stamped 2^31 ms out
        /// held it for the better part of an hour, and one stamped NaN held it for good. Frames past
        /// the bound are emitted where the tape stands at it, so every real stream derives as before.
        /// </summary>
        public const int MAX_WALL_TICKS = 24 * 60 * 60 * 1000;

        /// <summary>
        /// The co-simulation itself. Returns one derived frame per input frame, in order, so a
        /// caller's frame accounting (the scorer's <c>UnconsumedFrames</c>, for one) means the same
        /// thing on either side of it. <paramref name="maxWallTicks"/> is <see cref="MAX_WALL_TICKS"/>
        /// everywhere but in its test.
        /// </summary>
        public static IReadOnlyList<TypeBeatReplayFrame> Derive(IBeatmap playable, IReadOnlyList<Mod> mods, Replay replay, int maxWallTicks = MAX_WALL_TICKS)
        {
            ArgumentNullException.ThrowIfNull(playable);
            ArgumentNullException.ThrowIfNull(replay);

            mods ??= Array.Empty<Mod>();

            var frames = replay.Frames.OfType<TypeBeatReplayFrame>().ToList();

            var config = frames.FirstOrDefault(f => f.IsConfig);

            if (config == null || !config.WallClockFrames)
                return frames;

            var derived = new List<TypeBeatReplayFrame>(frames.Count);

            var derivation = new Derivation(playable, mods, derived.Add, maxWallTicks);
            derivation.Add(frames);

            return derived;
        }

        /// <summary>
        /// The replay a WATCHER runs for a wall-stamped one, still arriving or whole: a replay of
        /// derived track-time frames that grows as <paramref name="source"/> does, as far as
        /// <see cref="LiveDerivation.Pump"/> has been asked to take it.
        /// </summary>
        public static LiveDerivation DerivedLive(IBeatmap playable, IReadOnlyList<Mod> mods, Replay source) => new LiveDerivation(playable, mods, source);

        /// <summary>
        /// <see cref="Derive"/> for a stream that GROWS (a spectated play, backlog 521): the
        /// derived replay's frames are the ones <see cref="Derive"/> would give for whatever part of
        /// the source has arrived, and they are the same frames, bit for bit, because both run the
        /// one <see cref="Derivation"/>. The co-simulation is causal (a frame's derived time is
        /// fixed by the frames before it and the tape), so deriving a prefix and carrying on later
        /// is the same computation as deriving the whole stream at once.
        ///
        /// <para>The derived replay is held back exactly where the source is: it claims every frame
        /// only once the source does, and only after the last of them has been derived, so a
        /// watcher's clock waits on it the way it waits on any other incomplete replay. One pump runs
        /// at most <see cref="TICKS_PER_PUMP"/> ticks, as it is called on the update thread and the
        /// stamps are someone else's: a whole <see cref="MAX_WALL_TICKS"/> at once stops the game for
        /// half a minute.</para>
        ///
        /// <para>The source is read as APPEND ONLY. A wall-stamped stream is sorted by construction
        /// (the anchor is its first frame and the tick count only grows), so a spectator's
        /// time-ordered insert of it is an append.</para>
        /// </summary>
        public sealed class LiveDerivation
        {
            /// <summary>Half a minute of play: longer than nearly any pause between two keys, and some 20 ms of work.</summary>
            internal const int TICKS_PER_PUMP = 30_000;

            /// <summary>The derived replay. Its frame list is read, not cached, on every pump, since a
            /// replay input handler replaces it with a sorted copy when it is created.</summary>
            public Replay Replay { get; }

            /// <summary>The tape the frames were derived on, as far as they are.</summary>
            public RecordedTape Tape { get; } = new RecordedTape();

            private readonly Replay source;
            private readonly Derivation derivation;
            private int taken;

            internal LiveDerivation(IBeatmap playable, IReadOnlyList<Mod> mods, Replay source)
            {
                ArgumentNullException.ThrowIfNull(playable);
                ArgumentNullException.ThrowIfNull(source);

                this.source = source;
                Replay = new Replay { HasReceivedAllFrames = false };
                derivation = new Derivation(playable, mods ?? Array.Empty<Mod>(), f => Replay.Frames.Add(f), recorded: Tape);

                Pump();
            }

            /// <summary>Derive the source frames that have arrived, as far as one pump goes.</summary>
            public void Pump()
            {
                var frames = source.Frames;

                if (frames.Count > taken || !derivation.CaughtUp)
                {
                    derivation.Add(frames.Skip(taken).OfType<TypeBeatReplayFrame>(), TICKS_PER_PUMP);
                    taken = frames.Count;
                }

                Replay.HasReceivedAllFrames = source.HasReceivedAllFrames && derivation.CaughtUp;
            }
        }

        /// <summary>
        /// Where the tape of a derivation stood at every moment of the run, for whoever plays the run back
        /// (<see cref="WatchedTape"/>). It only ever moves forwards, so a position names a moment as well.
        /// </summary>
        public sealed class RecordedTape
        {
            /// <summary>One position is kept for this many ticks, and those between lie on the line from one to the next: 2 MB for an hour.</summary>
            private const int ticks_per_sample = 16;

            private readonly List<double> samples = new List<double>();
            private int ticks;

            /// <summary>The tape after the last tick derived.</summary>
            public PuppeteerState End { get; private set; }

            /// <summary>How much wall time the tape covers, from the anchor on.</summary>
            public double LengthMs => ticks * PuppeteerClock.TICK_MS;

            internal void Start(PuppeteerState state)
            {
                samples.Add(state.PositionMs);
                End = state;
            }

            internal void Tick(PuppeteerState state)
            {
                if (++ticks % ticks_per_sample == 0)
                    samples.Add(state.PositionMs);

                End = state;
            }

            /// <summary>The tape <paramref name="wallMs"/> into the run. Ahead of the run the song plays at its own speed.</summary>
            public PuppeteerState At(double wallMs)
            {
                if (wallMs >= LengthMs)
                    return End;

                if (wallMs < 0)
                    return PuppeteerState.AnchoredAt(samples[0] + wallMs);

                int sample = (int)(wallMs / ticks_per_sample);
                double velocity = velocityAfter(sample);

                return PuppeteerState.AnchoredAt(samples[sample] + velocity * (wallMs - sample * ticks_per_sample)) with { Velocity = velocity };
            }

            /// <summary>The moment the tape stood at <paramref name="positionMs"/>, or its end when it never came that far.</summary>
            public double WallAt(double positionMs)
            {
                if (ticks == 0 || positionMs >= End.PositionMs)
                    return LengthMs;

                if (positionMs <= samples[0])
                    return positionMs - samples[0];

                int found = samples.BinarySearch(positionMs);
                int sample = found >= 0 ? found : ~found - 1;

                return sample * ticks_per_sample + (positionMs - samples[sample]) / velocityAfter(sample);
            }

            private double velocityAfter(int sample) => sample + 1 < samples.Count
                ? (samples[sample + 1] - samples[sample]) / ticks_per_sample
                : (End.PositionMs - samples[sample]) / (ticks - sample * ticks_per_sample);
        }

        /// <summary>
        /// The co-simulation as a state machine that can stop at the end of the frames it has and
        /// carry on when more are added. Every derivation, whole or live, is one of these, so the two
        /// cannot differ.
        /// </summary>
        private sealed class Derivation
        {
            private readonly TypingEngine engine;
            private readonly PuppeteerTuning tuning;
            private readonly Action<TypeBeatReplayFrame> sink;
            private readonly List<TypeBeatReplayFrame> frames = new List<TypeBeatReplayFrame>();

            private readonly int maxWallTicks;
            private readonly RecordedTape? recorded;

            private PuppeteerState tape;
            private double wall;
            private int ticks;

            /// <summary>The index of the first frame not yet emitted, or -1 before the CONFIG frame.</summary>
            private int next = -1;

            /// <summary>Whether every frame it was given is emitted (or none can be, with no CONFIG frame).</summary>
            public bool CaughtUp => next < 0 || next == frames.Count;

            public Derivation(IBeatmap playable, IReadOnlyList<Mod> mods, Action<TypeBeatReplayFrame> sink, int maxWallTicks = MAX_WALL_TICKS, RecordedTape? recorded = null)
            {
                this.sink = sink;
                this.maxWallTicks = maxWallTicks;
                this.recorded = recorded;

                var lineObjects = playable.HitObjects.OfType<TypeBeatHitObject>().OrderBy(h => h.LineIndex).ToList();

                // Normalize exactly as the scorer and the drawable ruleset do, so engine position ==
                // LineIndex. The scratch engine is built by the SCORER's own builder rather than by a
                // copy of it: the engine this reads arms off and the engine that judges the derived
                // frames have to be the same engine, or the tape would be re-derived against a line
                // lifecycle the run was never judged on.
                for (int i = 0; i < lineObjects.Count; i++)
                    lineObjects[i].LineIndex = i;

                engine = TypeBeatReplayScorer.CreateEngine(playable, lineObjects, mods, RateWindowRule.ScaledByRate);

                // THE MODE (backlog 258). The model's tuning is a function of the mod's "Adjust pitch"
                // toggle, so the preset has to come out of the stored mod list rather than being
                // assumed: re-deriving a frequency-mode run under the tempo preset (or the other way
                // round) puts the watcher on a tape the player never heard, which is the same class of
                // failure as moving a model constant. The toggle rides into a stored score with the mod
                // settings payload, so it is there to be read.
                tuning = TypeBeatModPuppeteer.TuningFor(mods);
            }

            /// <summary>Take <paramref name="more"/> frames and derive as far as they, or that many ticks, go.</summary>
            public void Add(IEnumerable<TypeBeatReplayFrame> more, int maxTicks = int.MaxValue)
            {
                frames.AddRange(more);

                if (next < 0)
                {
                    var config = frames.FirstOrDefault(f => f.IsConfig);

                    // Nothing can be derived before the anchor is known.
                    if (config == null)
                        return;

                    // A recorder's anchor is a track time. One that is not a number would make every derived time one.
                    double anchor = double.IsFinite(config.AnchorMs) ? config.AnchorMs : 0;
                    tape = PuppeteerState.AnchoredAt(anchor);
                    recorded?.Start(tape);

                    int configIndex = frames.IndexOf(config);

                    // A recorder emits the CONFIG frame first and nothing before it. Were a stream
                    // ever to carry something ahead of its header, it is emitted at the anchor rather
                    // than dropped, so the derived stream still holds exactly one frame per stored
                    // frame and a caller's frame accounting means the same thing on both sides.
                    for (int i = 0; i < configIndex; i++)
                        emit(frames[i], anchor);

                    // The CONFIG frame keeps the anchor as its time, which is what it already held,
                    // and drops bit 9: the stream is track time now. Its era flags reach the scratch
                    // engine before a single arm is read, exactly as playback applies them before a
                    // single keystroke is judged.
                    emit(config, anchor);

                    next = configIndex + 1;
                    wall = anchor;
                }

                // Anything stamped at the wall position the tape stands on lands before the next
                // tick: on the first pass that is the anchor itself, and on a later one it is a frame
                // that arrived stamped at the tick an earlier pass stopped on, which an uninterrupted
                // derivation would have emitted at that same tick and position.
                emitDue(tape.PositionMs);

                for (; next < frames.Count && maxTicks > 0; maxTicks--)
                {
                    engine.Update(tape.PositionMs);
                    tape = PuppeteerClock.Step(tape, TypeBeatModPuppeteer.ArmFor(engine, tape.PositionMs), tuning);

                    recorded?.Tick(tape);

                    wall += PuppeteerClock.TICK_MS;
                    ticks++;

                    emitDue(tape.PositionMs);
                }
            }

            /// <summary>
            /// Emit every frame stamped at or before the current wall position at the tape's current
            /// position, feeding each to the scratch engine so the arms that follow see the caret the
            /// keystroke moved.
            /// </summary>
            private void emitDue(double position)
            {
                // "Not after the wall" rather than "at or before it": the same for every number, and a
                // stamp of NaN is due at once instead of never. Past the bound, everything is due.
                while (next < frames.Count && (ticks >= maxWallTicks || !(frames[next].Time > wall)))
                {
                    emit(frames[next], Math.Round(position));
                    next++;
                }
            }

            /// <summary>
            /// One derived frame: the stored frame at a track time, with bit 9 cleared (the derived
            /// stream is ordinary track time and must describe itself as such, which is also what
            /// makes this transform idempotent), fed to the scratch engine through the same
            /// <see cref="ReplayEngineFeed.Apply"/> live play and the scorer use.
            /// </summary>
            private void emit(TypeBeatReplayFrame source, double time)
            {
                var frame = Clone(source, time);

                frame.WallClockFrames = false;

                sink(frame);
                ReplayEngineFeed.Apply(engine, frame);
            }
        }

        /// <summary>The stored frame at a new time, every era field, header value and key number carried across.</summary>
        internal static TypeBeatReplayFrame Clone(TypeBeatReplayFrame source, double time)
        {
            var frame = new TypeBeatReplayFrame(time, source.Character) { KeyNumber = source.KeyNumber, JapaneseAlignmentEra = source.JapaneseAlignmentEra, DanmuValue = source.DanmuValue };
            ReplayEraBits.Copy(source, frame);
            return frame;
        }
    }
}

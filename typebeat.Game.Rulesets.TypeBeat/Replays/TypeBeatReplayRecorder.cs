// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using typebeat.Game.Rulesets.Replays;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.UI;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play.Danmu;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Replays
{
    /// <summary>
    /// Records typing input into the target score's replay. Unlike positional rulesets there is no
    /// periodic sampling: the playfield's key handler pushes one event per EFFECTIVE engine call
    /// (accepted char, rejected-wrong char, or backspace that erased something) via
    /// <see cref="RecordInput"/>, and each becomes exactly one <see cref="TypeBeatReplayFrame"/>.
    /// The base class's periodic <c>RecordFrame(false)</c> ticks and the judgement-driven
    /// <c>RecordFrame(true)</c> calls find no pending event and record nothing.
    ///
    /// The first recorded event is preceded by a CONFIG frame capturing the engine's
    /// judgement-relevant settings (allow-wrong-input, space-skips-word, syllable-span timing,
    /// wrong-input-on-word-gaps, strict spaces, char-timed stretch, flexible lines, the rush
    /// bound and first-char timing), so playback
    /// can reproduce judgement regardless of
    /// the watching machine's local config, and regardless of which JUDGEMENT ERA the client watching
    /// it ships. Since backlog 347 a second header, the EXTENDED CONFIG frame, follows it at the same
    /// time with the second flags word (the rush cap's accuracy era and the second input era).
    ///
    /// <para>The key handler also records the KEYBOARD itself through <see cref="RecordKey"/>: a
    /// frame for each key going down and coming up (see <see cref="TypeBeatReplayFrame.KEY_DOWN"/>),
    /// so a replay holds the run's whole input. Such a frame is no engine call and playback ignores
    /// it, but it is a recorded event all the same, so the first one of a run opens it with the
    /// header frames just as a first typed character does.</para>
    ///
    /// <para><b>THE FRAME AXIS (backlog 256).</b> Ordinarily a frame's time is the lyric time the
    /// engine was fed at, and that is the whole of it. Under the PUPPETEER mod the song's position
    /// is a function of the typing, so a lyric time is an output of the tape model rather than an
    /// input to it, and a run stored that way could not reproduce the tape it was played on. Such a
    /// run is stamped on the mod's own WALL axis instead
    /// (<see cref="Mods.TypeBeatModPuppeteer.WallStampMs"/>) and says so in CONFIG frame bit 9;
    /// <c>PuppeteerReplayTransform</c> turns it back into track time by re-running the model.</para>
    ///
    /// <para>The axis must be the mod's OWN, not a second stopwatch that merely started at a similar
    /// time: the transform runs one canonical model tick per unit of it, so anything but the live
    /// model's own tick count re-derives a shifted tape. The mod instance is therefore handed in
    /// (<see cref="UI.DrawableTypeBeatRuleset"/> creates both this and the mods and is the one place
    /// that holds the list), rather than being looked up or approximated here.</para>
    ///
    /// <para>The decision is made ONCE, at the CONFIG frame, and the whole run follows it. A mixed
    /// stream would be unreadable, and the alternative (deciding per frame) could produce one if the
    /// tape were somehow not yet anchored. Without the mod, or before the tape is anchored, this
    /// records exactly what it always did: lyric times, bit 9 clear.</para>
    ///
    /// <para><b>THE STREAM TICK (backlog 521).</b> A spectated play's watcher can only play up to
    /// the newest frame it has been sent, and this records a frame for nothing but a keystroke, so
    /// while the player is not typing the recorder also STREAMS a
    /// <see cref="TypeBeatReplayFrame.STREAM_TICK"/> frame (never into the replay) whenever
    /// <see cref="STREAM_TICK_INTERVAL_MS"/> has passed since the newest streamed frame. A tick is
    /// stamped <see cref="STREAM_TICK_LAG_MS"/> behind the play, on the run's own axis, so a press that
    /// is recorded a little after its key time (at most the pairing grace) is never stamped earlier than
    /// a tick a watcher may already have played past. Ticks only follow the CONFIG frame: a stream
    /// opens with its header or a watcher cannot judge it.</para>
    ///
    /// <para><b>BEFORE THE FIRST KEY</b> the header is streamed as well (never into the replay, whose own still
    /// comes with the first key), so that ticks carry a watcher through the intro. The first key's header follows it
    /// in the stream and selects the same rules again. Not under the Puppeteer mod: there the header's time is the
    /// anchor of the whole run.</para>
    /// </summary>
    public partial class TypeBeatReplayRecorder : ReplayRecorder<TypeBeatAction>
    {
        private readonly TypingEngine engine;

        /// <summary>The Puppeteer mod in this run's stack, or null (which is every ordinary play).</summary>
        private readonly TypeBeatModPuppeteer? puppeteer;

        private TypeBeatReplayFrame? pendingFrame;
        private bool configEmitted;

        /// <summary>How long the stream may go without a frame before a tick is streamed.</summary>
        public const double STREAM_TICK_INTERVAL_MS = 250;

        /// <summary>
        /// How far behind the play a tick is stamped: five times the key handler's pairing grace (the
        /// most a press is recorded after its key time), with room for a rate mod.
        /// </summary>
        public const double STREAM_TICK_LAG_MS = 250;

        /// <summary>Whether the session being streamed was opened with a header ahead of the run's own.</summary>
        private bool streamOpened;

        /// <summary>The time of the newest frame recorded or streamed, on the run's axis.</summary>
        private double newestStreamedTime = double.NegativeInfinity;

        /// <summary>
        /// Whether this run is being stamped on the wall axis. Decided once, at the CONFIG frame,
        /// and then fixed for the whole run.
        /// </summary>
        private bool wallStamped;

        public TypeBeatReplayRecorder(Score score, TypingEngine engine, TypeBeatModPuppeteer? puppeteer = null)
            : base(score)
        {
            this.engine = engine;
            this.puppeteer = puppeteer;
        }

        /// <summary>
        /// Record one typing event. <paramref name="character"/> is the exact char fed to the engine
        /// (or <see cref="TypeBeatReplayFrame.BACKSPACE"/>); <paramref name="time"/> is the exact
        /// (already integral) engine time it was fed at. <paramref name="wallStamp"/> is the Puppeteer
        /// wall stamp of that same instant when the input is recorded later than it (a press judged
        /// at its key time once its text commit arrived, see <see cref="Gameplay.TypingEngine.KeyTimeJudgement"/>);
        /// null for the mod's current stamp.
        /// </summary>
        public void RecordInput(char character, double time, double? wallStamp = null)
        {
            emitHeaderAt(time);
            emit(new TypeBeatReplayFrame(stampOf(time, wallStamp), character));
        }

        /// <summary>
        /// Record one key frame (see <see cref="TypeBeatReplayFrame.KEY_DOWN"/>): a key went down
        /// when <paramref name="down"/>, came up otherwise. <paramref name="time"/> and
        /// <paramref name="wallStamp"/> are the lyric time and the Puppeteer wall stamp of the moment it
        /// did, read off exactly what a typed character's are, so it lands on the run's axis like
        /// one. The first key frame of a run opens it with the header frames, as a first typed
        /// character does.
        /// </summary>
        public void RecordKey(bool down, int keyNumber, double time, double? wallStamp = null)
        {
            emitHeaderAt(time);
            emit(TypeBeatReplayFrame.CreateKeyFrame(stampOf(time, wallStamp), down, keyNumber));
        }

        /// <summary>
        /// Record one frame of the danmu box (see <see cref="TypeBeatReplayFrame.DANMU_OPEN"/>), at the lyric time
        /// <paramref name="time"/> and the Puppeteer wall stamp <paramref name="wallStamp"/> of the moment the box changed,
        /// so it lands on the run's axis like a key frame. The first one of a run opens it with the header frames.
        /// </summary>
        public void RecordDanmu(DanmuFrameKind kind, int value, double time, double? wallStamp = null)
        {
            emitHeaderAt(time);
            emit(TypeBeatReplayFrame.CreateDanmuFrame(stampOf(time, wallStamp), kind, value));
        }

        /// <summary>
        /// Whether this run's frames are, or once its header is written will be, stamped on the
        /// Puppeteer wall axis, so a caller ordering frames compares them on the axis they are
        /// written on.
        /// </summary>
        public bool StampsOnWallAxis => configEmitted ? wallStamped : WallStamps(puppeteer);

        private double stampOf(double time, double? wallStamp) => wallStamped && wallStamp is double stamp ? stamp : StampFor(puppeteer, wallStamped, time);

        /// <summary>Writes the header frames ahead of a run's first frame, which is at <paramref name="time"/>.</summary>
        private void emitHeaderAt(double time)
        {
            if (configEmitted)
                return;

            configEmitted = true;

            // The axis decision, made once. The CONFIG frame's own time is the ANCHOR under
            // bit 9: the track position the tape started at, which is also the origin every
            // other frame's stamp is measured from. One number, two jobs, and it is the whole of
            // what the transform needs to re-derive the run.
            wallStamped = WallStamps(puppeteer);

            double configTime = wallStamped ? AnchorTimeFor(puppeteer!.AnchorMs!.Value) : HeaderTimeFor(time);

            foreach (var frame in headerAt(configTime))
                emit(frame);
        }

        private IEnumerable<TypeBeatReplayFrame> headerAt(double time)
        {
            var (config, extended, third) = HeaderFramesFor(engine, time, wallStamped);

            yield return config;
            yield return extended;
            yield return third;

            if (engine.UsesJapaneseRomaji)
                yield return TypeBeatReplayFrame.CreateJapaneseAlignmentFrame(time);
        }

        /// <summary>
        /// Opens the stream ahead of the first key, from the moment the song runs. One that begins again after a lost
        /// connection is opened again: with nothing typed yet, a watcher can still judge all of it.
        /// </summary>
        /// <returns>Whether it is open.</returns>
        private bool openStream()
        {
            if (!IsStreaming || puppeteer != null)
                return streamOpened = false;

            // The clock may still be on its way back to the start of the play.
            if (streamOpened || Time.Elapsed <= 0)
                return streamOpened;

            double time = HeaderTimeFor(Math.Floor(Time.Current));

            foreach (var frame in headerAt(time))
                SendToSpectators(frame);

            newestStreamedTime = time;
            return streamOpened = true;
        }

        /// <summary>
        /// The header frames a run opens with, read off <paramref name="engine"/> through
        /// <see cref="ReplayEraBits"/>: the CONFIG
        /// frame, and the SECOND (backlog 347) and THIRD flags words straight after it at the same time, which
        /// is the order <see cref="ReplayEngineFeed.Apply"/> relies on (the CONFIG frame clears those
        /// flags, the later ones set them). Static for the same reason <see cref="WallStamps"/>
        /// is: a recorder cannot be stood up headlessly, and this is what a test feeds a second
        /// engine to prove it ends up judging like the first.
        /// </summary>
        public static (TypeBeatReplayFrame Config, TypeBeatReplayFrame Extended, TypeBeatReplayFrame Third) HeaderFramesFor(TypingEngine engine, double time, bool wallClockFrames)
        {
            var config = new TypeBeatReplayFrame(time, TypeBeatReplayFrame.CONFIG);
            ReplayEraBits.Record(engine, config, EraWord.Config);

            // The one bit that is not an engine flag: the axis decision, made by the caller.
            config.WallClockFrames = wallClockFrames;

            var extended = new TypeBeatReplayFrame(time, TypeBeatReplayFrame.CONFIG_EXTENDED);
            ReplayEraBits.Record(engine, extended, EraWord.ConfigExtended);

            var third = new TypeBeatReplayFrame(time, TypeBeatReplayFrame.CONFIG_THIRD);
            ReplayEraBits.Record(engine, third, EraWord.ConfigThird);

            return (config, extended, third);
        }

        /// <summary>
        /// Whether a run is stamped on the wall axis: only when the Puppeteer mod is in the stack AND
        /// its tape has been anchored, which the first gameplay frame does. Before that there is no
        /// axis to stamp on, so the run records the way every other run does and the era bit stays
        /// clear. That is a safe degradation rather than a compromise: it needs a keystroke to arrive
        /// before the first frame of the play, and the answer it gives is an ordinary, correct,
        /// if less faithful, replay.
        ///
        /// <para>Public and static because it is the whole of the axis POLICY, and a recorder is a
        /// drawable that cannot be stood up headlessly; the instance path is a one-liner over
        /// this.</para>
        /// </summary>
        public static bool WallStamps(TypeBeatModPuppeteer? puppeteer) => puppeteer?.AnchorMs != null;

        /// <summary>
        /// The time written to a frame: the mod's wall stamp for a Puppeteer run, the lyric time the
        /// engine was fed at for every other. The stamp is already integral (a rounded anchor plus a
        /// whole number of model ticks), so the legacy .osr encoding stays lossless either way.
        ///
        /// <para><paramref name="wallStamped"/> is passed in rather than re-derived, because the
        /// decision belongs to the RUN and is made once at its CONFIG frame: a stream that changed
        /// axis half way through would be unreadable.</para>
        /// </summary>
        public static double StampFor(TypeBeatModPuppeteer? puppeteer, bool wallStamped, double time)
            => wallStamped && puppeteer?.WallStampMs is double stamp ? stamp : time;

        /// <summary>
        /// The anchor, nudged off the one value the legacy decoder cannot carry. A CONFIG frame is
        /// the first frame of a run, so its time IS its encoded delta, and
        /// <c>LegacyScoreDecoder.readLegacyReplay</c> silently drops a frame whose delta reads
        /// "-12345" (stable's seed-frame sentinel), which would take the run's whole header with it,
        /// nine era bits and the anchor included. The anchor is a free choice of origin and the
        /// transform reads back whatever was written, so moving it by a millisecond costs nothing and
        /// cannot desynchronise anything.
        /// </summary>
        public static double AnchorTimeFor(double anchor)
            => anchor.Equals(legacy_seed_sentinel_time) ? anchor + 1 : anchor;

        /// <summary>
        /// The header time of a run on the LYRIC axis, whose first frame is at
        /// <paramref name="firstFrameTime"/>, nudged off the same sentinel. A key can go down during
        /// the lead-in, long before any line, so the run's first frame can now fall anywhere the
        /// gameplay clock has been. The nudge is DOWN, so the first frame itself (which keeps its
        /// own time, and whose delta is then 1) still follows the header in time order. Playback
        /// ticks nothing on a header frame, so its time moves no judgement.
        /// </summary>
        public static double HeaderTimeFor(double firstFrameTime)
            => firstFrameTime.Equals(legacy_seed_sentinel_time) ? firstFrameTime - 1 : firstFrameTime;

        /// <summary>The frame delta the legacy decoder reads as stable's seed frame and discards.</summary>
        private const double legacy_seed_sentinel_time = -12345;

        private void emit(TypeBeatReplayFrame frame)
        {
            pendingFrame = frame;
            RecordFrame(true);
            pendingFrame = null;

            newestStreamedTime = Math.Max(newestStreamedTime, frame.Time);
        }

        protected override void Update()
        {
            base.Update();

            if (!configEmitted && !openStream())
                return;

            double? tick = StreamTickTime(newestStreamedTime, StampFor(puppeteer, wallStamped, Math.Floor(Time.Current)));

            if (tick == null)
                return;

            newestStreamedTime = tick.Value;
            SendToSpectators(new TypeBeatReplayFrame(tick.Value, TypeBeatReplayFrame.STREAM_TICK));
        }

        /// <summary>
        /// The time of the tick to stream when the newest frame streamed so far is at
        /// <paramref name="newestStreamed"/> and the play is at <paramref name="now"/> (both on the run's
        /// axis), or null when none is due. Static for the reason <see cref="WallStamps"/> is.
        /// </summary>
        public static double? StreamTickTime(double newestStreamed, double now)
        {
            double tick = now - STREAM_TICK_LAG_MS;

            return tick - newestStreamed >= STREAM_TICK_INTERVAL_MS ? tick : null;
        }

        protected override ReplayFrame? HandleFrame(Vector2 mousePosition, List<TypeBeatAction> actions, ReplayFrame? previousFrame)
        {
            var frame = pendingFrame;
            pendingFrame = null;
            return frame;
        }
    }
}

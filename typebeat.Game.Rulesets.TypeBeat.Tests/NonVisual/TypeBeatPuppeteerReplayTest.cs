// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Timing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Replays;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Rulesets.TypeBeat.UI;
using Assert = NUnit.Framework.Legacy.ClassicAssert;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The Puppeteer REPLAY ERA (backlog 256, phase 2): a run under the mod stores WALL stamps
    /// behind CONFIG frame bit 9, and its track times are re-derived by re-running the tape model.
    ///
    /// <para>Four things are pinned here. THE BIT, on the same terms every era bit before it was
    /// pinned on: a legacy round trip, a value of 512, and every older bit left exactly where it
    /// was. THE AXIS DECISION, which is what the recorder writes and when. THE TRANSFORM, which is
    /// the heart: derived times monotonic, bit-identical twice, idempotent, and an ordinary replay
    /// handed straight back. And THE END TO END equivalence, that a simulated live run and the
    /// re-derivation of its stored wall stamps produce the same account.</para>
    ///
    /// <para>The model itself is <c>TypeBeatModPuppeteerTest</c>'s subject; nothing here re-pins
    /// it.</para>
    /// </summary>
    [TestFixture]
    public class TypeBeatPuppeteerReplayTest
    {
        // -----------------------------------------------------------------------------------------
        // The axis decision (what the recorder writes).
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// WITHOUT PUPPETEER NOTHING MOVED. The stamp is the lyric time the engine was fed at, the
        /// axis decision is false, and the CONFIG frame's word is the one every stored replay
        /// carries. This is the pin that says the era costs the other 99% of runs nothing.
        /// </summary>
        [Test]
        public void RecordingIsUntouchedWithoutPuppeteer()
        {
            Assert.IsFalse(TypeBeatReplayRecorder.WallStamps(null), "no mod, no wall axis");
            Assert.AreEqual(1234, TypeBeatReplayRecorder.StampFor(null, false, 1234), 1e-12);

            // ...and a mod that has not been through a gameplay frame has no axis to offer yet, so
            // the decision is still false rather than half-made.
            var unanchored = new TypeBeatModPuppeteer();

            Assert.IsNull(unanchored.AnchorMs);
            Assert.IsNull(unanchored.WallStampMs);
            Assert.IsFalse(TypeBeatReplayRecorder.WallStamps(unanchored));
            Assert.AreEqual(1234, TypeBeatReplayRecorder.StampFor(unanchored, false, 1234), 1e-12);
        }

        /// <summary>
        /// The one number that cannot be an anchor. A CONFIG frame is the first frame of a run, so
        /// its time IS its encoded delta, and <c>LegacyScoreDecoder</c> silently DROPS a frame whose
        /// delta reads "-12345" (stable's seed-frame sentinel): the run would lose its whole header,
        /// which is nine era bits and the anchor itself. The origin is a free choice, so it is moved
        /// by a millisecond and the transform reads back whatever was written.
        /// </summary>
        [Test]
        public void TheAnchorIsNudgedOffTheLegacyDecodersSeedSentinel()
        {
            Assert.AreEqual(-12344, TypeBeatReplayRecorder.AnchorTimeFor(-12345), 1e-12);

            foreach (double anchor in new[] { -12346d, -12344d, -3000d, 0d, 512d })
                Assert.AreEqual(anchor, TypeBeatReplayRecorder.AnchorTimeFor(anchor), 1e-12, "every other anchor is written as it is");
        }

        // -----------------------------------------------------------------------------------------
        // The transform.
        // -----------------------------------------------------------------------------------------

        [Test]
        public void AnOrdinaryReplayIsHandedStraightBack()
        {
            var map = twoLineMap();

            var replay = new Replay();
            replay.Frames.Add(TypeBeatReplayFrame.CreateConfigFrame(0, true, syllableTiming: true));
            replay.Frames.Add(new TypeBeatReplayFrame(2000, 'a'));

            Assert.IsFalse(PuppeteerReplayTransform.IsWallClockStamped(replay));

            Assert.IsTrue(ReferenceEquals(replay, PuppeteerReplayTransform.Derived(map, Array.Empty<Mod>(), replay)),
                "a track-time replay must not even be copied, let alone re-timed");
        }

        /// <summary>
        /// AUTOPLAY UNDER PUPPETEER STAYS ON TRACK TIME. The generator writes target times, which are
        /// lyric times by construction and have no wall axis behind them, so it sets no bit and the
        /// transform is a no-op on its output. Keying the transform on the BIT rather than on the mod
        /// list is what makes that true without the generator having to know the mod exists.
        /// </summary>
        [Test]
        public void AutoplayIsNeverWallStampedEvenWithPuppeteerInTheStack()
        {
            var map = twoLineMap();

            var generated = new TypeBeatAutoGenerator(map, syllableTiming: true).Generate();

            Assert.IsFalse(PuppeteerReplayTransform.IsWallClockStamped(generated),
                "an autoplay frame's time is a target time, which is already a lyric time");

            var mods = new Mod[] { new TypeBeatModPuppeteer() };

            Assert.IsTrue(ReferenceEquals(generated, PuppeteerReplayTransform.Derived(map, mods, generated)),
                "the mod being in the stack must not re-time frames that were never on the wall axis");
        }

        /// <summary>
        /// The shape of a derived stream: the CONFIG frame keeps the anchor it carried (that is what
        /// its time always was), every keystroke lands on a track time, the whole thing is monotonic
        /// because the tape never rewinds, and bit 9 is CLEAR because the stream is track time now.
        /// One derived frame per stored frame, so a caller's frame accounting means the same thing
        /// on both sides.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void AWallStampedRunIsDerivedBackToTrackTime(bool adjustPitch)
        {
            var map = twoLineMap();
            var mods = puppeteer(adjustPitch);

            var run = simulateLiveRun(map, mods, defaultKeys, anchor: -2000, frameMs: 16);

            var derived = PuppeteerReplayTransform.Derive(map, mods, wallReplay(run));

            Assert.AreEqual(run.WallFrames.Count, derived.Count, "one derived frame per stored frame");

            Assert.IsTrue(derived[0].IsConfig);
            Assert.AreEqual(-2000, derived[0].Time, 1e-12, "the CONFIG frame keeps the anchor");
            Assert.IsFalse(derived[0].WallClockFrames, "a derived stream must describe itself as track time");
            Assert.IsTrue(derived[0].SyllableTiming, "...while every judgement bit it carried survives");

            for (int i = 1; i < derived.Count; i++)
            {
                Assert.GreaterOrEqual(derived[i].Time, derived[i - 1].Time,
                    $"derived frame {i} went backwards, which the tape's own monotonicity forbids");

                Assert.AreEqual(run.WallFrames[i].Character, derived[i].Character, $"frame {i} changed character");
                Assert.IsFalse(derived[i].WallClockFrames);
            }

            // Not vacuous: the stored stamps and the derived times are genuinely different numbers,
            // which is the whole reason this transform exists.
            Assert.Greater(derived.Skip(1).Zip(run.WallFrames.Skip(1), (d, w) => Math.Abs(d.Time - w.Time)).Max(), 100,
                "the wall axis and the track axis came out the same, so nothing was really re-derived");
        }

        /// <summary>
        /// EVERY ERA BIT SURVIVES THE DERIVATION. The derived CONFIG frame is what the scorer and the
        /// watch path judge the run under, so it has to say everything the stored one said except
        /// bit 9, which it clears because the stream is track time now. Compared as the whole .osr
        /// flags word, so a bit added later that the transform forgets to carry fails here rather
        /// than re-deriving a run under the wrong rule (bits 14 and 15, the manual newlines, were
        /// once dropped exactly that way).
        /// </summary>
        [Test]
        public void EveryEraBitSurvivesTheDerivation()
        {
            var map = twoLineMap();
            var mods = puppeteer(false);

            var run = simulateLiveRun(map, mods, defaultKeys, anchor: -2000, frameMs: 16);

            var storedConfig = TypeBeatReplayFrame.CreateConfigFrame(-2000, allowWrongInput: true, spaceSkipsWord: true, syllableTiming: true,
                wrongInputOnWordGaps: true, strictSpaces: true, charTimedStretch: true, flexibleLines: true, boundedRush: true,
                firstCharTiming: true, wallClockFrames: true, backDatedSealBreak: true, losslessSkipReclaim: true,
                foldsDisplacedClaim: true, unhalvedHardRockWindows: true, manualNewlines: true, newlineOnTypedLetter: true,
                firstLineLeadIn: true);

            // Built by hand rather than through this fixture's clone helper, which predates the newer
            // bits and would strip them before the transform ever saw them.
            var stored = new Replay();
            stored.Frames.Add(storedConfig);

            // The SECOND flags word (backlog 347) rides its own header at the anchor, and has to
            // survive the derivation the same way.
            stored.Frames.Add(TypeBeatReplayFrame.CreateExtendedConfigFrame(-2000, rushCapCostsAccuracy: true, inputEra2: true, authoredSyllablesOnly: true,
                japaneseInputEra3: true, japaneseCharacterTiming: true, japaneseInputScoring: true, japaneseKanaInput: true, bestRetypeJudgement: true, keyTimeJudgement: true));

            foreach (var frame in run.WallFrames.Skip(1).Where(f => !f.IsConfigExtended && !f.IsConfigThird))
                stored.Frames.Add(new TypeBeatReplayFrame(frame.Time, frame.Character));

            var derived = PuppeteerReplayTransform.Derive(map, mods, stored);

            Assert.IsTrue(derived[1].IsConfigExtended, "the extended header keeps its place");
            Assert.IsTrue(derived[1].RushCapCostsAccuracy, "second-word bit 0 carried");
            Assert.IsTrue(derived[1].InputEra2, "second-word bit 1 carried");
            Assert.IsTrue(derived[1].AuthoredSyllablesOnly, "second-word bit 2 carried (backlog 363)");
            Assert.IsTrue(derived[1].JapaneseInputEra3, "word-aware Japanese input carried");
            Assert.IsTrue(derived[1].JapaneseCharacterTiming, "Japanese start/end timing carried");
            Assert.IsTrue(derived[1].JapaneseInputScoring, "Japanese per-input scoring carried");
            Assert.IsTrue(derived[1].JapaneseKanaInput, "furigana kana input carried");
            Assert.IsTrue(derived[1].BestRetypeJudgement, "best retype judgement carried");
            Assert.IsTrue(derived[1].KeyTimeJudgement);
            Assert.AreEqual(16135, derived[1].ToLegacy(map).MouseY, "the whole second word survives");
            Assert.AreEqual(-2000, derived[1].Time, "at the anchor, beside the CONFIG frame");

            Assert.IsTrue(derived[0].IsConfig);
            Assert.IsTrue(derived[0].ManualNewlines, "bit 14 carried");
            Assert.IsTrue(derived[0].NewlineOnTypedLetter, "bit 15 carried");
            Assert.IsTrue(derived[0].FirstLineLeadIn, "bit 16 carried");
            Assert.AreEqual(storedConfig.ToLegacy(map).MouseY - 512, derived[0].ToLegacy(map).MouseY,
                "every bit but the wall axis survives, and that one is cleared");
        }

        /// <summary>
        /// BIT-LEVEL DETERMINISM. The transform reads the frames, the beatmap and the mods and
        /// nothing else (no wall clock, no frame timing, no random), so the same stored run derives
        /// to the identical times twice. This is the property the whole era rests on: it is what
        /// makes a stored Puppeteer run mean one thing rather than whatever the watching machine
        /// happened to do.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TheTransformIsBitIdenticalTwice(bool adjustPitch)
        {
            var map = twoLineMap();
            var mods = puppeteer(adjustPitch);

            var stored = wallReplay(simulateLiveRun(map, mods, defaultKeys, anchor: -2000, frameMs: 16));

            var first = PuppeteerReplayTransform.Derive(map, mods, stored);
            var second = PuppeteerReplayTransform.Derive(map, mods, stored);

            Assert.AreEqual(first.Count, second.Count);

            for (int i = 0; i < first.Count; i++)
            {
                Assert.IsTrue(first[i].Time.Equals(second[i].Time),
                    $"frame {i} derived to {first[i].Time:R} and then to {second[i].Time:R}");

                Assert.AreEqual(first[i].Character, second[i].Character);
            }

            // ...and it is IDEMPOTENT, because the derived stream carries bit 9 clear. A second pass
            // over an already-derived run must not re-time it as though its track times were stamps.
            var again = PuppeteerReplayTransform.Derive(map, mods, trackReplay(first));

            for (int i = 0; i < first.Count; i++)
                Assert.IsTrue(first[i].Time.Equals(again[i].Time), $"a second pass moved frame {i}");
        }

        /// <summary>
        /// A SPECTATED run (backlog 521) arrives a bundle at a time, so its derivation is pumped as
        /// the stream grows rather than run once over a stored replay. The derived frames have to be
        /// the stored replay's derivation exactly, however the stream was cut: one frame at a time,
        /// the header alone first, or a bundle ending on the frame before a long hesitation. And the
        /// derived replay must not claim to be complete before the stream is, or a watcher's clock
        /// would run on past frames that have not been derived yet.
        ///
        /// <para>The shared-tick schedule puts two keys in one display frame, so they carry the same
        /// wall stamp, and a bundle of one frame splits them: the second arrives after the derivation
        /// has stopped on the tick the first was emitted at, and has to be emitted on that same tick
        /// and position rather than one tick on.</para>
        /// </summary>
        [TestCase(false, 1, false)]
        [TestCase(true, 1, false)]
        [TestCase(false, 2, false)]
        [TestCase(true, 3, false)]
        [TestCase(false, 1, true)]
        [TestCase(true, 1, true)]
        public void AGrowingRunIsDerivedAsTheWholeRunIs(bool adjustPitch, int bundleSize, bool sharedTick)
        {
            var map = sharedTick ? sprintMap() : twoLineMap();
            var mods = puppeteer(adjustPitch);

            var keys = sharedTick ? sharedTickKeys : defaultKeys;
            var stored = wallReplay(simulateLiveRun(map, mods, keys, anchor: -2000, frameMs: 16));

            if (sharedTick)
                Assert.AreEqual(stored.Frames[7].Time, stored.Frames[8].Time, "the schedule stamps 'g' and 'h' on one tick");
            var whole = PuppeteerReplayTransform.Derive(map, mods, stored);

            var arriving = new Replay { HasReceivedAllFrames = false };
            var live = PuppeteerReplayTransform.DerivedLive(map, mods, arriving);

            Assert.IsEmpty(live.Replay.Frames, "nothing to derive before the header arrives");
            Assert.IsFalse(live.Replay.HasReceivedAllFrames);

            foreach (var bundle in stored.Frames.Chunk(bundleSize))
            {
                arriving.Frames.AddRange(bundle);
                live.Pump();

                Assert.AreEqual(arriving.Frames.Count, live.Replay.Frames.Count, "every arrived frame is derived on the pump that follows it");
                Assert.IsFalse(live.Replay.HasReceivedAllFrames, "not complete while the stream is not");
            }

            arriving.HasReceivedAllFrames = true;
            live.Pump();

            Assert.IsTrue(live.Replay.HasReceivedAllFrames);
            Assert.AreEqual(whole.Count, live.Replay.Frames.Count);

            for (int i = 0; i < whole.Count; i++)
            {
                var derived = (TypeBeatReplayFrame)live.Replay.Frames[i];

                Assert.IsTrue(whole[i].Time.Equals(derived.Time), $"frame {i} derived live to {derived.Time:R}, whole to {whole[i].Time:R}");
                Assert.AreEqual(whole[i].Character, derived.Character);
                Assert.IsFalse(derived.WallClockFrames, "a derived stream is track time");
            }

            Assert.AreEqual(account(map, mods, stored).TotalScore, account(map, mods, live.Replay).TotalScore, "the live derivation scores as the stored run does");
        }

        /// <summary>
        /// THE MODE IS PART OF WHAT A STORED RUN MEANS (backlog 258). The model's tuning is now a
        /// function of the mod's "Adjust pitch" toggle, so the transform reads that toggle off the
        /// stored mod list rather than assuming a preset: re-deriving a frequency-mode run under the
        /// tempo preset puts the watcher on a tape the player never heard, which is the same class of
        /// failure as moving a model constant, and the toggle rides into a stored score with the mod
        /// settings payload precisely so that it does not have to be inferred.
        ///
        /// <para>The wall stamps a run stores are <c>anchor + ticks</c>, which is a function of the
        /// key schedule and nothing else, so THE SAME STORED FRAMES can be derived under both
        /// presets. That is what makes this pin sharp: the input is identical and only the toggle
        /// differs, so any difference in the output is the toggle and nothing else.</para>
        /// </summary>
        [Test]
        public void AStoredRunIsDerivedUnderThePresetItsToggleNames()
        {
            var map = twoLineMap();

            var tempoMods = puppeteer(false);
            var pitchMods = puppeteer(true);

            Assert.IsTrue(PuppeteerTuning.Tempo.Equals(TypeBeatModPuppeteer.TuningFor(tempoMods)), "the default is the tempo preset");
            Assert.IsTrue(PuppeteerTuning.Frequency.Equals(TypeBeatModPuppeteer.TuningFor(pitchMods)));

            // A run whose mod list was lost, trimmed or resolved to UnknownMod reads as the default,
            // which is the same thing an absent toggle in the payload means.
            Assert.IsTrue(PuppeteerTuning.Tempo.Equals(TypeBeatModPuppeteer.TuningFor(Array.Empty<Mod>())));
            Assert.IsTrue(PuppeteerTuning.Tempo.Equals(TypeBeatModPuppeteer.TuningFor(null)));

            var stored = wallReplay(simulateLiveRun(map, tempoMods, defaultKeys, anchor: -2000, frameMs: 16));

            var underTempo = PuppeteerReplayTransform.Derive(map, tempoMods, stored);
            var underPitch = PuppeteerReplayTransform.Derive(map, pitchMods, stored);

            Assert.AreEqual(underTempo.Count, underPitch.Count);

            double worst = 0;

            for (int i = 0; i < underTempo.Count; i++)
                worst = Math.Max(worst, Math.Abs(underTempo[i].Time - underPitch[i].Time));

            Assert.Greater(worst, 20,
                $"the two presets derived the same tape from the same stamps (worst difference {worst:N1} ms), so nothing here proves the toggle was read at all");

            // ...and the run really was played on the tempo tape, so THAT is the one its own derived
            // times have to match. This is the assertion a wrong preset breaks.
            var run = simulateLiveRun(map, tempoMods, defaultKeys, anchor: -2000, frameMs: 16);

            for (int i = 1; i < underTempo.Count; i++)
            {
                Assert.IsTrue(underTempo[i].Time.Equals(run.TrackFrames[i].Time),
                    $"frame {i} derived to {underTempo[i].Time:R} where the live tempo run fed it at {run.TrackFrames[i].Time:R}");
            }
        }

        // -----------------------------------------------------------------------------------------
        // End to end.
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// THE EQUIVALENCE PIN. A simulated live run under the driver's own shape produces two
        /// things: the track times its engine was actually fed at, and the wall stamps a recorder
        /// would have stored. Re-deriving the second must reproduce the account of the first.
        ///
        /// <para>The two are NOT computed the same way, which is what gives the pin content: the
        /// live driver samples its arm once per display frame and steps the model in batches, while
        /// the transform samples it every canonical millisecond. On this fixture they nonetheless
        /// come out EXACTLY equal, and that is worth understanding rather than assuming: the arm
        /// only moves when a keystroke moves the caret or a line boundary is crossed, keystrokes
        /// land on tick boundaries by construction (the stamp is a tick COUNT), and the tape is
        /// parked on the next vocal when the boundaries here are crossed, so the two cadences have
        /// nothing to disagree about. A map that crossed a line boundary while the tape was moving
        /// would separate them by a few milliseconds, and the ACCOUNT equality above is the pin that
        /// has to survive that; the exact time equality below is a bonus, and a very loud alarm if
        /// the wall origin is ever wrong.</para>
        ///
        /// <para>What this harness does NOT model is the gameplay clock's own lag behind the model
        /// (the correction transient and the audio buffer), which cannot be simulated without an
        /// audio stack. That is the source of the recorded seal-boundary limitation documented on
        /// <see cref="PuppeteerReplayTransform"/>, and it is documented rather than pinned
        /// precisely because a headless harness cannot honestly reproduce it.</para>
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ADerivedRunReproducesTheLiveRunsAccount(bool adjustPitch)
        {
            var map = twoLineMap();
            var mods = puppeteer(adjustPitch);

            var run = simulateLiveRun(map, mods, defaultKeys, anchor: -2000, frameMs: 16);

            var live = account(map, mods, trackReplay(run.TrackFrames));
            var rederived = account(map, mods, wallReplay(run));

            Assert.AreEqual(live.MaxCombo, rederived.MaxCombo, "max combo moved under re-derivation");
            Assert.AreEqual(live.Accuracy, rederived.Accuracy, 1e-12);
            Assert.AreEqual(live.Completion, rederived.Completion, 1e-12);
            Assert.AreEqual(live.TotalScore, rederived.TotalScore);
            Assert.AreEqual(live.Rank, rederived.Rank);
            Assert.AreEqual(0, rederived.UnconsumedFrames, "every derived frame must be fed");

            foreach (var (result, count) in live.Statistics)
                Assert.AreEqual(count, rederived.Statistics.GetValueOrDefault(result), $"{result} count moved under re-derivation");

            Assert.AreEqual(live.Statistics.Count, rederived.Statistics.Count);

            // Not vacuous: the run actually typed something and was paid for it.
            Assert.AreEqual(defaultKeys.Count, live.Statistics.GetValueOrDefault(HitResult.Great));

            // ...and here the derived times ARE the live ones, to the millisecond. See the remarks:
            // this is exact rather than close because nothing on this fixture gives the two arm
            // cadences anything to disagree about. It is the sharp end of the pin, because a wrong
            // wall ORIGIN moves every one of these at once.
            var derived = PuppeteerReplayTransform.Derive(map, mods, wallReplay(run));

            double worst = 0;
            int worstFrame = 0;

            for (int i = 1; i < derived.Count; i++)
            {
                double drift = derived[i].Time - run.TrackFrames[i].Time;

                if (Math.Abs(drift) > Math.Abs(worst))
                {
                    worst = drift;
                    worstFrame = i;
                }
            }

            Assert.IsTrue(worst.Equals(0d),
                $"frame {worstFrame} derived {worst:N0} ms from where the live run fed it (at {derived[worstFrame].Time:R} rather than {run.TrackFrames[worstFrame].Time:R})");

            // Not vacuous: those times are real track times a long way from the wall stamps they
            // were derived from.
            Assert.Greater(derived[^1].Time, 20000);
        }

        /// <summary>
        /// ...AND WITH A GAP FLOOR IN THE TRAJECTORY (backlog 261, backlog 266). The floor lives on
        /// <see cref="PuppeteerState"/> rather than on the mod precisely so that this works with no
        /// edit to the transform at all: it threads a state through
        /// <see cref="PuppeteerClock.Step"/> and never builds the driver, so a floor parked on the
        /// driver would have been invisible to every stored run and a watcher would see a tape the
        /// player never heard. Backlog 266 changed what the field MEANS (a floor the chase still sits
        /// on top of, released when the tape catches the caret, rather than a frozen rate released at
        /// the cue) and needed no edit to the transform either, for the same reason.
        ///
        /// <para>The fixture sprints a line so the tape is well above the song's own speed when the
        /// caret runs off the end of it, then runs a thirty second instrumental gap at no less than
        /// that speed. The account has to survive it and the derivation has to be bit identical twice,
        /// which is the same pair of claims the ordinary fixture makes, on a trajectory that
        /// exercises the state field.</para>
        ///
        /// <para>The exact per-frame time equality of
        /// <see cref="ADerivedRunReproducesTheLiveRunsAccount"/> is deliberately NOT asserted here:
        /// this run crosses a line boundary while the tape is MOVING, which is the case those remarks
        /// name as the one that separates the live driver's per-frame arm cadence from the transform's
        /// per-millisecond one. The account is what has to survive that, and does.</para>
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ADerivedRunReproducesAGapFloor(bool adjustPitch)
        {
            var map = sprintMap();
            var mods = puppeteer(adjustPitch);

            var run = simulateLiveRun(map, mods, sprintKeys, anchor: -2000, frameMs: 16);

            Assert.Greater(run.PeakHeldFloor, 1.2,
                $"the scripted sprint's gap only floored at {run.PeakHeldFloor:R}, so this is not a gap-floor fixture at all");

            var live = account(map, mods, trackReplay(run.TrackFrames));
            var rederived = account(map, mods, wallReplay(run));

            Assert.AreEqual(live.MaxCombo, rederived.MaxCombo, "max combo moved under re-derivation");
            Assert.AreEqual(live.Accuracy, rederived.Accuracy, 1e-12);
            Assert.AreEqual(live.Completion, rederived.Completion, 1e-12);
            Assert.AreEqual(live.TotalScore, rederived.TotalScore);
            Assert.AreEqual(0, rederived.UnconsumedFrames);

            foreach (var (result, count) in live.Statistics)
                Assert.AreEqual(count, rederived.Statistics.GetValueOrDefault(result), $"{result} count moved under re-derivation");

            // Not vacuous: every character of both lines was typed, paid and credited, so the two
            // accounts being equal is a statement about a run that actually happened.
            Assert.AreEqual(sprintKeys.Count, live.Statistics.GetValueOrDefault(HitResult.Great));
            Assert.AreEqual(sprintKeys.Count, live.MaxCombo);

            // ...and the derivation is bit identical twice, on this trajectory as on the other.
            var stored = wallReplay(run);

            var first = PuppeteerReplayTransform.Derive(map, mods, stored);
            var second = PuppeteerReplayTransform.Derive(map, mods, stored);

            for (int i = 0; i < first.Count; i++)
                Assert.IsTrue(first[i].Time.Equals(second[i].Time), $"frame {i} derived to {first[i].Time:R} and then to {second[i].Time:R}");
        }

        /// <summary>
        /// ...and the SCORER runs the transform itself, so a caller that knows nothing about the era
        /// still gets the right account out of a stored wall-stamped run. Scoring the raw stamps as
        /// though they were lyric times is the failure this prevents, and it is not subtle: the
        /// keystrokes land at wall times that have no relation to the song.
        /// </summary>
        [Test]
        public void TheScorerDerivesAWallStampedRunBeforeJudgingIt()
        {
            var map = twoLineMap();
            var mods = new Mod[] { new TypeBeatModPuppeteer() };

            var run = simulateLiveRun(map, mods, defaultKeys, anchor: -2000, frameMs: 16);

            var scored = account(map, mods, wallReplay(run));

            Assert.AreEqual(defaultKeys.Count, scored.Statistics.GetValueOrDefault(HitResult.Great),
                "every character was typed, so every character must be paid");

            Assert.AreEqual(0, scored.Statistics.GetValueOrDefault(HitResult.Miss));
            Assert.AreEqual(1.0, scored.Completion, 1e-12, "the run typed the whole map");
            Assert.AreEqual(0, scored.UnconsumedFrames);

            // The stored replay itself is untouched by the scoring pass: it still says what it is.
            var stored = wallReplay(run);

            account(map, mods, stored);

            Assert.IsTrue(PuppeteerReplayTransform.IsWallClockStamped(stored),
                "scoring a run must not quietly rewrite the stored frames it was handed");
        }

        // -----------------------------------------------------------------------------------------
        // The harness.
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// Wall milliseconds (since the anchor) at which each character is struck, and the shape is
        /// chosen so the two axes genuinely disagree rather than merely differing by a constant.
        /// The player waits out the pre-roll, types two characters, then HESITATES for fifteen
        /// seconds mid-line, which is the mod's signature behaviour: the tape parks on their caret,
        /// so fifteen seconds of wall time buy almost no song at all. They then finish the line, wait
        /// out the instrumental gap the tape coasts through at 1.00x, and type the second line.
        ///
        /// <para>That hesitation is what makes the end-to-end pins non-vacuous. Fed on the wrong
        /// axis, every keystroke after it lands fifteen seconds late, which is past the first line's
        /// seal and into a different line entirely, so an account scored from the raw stamps cannot
        /// accidentally match the real one.</para>
        /// </summary>
        private static readonly IReadOnlyList<(int WallMs, char Character)> defaultKeys = new[]
        {
            (4200, 'a'), (5100, 'b'), (20100, 'c'),
            (33000, 'd'), (34500, 'e'), (36000, 'f'),
        };

        /// <summary>
        /// The wall stamps come from a score file or another player's stream, and the co-simulation
        /// runs one pass per tick up to each: a stamp no run could reach (2^31 ms out, infinite, not a
        /// number) must not hold it. Those frames land where the tape stands at the bound, and the
        /// frames of a real stream land exactly where they did.
        /// </summary>
        [Test]
        public void AStampNoRunCouldReachDoesNotHoldTheDerivation()
        {
            const int bound = 6000;

            Replay stream(params double[] stamps)
            {
                var replay = new Replay();
                replay.Frames.Add(TypeBeatReplayFrame.CreateConfigFrame(0, true, wallClockFrames: true));
                foreach (double stamp in stamps)
                    replay.Frames.Add(new TypeBeatReplayFrame(stamp, 'a'));
                return replay;
            }

            var real = PuppeteerReplayTransform.Derive(twoLineMap(), puppeteer(true), stream(4200, 5100));
            var hostile = PuppeteerReplayTransform.Derive(twoLineMap(), puppeteer(true), stream(4200, 5100, double.NaN, int.MaxValue, double.PositiveInfinity), bound);

            Assert.That(hostile, Has.Count.EqualTo(6), "one derived frame per stored frame");
            Assert.That(hostile.Take(3).Select(f => f.Time), Is.EqualTo(real.Select(f => f.Time)), "frames inside the bound are untouched");
            Assert.That(hostile.Select(f => f.Time), Is.Ordered.And.All.InRange(0, bound * TypeBeatModPuppeteer.V_MAX));

            var nanAnchor = stream(4200);
            nanAnchor.Frames[0].Time = double.NaN;
            Assert.That(PuppeteerReplayTransform.Derive(twoLineMap(), puppeteer(true), nanAnchor, bound).Select(f => f.Time), Is.All.Matches<double>(double.IsFinite));
        }

        /// <summary>
        /// The watch path derives on the update thread, so one pump may not run to a far stamp in one go. It carries on
        /// at the next, gives the frames a whole derivation does, and is not complete before the last of them.
        /// </summary>
        [Test]
        public void AWatchedReplayIsDerivedHalfAMinuteOfPlayAtATime()
        {
            var stored = new Replay();
            stored.Frames.Add(TypeBeatReplayFrame.CreateConfigFrame(0, true, wallClockFrames: true));
            stored.Frames.Add(new TypeBeatReplayFrame(4200, 'a'));
            stored.Frames.Add(new TypeBeatReplayFrame(2.5 * PuppeteerReplayTransform.LiveDerivation.TICKS_PER_PUMP, 'b'));

            var live = PuppeteerReplayTransform.DerivedLive(twoLineMap(), puppeteer(true), stored);

            for (int pumps = 1; pumps < 3; pumps++)
            {
                Assert.That(live.Replay.Frames, Has.Count.EqualTo(2), $"after pump {pumps}");
                Assert.That(live.Replay.HasReceivedAllFrames, Is.False);
                live.Pump();
            }

            Assert.That(live.Replay.HasReceivedAllFrames, Is.True);
            Assert.That(live.Replay.Frames.Select(f => f.Time), Is.EqualTo(PuppeteerReplayTransform.Derive(twoLineMap(), puppeteer(true), stored).Select(f => f.Time)));
        }

        /// <summary>
        /// Skipping the intro leaves its mark on the recorded axis, so the keys after it derive to where the song was when
        /// they were typed. Played through the mod itself, on its own stopwatch.
        /// </summary>
        [Test]
        public void ARunThatSkippedTheIntroIsWatchedAsItWasPlayed()
        {
            var map = beatmap(new LyricLine
            {
                RawText = "abcd",
                StartTime = 18000,
                EndTime = 30000,
                SingEndTime = 21000,
                Units = new[] { new TimedUnit { Text = "abcd", StartTime = 20000, EndTime = 21000 } },
            });
            var mods = puppeteer(false);
            var mod = (TypeBeatModPuppeteer)mods[0];

            var engine = engineFor(map, mods);
            var stored = new Replay();
            var pressedAt = new List<double>();

            var songClock = new ManualClock { CurrentTime = 0, IsRunning = true };
            var playfield = new TypeBeatPlayfield(engine) { Clock = new FramedClock(songClock) };
            var wallClock = Stopwatch.StartNew();
            double lastWall = 0;

            frame();

            var config = TypeBeatReplayFrame.CreateConfigFrame(mod.AnchorMs!.Value, true, true, true, true, true, true, flexibleLines: true, boundedRush: true, firstCharTiming: true, wallClockFrames: true);
            ReplayEngineFeed.Apply(engine, config);
            stored.Frames.Add(config);

            playTo(200);

            // The skip, in a frame of its own.
            songClock.CurrentTime = 19000;
            frame();

            foreach ((double at, char key) in new[] { (20000.0, 'a'), (20200, 'b'), (20400, 'c'), (20600, 'd') })
            {
                playTo(at);
                pressedAt.Add(songClock.CurrentTime);
                ReplayEngineFeed.Apply(engine, new TypeBeatReplayFrame(songClock.CurrentTime, key));
                stored.Frames.Add(new TypeBeatReplayFrame(mod.WallStampMs!.Value, key));
            }

            var derived = PuppeteerReplayTransform.Derive(map, mods, stored).Skip(1).Select(f => f.Time).ToArray();

            for (int i = 0; i < derived.Length; i++)
                Assert.AreEqual(pressedAt[i], derived[i], 300, $"key {i}");

            Assert.AreEqual(4, engine.Lines[0].Cells.Count(c => c.State == CellState.Correct), "the run itself typed every letter");
            Assert.AreEqual(4, account(map, mods, stored).Statistics.GetValueOrDefault(HitResult.Great), "and so does its replay");

            void playTo(double time)
            {
                while (songClock.CurrentTime < time)
                {
                    Thread.Sleep(5);
                    double wall = wallClock.Elapsed.TotalMilliseconds;
                    // A stalled test machine is no stretch of song, as it is none to the mod.
                    songClock.CurrentTime += Math.Min(wall - lastWall, 50) * mod.CurrentRate;
                    lastWall = wall;
                    frame();
                }
            }

            void frame()
            {
                playfield.Clock.ProcessFrame();
                mod.Update(playfield);
                engine.Update(songClock.CurrentTime);
            }
        }

        /// <summary>
        /// The same for a gap a fast player skipped, where the live tape goes on at the song's own speed and the derived
        /// one at the speed the gap was entered at.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ARunThatSkippedAGapReproducesItsAccount(bool adjustPitch)
        {
            var map = sprintMap();
            var mods = puppeteer(adjustPitch);

            var keys = sprintKeys.Take(8).Concat(new[] { (13000, 'x'), (13500, 'y'), (14000, 'z') }).ToArray();
            var run = simulateLiveRun(map, mods, keys, anchor: -2000, frameMs: 16, skip: (9000, 37000));

            Assert.Greater(run.PeakHeldFloor, 1.3, "the gap was entered faster than the song");
            Assert.Greater(run.TrackFrames[9].Time, 39000, "the skip went past the gap");

            var live = account(map, mods, trackReplay(run.TrackFrames));
            var rederived = account(map, mods, wallReplay(run));

            Assert.AreEqual(keys.Length, live.Statistics.GetValueOrDefault(HitResult.Great));
            Assert.That(rederived.Statistics, Is.EquivalentTo(live.Statistics));
            Assert.AreEqual(live.TotalScore, rederived.TotalScore);
        }

        /// <summary>
        /// The mod stack for a run in one mode. Since backlog 258 the toggle selects the model
        /// preset, so it is an input to every harness here rather than a cosmetic setting.
        /// </summary>
        private static Mod[] puppeteer(bool adjustPitch)
            => new Mod[] { new TypeBeatModPuppeteer { AdjustPitch = { Value = adjustPitch } } };

        private sealed class LiveRun
        {
            public required double Anchor { get; init; }

            /// <summary>What a recorder would have stored: the CONFIG frame at the anchor, then wall stamps.</summary>
            public required List<TypeBeatReplayFrame> WallFrames { get; init; }

            /// <summary>What the live engine was actually fed: the same events at track times.</summary>
            public required List<TypeBeatReplayFrame> TrackFrames { get; init; }

            /// <summary>
            /// The largest gap floor the run's tape ever carried (backlog 261, backlog 266), or
            /// <see cref="PuppeteerClock.NO_HELD_FLOOR"/> if it never carried one. Recorded so a
            /// co-simulation pin can say that the trajectory it re-derived actually had a floor in
            /// it. Since backlog 266 the floor outlives the next line's cue, so this peak is now
            /// carried across the cue as well as through the coast, which is a wider claim about the
            /// same number rather than a different one.
            /// </summary>
            public required double PeakHeldFloor { get; init; }
        }

        /// <summary>
        /// The live driver's shape, headless. Per display frame it advances the tape by that frame's
        /// worth of canonical ticks under ONE arm (which is what
        /// <c>TypeBeatModPuppeteer.Update</c> does: the playfield dispatches the mod before its
        /// children, so the arm is sampled once and held), then feeds any keystroke that arrived
        /// during the frame to the engine at the tape's position.
        ///
        /// <para>The stamp it stores is <c>anchor + ticks</c>, which is
        /// <c>TypeBeatModPuppeteer.WallStampMs</c>'s definition: the number of ticks the model has
        /// been stepped, never the raw stopwatch.</para>
        /// </summary>
        private static LiveRun simulateLiveRun(IBeatmap map, IReadOnlyList<Mod> mods, IReadOnlyList<(int WallMs, char Character)> keys, double anchor, int frameMs, (int WallMs, double To)? skip = null)
        {
            var engine = engineFor(map, mods);

            var config = TypeBeatReplayFrame.CreateConfigFrame(anchor, true, true, true, true, true, true,
                flexibleLines: true, boundedRush: true, firstCharTiming: true, wallClockFrames: true);

            ReplayEngineFeed.Apply(engine, config);

            var wallFrames = new List<TypeBeatReplayFrame> { config };

            var trackConfig = TypeBeatReplayFrame.CreateConfigFrame(anchor, true, true, true, true, true, true,
                flexibleLines: true, boundedRush: true, firstCharTiming: true);

            var trackFrames = new List<TypeBeatReplayFrame> { trackConfig };

            var tape = PuppeteerState.AnchoredAt(anchor);

            long ticks = 0;
            long skipped = 0;
            int next = 0;
            double peakHeld = PuppeteerClock.NO_HELD_FLOOR;

            while (next < keys.Count)
            {
                engine.Update(tape.PositionMs);
                tape = PuppeteerClock.Run(tape, TypeBeatModPuppeteer.ArmFor(engine, tape.PositionMs), TypeBeatModPuppeteer.TuningFor(mods), frameMs);
                ticks += frameMs;

                if (skip is { } s && ticks >= s.WallMs)
                {
                    skipped = PuppeteerClock.TicksTo(tape, s.To, TypeBeatModPuppeteer.ArmFor(engine, tape.PositionMs), TypeBeatModPuppeteer.TuningFor(mods));
                    tape = TypeBeatModPuppeteer.SeekReanchor(s.To, s.To - tape.PositionMs)!.Value;
                    skip = null;
                }

                peakHeld = Math.Max(peakHeld, tape.HeldFloorVelocity);

                while (next < keys.Count && keys[next].WallMs <= ticks)
                {
                    var fed = new TypeBeatReplayFrame(Math.Round(tape.PositionMs), keys[next].Character);

                    ReplayEngineFeed.Apply(engine, fed);

                    trackFrames.Add(fed);
                    wallFrames.Add(new TypeBeatReplayFrame(anchor + ticks + skipped, keys[next].Character));

                    next++;
                }
            }

            return new LiveRun { Anchor = anchor, WallFrames = wallFrames, TrackFrames = trackFrames, PeakHeldFloor = peakHeld };
        }

        private static Replay wallReplay(LiveRun run) => trackReplay(run.WallFrames);

        private static Replay trackReplay(IEnumerable<TypeBeatReplayFrame> frames)
        {
            var replay = new Replay();

            foreach (var frame in frames)
                replay.Frames.Add(clone(frame));

            return replay;
        }

        /// <summary>Fresh frame objects, so a test cannot accidentally share mutable state between two runs.</summary>
        private static TypeBeatReplayFrame clone(TypeBeatReplayFrame source) => new TypeBeatReplayFrame(source.Time, source.Character)
        {
            AllowWrongInput = source.AllowWrongInput,
            SpaceSkipsWord = source.SpaceSkipsWord,
            SyllableTiming = source.SyllableTiming,
            WrongInputOnWordGaps = source.WrongInputOnWordGaps,
            StrictSpaces = source.StrictSpaces,
            FlexibleLines = source.FlexibleLines,
            CharTimedStretch = source.CharTimedStretch,
            BoundedRush = source.BoundedRush,
            FirstCharTiming = source.FirstCharTiming,
            WallClockFrames = source.WallClockFrames,
        };

        private static TypeBeatReplayAccount account(IBeatmap map, IReadOnlyList<Mod> mods, Replay replay)
            => TypeBeatReplayScorer.Score(map, mods, replay, TypoRule.Deferred, ComboRestoreRule.OnFix);

        private static TypingEngine engineFor(IBeatmap map, IReadOnlyList<Mod> mods)
        {
            var lineObjects = map.HitObjects.OfType<TypeBeatHitObject>().OrderBy(h => h.LineIndex).ToList();

            for (int i = 0; i < lineObjects.Count; i++)
                lineObjects[i].LineIndex = i;

            return TypeBeatReplayScorer.CreateEngine(map, lineObjects, mods, RateWindowRule.ScaledByRate);
        }

        /// <summary>
        /// <see cref="sprintKeys"/> with the sprint's last two keys inside one 16 ms display frame,
        /// struck while the tape runs at the preset's ceiling, so a key emitted one tick late would be
        /// emitted at a different position.
        /// </summary>
        private static readonly IReadOnlyList<(int WallMs, char Character)> sharedTickKeys = new[]
        {
            (4500, 'a'), (4750, 'b'), (5000, 'c'), (5250, 'd'),
            (5500, 'e'), (5750, 'f'), (6001, 'g'), (6010, 'h'),
            (30000, 'x'), (30500, 'y'), (31000, 'z'),
        };

        /// <summary>
        /// A SPRINT and a long instrumental gap (backlog 261). Eight cells 750 ms apart struck every
        /// 250 wall ms, which is three times the song's own pace, so the tape is pinned at the
        /// preset's ceiling when the caret runs off the end of the line and the coast has a real speed
        /// to keep. The second line's vocals do not arrive until 40000, so the floored gap runs for
        /// thirty seconds of song before the hand-over.
        ///
        /// <para>The last three keys are placed where the tape is parked on line 1's first cell under
        /// EITHER preset (the tempo tape crosses the gap slower, so it arrives later), which is what
        /// lets one schedule serve both.</para>
        /// </summary>
        private static readonly IReadOnlyList<(int WallMs, char Character)> sprintKeys = new[]
        {
            (4500, 'a'), (4750, 'b'), (5000, 'c'), (5250, 'd'),
            (5500, 'e'), (5750, 'f'), (6000, 'g'), (6250, 'h'),
            (30000, 'x'), (30500, 'y'), (31000, 'z'),
        };

        private static TypeBeatBeatmap sprintMap() => beatmap(
            new LyricLine
            {
                RawText = "abcdefgh",
                StartTime = 0,
                EndTime = 12000,
                SingEndTime = 10000,
                Units = new[] { new TimedUnit { Text = "abcdefgh", StartTime = 2000, EndTime = 8000 } },
            },
            new LyricLine
            {
                RawText = "xyz",
                StartTime = 12000,
                EndTime = 60000,
                SingEndTime = 58000,
                Units = new[] { new TimedUnit { Text = "xyz", StartTime = 40000, EndTime = 46000 } },
            });

        /// <summary>
        /// Two three-character lines with an instrumental stretch between them, so the tape has a
        /// pre-roll to coast through, a line to chase, a gap to coast again and a second line.
        /// </summary>
        private static TypeBeatBeatmap twoLineMap() => beatmap(
            new LyricLine
            {
                RawText = "abc",
                StartTime = 0,
                EndTime = 12000,
                SingEndTime = 10000,
                Units = new[] { new TimedUnit { Text = "abc", StartTime = 2000, EndTime = 8000 } },
            },
            new LyricLine
            {
                RawText = "def",
                StartTime = 12000,
                EndTime = 30000,
                SingEndTime = 28000,
                Units = new[] { new TimedUnit { Text = "def", StartTime = 20000, EndTime = 26000 } },
            });

        /// <summary>The lines as a playable beatmap, with the line indices the engine reads position off.</summary>
        private static TypeBeatBeatmap beatmap(params LyricLine[] lines)
        {
            var map = new TypeBeatBeatmap();

            for (int i = 0; i < lines.Length; i++)
                map.HitObjects.Add(new TypeBeatHitObject { StartTime = lines[i].StartTime, LineIndex = i, Line = lines[i], Granularity = TimingGranularity.Line });

            foreach (var hitObject in map.HitObjects)
                hitObject.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty(), CancellationToken.None);

            return map;
        }
    }
}

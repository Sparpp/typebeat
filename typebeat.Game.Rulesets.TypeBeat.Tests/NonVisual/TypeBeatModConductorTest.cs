// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using osu.Framework.Audio;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Rulesets.UI;
using typebeat.Game.Utils;
using Assert = NUnit.Framework.Legacy.ClassicAssert;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The Conductor mod (backlog 226): the song's playback rate follows the player. RETIRED in
    /// backlog 257, when <see cref="TypeBeatModPuppeteer"/> replaced it as the one follower and took
    /// its name; everything below is pinned unchanged BECAUSE it is retired, since stored "CT"
    /// scores and replays still resolve here and still re-derive on this control law. Two halves are
    /// pinned here.
    ///
    /// <para>THE SHIPPING SURFACE: the acronym the server keys its always-unranked list off, the
    /// unranked flag, the System listing that makes it unselectable without making it unresolvable,
    /// the flat 1.0x, the rate-mod exclusions, and the one thing the mod actually does to audio,
    /// which is write a tempo (not frequency) adjustment onto the aggregate the gameplay clock's
    /// rate is read from.</para>
    ///
    /// <para>THE CONTROL LAW: <see cref="ConductorController.Step"/> is a pure function, so the
    /// whole controller is driven here with no drawables, no clock and no audio at all. That is the
    /// point of factoring it out: a rate curve that has to be reproducible from a replay must be
    /// reproducible from nothing but its inputs.</para>
    /// </summary>
    [TestFixture]
    public class TypeBeatModConductorTest
    {
        private static ConductorTuning tuning(double min = TypeBeatModConductor.DEFAULT_MIN_RATE, double max = TypeBeatModConductor.DEFAULT_MAX_RATE)
            => ConductorTuning.Default.WithRateBand(min, max);

        /// <summary>Advance the controller by <paramref name="steps"/> fixed steps of the same input.</summary>
        private static ConductorState run(ConductorState state, ConductorInputs inputs, ConductorTuning tune, int steps)
        {
            for (int i = 0; i < steps; i++)
                state = ConductorController.Step(state, inputs, tune, ConductorController.STEP_SECONDS);

            return state;
        }

        /// <summary>A player typing at exactly <paramref name="cellsPerSecond"/>, perfectly smoothly.</summary>
        private static ConductorInputs typing(double cellsPerSecond, double demand, double? phaseErrorMs = null)
            => new ConductorInputs(cellsPerSecond * ConductorController.STEP_SECONDS, demand, phaseErrorMs, true, false);

        // -----------------------------------------------------------------------------------------
        // The shipping surface.
        // -----------------------------------------------------------------------------------------

        [Test]
        public void ReportsUnrankedRetiredModWithCtAcronym()
        {
            var mod = new TypeBeatModConductor();

            // RETIRED in backlog 257: Puppeteer replaced it as the one follower and took the NAME
            // "Conductor" with it. Everything else about this mod is frozen, not removed, because
            // scores and replays already exist carrying "CT".
            Assert.AreEqual("CT", mod.Acronym);
            Assert.AreEqual(ModType.System, mod.Type);
            Assert.IsFalse(mod.UserPlayable, "nobody may put a retired mod on a new play");
            Assert.IsFalse(mod.Ranked,
                "the song meeting the player halfway is exactly the kind of generosity a leaderboard cannot price");
            Assert.IsTrue(mod.HasImplementation, "an old CT replay still has to watch on the law it was played under");
            Assert.IsNotNull(mod.Icon);

            // A follower's rate is one player's typing; there is nothing to share with a room.
            Assert.IsFalse(mod.ValidForMultiplayer);
            Assert.IsFalse(mod.ValidForMultiplayerAsFreeMod);
        }

        [Test]
        public void AcronymDoesNotCollideWithAnyOtherRulesetMod()
        {
            var ruleset = new TypeBeatRuleset();

            var acronyms = ruleset.AllMods.Select(m => m.Acronym).ToList();

            Assert.AreEqual(acronyms.Count, acronyms.Distinct().Count(), "two mods share an acronym");
            Assert.AreEqual(1, acronyms.Count(a => a == "CT"));
        }

        /// <summary>
        /// The retirement, on exactly the terms "FT" was retired on (see
        /// <c>TypeBeatModFletcherTest</c>): unselectable, because the mod-select overlay builds
        /// columns for the five player-facing types only and marks every System mod invalid, and
        /// still RESOLVABLE, because <c>Ruleset.CreateAllMods</c> walks every ModType. Drop the
        /// listing instead and every stored CT row resolves to <c>UnknownMod</c> and re-derives
        /// without the mod it was played with.
        /// </summary>
        [Test]
        public void RulesetHidesTheRetiredConductorButStillResolvesIt()
        {
            var ruleset = new TypeBeatRuleset();

            foreach (var type in new[] { ModType.DifficultyReduction, ModType.DifficultyIncrease, ModType.Conversion, ModType.Automation, ModType.Fun })
            {
                Assert.IsFalse(ruleset.GetModsFor(type).Any(m => m is TypeBeatModConductor),
                    $"the retired mod must not be selectable under {type}");
            }

            Assert.IsTrue(ruleset.GetModsFor(ModType.System).Any(m => m is TypeBeatModConductor),
                "...but it must stay listed, or a stored CT score resolves to UnknownMod");

            Assert.IsInstanceOf<TypeBeatModConductor>(ruleset.CreateModFromAcronym("CT"));

            // The surviving follower is the one on offer, and it is the one called "Conductor" now.
            var puppeteer = ruleset.GetModsFor(ModType.Fun).OfType<TypeBeatModPuppeteer>().SingleOrDefault();

            Assert.IsNotNull(puppeteer, "the tape-reel follower must be the one in the Fun column");
            Assert.AreEqual("PT", puppeteer!.Acronym, "the display name moved; the wire identity did not");
        }

        /// <summary>
        /// The whole premise of the mod is that it lives in the mod layer. If someone ever reaches
        /// for the engine, the score processor or the window scale to make the feel better, this
        /// fails first: those are the surfaces with a byte-compatible JS mirror in the web repo.
        /// </summary>
        [Test]
        public void DoesNotHookAnythingThatCouldAffectScoring()
        {
            var mod = new TypeBeatModConductor();

            Assert.IsTrue(mod is IApplicableToTrack);
            Assert.IsTrue(mod is IUpdatableByPlayfield);

            Assert.IsFalse(mod is IApplicableToScoreProcessor);
            Assert.IsFalse(mod is IApplicableToHealthProcessor);
            Assert.IsFalse(mod is IApplicableToBeatmap);
            Assert.IsFalse(mod is IApplicableToBeatmapConverter);
            Assert.IsFalse(mod is IApplicableToDifficulty);
            Assert.IsFalse(mod is IApplicableFailOverride);
            Assert.IsFalse(mod is ICreateReplayData);
            Assert.IsFalse(mod is IApplicableToTypingEngine);
            Assert.IsFalse(mod is IApplicableToDrawableHitObject);

            // NOT ApplyToRate: song select and the star-rating calculator ask for one number that
            // describes the whole play, and a follower has none. They show 1.00x, which is honest.
            Assert.IsFalse(mod is IApplicableToRate);

            // It IS applied to the drawable ruleset, but only to publish the live rate for the HUD
            // readout; unlike the rate mods it must never reach Engine.WindowScale from there.
            Assert.IsTrue(mod is IApplicableToDrawableRuleset<TypeBeatHitObject>);
        }

        [Test]
        public void ExcludesEveryOtherOwnerOfThePlaybackRateKnob()
        {
            var mod = new TypeBeatModConductor();

            var incompatible = mod.IncompatibleMods;

            Assert.AreEqual(4, incompatible.Length);
            Assert.Contains(typeof(ModRateAdjust), incompatible);
            Assert.Contains(typeof(ModTimeRamp), incompatible);
            Assert.Contains(typeof(ModAdaptiveSpeed), incompatible);

            // The sibling follower (backlog 256), and the one entry declared from both sides:
            // TypeBeatModPuppeteer names this type as well.
            Assert.Contains(typeof(TypeBeatModPuppeteer), incompatible);

            foreach (var other in new Mod[]
                     {
                         new TypeBeatModPuppeteer(),
                         new TypeBeatModDoubleTime(),
                         new TypeBeatModNightcore(),
                         new TypeBeatModHalfTime(),
                         new ModWindUp(),
                         new ModWindDown(),
                     })
            {
                Assert.IsFalse(ModUtils.CheckCompatibleSet(new[] { (Mod)new TypeBeatModConductor(), other }),
                    $"Conductor and {other.Acronym} would fight over the same knob");
            }

            // ...and it composes with everything that does not touch the rate.
            Assert.IsTrue(ModUtils.CheckCompatibleSet(new Mod[] { new TypeBeatModConductor(), new TypeBeatModMuted() }));
            Assert.IsTrue(ModUtils.CheckCompatibleSet(new Mod[] { new TypeBeatModConductor(), new TypeBeatModFlashlight(), new TypeBeatModLiterate() }));
        }

        /// <summary>
        /// What the mod does to audio, and the only thing it does: it writes its rate onto the
        /// aggregate the gameplay clock's rate is read off
        /// (<c>GameplayClockExtensions.GetTrueGameplayRate</c> is sign * AggregateFrequency *
        /// AggregateTempo of exactly this component). So this is the clock-level proof that a
        /// controller write moves gameplay time, without standing up a Player.
        ///
        /// <para>Since backlog 252 it is a PAIR of adjustments on the default path, because the band
        /// now reaches under the 0.05 tempo TrackBass throws below: there the tempo is pinned at that
        /// floor and the remainder is handed to the frequency as a power of two, so the product is
        /// still the rate bit for bit. Only a rate of exactly 0 publishes something else, a crawl of
        /// about 1e-4 rather than the zero frequency that would make the framework stop the track.</para>
        /// </summary>
        [Test]
        public void SpeedChangeMovesTheGameplayRateAsTempoByDefaultAndPitchOnDemand()
        {
            var mod = new TypeBeatModConductor();
            var adjustments = new AudioAdjustments();

            mod.ApplyToTrack(adjustments);

            Assert.AreEqual(1.0, adjustments.AggregateTempo.Value * adjustments.AggregateFrequency.Value, 1e-9);

            mod.SpeedChange.Value = 1.25;

            Assert.AreEqual(1.25, adjustments.AggregateTempo.Value, 1e-9, "the default adjustment is tempo, so pitch is preserved");
            Assert.AreEqual(1.0, adjustments.AggregateFrequency.Value, 1e-9);
            Assert.AreEqual(1.25, adjustments.AggregateTempo.Value * adjustments.AggregateFrequency.Value, 1e-9,
                "this product IS GetTrueGameplayRate");

            foreach (double rate in new[] { 51.0, 1.5, 1.0, 0.05, 0.02, 0.0 })
            {
                mod.SpeedChange.Value = rate;

                double tempo = adjustments.AggregateTempo.Value;
                double frequency = adjustments.AggregateFrequency.Value;

                Assert.GreaterOrEqual(tempo, TypeBeatModConductor.TEMPO_FLOOR_RATE,
                    $"TrackBass THROWS on an aggregate tempo below 0.05, and the rate here is {rate}");
                Assert.Greater(frequency, 0,
                    $"a frequency of exactly zero STOPS the track rather than slowing it, and the rate here is {rate}");

                if (rate > 0)
                {
                    Assert.IsTrue((tempo * frequency).Equals(rate),
                        $"the published pair must reconstruct {rate} exactly, got {tempo * frequency:R} ({tempo:R} * {frequency:R})");
                }
                else
                {
                    Assert.AreEqual(TypeBeatModConductor.TEMPO_FLOOR_RATE * TypeBeatModConductor.MIN_FREQUENCY_SCALE,
                        tempo * frequency, 1e-12, "a rate of 0 crawls instead of stopping");
                    Assert.AreEqual(0, (int)Math.Round(tempo * frequency * 100), "...and still reads 0% on the HUD");
                }
            }

            mod.AdjustPitch.Value = true;

            mod.SpeedChange.Value = 1.25;

            Assert.AreEqual(1.25, adjustments.AggregateFrequency.Value, 1e-9);
            Assert.AreEqual(1.0, adjustments.AggregateTempo.Value, 1e-9, "the tempo adjustment leaves the track entirely in pitch mode");
            Assert.AreEqual(1.25, adjustments.AggregateTempo.Value * adjustments.AggregateFrequency.Value, 1e-9);

            mod.SpeedChange.Value = TypeBeatModConductor.ABSOLUTE_MAX_RATE;

            Assert.AreEqual(TypeBeatModConductor.PITCH_ABSOLUTE_MAX_RATE,
                adjustments.AggregateTempo.Value * adjustments.AggregateFrequency.Value, 1e-9,
                "the frequency path is capped where it stops tracking, it does not get the tempo path's ceiling");

            mod.SpeedChange.Value = 0;

            Assert.Greater(adjustments.AggregateFrequency.Value, 0, "still never exactly zero");
            Assert.Less(adjustments.AggregateFrequency.Value, 0.005);
            Assert.AreEqual(1.0, adjustments.AggregateTempo.Value, 1e-9);

            // ...and switching back restores the tempo path without doubling either adjustment up.
            mod.AdjustPitch.Value = false;
            mod.SpeedChange.Value = 3;

            Assert.AreEqual(3.0, adjustments.AggregateTempo.Value, 1e-9);
            Assert.AreEqual(1.0, adjustments.AggregateFrequency.Value, 1e-9);
        }

        /// <summary>
        /// The submission payload. The acronym is the whole of what the server needs, because the
        /// server's ONLY job for this mod is to recognise "CT" in its always-unranked list; there is
        /// no rate to price, and no wire field carries one.
        /// </summary>
        [Test]
        public void WirePayloadIsTheBareAcronymAtTheDefaults()
        {
            Assert.AreEqual(@"{""acronym"":""CT""}", JsonConvert.SerializeObject(new APIMod(new TypeBeatModConductor())));

            var ruleset = new TypeBeatRuleset();
            var decoded = JsonConvert.DeserializeObject<APIMod>(@"{""acronym"":""CT""}")!.ToMod(ruleset);

            Assert.IsInstanceOf<TypeBeatModConductor>(decoded, "a stored CT score must not resolve to UnknownMod");
            Assert.IsFalse(decoded.Ranked);
        }

        // -----------------------------------------------------------------------------------------
        // Demand: the map's side of the feed-forward.
        // -----------------------------------------------------------------------------------------

        // -----------------------------------------------------------------------------------------
        // The control law.
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// WALKING AWAY (backlog 254, complaint 1). A player who stops typing entirely, mid-line,
        /// with the band floor at a true 0, must have the song come to a full stop, and soon enough
        /// that it reads as the song waiting for them rather than as the song ignoring them.
        ///
        /// <para>There is no pause machinery: the supply EMA empties over its own time constant, the
        /// song walks away from the parked caret so the position term grows without bound, the target
        /// pins to the bottom of the band and the slew carries the rate down to an EXACT zero. The
        /// only thing that makes any of that land in bounded time is the clock it is integrated on
        /// being REAL: on track seconds the slew bound was 0.8 * rate per real second, which is an
        /// exponential decay that approaches 0 and never arrives, and the EMA emptied more slowly the
        /// more the song had already slowed.</para>
        /// </summary>
        [Test]
        public void SilenceAtAZeroFloorBringsTheSongToAFullStopInBoundedRealTime()
        {
            var band = tuning(TypeBeatModConductor.ABSOLUTE_MIN_RATE, TypeBeatModConductor.DEFAULT_MAX_RATE);

            // A converged typist running 40% hot, who then takes their hands off the keyboard.
            var state = run(ConductorState.Initial, typing(5.6, 4), band, 2000);

            Assert.AreEqual(1.4, state.Rate, 1e-9);

            // Three real seconds at the fixed step. The steps ARE real seconds now, which is the
            // whole point: under the old law this many steps was three TRACK seconds, an interval
            // that stretches without limit as the rate it is measuring falls.
            const int budget = 150;

            double error = 0;
            int parkedAt = -1;

            for (int i = 0; i < budget; i++)
            {
                // The caret has not moved, so the song walks away from it by exactly as much of
                // itself as this step actually played.
                error -= state.Rate * ConductorController.STEP_MS;

                state = ConductorController.Step(state, new ConductorInputs(0, 4, error, true, false), band, ConductorController.STEP_SECONDS);

                if (parkedAt < 0 && state.Rate.Equals(0d))
                    parkedAt = i + 1;
            }

            Assert.Greater(parkedAt, 0,
                $"three real seconds after the last keypress the song was still playing at {state.Rate:R}");

            // It glides there rather than cutting out: 1.4 of rate at the slew limit cannot be spent
            // in less than 1.75 real seconds however hard the law wants to.
            Assert.GreaterOrEqual(parkedAt, (int)Math.Ceiling(1.4 / TypeBeatModConductor.SLEW_PER_SECOND / ConductorController.STEP_SECONDS),
                "the song stopped faster than the slew limit allows, which would be audible as a cut");

            // ...and it STAYS stopped. Track time is frozen now, so the phase error stops growing
            // and the line is never sealed: the song waits for as long as the player is away.
            for (int i = 0; i < 500; i++)
            {
                error -= state.Rate * ConductorController.STEP_MS;
                state = ConductorController.Step(state, new ConductorInputs(0, 4, error, true, false), band, ConductorController.STEP_SECONDS);

                Assert.IsTrue(state.Rate.Equals(0d), $"the parked song crept back to {state.Rate:R} at step {i}");
            }

            // A floor above zero is the same rule with a different answer: it sits at the floor.
            var floored = run(run(ConductorState.Initial, typing(5.6, 4), tuning(0.25, 1.5), 2000),
                new ConductorInputs(0, 4, -5000, true, false), tuning(0.25, 1.5), 400);

            Assert.AreEqual(0.25, floored.Rate, 1e-9, "the pause IS the band floor, so a floor above 0 is where it stops");
        }

        // -----------------------------------------------------------------------------------------
        // Frame pacing (backlog 252, re-based on real time by backlog 254). The driver's own
        // decision, extracted so it is pinned without a playfield: how far to advance the fixed-step
        // accumulator, and when the filter is stale.
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// THE RESUME (backlog 252). With the band floor at a true 0 the song can be brought to a
        /// complete stop, and a stopped song freezes the very axis the controller integrates on. The
        /// law reaches an exact 0 (pinned here rather than assumed: the slew lands on the target
        /// rather than approaching it), and from there the pacing seam is the whole of what makes the
        /// floor a door rather than a wall: one accepted keypress, stepped at real-time pace, lifts
        /// the rate off zero and the song starts again.
        /// </summary>
        [Test]
        public void AParkedSongIsStartedAgainByASingleKeypress()
        {
            var band = tuning(TypeBeatModConductor.ABSOLUTE_MIN_RATE, TypeBeatModConductor.DEFAULT_MAX_RATE);

            // A converged typist who then goes silent MID-LINE, with characters still in front of the
            // caret: the one reading that really does mean "behind", so the song slows to wait, and
            // with a floor of 0 it waits all the way to a standstill.
            var state = run(ConductorState.Initial, typing(5.6, 4), band, 2000);

            Assert.AreEqual(1.4, state.Rate, 1e-9);

            state = run(state, new ConductorInputs(0, 4, -200, true, false), band, 400);

            Assert.IsTrue(state.Rate.Equals(0d), $"the law must reach a TRUE zero, got {state.Rate:R}");

            double accumulator = 0;
            double pending = 1;
            int frames = 0;

            while (state.Rate <= 0 && frames < 20)
            {
                frames++;

                // Track time is frozen at rate 0, so this is what every frame looks like: a real
                // 16 ms, and nothing at all of the song.
                var pacing = ConductorPacing.Decide(state.Rate * 16, 16);

                Assert.IsFalse(pacing.ClearFilter, $"the parked frame {frames} threw the waiting keypress away");

                accumulator = Math.Min(accumulator + pacing.AdvanceMs, 8 * ConductorController.STEP_MS);

                while (accumulator >= ConductorController.STEP_MS)
                {
                    accumulator -= ConductorController.STEP_MS;

                    state = ConductorController.Step(state, new ConductorInputs(pending, 4, 0, true, false), band, ConductorController.STEP_SECONDS);
                    pending = 0;
                }
            }

            Assert.Greater(state.Rate, 0, $"the song never restarted, {frames} real-time frames in");
            Assert.LessOrEqual(frames, 3, "one keypress should lift a parked song inside a couple of frames");
        }

        /// <summary>
        /// The determinism the replay story rests on. The controller reads nothing but its own state
        /// and the inputs it is handed (no wall clock, no frame time, no random), so the same
        /// keystrokes always produce the same rate curve, bit for bit.
        /// </summary>
        [Test]
        public void TheSameInputsAlwaysProduceTheSameCurve()
        {
            var script = scriptedInputs(600);

            double[] first = curve(script);
            double[] second = curve(script);

            Assert.AreEqual(first.Length, second.Length);

            for (int i = 0; i < first.Length; i++)
            {
                Assert.IsTrue(first[i].Equals(second[i]),
                    $"the curve diverged at step {i}: {first[i]:R} vs {second[i]:R}");
            }

            // Not vacuous: the script actually moves the rate around.
            Assert.Greater(first.Max() - first.Min(), 0.2);
        }

        private static double[] curve(ConductorInputs[] script)
        {
            var state = ConductorState.Initial;
            double[] result = new double[script.Length];

            for (int i = 0; i < script.Length; i++)
            {
                state = ConductorController.Step(state, script[i], tuning(), ConductorController.STEP_SECONDS);
                result[i] = state.Rate;
            }

            return result;
        }

        /// <summary>
        /// A reproducible stand-in for a play: bursts of typing, varying line density, a phase error
        /// that wanders either side of the deadband, two stretches with no active line and one where
        /// the line is active but finished. Built off an explicit LCG rather than <c>Random</c> so
        /// the fixture does not depend on the runtime's generator.
        /// </summary>
        private static ConductorInputs[] scriptedInputs(int count)
        {
            var script = new ConductorInputs[count];
            ulong seed = 0x2545F4914F6CDD1DUL;

            for (int i = 0; i < count; i++)
            {
                seed = (seed * 6364136223846793005UL) + 1442695040888963407UL;
                double roll = (seed >> 40) / (double)(1 << 24);

                bool active = i < 200 || i >= 260;
                active &= i < 420 || i >= 460;

                // Two stretches with no line at all, and a third where the line is still active but
                // the caret has run off the end of it (a player who finished early and is waiting).
                bool finished = active && i >= 300 && i < 340;

                script[i] = new ConductorInputs(
                    active && !finished && roll > 0.7 ? 1 : 0,
                    3 + (i % 7),
                    active && !finished ? (roll - 0.5) * 400 : null,
                    active,
                    finished);
            }

            return script;
        }
    }
}

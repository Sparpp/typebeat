// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Formats;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets.TypeBeat.Replays;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Pins the replay frame format's legacy (.osr) mapping: a frame is (integral time, char code in
    /// MouseX, config flags in MouseY), and encode/decode must round-trip every value on the
    /// typeable surface (a-z / A-Z / 0-9 / space) plus all three sentinels (backspace, line skip,
    /// config) exactly.
    /// The decoder path being simulated is <c>LegacyScoreDecoder.convertFrame</c>: FromLegacy is
    /// called first, then Time is overwritten with the integral legacy time.
    /// </summary>
    [TestFixture]
    public class TypeBeatReplayFrameTest
    {
        private static readonly Beatmap dummy_beatmap = new Beatmap();

        /// <summary>Encode to legacy, then decode the way the score decoder does.</summary>
        private static TypeBeatReplayFrame roundTrip(TypeBeatReplayFrame original)
        {
            LegacyReplayFrame legacy = original.ToLegacy(dummy_beatmap);

            // The legacy format stores integral frame times; recorded frames are integral already.
            double storedTime = Math.Round(legacy.Time);

            var decoded = new TypeBeatReplayFrame();
            decoded.FromLegacy(new LegacyReplayFrame(storedTime, legacy.MouseX, legacy.MouseY, legacy.ButtonState), dummy_beatmap);
            decoded.Time = storedTime; // LegacyScoreDecoder.convertFrame overwrites Time after FromLegacy.

            return decoded;
        }

        [TestCase('a')]
        [TestCase('z')]
        [TestCase('A')] // Shift-cased capitals matter under the Literate mod.
        [TestCase('Z')]
        [TestCase('0')]
        [TestCase('9')]
        [TestCase(' ')]
        public void CharacterFramesRoundTrip(char c)
        {
            var frame = roundTrip(new TypeBeatReplayFrame(1234, c));

            Assert.AreEqual(1234, frame.Time);
            Assert.AreEqual(c, frame.Character);
            Assert.IsFalse(frame.IsBackspace);
            Assert.IsFalse(frame.IsEnter);
            Assert.IsFalse(frame.IsConfig);
        }

        [Test]
        public void BackspaceFrameRoundTrips()
        {
            var frame = roundTrip(new TypeBeatReplayFrame(56789, TypeBeatReplayFrame.BACKSPACE));

            Assert.AreEqual(56789, frame.Time);
            Assert.IsTrue(frame.IsBackspace);
            Assert.IsFalse(frame.IsEnter);
            Assert.IsFalse(frame.IsConfig);
        }

        /// <summary>
        /// The third sentinel (backlog 241): a LINE SKIP frame survives the legacy encoding exactly as
        /// the other two do, and carries no config flags of its own.
        /// </summary>
        [Test]
        public void EnterFrameRoundTrips()
        {
            var frame = roundTrip(new TypeBeatReplayFrame(56789, TypeBeatReplayFrame.ENTER));

            Assert.AreEqual(56789, frame.Time);
            Assert.IsTrue(frame.IsEnter);
            Assert.IsFalse(frame.IsBackspace);
            Assert.IsFalse(frame.IsConfig);
            Assert.AreEqual(0f, new TypeBeatReplayFrame(56789, TypeBeatReplayFrame.ENTER).ToLegacy(dummy_beatmap).MouseY);
        }

        /// <summary>
        /// BIT 16 (value 65536): the map's first line took its head start, so a press shortly before
        /// the first vocal opened it. The same legacy round trip and append-only statement every era
        /// bit before it makes, because it decides whether a keystroke is ACCEPTED: re-derived under
        /// the wrong arm, a press near the first line's activation is refused or accepted and every
        /// press after it lands on a different cell.
        ///
        /// <para>And the CEILING: bit 16 is the last bit the .osr carrier holds, because the decoder
        /// parses MouseY against <see cref="Parsing.MAX_COORDINATE_VALUE"/> and throws above it. The
        /// fully set word must still parse, exactly as the encoder writes it.</para>
        /// </summary>
        [Test]
        public void FirstLineLeadInIsBitSixteenAndLeavesEveryOlderBitWhereItWas()
        {
            var legacy = TypeBeatReplayFrame.CreateConfigFrame(0, allowWrongInput: false, firstLineLeadIn: true).ToLegacy(dummy_beatmap);

            Assert.AreEqual(65536f, legacy.MouseY, "bit 16 is 65536 and nothing else may be set");
            Assert.AreEqual(0f, legacy.MouseX, "a CONFIG frame's MouseX is still the NUL sentinel");

            var decoded = roundTrip(TypeBeatReplayFrame.CreateConfigFrame(0, allowWrongInput: false, firstLineLeadIn: true));

            Assert.IsTrue(decoded.IsConfig);
            Assert.IsTrue(decoded.FirstLineLeadIn);
            Assert.IsFalse(decoded.AllowWrongInput);
            Assert.IsFalse(decoded.NewlineOnTypedLetter);
            Assert.IsFalse(decoded.ManualNewlines);
            Assert.IsFalse(decoded.BoundedRush);

            Assert.IsFalse(roundTrip(TypeBeatReplayFrame.CreateConfigFrame(0, allowWrongInput: true)).FirstLineLeadIn, "and a clear bit decodes clear");

            // Every word a stored replay can carry, bits 14 and 15 included: the new bit reads false
            // and no older bit moves.
            foreach (int flags in new[] { 0, 1, 4, 256, 509, 511, 512, 1024, 4095, 8191, 15869, 16383, 16384 + 15869, 32767, 32768, 65535 })
            {
                var stored = new TypeBeatReplayFrame();
                stored.FromLegacy(new LegacyReplayFrame(0, (float)TypeBeatReplayFrame.CONFIG, flags, ReplayButtonState.None), dummy_beatmap);

                Assert.IsFalse(stored.FirstLineLeadIn, $"a stored replay with flags {flags} opened its first line on the line's own activation");
                Assert.AreEqual((flags & 1) != 0, stored.AllowWrongInput);
                Assert.AreEqual((flags & 128) != 0, stored.BoundedRush);
                Assert.AreEqual((flags & 8192) != 0, stored.UnhalvedHardRockWindows);
                Assert.AreEqual((flags & 16384) != 0, stored.ManualNewlines);
                Assert.AreEqual((flags & 32768) != 0, stored.NewlineOnTypedLetter);
            }

            // The word a live stack writes today (bits 14 and 15 ride the manual-newlines setting,
            // so they are off here), and the fully set word, which must survive the decoder's
            // coordinate limit as the encoder formats it.
            Assert.AreEqual(65536f + 15869f, TypeBeatReplayFrame.CreateConfigFrame(500, allowWrongInput: true, syllableTiming: true, wrongInputOnWordGaps: true, strictSpaces: true, charTimedStretch: true, flexibleLines: true, boundedRush: true, firstCharTiming: true, backDatedSealBreak: true, losslessSkipReclaim: true, foldsDisplacedClaim: true, unhalvedHardRockWindows: true, firstLineLeadIn: true).ToLegacy(dummy_beatmap).MouseY);

            float everyBit = TypeBeatReplayFrame.CreateConfigFrame(500, allowWrongInput: true, spaceSkipsWord: true, syllableTiming: true, wrongInputOnWordGaps: true, strictSpaces: true, charTimedStretch: true, flexibleLines: true, boundedRush: true, firstCharTiming: true, wallClockFrames: true, backDatedSealBreak: true, losslessSkipReclaim: true, foldsDisplacedClaim: true, unhalvedHardRockWindows: true, manualNewlines: true, newlineOnTypedLetter: true, firstLineLeadIn: true).ToLegacy(dummy_beatmap).MouseY!.Value;

            Assert.AreEqual(131071f, everyBit);
            Assert.AreEqual(131071f, Parsing.ParseFloat(FormattableString.Invariant($"{everyBit}"), Parsing.MAX_COORDINATE_VALUE), "the fully set word is still decodable");
        }

        [Test]
        public void KeystrokeFramesNeverCollapse()
        {
            // The base recorder replaces the previous frame when IsEquivalentTo returns true. Two
            // real keypresses can share one rounded millisecond ('l' 'l' inside a single input
            // frame), so equivalence-collapse must be disabled outright.
            var a = new TypeBeatReplayFrame(1000, 'l');
            var b = new TypeBeatReplayFrame(1000, 'l');

            Assert.IsFalse(a.IsEquivalentTo(b));
            Assert.IsFalse(a.IsEquivalentTo(a));
        }
    }
}

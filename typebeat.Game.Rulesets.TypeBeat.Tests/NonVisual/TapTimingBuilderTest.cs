// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The pure heart of tap timing: taps in, a whole new sheet out, one shot, no mutation.
    /// Everything the editor's "Time" button can produce is decided here, so this fixture pins the
    /// rules the mapper will feel: what a tap means, where word ends come from, what happens on a
    /// completely untimed sheet, when only a middle section is retimed, when the taps collide with
    /// content outside the pass, and when the mapper finishes early.
    /// </summary>
    [TestFixture]
    public class TapTimingBuilderTest
    {
        private const double tail = TypeBeatEditorOperations.LAST_LINE_TAIL_MS;

        private static LyricLine line(string text, double start, double end, double singEnd, params (double s, double e)[] words)
        {
            string[] tokens = text.Split(' ');

            return new LyricLine
            {
                RawText = text,
                StartTime = start,
                EndTime = end,
                SingEndTime = singEnd,
                Units = words.Select((w, i) => new TimedUnit
                {
                    Text = tokens[i],
                    StartTime = w.s,
                    EndTime = w.e,
                    Source = TimingSource.Explicit,
                }).ToArray(),
            };
        }

        /// <summary>Copy of <paramref name="source"/> with word <paramref name="unitIndex"/> subdivided at <paramref name="boundaries"/>.</summary>
        private static LyricLine subdivide(LyricLine source, int unitIndex, params double[] boundaries)
        {
            var units = source.Units.Select((u, i) => i != unitIndex
                ? u
                : new TimedUnit
                {
                    Text = u.Text,
                    StartTime = u.StartTime,
                    EndTime = u.EndTime,
                    Source = u.Source,
                    Confidence = u.Confidence,
                    SyllableBoundaries = boundaries,
                }).ToArray();

            return new LyricLine
            {
                RawText = source.RawText,
                StartTime = source.StartTime,
                EndTime = source.EndTime,
                SingEndTime = source.SingEndTime,
                Units = units,
                SealGraceMs = source.SealGraceMs,
                Estimated = source.Estimated,
            };
        }

        /// <summary>
        /// The user's own example: "remember me", where remember carries two subdivisions and so
        /// asks for THREE taps, making four for the line. Followed by an ordinary undivided line.
        /// </summary>
        private static List<LyricLine> subdividedSheet() => new List<LyricLine>
        {
            subdivide(line("remember me", 1000, 3000, 2800, (1000, 1800), (1900, 2800)), 0, 1300, 1550),
            line("hold on", 3000, 6000, 5500, (3000, 4200), (4300, 5500)),
        };

        /// <summary>Three fully timed lines of two words each: [1000..3000], [3000..6000], [6000..8000].</summary>
        private static List<LyricLine> timedSheet() => new List<LyricLine>
        {
            line("alpha beta", 1000, 3000, 2800, (1000, 1800), (1900, 2800)),
            line("gamma delta", 3000, 6000, 5500, (3000, 4200), (4300, 5500)),
            line("eta theta", 6000, 8000, 7800, (6000, 6800), (6900, 7800)),
        };

        /// <summary>
        /// A freshly pasted sheet: real words, timing that means nothing (everything crammed into
        /// the first couple of seconds, as a text-only import produces).
        /// </summary>
        private static List<LyricLine> untimedSheet() => new List<LyricLine>
        {
            line("one two", 0, 1000, 900, (0, 450), (450, 900)),
            line("three four", 1000, 2000, 1900, (1000, 1450), (1450, 1900)),
        };

        [Test]
        public void TestUntimedSheetTimedEndToEnd()
        {
            var lines = untimedSheet();
            var queue = TapTimingBuilder.BuildQueue(lines);

            Assert.That(queue, Is.EqualTo(new[]
            {
                new TapTarget(0, 0), new TapTarget(0, 1), new TapTarget(1, 0), new TapTarget(1, 1),
            }));

            var built = TapTimingBuilder.Build(lines, queue, new[] { 5000d, 5500, 6200, 6800 });

            // Each tap is a word START; inside a line a word runs until the next one.
            Assert.That(built[0].Units.Select(u => (u.StartTime, u.EndTime)),
                Is.EqualTo(new[] { (5000d, 5500d), (5500d, 6000d) }));

            // The line's LAST word takes its default width instead of running to the next line:
            // "one" (3 chars) was given 500ms, so 166.67ms a character, and "two" is also 3 chars,
            // so the 200ms gap before the next line survives instead of being sung through.
            Assert.That(built[0].SingEndTime, Is.EqualTo(6000));

            // Boundary invariant: EndTime_i == StartTime_(i+1).
            Assert.That(built[0].StartTime, Is.EqualTo(5000));
            Assert.That(built[0].EndTime, Is.EqualTo(6200));
            Assert.That(built[1].StartTime, Is.EqualTo(6200));

            Assert.That(built[1].Units.Select(u => (u.StartTime, u.EndTime)),
                Is.EqualTo(new[] { (6200d, 6800d), (6800d, 7280d) }));

            // The very last word has no next tap, so it takes its DEFAULT WIDTH at the line's own
            // measured rate: "three" (5 chars) was given 600ms, so 120ms a character, and "four"
            // (4 chars) is 480ms. A flat mean would have given the shorter word the longer one's
            // 600ms; the width scales with what the player has to type.
            Assert.That(built[1].SingEndTime, Is.EqualTo(7280));
            Assert.That(built[1].EndTime, Is.EqualTo(7280 + tail));

            Assert.That(built.SelectMany(l => l.Units).All(u => u.Source == TimingSource.Explicit), Is.True,
                "tapped words are hand timing");
            Assert.That(built.All(l => !l.Estimated), Is.True, "a fully tapped sheet is not estimated");

            // Purity: the input sheet is untouched.
            Assert.That(lines[0].StartTime, Is.EqualTo(0));
            Assert.That(lines[0].Units[0].StartTime, Is.EqualTo(0));
        }

        [Test]
        public void TestNoTapsChangesNothing()
        {
            var lines = timedSheet();
            var built = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines), System.Array.Empty<double>());

            // The very same line objects, so nothing inside them moved either.
            Assert.That(built, Is.EqualTo(lines));
        }

        [Test]
        public void TestMiddleSectionBetweenTimedNeighbours()
        {
            var lines = timedSheet();
            var queue = TapTimingBuilder.BuildQueue(lines, 1, 0, 1, 1);

            var built = TapTimingBuilder.Build(lines, queue, new[] { 3500d, 4200 });

            // The section moves...
            Assert.That(built[1].StartTime, Is.EqualTo(3500));
            Assert.That(built[1].Units.Select(u => (u.StartTime, u.EndTime)),
                Is.EqualTo(new[] { (3500d, 4200d), (4200d, 4900d) }));
            Assert.That(built[1].SingEndTime, Is.EqualTo(4900));

            // ...the line BEFORE it keeps its own timing, only its window end follows the boundary...
            Assert.That(built[0].StartTime, Is.EqualTo(1000));
            Assert.That(built[0].Units.Select(u => (u.StartTime, u.EndTime)),
                Is.EqualTo(new[] { (1000d, 1800d), (1900d, 2800d) }));
            Assert.That(built[0].EndTime, Is.EqualTo(3500));

            // ...and the line AFTER it is left exactly where it was (no collision to resolve).
            Assert.That(built[2].StartTime, Is.EqualTo(6000));
            Assert.That(built[2].EndTime, Is.EqualTo(8000));
            Assert.That(built[2].Units.Select(u => (u.StartTime, u.EndTime)),
                Is.EqualTo(new[] { (6000d, 6800d), (6900d, 7800d) }));
            Assert.That(built[1].EndTime, Is.EqualTo(6000));
        }

        [Test]
        public void TestTapsCollidingWithLaterContentPushItOut()
        {
            var lines = timedSheet();
            var queue = TapTimingBuilder.BuildQueue(lines, 1, 0, 1, 1);

            // The second tap lands past where line 3 currently starts.
            var built = TapTimingBuilder.Build(lines, queue, new[] { 3500d, 6500 });

            Assert.That(built[1].Units[1].StartTime, Is.EqualTo(6500), "the tap wins");

            // Line 3 is pushed just far enough to stay ordered AND to leave the tapped last word
            // ("delta", 5 chars) its guaranteed default width of 5 * DEFAULT_CHAR_MS = 400ms, and
            // nothing more. The guarantee is deliberately the flat default and not this line's own
            // 3000ms-a-word cadence: the shove lands on content the mapper never tapped, so it is
            // bounded by the word's length rather than by how slowly they were tapping.
            Assert.That(built[1].Units[1].EndTime, Is.EqualTo(6900), "the last word is not a 30ms sliver");
            Assert.That(built[2].StartTime, Is.EqualTo(6900));
            Assert.That(built[2].Units[0].StartTime, Is.EqualTo(6900));
            Assert.That(built[2].Units[1].StartTime, Is.EqualTo(6930), "ordering only, no retiming");

            // Boundary invariant survives the push.
            Assert.That(built[1].EndTime, Is.EqualTo(built[2].StartTime));
        }

        [Test]
        public void TestShortWordsPushedByTheTapsKeepAWidth()
        {
            // "I" is over before the pushed line starts, and so is "a", whose line is followed by one with a lead-in.
            var lines = new List<LyricLine>
            {
                line("alpha somewhere", 1000, 3000, 3000, (1000, 2000), (2000, 3000)),
                line("I can", 3000, 4000, 3250, (3000, 3150), (3150, 3250)),
                line("a", 4000, 4100, 4050, (4000, 4050)),
                line("long rest", 4100, 8000, 7000, (6000, 6500), (6500, 7000)),
            };

            var built = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines, 0, 0, 0, 1), new[] { 1050d, 3400 });

            // "somewhere" is guaranteed 9 * DEFAULT_CHAR_MS = 720ms from its tap.
            Assert.That(built[1].Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (4120d, 4150d), (4150d, 4180d) }));
            Assert.That(built[2].Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (4180d, 4210d) }));
            Assert.That(built[3].StartTime, Is.EqualTo(4210), "the lead-in gives way");
            Assert.That(built[3].Units[0], Has.Property(nameof(TimedUnit.StartTime)).EqualTo(6000), "and the words after it stay");
            assertMonotonic(built);
        }

        [Test]
        public void TestWordsBesideTheTapsKeepTheirHoldsAndRests()
        {
            var held = line("take me", 1000, 3000, 3000, (1000, 1500), (1500, 3000));
            held = withUnits(held, held.Units[0], held.Units[1].WithObjects(new WordObjects { Holds = new[] { new WordHold(1, 1900, 2900) } }));

            var paused = new TimedUnit
            {
                Text = "wait", StartTime = 5000, EndTime = 7000, Source = TimingSource.Explicit,
                Pauses = new[] { new WordPause(5100, 5200, 1), new WordPause(6000, 6200, 2) },
            };

            var lines = new List<LyricLine>
            {
                held,
                line("I breathe", 3000, 5000, 4900, (3000, 3300), (3400, 4900)),
                withUnits(line("wait", 5000, 7000, 7000, (5000, 7000)), paused),
            };

            Assert.That(HeldWord.UsableHolds(lines[0].Units[1]), Has.Count.EqualTo(1));
            Assert.That(HeldWord.RestsOf(paused), Has.Count.EqualTo(2));

            // The first tap cuts into "me", the last one pushes "wait".
            var built = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines, 1, 0, 1, 1), new[] { 2850d, 4900 });

            Assert.That(built[0].Units[1].EndTime, Is.EqualTo(2850));
            Assert.That(HeldWord.UsableHolds(built[0].Units[1]).Select(h => (h.StartTime, h.EndTime)), Is.EqualTo(new[] { (1900d, 2850d) }));

            Assert.That(built[2].Units[0].StartTime, Is.GreaterThan(5200));
            Assert.That(HeldWord.RestsOf(built[2].Units[0]).Select(r => (r.StartTime, r.EndTime)), Is.EqualTo(new[] { (6000d, 6200d) }));

            static LyricLine withUnits(LyricLine l, params TimedUnit[] units) => new LyricLine
            {
                RawText = l.RawText, StartTime = l.StartTime, EndTime = l.EndTime, SingEndTime = l.SingEndTime, Units = units,
            };
        }

        [Test]
        public void TestTapsBeforeEarlierContentAreClampedNotReordered()
        {
            var lines = timedSheet();
            var queue = TapTimingBuilder.BuildQueue(lines, 1, 0, 1, 1);

            // Tapping the middle section earlier than the previous line's last word: content before
            // the pass is never moved, so the taps clamp against it and stay ordered.
            var built = TapTimingBuilder.Build(lines, queue, new[] { 500d, 800 });

            Assert.That(built[0].StartTime, Is.EqualTo(1000), "the earlier line does not move");
            Assert.That(built[1].StartTime, Is.GreaterThanOrEqualTo(1900 + TypeBeatEditorOperations.MIN_SPAN_MS));
            Assert.That(built[1].Units[0].StartTime, Is.LessThan(built[1].Units[1].StartTime));
            assertMonotonic(built);
        }

        [Test]
        public void TestFinishingEarlyOnAnUntimedSheetPacesTheRemainder()
        {
            var lines = untimedSheet();
            var queue = TapTimingBuilder.BuildQueue(lines);

            // Only the first line was tapped, then Finish.
            var built = TapTimingBuilder.Build(lines, queue, new[] { 5000d, 5500 });

            Assert.That(built[0].Units.Select(u => u.StartTime), Is.EqualTo(new[] { 5000d, 5500d }));
            Assert.That(built[0].Units.All(u => u.Source == TimingSource.Explicit), Is.True);
            Assert.That(built[0].Estimated, Is.False);

            // The untapped remainder had no usable timing left (it sat before the last tap), so it is
            // paced on at the mean tapped word duration and the line says it is estimated.
            Assert.That(built[1].Units.Select(u => u.StartTime), Is.EqualTo(new[] { 6000d, 6500d }));
            Assert.That(built[1].Units.All(u => u.Source == TimingSource.Interpolated), Is.True);
            Assert.That(built[1].Estimated, Is.True);
            assertMonotonic(built);
        }

        [Test]
        public void TestFinishingEarlyKeepsStillValidExistingTiming()
        {
            var lines = timedSheet();
            var queue = TapTimingBuilder.BuildQueue(lines);

            // One tap, right at the top of the song. Everything after it still sits later than the
            // tap, so it is left exactly as it was rather than being paced over.
            var built = TapTimingBuilder.Build(lines, queue, new[] { 1100d });

            Assert.That(built[0].Units[0].StartTime, Is.EqualTo(1100));
            Assert.That(built[0].Units[1].StartTime, Is.EqualTo(1900));
            Assert.That(built[1].StartTime, Is.EqualTo(3000));
            Assert.That(built[2].StartTime, Is.EqualTo(6000));
            Assert.That(built.All(l => !l.Estimated), Is.True, "nothing had to be guessed");
        }

        [Test]
        public void TestWordRunInsideOneLine()
        {
            var lines = timedSheet();

            // Only the second word of line 2 was selected.
            var queue = TapTimingBuilder.BuildQueue(lines, 1, 1, 1, 1);
            Assert.That(queue, Is.EqualTo(new[] { new TapTarget(1, 1) }));

            var built = TapTimingBuilder.Build(lines, queue, new[] { 4600d });

            Assert.That(built[1].StartTime, Is.EqualTo(3000), "the line boundary is not part of the pass");
            Assert.That(built[1].Units[0].StartTime, Is.EqualTo(3000), "the untouched word keeps its timing");
            Assert.That(built[1].Units[1].StartTime, Is.EqualTo(4600));

            // The single tapped word is the last of its line, so it takes the default word duration.
            Assert.That(built[1].Units[1].EndTime, Is.EqualTo(4600 + TapTimingBuilder.DEFAULT_WORD_MS));
            Assert.That(built[1].Units[1].Source, Is.EqualTo(TimingSource.Explicit));
            Assert.That(built[1].Units[0].Source, Is.EqualTo(TimingSource.Explicit));
        }

        [Test]
        public void TestLastWordWidthScalesWithItsCharacterCount()
        {
            // Two lines tapped at the SAME cadence (200ms per two-character word, so 100ms a
            // character), differing only in how long their last word is.
            var lines = new List<LyricLine>
            {
                line("aa bb cccc", 0, 1000, 900, (0, 300), (300, 600), (600, 900)),
                line("aa bb cc", 1000, 2000, 1900, (1000, 1300), (1300, 1600), (1600, 1900)),
            };

            var built = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines),
                new[] { 1000d, 1200, 1400, 5000, 5200, 5400 });

            // Inside a line a word still runs to the next word, unchanged.
            Assert.That(built[0].Units.Select(u => (u.StartTime, u.EndTime)).Take(2),
                Is.EqualTo(new[] { (1000d, 1200d), (1200d, 1400d) }));

            // The last word has no next word of its own line, so it takes the line's rate times its
            // own character count: 4 chars -> 400ms, 2 chars -> 200ms, at the same 100ms a char.
            Assert.That(built[0].Units[^1].EndTime - built[0].Units[^1].StartTime, Is.EqualTo(400));
            Assert.That(built[1].Units[^1].EndTime - built[1].Units[^1].StartTime, Is.EqualTo(200));

            // Backlog 246: the line's sung end is its last word's end, so it follows the widening.
            Assert.That(built[0].SingEndTime, Is.EqualTo(1800));
            Assert.That(built[1].SingEndTime, Is.EqualTo(5600));
            Assert.That(built[1].EndTime, Is.EqualTo(5600 + tail));
            assertMonotonic(built);
        }

        [Test]
        public void TestLastWordFallsBackToTheDefaultCharRate()
        {
            // Nothing to measure a cadence from: one tap, on the last word of its line, with the
            // word before it untouched. The width is then the flat per-character default.
            var lines = new List<LyricLine>
            {
                line("alpha go", 1000, 3000, 2800, (1000, 1800), (1900, 2800)),
                line("omega", 3000, 5000, 4800, (3000, 4800)),
            };

            var built = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines, 0, 1, 0, 1), new[] { 2000d });

            // "go" is TWO characters, so the old flat DEFAULT_WORD_MS would have been 2.5x too wide.
            Assert.That(TapTimingBuilder.DEFAULT_WORD_MS, Is.EqualTo(5 * TapTimingBuilder.DEFAULT_CHAR_MS),
                "the flat default is the per-char default at the mean English word length");
            Assert.That(built[0].Units[1].EndTime, Is.EqualTo(2000 + 2 * TapTimingBuilder.DEFAULT_CHAR_MS));
            Assert.That(built[0].SingEndTime, Is.EqualTo(2000 + 2 * TapTimingBuilder.DEFAULT_CHAR_MS));

            // The default is small enough that the line behind it never has to move for it.
            Assert.That(built[1].StartTime, Is.EqualTo(3000));
            assertMonotonic(built);
        }

        [Test]
        public void TestLastWordIsNotSquashedByUntimedContentBehindIt()
        {
            // The reported bug: ONE line of a freshly pasted sheet is tap-timed. Everything behind
            // the pass still carries the import's meaningless times, so the ordering pass used to
            // drop the next line MIN_SPAN_MS after the final tap and leave the last word a 30ms
            // sliver. It now clears the word's default width first.
            var lines = untimedSheet();
            var built = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines, 0, 0, 0, 1), new[] { 5000d, 5500 });

            double width = built[0].Units[1].EndTime - built[0].Units[1].StartTime;

            Assert.That(width, Is.EqualTo(3 * TapTimingBuilder.DEFAULT_CHAR_MS), "\"two\" is three characters");
            Assert.That(width, Is.GreaterThan(TypeBeatEditorOperations.MIN_SPAN_MS));
            Assert.That(built[0].SingEndTime, Is.EqualTo(built[0].Units[1].EndTime));

            // The untimed line behind it is only ORDERED, never retimed: it lands exactly where the
            // room ran out and keeps its own shape from there.
            Assert.That(built[1].StartTime, Is.EqualTo(5500 + 3 * TapTimingBuilder.DEFAULT_CHAR_MS));
            assertMonotonic(built);
        }

        [Test]
        public void TestLastWordNeverPushesOverTheNextTap()
        {
            // The mapper tapped the next line's first word 100ms after the line's last word: that is
            // what they sang, so the word is 100ms and nothing moves. The width is a default for
            // when there is nothing better, never an override of a tap.
            var lines = untimedSheet();
            var built = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines), new[] { 5000d, 5500, 5600, 6200 });

            Assert.That(built[0].Units[1].EndTime, Is.EqualTo(5600));
            Assert.That(built[1].StartTime, Is.EqualTo(5600));
            Assert.That(built[1].Units[0].StartTime, Is.EqualTo(5600));
            assertMonotonic(built);
        }

        [Test]
        public void TestRetimedWordKeepsSubdivisionsOnlyWhenTapsCoveredThem()
        {
            var lines = timedSheet();

            // Give the first word of line 2 a subdivision, as the editor's D key would.
            var withBoundary = lines[1].Units.ToArray();
            withBoundary[0] = new TimedUnit
            {
                Text = withBoundary[0].Text,
                StartTime = withBoundary[0].StartTime,
                EndTime = withBoundary[0].EndTime,
                Source = TimingSource.Explicit,
                SyllableBoundaries = new[] { 3600d },
            };
            lines[1] = new LyricLine
            {
                RawText = lines[1].RawText,
                StartTime = lines[1].StartTime,
                EndTime = lines[1].EndTime,
                SingEndTime = lines[1].SingEndTime,
                Units = withBoundary,
            };

            // The subdivided word now asks for TWO taps, so this queue is three slots, not two.
            var queue = TapTimingBuilder.BuildQueue(lines, 1, 0, 1, 1);
            Assert.That(queue, Is.EqualTo(new[] { new TapTarget(1, 0, 0), new TapTarget(1, 0, 1), new TapTarget(1, 1) }));

            // BOTH of the word's syllables were tapped, so the taps SET the subdivision: the old
            // 3600 mark is replaced by the 4200 the mapper actually sang.
            var covered = TapTimingBuilder.Build(lines, queue, new[] { 3500d, 4200 });
            Assert.That(covered[1].Units[0].StartTime, Is.EqualTo(3500));
            Assert.That(covered[1].Units[0].SyllableBoundaries, Is.EqualTo(new[] { 4200d }));

            // The mapper finished after the word's FIRST syllable: the word moved wholesale but its
            // second syllable never got a time, so the old mark is meaningless and goes.
            var partial = TapTimingBuilder.Build(lines, queue, new[] { 3500d });
            Assert.That(partial[1].Units[0].StartTime, Is.EqualTo(3500));
            Assert.That(partial[1].Units[0].SyllableBoundaries, Is.Empty, "the second syllable was never tapped");
            Assert.That(partial[1].Units[1].StartTime, Is.EqualTo(4300), "the untapped word kept its still-valid time");

            // Two of three syllables tapped: the cuts are not complete, so none are kept.
            var three = subdividedSheet();
            var twoOfThree = TapTimingBuilder.Build(three, TapTimingBuilder.BuildQueue(three, 0, 0, 0, 1), new[] { 1000d, 1250 });
            Assert.That(twoOfThree[0].Units[0].SyllableBoundaries, Is.Empty);

            // A word the pass never touched keeps everything about it.
            var untouched = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines, 0, 0, 0, 1), new[] { 1000d, 1900 });
            Assert.That(untouched[1].Units[0].SyllableBoundaries, Is.EqualTo(new[] { 3600d }));
        }

        [Test]
        public void TestSyllableTapsSetTheWordsSubdivisionTimes()
        {
            var lines = subdividedSheet();
            var queue = TapTimingBuilder.BuildQueue(lines, 0, 0, 0, 1);

            // remember start / -mem / -ber, then "me". The old boundaries (1300, 1550) are replaced
            // outright by what was tapped, so the caret sweeps at the speed the mapper sang.
            var built = TapTimingBuilder.Build(lines, queue, new[] { 1000d, 1250, 1600, 2000 });

            Assert.That(built[0].Units[0].StartTime, Is.EqualTo(1000));
            Assert.That(built[0].Units[0].EndTime, Is.EqualTo(2000), "the word runs to the next word's start");

            // Taps comfortably inside the word pass through untouched: segments of 250, 350 and
            // 400ms, which is what save/decode must reproduce exactly.
            Assert.That(built[0].Units[0].SyllableBoundaries, Is.EqualTo(new[] { 1250d, 1600d }));

            // The undivided word alongside it takes no boundaries at all.
            Assert.That(built[0].Units[1].StartTime, Is.EqualTo(2000));
            Assert.That(built[0].Units[1].SyllableBoundaries, Is.Empty);

            // Nothing outside the pass moved.
            Assert.That(built[1].Units[0].StartTime, Is.EqualTo(3000));
            assertMonotonic(built);
        }

        [Test]
        public void TestPacedWordDropsTheSubdivisionsItsTapsNeverCovered()
        {
            var lines = new List<LyricLine>
            {
                line("one two", 0, 1000, 900, (0, 450), (450, 900)),
                subdivide(line("remember me", 1000, 2000, 1900, (1000, 1450), (1450, 1900)), 0, 1150, 1300),
            };

            // Only the first line was tapped; the rest is paced on and never got a syllable time.
            var built = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines), new[] { 5000d, 5400 });

            Assert.That(built[1].Units[0].StartTime, Is.EqualTo(5800), "paced on at the mean tapped word duration");
            Assert.That(built[1].Units[0].SyllableBoundaries, Is.Empty, "a paced word's old sub-word marks mean nothing");
            Assert.That(built[1].Units[0].Source, Is.EqualTo(TimingSource.Interpolated));
            Assert.That(built[1].Estimated, Is.True);
        }

        [Test]
        public void TestPacingMeasuresWordsNotSyllables()
        {
            var lines = subdividedSheet();

            // Four taps for line 1, but only two of them are WORD starts (4000 and 4500), so the
            // untapped tail is paced at 500ms per word. Measuring the mean over all four taps would
            // give 167ms and cram the rest of the sheet into a third of the time.
            var built = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines), new[] { 4000d, 4100, 4200, 4500 });

            Assert.That(built[1].Units[0].StartTime, Is.EqualTo(5000));
            Assert.That(built[1].Units[1].StartTime, Is.EqualTo(5500));
        }

        [Test]
        public void TestSyllableTapsAreFittedInsideTheFinalWordSpan()
        {
            var lines = subdividedSheet();
            var queue = TapTimingBuilder.BuildQueue(lines, 0, 0, 0, 1);

            // Defensive: syllable taps handed in past the word's own end (a caller that did not
            // order them) still come out strictly inside it, ascending and spaced, because that is
            // what TimedUnit.SyllableBoundaries promises and what the encoder round-trips.
            var built = TapTimingBuilder.Build(lines, queue, new[] { 1000d, 1700, 1750, 1100 });

            var unit = built[0].Units[0];
            Assert.That(unit.StartTime, Is.EqualTo(1000));
            Assert.That(unit.EndTime, Is.EqualTo(1100));
            Assert.That(unit.SyllableBoundaries, Is.EqualTo(new[] { 1060d, 1080d }));

            foreach (double boundary in unit.SyllableBoundaries)
            {
                Assert.That(boundary, Is.GreaterThan(unit.StartTime));
                Assert.That(boundary, Is.LessThan(unit.EndTime));
            }
        }

        [Test]
        public void TestALastWordLastsPastItsLastSyllable()
        {
            var sung = subdivide(line("hold on remember", 0, 1000, 900, (0, 300), (300, 600), (600, 900)), 2, 700, 800);
            double[] taps = { 1000, 1200, 1400, 2200, 3000 };

            // Nothing behind it: "ber" gets its three letters at the line's 400 ms for six.
            var alone = build(taps, line("later", 9000, 10000, 9900, (9000, 9900)));
            Assert.That(alone[0].Units[2].SyllableBoundaries, Is.EqualTo(new[] { 2200d, 3000 }));
            Assert.That(alone[0].Units[2].EndTime, Is.EqualTo(3200).Within(1e-6));

            // An untapped line that would begin in the middle of the word is moved behind it.
            var pushed = build(taps, line("later", 2500, 4000, 3900, (2500, 3900)));
            Assert.That(pushed[0].Units[2].SyllableBoundaries, Is.EqualTo(new[] { 2200d, 3000 }));
            Assert.That(pushed[1].StartTime, Is.EqualTo(3200).Within(1e-6));

            // The next line's tap still ends it.
            var tapped = build(taps.Append(3100).ToArray(), line("later", 9000, 10000, 9900, (9000, 9900)));
            Assert.That(tapped[0].Units[2].SyllableBoundaries, Is.EqualTo(new[] { 2200d, 3000 }));
            Assert.That(tapped[0].Units[2].EndTime, Is.EqualTo(3100));

            IReadOnlyList<LyricLine> build(double[] times, LyricLine next)
            {
                var lines = new[] { sung, next };
                var built = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines, 0, 0, times.Length > 5 ? 1 : 0, 2), times);
                assertMonotonic(built);
                return built;
            }
        }

        [Test]
        public void TestAHeldLastWordLastsUntilTheRelease()
        {
            var sung = line("my love", 0, 1000, 900, (0, 450), (450, 900));

            // At the line's 100 ms a letter "love" would be over at 1600.
            var alone = build(line("later", 9000, 10000, 9900, (9000, 9900)), 4200);
            Assert.That(alone[0].Units[1].EndTime, Is.EqualTo(4200 + TypeBeatEditorOperations.MIN_SYLLABLE_MS), "\"ove\" still has a moment");
            Assert.That(holds(alone), Is.EqualTo(new[] { new WordHold(0, 1200, 4200) }));

            // An untapped line it was sung over is moved behind it...
            var pushed = build(line("later", 2500, 6000, 5900, (2500, 5900)), 4200);
            Assert.That(holds(pushed), Is.EqualTo(new[] { new WordHold(0, 1200, 4200) }));
            Assert.That(pushed[1].StartTime, Is.EqualTo(4200 + TypeBeatEditorOperations.MIN_SYLLABLE_MS));

            // ...but not for a key let go a moment too late, nor when the next line was tapped.
            var late = build(line("later", 4100, 6000, 5900, (4100, 5900)), 4200);
            Assert.That(holds(late), Is.EqualTo(new[] { new WordHold(0, 1200, 4100 - TypeBeatEditorOperations.MIN_SYLLABLE_MS) }));
            Assert.That(late[1].StartTime, Is.EqualTo(4100));

            var tapped = build(line("later", 9000, 10000, 9900, (9000, 9900)), 4200, 4200);
            Assert.That(holds(tapped), Is.EqualTo(new[] { new WordHold(0, 1200, 4200 - TypeBeatEditorOperations.MIN_SYLLABLE_MS) }));
            Assert.That(tapped[1].StartTime, Is.EqualTo(4200));

            IReadOnlyList<LyricLine> build(LyricLine next, double release, params double[] nextTaps)
            {
                var lines = new[] { sung, next };
                var queue = TapTimingBuilder.BuildQueue(lines, 0, 0, nextTaps.Length, 1);
                var built = TapTimingBuilder.Build(lines, queue, new[] { 1000d, 1200 }.Concat(nextTaps).ToArray(), new double?[] { null, release, null });
                assertMonotonic(built);
                return built;
            }

            static IReadOnlyList<WordHold> holds(IReadOnlyList<LyricLine> built) => HeldWord.UsableHolds(built[0].Units[1]);
        }

        [Test]
        public void TestAHoldFollowsItsSyllableWhenTheWordIsTappedAgain()
        {
            var sheet = subdividedSheet()[0];
            var hold = new WordHold(0, 1000, 1280) { Ticks = new[] { 1100d } };

            var lines = new[]
            {
                new LyricLine
                {
                    RawText = sheet.RawText, StartTime = sheet.StartTime, EndTime = sheet.EndTime, SingEndTime = sheet.SingEndTime,
                    Units = new[] { sheet.Units[0].WithObjects(new WordObjects { Holds = new[] { hold } }), sheet.Units[1] },
                },
            };
            Assert.That(HeldWord.UsableHolds(lines[0].Units[0]), Has.Count.EqualTo(1));

            // "re" is a third shorter than before, the word as a whole longer.
            var word = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines), new[] { 5000d, 5200, 5600, 6000 })[0].Units[0];

            Assert.That(word.SyllableBoundaries, Is.EqualTo(new[] { 5200d, 5600 }));
            Assert.That(word.Objects.Holds.Single().EndTime, Is.EqualTo(5000 + 200 * 280 / 300d).Within(1e-6));
            Assert.That(word.Objects.Holds.Single().Ticks, Has.Count.EqualTo(1));
            Assert.That(HeldWord.UsableHolds(word), Is.EqualTo(word.Objects.Holds));
        }

        [Test]
        public void TestAHoldPastManyUntappedWordsMovesThemWhole()
        {
            // Sung over a whole line that was timed already: the line moves as it is, the gap behind it takes up the rest.
            var sheet = new[]
            {
                line("my love", 1000, 2300, 1600, (1000, 1200), (1200, 1600)),
                line("you were always", 2300, 6000, 3700, (2500, 2900), (2900, 3300), (3300, 3700)),
                line("on my mind", 6000, 8000, 7200, (6100, 6400), (6400, 6800), (6800, 7200)),
            };
            var built = build(sheet, 1, new[] { 1000d, 1200 }, 4200);
            Assert.That(spans(built[1]), Is.EqualTo(new[] { (4420d, 4820d), (4820, 5220), (5220, 5620) }));
            Assert.That(spans(built[2]), Is.EqualTo(spans(sheet[2])));
            Assert.That(built[2].StartTime, Is.EqualTo(6000));

            // With less room behind it the next line gives up its lead-in before it moves.
            sheet[2] = line("on my mind", 5400, 8000, 6700, (5600, 5900), (5900, 6300), (6300, 6700));
            built = build(sheet, 1, new[] { 1000d, 1200 }, 4200);
            Assert.That(built[2].StartTime, Is.EqualTo(5620));
            Assert.That(spans(built[2]), Is.EqualTo(new[] { (5620d, 5920d), (5920, 6320), (6320, 6720) }));

            // The same inside a line of which only one word is timed again.
            sheet = new[] { line("my love is gone away", 1000, 9000, 3000, (1000, 1200), (1200, 1600), (1600, 2000), (2000, 2500), (2500, 3000)) };
            var queue = new[] { new TapTarget(0, 1) };
            built = TapTimingBuilder.Build(sheet, queue, new[] { 1200d }, new double?[] { 3200 });
            assertMonotonic(built);
            Assert.That(spans(built[0]).Skip(2), Is.EqualTo(new[] { (3220d, 3620d), (3620, 4120), (4120, 4620) }));

            static IReadOnlyList<LyricLine> build(LyricLine[] lines, int lastUnit, double[] taps, double release)
            {
                var result = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines, 0, 0, 0, lastUnit), taps, new double?[] { null, release });
                assertMonotonic(result);
                return result;
            }
        }

        /// <summary>How long a word was held says nothing about the letters of the line's last word.</summary>
        [Test]
        public void TestAHeldWordDoesNotStretchTheLastOne()
        {
            // "my" is held for two seconds. The other two words take 300 ms each, for seven letters.
            Assert.That(lastWidth("oh my sweet love", new[] { 1000d, 1300, 3500, 3800 }, 1), Is.EqualTo(4 * 600d / 7).Within(0.01));

            // Nothing but the held word to go by.
            Assert.That(lastWidth("my love", new[] { 1000d, 3200 }, 0), Is.EqualTo(4 * TapTimingBuilder.DEFAULT_CHAR_MS));

            static double lastWidth(string text, double[] taps, int held)
            {
                var sheet = new[] { line(text, 1000, 20000, 1800, taps.Select((_, i) => (1000d + i * 200, 1200d + i * 200)).ToArray()) };
                var releases = taps.Select((t, i) => i == held ? t + 2000 : (double?)null).ToArray();
                var built = TapTimingBuilder.Build(sheet, TapTimingBuilder.BuildQueue(sheet, 0, 0, 0, taps.Length - 1), taps, releases);
                return built[0].Units[^1].EndTime - built[0].Units[^1].StartTime;
            }
        }

        [Test]
        public void TestThePassFinishedAfterAHoldIsPacedOnFromTheRelease()
        {
            // Twelve words nobody has timed, four tapped 400 ms apart and the fourth held.
            var lines = Enumerable.Range(0, 3)
                                  .Select(l => line("one two six ten", l * 400, l * 400 + 400, l * 400 + 400,
                                      Enumerable.Range(0, 4).Select(w => (l * 400 + w * 100d, l * 400 + w * 100d + 100)).ToArray())).ToArray();
            var built = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines), new[] { 5000d, 5400, 5800, 6200 }, new double?[] { null, null, null, 9500 });

            assertMonotonic(built);
            Assert.That(HeldWord.UsableHolds(built[0].Units[3]).Single().EndTime, Is.EqualTo(9500));
            Assert.That(built.Skip(1).SelectMany(l => l.Units).Select(u => u.StartTime), Is.EqualTo(Enumerable.Range(1, 8).Select(i => 9500d + i * 400)));

            // Paced past the end of the timed part, they move the line behind it whole.
            var timed = new[]
            {
                line("my love is", 1000, 2300, 2000, (1000, 1200), (1200, 1600), (1600, 2000)),
                line("you were always", 2300, 6000, 3700, (2500, 2900), (2900, 3300), (3300, 3700)),
            };
            built = TapTimingBuilder.Build(timed, TapTimingBuilder.BuildQueue(timed, 0, 0, 0, 2), new[] { 1000d, 1200 }, new double?[] { null, 3200 });

            assertMonotonic(built);
            Assert.That(built[0].Units[2].StartTime, Is.EqualTo(3400));
            Assert.That(spans(built[1]).Select(s => s.end - s.start), Is.EqualTo(new[] { 400d, 400, 400 }));
        }

        [Test]
        public void TestSyllablesTappedPastTheNextWordMoveIt()
        {
            // Only "remember" is timed, and sung on past where "me" (1900 to 2800) begins.
            var lines = subdividedSheet();
            var built = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines, 0, 0, 0, 0), new[] { 1000d, 1500, 2200 });

            Assert.That(built[0].Units[0].SyllableBoundaries, Is.EqualTo(new[] { 1500d, 2200 }));
            Assert.That(built[0].Units[1].StartTime, Is.EqualTo(2200 + TypeBeatEditorOperations.MIN_SYLLABLE_MS));
            assertMonotonic(built);

            // Sung past more than one word, they keep their widths until a gap takes the push up.
            var longer = new[] { subdivide(line("remember me now then", 1000, 9000, 4000, (1000, 1500), (1500, 1800), (1800, 2100), (3000, 4000)), 0, 1200, 1300) };
            built = TapTimingBuilder.Build(longer, TapTimingBuilder.BuildQueue(longer, 0, 0, 0, 0), new[] { 1000d, 1500, 2200 });

            Assert.That(spans(built[0]).Skip(1), Is.EqualTo(new[] { (2220d, 2520d), (2520, 2820), (3000, 4000) }));
            assertMonotonic(built);
        }

        [Test]
        public void TestWordLeftTooNarrowForItsSyllablesKeepsNone()
        {
            var lines = subdividedSheet();
            var queue = TapTimingBuilder.BuildQueue(lines, 0, 0, 0, 1);

            // Every tap crammed into 15ms: after collision clamping the word is MIN_SPAN_MS wide,
            // which cannot hold three syllables of MIN_SYLLABLE_MS each, so it holds none.
            var built = TapTimingBuilder.Build(lines, queue, new[] { 1000d, 1005, 1010, 1015 });

            Assert.That(built[0].Units[0].EndTime - built[0].Units[0].StartTime,
                Is.EqualTo(TypeBeatEditorOperations.MIN_SPAN_MS));
            Assert.That(built[0].Units[0].SyllableBoundaries, Is.Empty, "no room for three syllables");
            assertMonotonic(built);
        }

        [Test]
        public void TestTheTappedSyllablesAreTheWordsOwn()
        {
            // The pieces the timeline prints and the engine judges by, not equal shares of the letters.
            Assert.That(syllables("remember", 3), Is.EqualTo(new[] { "re", "mem", "ber" }));
            Assert.That(syllables("remember", 3, 3, 6), Is.EqualTo(new[] { "rem", "emb", "er" }), "cut by hand");
            Assert.That(syllables("me", 1), Is.EqualTo(new[] { "me" }));

            // Nothing is lost however many ways a word is cut, a word too short for its cuts included.
            foreach (string word in new[] { "remember", "hey!", "don't", "a", "rhythm", "fire" })
            {
                for (int count = 1; count <= 4; count++)
                    Assert.That(string.Concat(syllables(word, count)), Is.EqualTo(word), $"{word} split {count} ways");
            }

            static string[] syllables(string text, int count, params int[] splits)
            {
                var unit = new TimedUnit
                {
                    Text = text, StartTime = 1000, EndTime = 2000, SyllableSplits = splits,
                    SyllableBoundaries = Enumerable.Range(1, count - 1).Select(i => 1000d + 100 * i).ToArray(),
                };
                var line = new LyricLine { RawText = text, StartTime = 1000, EndTime = 2000, SingEndTime = 2000, Units = new[] { unit } };
                var session = new TapTimingSession(new[] { line }, TapTimingBuilder.BuildQueue(new[] { line }));

                return Enumerable.Range(0, session.Queue.Count).Select(session.SyllableTextAt).ToArray();
            }
        }

        [Test]
        public void TestTapsOutOfOrderAreClampedNotAccepted()
        {
            var lines = untimedSheet();

            // The builder is defensive: a caller handing it non-monotonic times still gets an
            // ordered, non-degenerate sheet rather than an inverted one.
            var built = TapTimingBuilder.Build(lines, TapTimingBuilder.BuildQueue(lines), new[] { 5000d, 4000, 4500, 9000 });

            assertMonotonic(built);
            Assert.That(built[0].Units[0].StartTime, Is.EqualTo(5000));
        }

        [Test]
        public void TestEmptySheetAndEmptyQueue()
        {
            Assert.That(TapTimingBuilder.Build(new List<LyricLine>(), new List<TapTarget>(), new[] { 1000d }), Is.Empty);

            var lines = timedSheet();
            var built = TapTimingBuilder.Build(lines, new List<TapTarget>(), new[] { 1000d });
            Assert.That(built, Is.EqualTo(lines));
        }

        [Test]
        public void TestBuildQueueSpansCtrlPickedGaps()
        {
            var lines = timedSheet();

            // Lines 1 and 3 picked with ctrl: the queue covers the contiguous span between them,
            // because taps are continuous in time and cannot skip the middle.
            var queue = TapTimingBuilder.BuildQueue(lines, 0, 0, 2, 1);
            Assert.That(queue, Has.Count.EqualTo(6));
            Assert.That(queue[2], Is.EqualTo(new TapTarget(1, 0)));
        }

        private static (double start, double end)[] spans(LyricLine line) => line.Units.Select(u => (u.StartTime, u.EndTime)).ToArray();

        /// <summary>Every line and word start is ordered, and no line or word is inverted.</summary>
        private static void assertMonotonic(IReadOnlyList<LyricLine> built)
        {
            double previous = double.NegativeInfinity;

            for (int i = 0; i < built.Count; i++)
            {
                var l = built[i];

                Assert.That(l.StartTime, Is.GreaterThan(previous), $"line {i} start out of order");
                Assert.That(l.SingEndTime, Is.GreaterThanOrEqualTo(l.StartTime), $"line {i} sung end inverted");
                Assert.That(l.EndTime, Is.GreaterThanOrEqualTo(l.SingEndTime), $"line {i} window end inverted");

                if (i + 1 < built.Count)
                    Assert.That(l.EndTime, Is.EqualTo(built[i + 1].StartTime), $"boundary invariant broken after line {i}");

                double cursor = l.StartTime;

                foreach (var u in l.Units)
                {
                    Assert.That(u.StartTime, Is.GreaterThanOrEqualTo(cursor), $"line {i} words out of order");
                    Assert.That(u.EndTime, Is.GreaterThanOrEqualTo(u.StartTime), $"line {i} word inverted");
                    Assert.That(u.EndTime, Is.LessThanOrEqualTo(l.EndTime), $"line {i} word spills past the line");
                    cursor = u.EndTime;
                }

                previous = l.StartTime;
            }
        }

        [Test]
        public void TestTheOriginalScriptSurvivesAPass()
        {
            TimedUnit word(string text, string original, double start, double end) => new TimedUnit
            {
                Text = text,
                Original = original,
                OriginalSplits = new[] { new OriginalLyricSplit(2, 1) },
                StartTime = start,
                EndTime = end,
                Source = TimingSource.Explicit,
            };

            LyricLine japanese(double start) => new LyricLine
            {
                RawText = "yoru kakeru",
                StartTime = start,
                EndTime = start + 2000,
                SingEndTime = start + 1000,
                Original = "夜に駆ける",
                Units = new[] { word("yoru", "夜に", start, start + 500), word("kakeru", "駆ける", start + 500, start + 1000) },
                UnromanisedWords = new[] { new UnromanisedWord(2, "よ", start + 1000, start + 1200) },
            };

            var before = new[] { japanese(1000), japanese(3000) };
            var after = TapTimingBuilder.Build(before, TapTimingBuilder.BuildQueue(before, 0, 0, 0, 1), new double[] { 1300, 1700 });

            Assert.That(after.Select(l => l.Original), Is.EqualTo(before.Select(l => l.Original)));
            Assert.That(after.SelectMany(l => l.Units).Select(u => u.Original), Is.EqualTo(before.SelectMany(l => l.Units).Select(u => u.Original)));
            Assert.That(after.SelectMany(l => l.Units).SelectMany(u => u.OriginalSplits), Is.EqualTo(before.SelectMany(l => l.Units).SelectMany(u => u.OriginalSplits)));

            // The word nobody has romanised yet is never tapped: it moves with its line, and stays where it was on the other.
            Assert.That(after.SelectMany(l => l.UnromanisedWords), Is.EqualTo(new[]
            {
                new UnromanisedWord(2, "よ", 2300, 2500),
                new UnromanisedWord(2, "よ", 4000, 4200),
            }));
        }
    }
}

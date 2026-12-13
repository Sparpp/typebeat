// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// A review flag snapshots what it points at, and the resolver finds that thing again after the owner edits the
    /// map: through retimes, lines inserted and deleted, identical repeated lines, retyped and split words, a global
    /// offset and changed subdivisions, without jumping to a look-alike elsewhere in the song.
    /// </summary>
    [TestFixture]
    public class ReviewAnchorResolverTest
    {
        private const double word_ms = 400;

        /// <summary>A line of <paramref name="words"/> from <paramref name="start"/>, each word 400ms, back to back.</summary>
        private static LyricLine line(double start, params string[] words) => new LyricLine
        {
            RawText = string.Join(' ', words),
            StartTime = start,
            EndTime = start + words.Length * word_ms + 200,
            SingEndTime = start + words.Length * word_ms,
            Units = words.Select((w, i) => new TimedUnit { Text = w, StartTime = start + i * word_ms, EndTime = start + (i + 1) * word_ms }).ToArray(),
        };

        /// <summary><paramref name="source"/> with its unit <paramref name="index"/> replaced by <paramref name="replacement"/>.</summary>
        private static LyricLine withUnit(LyricLine source, int index, TimedUnit replacement)
        {
            var units = source.Units.ToArray();
            units[index] = replacement;

            return new LyricLine
            {
                RawText = string.Join(' ', units.Select(u => u.Text)),
                StartTime = source.StartTime,
                EndTime = source.EndTime,
                SingEndTime = source.SingEndTime,
                Units = units,
            };
        }

        private static LyricLine shifted(LyricLine source, double offset) => new LyricLine
        {
            RawText = source.RawText,
            StartTime = source.StartTime + offset,
            EndTime = source.EndTime + offset,
            SingEndTime = source.SingEndTime + offset,
            Units = source.Units.Select(u => new TimedUnit
            {
                Text = u.Text,
                StartTime = u.StartTime + offset,
                EndTime = u.EndTime + offset,
                SyllableBoundaries = u.SyllableBoundaries.Select(b => b + offset).ToArray(),
            }).ToArray(),
        };

        private static TimedUnit unit(string text, double start, double end, params double[] boundaries) =>
            new TimedUnit { Text = text, StartTime = start, EndTime = end, SyllableBoundaries = boundaries };

        private static ResolvedAnchor resolve(APIMapReviewFlag flag, params LyricLine[] lines) => ReviewAnchorResolver.Resolve(flag, lines);

        private static void assertWord(ResolvedAnchor anchor, ReviewAnchorState state, int lineIndex, int unitIndex, int boundaryIndex = -1) =>
            Assert.That(anchor, Is.EqualTo(new ResolvedAnchor(state, lineIndex, 1, unitIndex, boundaryIndex)));

        [Test]
        public void TestATimingOnlyFixStaysExact()
        {
            var before = new[] { line(0, "we", "were", "young"), line(2000, "the", "company", "calls") };
            var flag = ReviewAnchors.CaptureWord(before, 1, 1, ReviewFlagPart.End);

            var company = before[1].Units[1];
            var after = new[] { before[0], withUnit(before[1], 1, unit("company", company.StartTime + 150, company.EndTime - 126)) };

            assertWord(resolve(flag, after), ReviewAnchorState.Exact, 1, 1);
        }

        [Test]
        public void TestALineInsertedAboveFollowsTheWord()
        {
            var before = new[] { line(0, "we", "were", "young"), line(2000, "the", "company", "calls") };
            var flag = ReviewAnchors.CaptureWord(before, 1, 1, ReviewFlagPart.Start);

            var after = new[] { line(-1500, "intro"), before[0], before[1] };

            assertWord(resolve(flag, after), ReviewAnchorState.Moved, 2, 1);
        }

        [Test]
        public void TestIdenticalChorusLinesWithALineDeletedAbove()
        {
            var before = new[]
            {
                line(0, "hello", "there"),
                line(5000, "la", "la", "love"),
                line(10000, "good", "night"),
                line(15000, "la", "la", "love"),
            };
            var flag = ReviewAnchors.CaptureWord(before, 3, 2, ReviewFlagPart.Whole);

            var after = new[] { before[1], before[2], before[3] };

            // The second chorus, now line 2; the first is the same text 10s earlier and must not win.
            assertWord(resolve(flag, after), ReviewAnchorState.Moved, 2, 2);
        }

        [Test]
        public void TestARetypedWordThatAlsoAppearsInAnIdenticalChorusLine()
        {
            var before = new[]
            {
                line(0, "I", "wanna", "dance"),
                line(3000, "with", "somebody"),
                line(6000, "I", "wanna", "dance"),
            };
            var flag = ReviewAnchors.CaptureWord(before, 0, 1, ReviewFlagPart.Whole);

            var wanna = before[0].Units[1];
            var after = new[] { withUnit(before[0], 1, unit("gonna", wanna.StartTime, wanna.EndTime)), before[1], before[2] };

            // The chorus line further on still says "wanna" within reach; the flag stays on the retyped word.
            assertWord(resolve(flag, after), ReviewAnchorState.Changed, 0, 1);
        }

        [Test]
        public void TestAWordSplitInTwoWithARepeatElsewhere()
        {
            var before = new[] { line(0, "I", "wanna", "go"), line(4000, "you", "wanna", "stay") };
            var flag = ReviewAnchors.CaptureWord(before, 0, 1, ReviewFlagPart.Whole);

            var split = new LyricLine
            {
                RawText = "I wan na go",
                StartTime = 0,
                EndTime = before[0].EndTime,
                SingEndTime = before[0].SingEndTime,
                Units = new[] { unit("I", 0, 400), unit("wan", 400, 600), unit("na", 600, 800), unit("go", 800, 1200) },
            };

            assertWord(resolve(flag, split, before[1]), ReviewAnchorState.Changed, 0, 1);
        }

        [Test]
        public void TestALinesLyricsFixOnARepeatedLine()
        {
            var before = new[] { line(0, "oh", "oh", "oh"), line(3000, "yeah"), line(7000, "oh", "oh", "oh") };
            var flag = ReviewAnchors.CaptureLines(before, 2, 1);

            var after = new[] { before[0], before[1], line(7000, "oh", "oh", "oh", "oh") };

            Assert.That(resolve(flag, after), Is.EqualTo(new ResolvedAnchor(ReviewAnchorState.Changed, 2, 1, -1, -1)));
        }

        [Test]
        public void TestAGlobalShiftWithACommonWord()
        {
            var before = new[]
            {
                line(0, "the", "sun"),
                line(2000, "the", "moon"),
                line(4000, "the", "stars"),
                line(6000, "the", "end"),
            };
            var flag = ReviewAnchors.CaptureWord(before, 2, 0, ReviewFlagPart.Start);

            var after = before.Select(l => shifted(l, 5000)).ToArray();

            // Line 0's "the" now starts 1s from the snapshot; the flag stays on its own line's word.
            assertWord(resolve(flag, after), ReviewAnchorState.Moved, 2, 0);
        }

        [Test]
        public void TestALinesFlagFollowsAGlobalShift()
        {
            var before = new[] { line(0, "the", "sun"), line(2000, "the", "moon"), line(4000, "the", "stars") };
            var flag = ReviewAnchors.CaptureLines(before, 1, 2);

            // Past the far search's reach, so only the line's own position can find it.
            var after = before.Select(l => shifted(l, 12000)).ToArray();

            Assert.That(resolve(flag, after), Is.EqualTo(new ResolvedAnchor(ReviewAnchorState.Moved, 1, 2, -1, -1)));
        }

        [Test]
        public void TestACutAddedBeforeTheFlaggedBoundary()
        {
            var before = new[] { new LyricLine { RawText = "beautiful", StartTime = 0, EndTime = 1100, SingEndTime = 900, Units = new[] { unit("beautiful", 0, 900, 300, 600) } } };
            var flag = ReviewAnchors.CaptureWord(before, 0, 0, ReviewFlagPart.Boundary, 1);

            var after = new[] { new LyricLine { RawText = "beautiful", StartTime = 0, EndTime = 1100, SingEndTime = 900, Units = new[] { unit("beautiful", 0, 900, 150, 300, 600) } } };

            // The boundary at 600ms is now the third one.
            assertWord(resolve(flag, after), ReviewAnchorState.Exact, 0, 0, 2);
        }

        [Test]
        public void TestABoundaryTieGoesToTheSnapshotIndex()
        {
            var before = new[] { new LyricLine { RawText = "beautiful", StartTime = 0, EndTime = 1100, SingEndTime = 900, Units = new[] { unit("beautiful", 0, 900, 300, 600) } } };
            var flag = ReviewAnchors.CaptureWord(before, 0, 0, ReviewFlagPart.Boundary, 1);

            var after = new[] { new LyricLine { RawText = "beautiful", StartTime = 0, EndTime = 1100, SingEndTime = 900, Units = new[] { unit("beautiful", 0, 900, 500, 700) } } };

            assertWord(resolve(flag, after), ReviewAnchorState.Exact, 0, 0, 1);
        }

        [Test]
        public void TestAWordWithNoBoundariesLeftPointsAtTheWholeWord()
        {
            var before = new[] { new LyricLine { RawText = "beautiful", StartTime = 0, EndTime = 1100, SingEndTime = 900, Units = new[] { unit("beautiful", 0, 900, 300, 600) } } };
            var flag = ReviewAnchors.CaptureWord(before, 0, 0, ReviewFlagPart.Boundary, 0);

            var after = new[] { new LyricLine { RawText = "beautiful", StartTime = 0, EndTime = 1100, SingEndTime = 900, Units = new[] { unit("beautiful", 0, 900) } } };

            assertWord(resolve(flag, after), ReviewAnchorState.Exact, 0, 0);
        }

        [Test]
        public void TestDetached()
        {
            var before = new[] { line(0, "we", "were", "young"), line(2000, "the", "company", "calls") };
            var word = ReviewAnchors.CaptureWord(before, 1, 1, ReviewFlagPart.Whole);
            var lines = ReviewAnchors.CaptureLines(before, 1, 1);

            var after = new[] { before[0], line(30000, "something", "else") };

            Assert.Multiple(() =>
            {
                Assert.That(resolve(word, after), Is.EqualTo(ResolvedAnchor.Detached));
                Assert.That(resolve(lines, after), Is.EqualTo(ResolvedAnchor.Detached));
            });
        }

        [Test]
        public void TestALinesFlagFallsBackToTheLineCoveringItsTime()
        {
            var before = new[] { line(0, "we", "were", "young"), line(2000, "the", "company", "calls") };
            var flag = ReviewAnchors.CaptureLines(before, 1, 1);

            // Both lines were merged into one retyped line that now covers the flag's time.
            var after = new[] { line(0, "we", "were", "young", "and", "the", "company", "called") };

            Assert.That(resolve(flag, after), Is.EqualTo(new ResolvedAnchor(ReviewAnchorState.Changed, 0, 1, -1, -1)));
        }

        [Test]
        public void TestTheRunIsClampedToTheLinesThatExist()
        {
            var before = Enumerable.Range(0, 7).Select(i => line(i * 2000, $"line{i}")).ToArray();
            var flag = ReviewAnchors.CaptureLines(before, 3, 4);

            var after = before.Take(5).ToArray();

            Assert.That(resolve(flag, after), Is.EqualTo(new ResolvedAnchor(ReviewAnchorState.Exact, 3, 2, -1, -1)));
        }

        [Test]
        public void TestHandEditedIndexesStillResolve()
        {
            // A draft file edited by hand can carry any int; ties are still broken towards the nearest real index.
            var tiedLines = new[] { line(0, "la", "la"), line(4000, "la", "la") };
            var linesFlag = ReviewAnchors.CaptureLines(tiedLines, 0, 1);
            linesFlag.LineIndex = int.MinValue;
            linesFlag.AnchorMs = 2000;

            var boundaryLines = new[] { new LyricLine { RawText = "beautiful", StartTime = 0, EndTime = 1100, SingEndTime = 900, Units = new[] { unit("beautiful", 0, 900, 300, 600) } } };
            var boundaryFlag = ReviewAnchors.CaptureWord(boundaryLines, 0, 0, ReviewFlagPart.Boundary, 1);
            boundaryFlag.BoundaryIndex = int.MinValue;
            boundaryFlag.AnchorMs = 450;

            var wordFlag = ReviewAnchors.CaptureWord(tiedLines, 0, 1, ReviewFlagPart.Whole);
            wordFlag.LineIndex = int.MinValue;
            wordFlag.UnitIndex = int.MaxValue;

            Assert.Multiple(() =>
            {
                Assert.That(resolve(linesFlag, tiedLines), Is.EqualTo(new ResolvedAnchor(ReviewAnchorState.Moved, 0, 1, -1, -1)));
                assertWord(resolve(boundaryFlag, boundaryLines), ReviewAnchorState.Exact, 0, 0, 0);
                Assert.That(resolve(wordFlag, tiedLines).State, Is.EqualTo(ReviewAnchorState.Moved));
            });
        }

        [Test]
        public void TestWholeDifficultyAndSetFlagsAreUnanchored()
        {
            var lines = new[] { line(0, "we", "were", "young") };

            Assert.Multiple(() =>
            {
                Assert.That(resolve(ReviewAnchors.CaptureDifficulty(), lines), Is.EqualTo(ResolvedAnchor.Unanchored));
                Assert.That(resolve(ReviewAnchors.CaptureSet(), lines), Is.EqualTo(ResolvedAnchor.Unanchored));
            });
        }

        [Test]
        public void TestLineTextIsComparedOnlyAsFarAsTheSnapshotKeepsIt()
        {
            string longText = new string('a', 450);
            var before = new[] { new LyricLine { RawText = longText, StartTime = 0, EndTime = 1000, SingEndTime = 900, Units = new[] { unit(longText, 0, 900) } } };
            var flag = ReviewAnchors.CaptureLines(before, 0, 1);

            // A change past the kept prefix, on a line moved past the near window, still matches the text.
            string edited = longText[..420] + "b";
            var after = new[] { line(-2000, "intro"), new LyricLine { RawText = edited, StartTime = 4000, EndTime = 5000, SingEndTime = 4900, Units = new[] { unit(edited, 4000, 4900) } } };

            Assert.Multiple(() =>
            {
                Assert.That(flag.LineText, Has.Length.EqualTo(ReviewAnchors.LINE_TEXT_LENGTH));
                Assert.That(resolve(flag, after), Is.EqualTo(new ResolvedAnchor(ReviewAnchorState.Moved, 1, 1, -1, -1)));
            });
        }

        [Test]
        public void TestCaptureSnapshotsTheFlaggedPart()
        {
            var lines = new List<LyricLine> { new LyricLine { RawText = "go beautiful", StartTime = 0, EndTime = 1500, SingEndTime = 1300, Units = new[] { unit("go", 0, 400), unit("beautiful", 400, 1300, 700, 1000) } } };

            var start = ReviewAnchors.CaptureWord(lines, 0, 1, ReviewFlagPart.Start);
            var end = ReviewAnchors.CaptureWord(lines, 0, 1, ReviewFlagPart.End);
            var boundary = ReviewAnchors.CaptureWord(lines, 0, 1, ReviewFlagPart.Boundary, 1);

            Assert.Multiple(() =>
            {
                Assert.That((start.AnchorMs, start.BoundaryIndex, start.Part), Is.EqualTo(((double?)400, (int?)null, (string?)MapReviewWire.PART_START)));
                Assert.That((end.AnchorMs, end.BoundaryIndex, end.Part), Is.EqualTo(((double?)1300, (int?)null, (string?)MapReviewWire.PART_END)));
                Assert.That((boundary.AnchorMs, boundary.BoundaryIndex, boundary.Part), Is.EqualTo(((double?)1000, (int?)1, (string?)MapReviewWire.PART_BOUNDARY)));
                Assert.That((boundary.WordText, boundary.WordStartMs, boundary.WordEndMs, boundary.LineText), Is.EqualTo(((string?)"beautiful", (double?)400, (double?)1300, (string?)"go beautiful")));
            });
        }
    }
}

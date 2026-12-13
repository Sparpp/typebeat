// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The flag index groups resolved flags for the line list and the timeline, rebuilds only when the flags' or the
    /// lines' revision moves, and allocates nothing on the frames in between.
    /// </summary>
    [TestFixture]
    public class ReviewFlagIndexTest
    {
        private static LyricLine line(double start, params string[] words) => new LyricLine
        {
            RawText = string.Join(' ', words),
            StartTime = start,
            EndTime = start + words.Length * 400 + 200,
            SingEndTime = start + words.Length * 400,
            Units = words.Select((w, i) => new TimedUnit { Text = w, StartTime = start + i * 400, EndTime = start + (i + 1) * 400 }).ToArray(),
        };

        private static readonly LyricLine[] lines =
        {
            line(0, "we", "were", "young"),
            line(2000, "the", "company", "calls"),
            line(4000, "and", "we", "answer"),
            line(6000, "every", "time"),
        };

        private static APIMapReviewFlag keyed(APIMapReviewFlag flag, long id, string kind = MapReviewWire.KIND_OTHER)
        {
            flag.Id = id;
            flag.Kind = kind;
            flag.Severity = MapReviewWire.SEVERITY_SUGGESTION;
            return flag;
        }

        private static APIMapReviewFlag[] mixedFlags() => new[]
        {
            keyed(ReviewAnchors.CaptureWord(lines, 1, 1, ReviewFlagPart.Start), 1, MapReviewWire.KIND_LATE),
            keyed(ReviewAnchors.CaptureLines(lines, 1, 2), 2),
            keyed(ReviewAnchors.CaptureDifficulty(), 3),
            keyed(new APIMapReviewFlag { Scope = MapReviewWire.SCOPE_WORD, LineIndex = 0, UnitIndex = 0, Part = MapReviewWire.PART_WHOLE, LineText = "gone", WordText = "gone", AnchorMs = 90000, WordStartMs = 90000, WordEndMs = 90400 }, 4),
            keyed(ReviewAnchors.CaptureSet(), 5),
            keyed(ReviewAnchors.CaptureSetting(MapReviewWire.SCREEN_SETUP, "setup/Resources/Background", "Resources: Background"), 6, MapReviewWire.KIND_OTHER),
        };

        [Test]
        public void TestFlagsAreGroupedByWhereTheyPoint()
        {
            var index = new ReviewFlagIndex();
            index.Update(mixedFlags(), 1, lines, 1);

            Assert.Multiple(() =>
            {
                Assert.That(index.OnLine(0), Is.Empty);
                Assert.That(index.OnLine(1).Select(e => e.Flag.Id), Is.EqualTo(new long[] { 1, 2 }));
                Assert.That(index.OnLine(2).Select(e => e.Flag.Id), Is.EqualTo(new long[] { 2 }));
                Assert.That(index.OnLine(3), Is.Empty);
                Assert.That(index.OnLine(4), Is.Empty);
                Assert.That(index.OnLine(-1), Is.Empty);
                Assert.That(index.TimelineEntries.Select(e => e.Flag.Id), Is.EqualTo(new long[] { 1, 2 }));

                // Whole-difficulty and whole-set flags first, then the ones that lost their place.
                Assert.That(index.UnanchoredAndDetached.Select(e => (e.Flag.Id, e.Anchor.State)),
                    Is.EqualTo(new[] { (3L, ReviewAnchorState.Unanchored), (5L, ReviewAnchorState.Unanchored), (4L, ReviewAnchorState.Detached) }));

                // A setting flag is on its own screen: not on the lines, and not among the flags the banner strip shows.
                Assert.That(index.SettingEntries.Select(e => (e.Flag.Id, e.Anchor.State)), Is.EqualTo(new[] { (6L, ReviewAnchorState.Unanchored) }));

                Assert.That(index.TryGetAnchor(2, out var run), Is.True);
                Assert.That(run, Is.EqualTo(new ResolvedAnchor(ReviewAnchorState.Exact, 1, 2, -1, -1)));
                Assert.That(index.TryGetAnchor(99, out _), Is.False);
            });
        }

        [Test]
        public void TestRebuildsOnlyWhenARevisionMoves()
        {
            var flags = mixedFlags();
            var index = new ReviewFlagIndex();

            index.Update(flags, 1, lines, 1);
            int revision = index.Revision;

            // A line inserted above, but the caller has not moved the revision: nothing is resolved again.
            var inserted = new[] { line(-2000, "intro") }.Concat(lines).ToArray();
            index.Update(flags, 1, inserted, 1);

            Assert.That(index.Revision, Is.EqualTo(revision));
            Assert.That(index.OnLine(1).Select(e => e.Flag.Id), Is.EqualTo(new long[] { 1, 2 }));

            index.Update(flags, 1, inserted, 2);

            Assert.Multiple(() =>
            {
                Assert.That(index.Revision, Is.GreaterThan(revision));
                Assert.That(index.OnLine(1), Is.Empty);
                Assert.That(index.OnLine(2).Select(e => e.Flag.Id), Is.EqualTo(new long[] { 1, 2 }));
                Assert.That(index.OnLine(3).Select(e => e.Flag.Id), Is.EqualTo(new long[] { 2 }));
            });

            index.Update(flags.Take(1).ToArray(), 2, inserted, 2);

            Assert.That(index.TimelineEntries.Select(e => e.Flag.Id), Is.EqualTo(new long[] { 1 }));
            Assert.That(index.UnanchoredAndDetached, Is.Empty);
            Assert.That(index.SettingEntries, Is.Empty);
        }

        [Test]
        public void TestAnUnchangedFrameAllocatesNothing()
        {
            var flags = mixedFlags();
            var hitObjects = lines.Select((l, i) => new TypeBeatHitObject { Line = l, LineIndex = i, StartTime = l.StartTime }).ToArray();

            var fromLines = new ReviewFlagIndex();
            var fromHitObjects = new ReviewFlagIndex();

            for (int i = 0; i < 10; i++)
            {
                fromLines.Update(flags, 1, lines, 1);
                fromHitObjects.Update(flags, 1, hitObjects, 1);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();

            for (int i = 0; i < 1000; i++)
            {
                fromLines.Update(flags, 1, lines, 1);
                fromHitObjects.Update(flags, 1, hitObjects, 1);
                _ = fromLines.OnLine(1);
                _ = fromHitObjects.TimelineEntries;
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Multiple(() =>
            {
                Assert.That(allocated, Is.Zero);
                Assert.That(fromHitObjects.OnLine(1).Select(e => e.Flag.Id), Is.EqualTo(fromLines.OnLine(1).Select(e => e.Flag.Id)));
            });
        }

        [Test]
        public void TestHitObjectLinesAreReadAgainWhenTheRevisionMoves()
        {
            var flags = mixedFlags();
            var hitObjects = lines.Select((l, i) => new TypeBeatHitObject { Line = l, LineIndex = i, StartTime = l.StartTime }).ToArray();
            var index = new ReviewFlagIndex();

            index.Update(flags, 1, hitObjects, 1);

            // An edit replaces line 1's payload on the same hit object, then the snapshot revision moves.
            hitObjects[1].Line = line(2000, "the", "company", "called");
            index.Update(flags, 1, hitObjects, 2);

            Assert.That(index.TryGetAnchor(2, out var run), Is.True);
            Assert.That(run.State, Is.EqualTo(ReviewAnchorState.Changed));
        }
    }
}

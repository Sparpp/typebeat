// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The notes of what a reviewer did to a copy of someone else's map in one go: when one is made, what several come to, and
    /// how they are kept in the map's file. What they turn into is pinned by <see cref="ReviewChangeConverterTest"/>.
    /// </summary>
    [TestFixture]
    public class ReviewEditLogTest
    {
        #region Noting

        [Test]
        public void OnlyACopyOfSomeoneElsesMapIsNoted()
        {
            var own = new EditorBeatmap(beatmapOf(sheet()));
            var copy = new EditorBeatmap(beatmapOf(sheet())) { KeepsReviewEdits = true };

            foreach (var editor in new[] { own, copy })
                TypeBeatEditorOperations.ShiftAllTimes(editor, 50);

            Assert.That(own.ReviewEdits, Is.Null);
            Assert.That(ReviewEditLog.Read(copy.ReviewEdits), Is.EqualTo(new[] { new ReviewOffset(50) }));
        }

        [Test]
        public void AllLinesThatHaveWordsAreTheWholeMap()
        {
            // Original script nobody has romanised yet has no words to time.
            var unromanised = new LyricLine
            {
                RawText = string.Empty,
                Original = "夜",
                StartTime = 9000,
                EndTime = 9500,
                SingEndTime = 9500,
                Units = Array.Empty<TimedUnit>(),
                UnromanisedWords = new[] { new UnromanisedWord(0, "夜", 9000, 9500) },
            };
            var editor = new EditorBeatmap(beatmapOf(sheet().Append(unromanised).ToArray())) { KeepsReviewEdits = true };

            ReviewEditLog.Retimed(editor, new[] { 0, 1, 2 });
            Assert.That(ReviewEditLog.Read(editor.ReviewEdits).Cast<ReviewRetime>().Single().Sheet.On, Is.Null);

            ReviewEditLog.Retimed(editor, Array.Empty<int>());
            Assert.That(ReviewEditLog.Read(editor.ReviewEdits), Has.Count.EqualTo(1), "timing nothing is no edit");
        }

        #endregion

        #region Several edits

        [Test]
        public void MovesOfTheWholeMapAddUp()
        {
            Assert.That(noted(new ReviewOffset(50), new ReviewOffset(-20)), Is.EqualTo(new[] { new ReviewOffset(30) }));
            Assert.That(noted(new ReviewOffset(50), new ReviewOffset(-50)), Is.Empty);
        }

        [Test]
        public void AMoveAfterNewTimingIsPartOfIt()
        {
            var timed = (ReviewRetime)noted(new ReviewOffset(50), retimed(), new ReviewOffset(30)).Single();

            Assert.That(timed.Sheet.Lines.Select(l => l.StartTime), Is.EqualTo(sheet().Select(l => l.StartTime + 30)));
        }

        [Test]
        public void AMoveAfterSnappingIsSaidAfterIt()
        {
            Assert.That(noted(new ReviewOffset(50), new ReviewQuantize(4, null), new ReviewOffset(30), new ReviewOffset(10)),
                Is.EqualTo(new ReviewEdit[] { new ReviewOffset(50), new ReviewQuantize(4, null), new ReviewOffset(40) }));
        }

        [Test]
        public void NewTimingForTheWholeMapReplacesWhatMovedItBefore()
        {
            var replace = new ReviewReplace("you", "u", false, false, false, false);
            var edits = noted(replace, new ReviewOffset(50), new ReviewQuantize(4, null), retimed(1), retimed());

            Assert.That(edits, Has.Count.EqualTo(2));
            Assert.That(edits[0], Is.EqualTo(replace));
            Assert.That(((ReviewRetime)edits[1]).Sheet.On, Is.Null);
        }

        [Test]
        public void PartsDoneOneAfterAnotherAreOneEdit()
        {
            var parts = (ReviewRetime)noted(retimed(0), retimed(1)).Single();
            Assert.That(parts.Sheet.On, Is.EqualTo(new[] { 0, 1 }));

            var all = (ReviewRetime)noted(retimed(0), retimed(1), retimed(2)).Single();
            Assert.That(all.Sheet.On, Is.Null, "every line in the end");

            var snapped = (ReviewQuantize)noted(quantized(4, 0), quantized(4, 2)).Single();
            Assert.That(snapped.Sheet!.On, Is.EqualTo(new[] { 0, 2 }));

            Assert.That(noted(quantized(4, 0), quantized(1, 2)), Has.Count.EqualTo(2), "to another grid");
        }

        [Test]
        public void TheSameReplaceTwiceIsOneEdit()
        {
            var replace = new ReviewReplace("you", "u", false, false, false, false);
            var other = new ReviewReplace("you", "ya", false, true, false, false);

            Assert.That(noted(replace, other, replace), Is.EqualTo(new[] { other, replace }));
        }

        [Test]
        public void TheOldestEditsGoFirst()
        {
            var edits = noted(Enumerable.Range(0, ReviewEditLog.MAX_EDITS + 2).Select(i => new ReviewReplace($"{i}", "u", false, false, false, false)).ToArray<ReviewEdit>());

            Assert.That(edits, Has.Count.EqualTo(ReviewEditLog.MAX_EDITS));
            Assert.That(((ReviewReplace)edits[0]).Find, Is.EqualTo("2"));
        }

        #endregion

        #region In the map's file

        [Test]
        public void EveryKindOfEditIsReadBackAsItWasWritten()
        {
            var edits = new ReviewEdit[]
            {
                new ReviewReplace("//you: \"[夜]\"", string.Empty, true, false, true, true),
                new ReviewOffset(-37.25),
                quantized(-2, 1),
                new ReviewQuantize(3, null),
                retimed(0, 2),
                new ReviewQuantize(4, null, true),
            };

            string written = ReviewEditLog.Write(edits)!;
            var read = ReviewEditLog.Read(written);

            Assert.That(written, Does.Match("^[A-Za-z0-9_-]+$"), "nothing the map's file could read as a comment, a section or another line");
            Assert.That(read.Select(e => e.GetType()), Is.EqualTo(edits.Select(e => e.GetType())));
            Assert.That(new[] { read[0], read[1], read[3], read[5] }, Is.EqualTo(new[] { edits[0], edits[1], edits[3], edits[5] }));
            Assert.That(((ReviewQuantize)read[2]).Sheet!.On, Is.EqualTo(new[] { 1 }));

            var sung = ((ReviewRetime)read[4]).Sheet;
            Assert.That(sung.On, Is.EqualTo(new[] { 0, 2 }));
            Assert.That(sung.Lines.Select(l => l.RawText), Is.EqualTo(sheet().Select(l => l.RawText)));

            // Cuts, pauses, holds and backing vocals too.
            Assert.That(ReviewEditLog.Write(read), Is.EqualTo(written));
        }

        [TestCase("")]
        [TestCase("not base64!")]
        [TestCase("nothing-this-version-knows")]
        public void WhatIsNoNoteIsNoEdits(string text) => Assert.That(ReviewEditLog.Read(text), Is.Empty);

        [TestCase("{}")]
        [TestCase("[1]")]
        [TestCase("[{\"offset\":\"far\"}]")]
        [TestCase("[{\"quantize\":0}]")]
        [TestCase("[{\"quantize\":-9}]")]
        [TestCase("[{\"retime\":1}]")]
        [TestCase("[{\"retime\":1,\"song_end_ms\":9000,\"lines\":[{\"start_ms\":1}]}]")]
        [TestCase("[{\"replace\":null,\"with\":\"u\"}]")]
        public void AnEditNoMapCanHaveHadIsNotRead(string json) => Assert.That(ReviewEditLog.Read(packed(json)), Is.Empty);

        [Test]
        public void AnEditOfANewerVersionIsSkipped()
        {
            Assert.That(ReviewEditLog.Read(packed("[{\"offset\":5},{\"something_new\":1}]")), Is.EqualTo(new[] { new ReviewOffset(5) }));
        }

        private static string packed(string json)
        {
            using var stream = new MemoryStream();

            using (var pack = new DeflateStream(stream, CompressionLevel.Optimal, leaveOpen: true))
                pack.Write(Encoding.UTF8.GetBytes(json));

            return Base64Url.EncodeToString(stream.ToArray());
        }

        #endregion

        private static IReadOnlyList<ReviewEdit> noted(params ReviewEdit[] edits) => edits.Aggregate<ReviewEdit, IReadOnlyList<ReviewEdit>>(Array.Empty<ReviewEdit>(), ReviewEditLog.With);

        private static ReviewRetime retimed(params int[] on) => new ReviewRetime(new ReviewSheet(sheet(), TimingGranularity.Word, on.Length > 0 ? on : null));

        private static ReviewQuantize quantized(int grid, params int[] on) => new ReviewQuantize(grid, new ReviewSheet(sheet(), TimingGranularity.Word, on));

        /// <summary>Three lines with something of everything a line can hold.</summary>
        private static LyricLine[] sheet() => new[]
        {
            line(1000, new[]
            {
                new TimedUnit { Text = "wanna", StartTime = 1000, EndTime = 1600, SyllableBoundaries = new[] { 1300d }, SyllableSplits = new[] { 3 } },
                new TimedUnit { Text = "go", StartTime = 1700, EndTime = 2000 },
            }),
            line(3000, new[]
            {
                new TimedUnit { Text = "gone", StartTime = 3000, EndTime = 3900, Pauses = new[] { new WordPause(3300, 3400, 2) } },
                new TimedUnit { Text = "now", StartTime = 4000, EndTime = 4500, Objects = new WordObjects { Holds = new[] { new WordHold(1, 4100, 4400) { Ticks = new[] { 4200d } } } } },
            }, new BackingVocal("ooh", 3200, 3600)),
            line(6000, new[] { new TimedUnit { Text = "yoru", Original = "夜", StartTime = 6000, EndTime = 6500 } }),
        };

        private static LyricLine line(double start, TimedUnit[] units, params BackingVocal[] backing) => new LyricLine
        {
            RawText = string.Join(' ', units.Select(u => u.Text)),
            StartTime = start,
            SingEndTime = units[^1].EndTime,
            EndTime = units[^1].EndTime + 200,
            Units = units,
            BackingVocals = backing,
        };

        private static Beatmap beatmapOf(IReadOnlyList<LyricLine> lines)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;

            for (int i = 0; i < lines.Count; i++)
                beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = lines[i].StartTime, LineIndex = i, Line = lines[i], Granularity = TimingGranularity.Word });

            return beatmap;
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.IO;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using Decoder = typebeat.Game.Beatmaps.Formats.Decoder;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Putting lines of the reviewed upload back into the map (<see cref="TypeBeatEditorOperations.PutBackLines"/>). Every
    /// call is also checked to be one undo step that gives the map before, or none at all when it was refused, and its
    /// result to be the same map once saved and opened again.
    /// </summary>
    [TestFixture]
    public class ReviewPutBackTest
    {
        private static readonly string[] song = { "we were young", "city of lights", "hold me closer", "never let go" };

        [SetUp]
        public void SetUp() => LyricBeatmapDecoder.Register();

        [Test]
        public void TestRetimed()
        {
            var up = lines(song);
            var map = editor(up);
            TypeBeatEditorOperations.SetLineStart(map, at(map, 1), 2900);
            TypeBeatEditorOperations.SetUnitTiming(map, at(map, 1), 2, 3800, 4300);

            Assert.That(putBack(map, up, 1), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(encode(map), Is.EqualTo(chart(up)));
        }

        [Test]
        public void TestRetypedKeepsTheOtherLinesEdits()
        {
            var up = lines(song);
            var map = editor(up);
            TypeBeatEditorOperations.SetLineText(map, at(map, 0), "we were old");
            TypeBeatEditorOperations.SetLineText(map, at(map, 1), "city of nights");
            TypeBeatEditorOperations.SetUnitTiming(map, at(map, 2), 0, 5000, 5150);
            string other = json(at(map, 2).Line);

            Assert.That(putBack(map, up, 1), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(texts(map), Is.EqualTo(new[] { "we were old", song[1], song[2], song[3] }));
            Assert.That(json(at(map, 2).Line), Is.EqualTo(other));
        }

        [Test]
        public void TestALineWrittenNearADeletedOneStays()
        {
            var up = new[] { withEnd(line(1000, song[0]), 7000), withEnd(line(7000, song[1]), 13000), line(13000, song[2]) };
            var map = editor(up);
            TypeBeatEditorOperations.DeleteLine(map, at(map, 1));
            TypeBeatEditorOperations.AddLine(map, 4000, "hey now");

            putBack(map, up, 1);
            Assert.That(texts(map), Does.Contain("hey now"));
        }

        [Test]
        public void TestRetypedAndMoved()
        {
            var up = lines(song);
            var map = editor(new[] { withEnd(up[0], 3600), withEnd(line(3600, "town of stars"), 5000), up[2], up[3] });

            Assert.That(putBack(map, up, 1), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(texts(map), Is.EqualTo(song));
        }

        [Test]
        public void TestJoinedPastADeletedLine()
        {
            var up = lines(song);
            var map = editor(up);
            TypeBeatEditorOperations.DeleteLine(map, at(map, 1));
            TypeBeatEditorOperations.MergeWithNext(map, at(map, 0));

            Assert.That(putBack(map, up, 0), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(texts(map), Is.EqualTo(new[] { song[0], song[2], song[3] }));
        }

        [Test]
        public void TestADeletedLineFarAwayStaysDeleted()
        {
            var map = editor(lines(song));
            TypeBeatEditorOperations.DeleteLine(map, at(map, 3));
            TypeBeatEditorOperations.SetLineText(map, at(map, 0), $"{song[0]} {song[3]}");

            Assert.That(putBack(map, lines(song), 0), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(texts(map), Is.EqualTo(song.Take(3)));
        }

        [Test]
        public void TestADeletedLineLeavesItsRetypedNeighbourAlone([Values(0, 1)] int flagged)
        {
            var up = new[] { withEnd(line(1000, "go now"), 5000), line(5000, song[1]), line(7000, song[2]) };
            var map = editor(up);
            TypeBeatEditorOperations.DeleteLine(map, at(map, 1));
            TypeBeatEditorOperations.SetLineText(map, at(map, 0), "go and find the way home");
            TypeBeatEditorOperations.SetSingEnd(map, at(map, 0), 4900);

            Assert.That(putBack(map, up, flagged), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(texts(map), Is.EqualTo(flagged == 0 ? new[] { "go now", song[2] } : new[] { "go and find the way home", song[1], song[2] }));
        }

        [TestCase("I know", "Baby", "I know, baby")]
        [TestCase("we were", "so long", "we were here and so far ago it seems")]
        public void TestJoinedThenRetyped(string first, string second, string joined)
        {
            var up = lines(first, second, song[2]);
            var map = editor(up);
            TypeBeatEditorOperations.MergeWithNext(map, at(map, 0));
            TypeBeatEditorOperations.SetLineText(map, at(map, 0), joined);

            Assert.That(putBack(map, up, 0), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(texts(map), Is.EqualTo(new[] { first, second, song[2] }));
        }

        /// <summary>The joined line holds the words of three, which all need their room back.</summary>
        [Test]
        public void TestNoWordsAreLostFromLinesJoinedAroundADeletedOne()
        {
            var map = editor(new[] { withEnd(line(1000, $"{song[0]} {song[2]} {song[3]}"), 4700), line(4700, "hey now") });

            Assert.That(putBack(map, lines(song), 1), Is.EqualTo(PutBackOutcome.NoRoom));
        }

        [Test]
        public void TestEverythingInTheLineComesBack()
        {
            var up = lines(song);
            var source = up[1];
            var units = source.Units.ToArray();
            units[0] = new TimedUnit
            {
                Text = "city", Original = "CITY", StartTime = 3000, EndTime = 3300, Source = TimingSource.Explicit, Confidence = 0.5,
                Pauses = new[] { new WordPause(3100, 3150, 2) },
            };
            units[2] = new TimedUnit
            {
                Text = "lights", StartTime = 3800, EndTime = 4600, Source = TimingSource.Explicit, SyllableBoundaries = new[] { 4000.0 }, SyllableSplits = new[] { 2 },
            }.WithObjects(new WordObjects { Holds = new[] { new WordHold(3, 4150, 4500) } });
            up[1] = new LyricLine
            {
                RawText = source.RawText, StartTime = 3000, EndTime = 5000, SingEndTime = 4600, Units = units, Original = "CITY of lights", SealGraceMs = 50,
                UnromanisedWords = new[] { new UnromanisedWord(1, "の", 3310, 3390) },
                BackingVocals = new[] { new BackingVocal("ooh", 4650, 4900) },
            };

            var map = editor(up);
            TypeBeatEditorOperations.SetLineText(map, at(map, 1), "new words here now");
            TypeBeatEditorOperations.SetBackingVocalText(map, at(map, 1), null);

            Assert.That(putBack(map, up, 1), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(encode(map), Is.EqualTo(chart(up)));
        }

        [Test]
        public void TestSplit()
        {
            var up = lines(song);
            var map = editor(up);
            TypeBeatEditorOperations.SplitLine(map, at(map, 1), 1);

            Assert.That(putBack(map, up, 1), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(encode(map), Is.EqualTo(chart(up)));
        }

        [TestCase(1, false)]
        [TestCase(2, false)]
        // A word retyped after the join: still both lines, since the joined one holds the words of both.
        [TestCase(1, true)]
        [TestCase(2, true)]
        public void TestJoined(int flagged, bool retyped)
        {
            var up = lines(song);
            var map = editor(up);
            TypeBeatEditorOperations.MergeWithNext(map, at(map, 1));

            if (retyped)
                TypeBeatEditorOperations.SetLineText(map, at(map, 1), "city of lights hold me tighter");

            Assert.That(putBack(map, up, flagged), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(encode(map), Is.EqualTo(chart(up)));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(3)]
        public void TestDeleted(int line)
        {
            var up = lines(song);
            var map = editor(up);
            TypeBeatEditorOperations.DeleteLine(map, at(map, line));

            Assert.That(putBack(map, up, line), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(encode(map), Is.EqualTo(chart(up)));
        }

        [Test]
        public void TestEveryLineDeleted()
        {
            var up = lines(song);
            var map = editor(up);
            TypeBeatEditorOperations.DeleteLines(map, TypeBeatEditorOperations.OrderedLines(map));

            Assert.That(putBack(map, up, 0, 4), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(encode(map), Is.EqualTo(chart(up)));
        }

        [Test]
        public void TestALineThatIsNowTheLastEndsLikeAReloadHasIt()
        {
            var up = lines(song);
            up[3] = line(20000, song[3]);
            up[2] = withEnd(up[2], 20000);

            var map = editor(up);
            TypeBeatEditorOperations.DeleteLines(map, new[] { at(map, 2), at(map, 3) });

            Assert.That(putBack(map, up, 2), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(at(map, 2).Line.EndTime, Is.EqualTo(up[2].SingEndTime + TypeBeatEditorOperations.LAST_LINE_TAIL_MS));
        }

        [Test]
        public void TestMovedInTheOrder()
        {
            var up = lines(song);
            // The second line now comes last.
            var map = editor(new[] { withEnd(up[0], 5000), up[2], withEnd(up[3], 9000), line(9000, song[1]) });

            Assert.That(putBack(map, up, 1), Is.EqualTo(PutBackOutcome.Done));
            // The last line's window reaches as far as the song did, as it does when the line after it is deleted.
            Assert.That(encode(map), Is.EqualTo(chart(up.SkipLast(1).Append(withEnd(up[3], 11000)).ToArray())));
        }

        [Test]
        public void TestALineStandingWhereAnotherWasIsNotTakenForIt()
        {
            var up = lines(song);
            // The first and third line changed places, so the third stands where the first is put back.
            var map = editor(new[] { line(1000, song[2]), up[1], line(5000, song[0]), up[3] });

            Assert.That(putBack(map, up, 0), Is.EqualTo(PutBackOutcome.NoRoom));
            Assert.That(putBack(map, up, 0, 3), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(encode(map), Is.EqualTo(chart(up)));
        }

        [Test]
        public void TestALineReachingOverADeletedOneIsNotTakenForIt()
        {
            var up = lines(song);
            var map = editor(up);
            TypeBeatEditorOperations.DeleteLine(map, at(map, 1));
            TypeBeatEditorOperations.SetLineText(map, at(map, 1), "hold me tighter");
            TypeBeatEditorOperations.SetLineStart(map, at(map, 1), 4000);

            Assert.That(putBack(map, up, 1), Is.EqualTo(PutBackOutcome.NoRoom));
            Assert.That(putBack(map, up, 2), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(texts(map), Is.EqualTo(new[] { song[0], song[2], song[3] }));
        }

        [Test]
        public void TestIdenticalLines()
        {
            var up = lines("sing it loud", "city of lights", "sing it loud", "never let go");
            var map = editor(up);
            TypeBeatEditorOperations.SetUnitTiming(map, at(map, 0), 0, 1000, 1200);
            TypeBeatEditorOperations.SetUnitTiming(map, at(map, 2), 0, 5000, 5200);
            string first = json(at(map, 0).Line);

            Assert.That(putBack(map, up, 2), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(json(at(map, 0).Line), Is.EqualTo(first));
            Assert.That(json(at(map, 2).Line), Is.EqualTo(json(up[2])));
        }

        // The line before now sings past the restored start, or starts right before it.
        [TestCase(true, 2000)]
        [TestCase(true, 2980)]
        // The line after now starts before the restored sung end, or right after its start.
        [TestCase(false, 4000)]
        [TestCase(false, 3020)]
        public void TestNoRoom(bool before, double start)
        {
            var up = lines(song);
            var map = editor(before
                ? new[] { withEnd(line(start, song[0]), start + 1800), withEnd(line(start + 1800, "city of nights"), start + 3600), line(start + 3600, song[2]) }
                : new[] { withEnd(up[0], start), withEnd(line(start, song[2]), 7000), up[3] });

            Assert.That(putBack(map, up, 1), Is.EqualTo(PutBackOutcome.NoRoom));
        }

        [Test]
        public void TestAWordOrBackingVocalOfTheLineBeforeIsNotCutShort()
        {
            var up = lines(song);
            var neighbour = new LyricLine
            {
                RawText = up[0].RawText, StartTime = 1000, EndTime = 3200, SingEndTime = up[0].SingEndTime, Units = up[0].Units,
                BackingVocals = new[] { new BackingVocal("ooh", 2800, 3100) },
            };
            var map = editor(new[] { neighbour, withEnd(line(3200, song[1]), 5000), up[2], up[3] });

            Assert.That(putBack(map, up, 1), Is.EqualTo(PutBackOutcome.NoRoom));
        }

        [Test]
        public void TestWordTimingIntoALineTimedMapAndBack()
        {
            var up = lines(song);
            var lineTimed = up.Select(l => new LyricLine
            {
                RawText = l.RawText, StartTime = l.StartTime, EndTime = l.EndTime, SingEndTime = l.SingEndTime,
                Units = LrcParser.InterpolateUnits(l.RawText, l.StartTime, l.SingEndTime),
            }).ToArray();

            var map = editor(lineTimed, TimingGranularity.Line);
            Assert.That(putBack(map, up, 1), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(json(at(map, 1).Line), Is.EqualTo(json(up[1])));
            Assert.That(TypeBeatEditorOperations.OrderedLines(map).Select(h => h.Granularity), Is.All.EqualTo(TimingGranularity.Word));

            map = editor(up);
            string other = json(up[0]);
            Assert.That(putBack(map, lineTimed, 1, 1, TimingGranularity.Line), Is.EqualTo(PutBackOutcome.Done));
            Assert.That(json(at(map, 0).Line), Is.EqualTo(other));
        }

        [Test]
        public void TestUnchanged()
        {
            var up = lines(song);
            var map = editor(up);
            TypeBeatEditorOperations.SetLineText(map, at(map, 0), "we were old");

            Assert.That(putBack(map, up, 1, 3), Is.EqualTo(PutBackOutcome.Unchanged));
        }

        [TestCase(-1, 1)]
        [TestCase(4, 1)]
        [TestCase(3, 2)]
        [TestCase(0, 0)]
        [TestCase(1, int.MaxValue)]
        public void TestOutsideTheChart(int first, int count)
        {
            var up = lines(song);
            Assert.That(putBack(editor(up.Take(2).ToArray()), up, first, count), Is.EqualTo(PutBackOutcome.NotFound));
        }

        #region Helpers

        private static PutBackOutcome putBack(EditorBeatmap map, IReadOnlyList<LyricLine> up, int first, int count = 1, TimingGranularity granularity = TimingGranularity.Word)
        {
            var reviewed = TypeBeatEditorOperations.OrderedLines(decode(chart(up, granularity)).HitObjects);
            var history = new RulesetBeatmapChangeHandler(map, new TypeBeatRuleset());
            map.SaveState();

            int transactions = 0;
            map.TransactionBegan += () => transactions++;
            string before = encode(map);

            var outcome = TypeBeatEditorOperations.PutBackLines(map, reviewed, first, count);
            string after = encode(map);

            Assert.That(transactions, Is.EqualTo(outcome == PutBackOutcome.Done ? 1 : 0));
            Assert.That(history.CanUndo.Value, Is.EqualTo(outcome == PutBackOutcome.Done));

            var now = TypeBeatEditorOperations.OrderedLines(map);
            var reopened = TypeBeatEditorOperations.OrderedLines(decode(after).HitObjects);

            Assert.That(now.Select(h => h.LineIndex), Is.EqualTo(Enumerable.Range(0, now.Count)));
            Assert.That(map.HitObjects, Is.EqualTo(now));
            Assert.That(now.Select(h => h.StartTime), Is.EqualTo(now.Select(h => h.Line.StartTime)));
            Assert.That(reopened.Select(h => (json(h.Line), h.Line.EndTime)), Is.EqualTo(now.Select(h => (json(h.Line), h.Line.EndTime))));

            history.RestoreState(-1);
            Assert.That(encode(map), Is.EqualTo(before));
            history.RestoreState(1);
            Assert.That(encode(map), Is.EqualTo(after));

            return outcome;
        }

        /// <summary>A line every 2 seconds from 1000, each until the next one starts.</summary>
        private static LyricLine[] lines(params string[] texts) => texts.Select((t, i) => line(1000 + i * 2000, t)).ToArray();

        /// <summary>Each word 300 ms, 100 ms apart.</summary>
        private static LyricLine line(double start, string text)
        {
            var units = text.Split(' ').Select((t, i) => new TimedUnit { Text = t, StartTime = start + i * 400, EndTime = start + i * 400 + 300, Source = TimingSource.Explicit }).ToArray();
            return new LyricLine { RawText = text, StartTime = start, EndTime = start + 2000, SingEndTime = units[^1].EndTime, Units = units };
        }

        private static LyricLine withEnd(LyricLine line, double end) => new LyricLine
        {
            RawText = line.RawText, StartTime = line.StartTime, EndTime = end, SingEndTime = Math.Min(line.SingEndTime, end), Units = line.Units,
        };

        private static TypeBeatHitObject at(EditorBeatmap map, int index) => TypeBeatEditorOperations.OrderedLines(map)[index];

        private static string[] texts(EditorBeatmap map) => TypeBeatEditorOperations.OrderedLines(map).Select(h => h.Line.RawText).ToArray();

        private static string json(LyricLine line) => chart(new[] { withoutWindow(line) });

        /// <summary>The line alone in a chart, whose end would be the song's.</summary>
        private static LyricLine withoutWindow(LyricLine line) => TypeBeatEditorOperations.Timed(line, line.StartTime, 1_000_000, line.SingEndTime, line.Units, line.BackingVocals);

        private static EditorBeatmap editor(IReadOnlyList<LyricLine> lines, TimingGranularity granularity = TimingGranularity.Word) => new EditorBeatmap(decode(chart(lines, granularity)));

        private static string chart(IReadOnlyList<LyricLine> lines, TimingGranularity granularity = TimingGranularity.Word)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.HitObjects.AddRange(lines.Select((l, i) => new TypeBeatHitObject { StartTime = l.StartTime, LineIndex = i, Line = l, Granularity = granularity }));
            return encode(beatmap);
        }

        private static string encode(IBeatmap beatmap)
        {
            using var writer = new StringWriter();
            TypeBeatBeatmapEncoder.Encode(beatmap, writer);
            return writer.ToString();
        }

        private static Beatmap decode(string text)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
            using var reader = new LineBufferedReader(stream);
            var beatmap = Decoder.GetDecoder<Beatmap>(reader).Decode(reader);
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            return beatmap;
        }

        #endregion
    }
}

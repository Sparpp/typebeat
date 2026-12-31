// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.IO;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Review;
using Decoder = typebeat.Game.Beatmaps.Formats.Decoder;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// "Convert local changes to review": a reviewer's edited copy of a chart against the upload becomes flags for the
    /// owner, one per change, anchored on the upload. Every flag here is also checked to be one the server takes, and every
    /// word or line anchor to resolve exactly where it was placed on the uploaded lines.
    /// </summary>
    [TestFixture]
    public class ReviewChangeConverterTest
    {
        private const long beatmap_id = 4242;
        private const long other_beatmap_id = 4343;
        private const string md5 = "0123456789ABCDEF0123456789ABCDEF";
        private const string other_md5 = "FEDCBA9876543210FEDCBA9876543210";

        [SetUp]
        public void SetUp() => LyricBeatmapDecoder.Register();

        #region The rows of the conversion table

        [Test]
        public void TestWordStartMoved()
        {
            var up = new[] { words(1000, "we", "were", "young") };
            var local = new[] { withWord(up[0], 1, w => word(w.Text, 1450, w.EndTime)) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "word 0:1 start early @1450" }));
        }

        [Test]
        public void TestWordEndMoved()
        {
            var up = new[] { words(1000, "we", "were", "young") };
            var local = new[] { withWord(up[0], 1, w => word(w.Text, w.StartTime, 1650)) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "word 0:1 end late @1650" }));
        }

        // The edge between "we" and "walk", dragged with Shift, then pulled apart, then met from both sides of a gap.
        [TestCase(1400, 1500, 1500, "word 0:0 end early @1500 \"we\" should end and \"walk\" should start at 00:01:500")]
        [TestCase(1400, 1300, 1300, "word 0:0 end late @1300 \"we\" should end and \"walk\" should start at 00:01:300")]
        [TestCase(1400, 1300, 1500, "word 0:0 end late @1300", "word 0:1 start early @1500")]
        [TestCase(1600, 1500, 1500, "word 0:0 end early @1500", "word 0:1 start late @1500")]
        public void TestAnEdgeTwoWordsShareIsOneFlagWhileTheyShareIt(double start, double endNow, double startNow, params string[] expected)
        {
            var up = new[] { lineFrom(1000, word("we", 1000, 1400), word("walk", start, 2000), word("on", 2000, 2400)) };
            var local = new[] { lineFrom(1000, word("we", 1000, endNow), word("walk", startNow, 2000), word("on", 2000, 2400)) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(expected));
        }

        [Test]
        public void TestSharedEdgesMovedAfterSnappingAreAFlagEach()
        {
            // Snapping makes the middle word longer before both its edges are dragged alike.
            var up = song(5, offGrid: true).Skip(1).Prepend(lineFrom(1000, word("we", 1000, 1400), word("walk", 1400, 1990), word("on", 1990, 2500))).ToArray();

            string local = edited(up, (editor, lines) =>
            {
                quantize(editor, lines, 4);
                TypeBeatEditorOperations.SetSharedUnitBoundary(editor, lines[0], 1, 2100);
                TypeBeatEditorOperations.SetSharedUnitBoundary(editor, lines[0], 0, 1475);
            }, withBeat);

            Assert.That(signatures(convert(chart(up, withBeat), local)), Is.EqualTo(new[]
            {
                "difficulty other Snap the whole map to 1/16",
                "word 0:0 end early @1475 \"we\" should end and \"walk\" should start at 00:01:475",
                "word 0:1 end early @2100 \"walk\" should end and \"on\" should start at 00:02:100",
            }));
        }

        [Test]
        public void TestVersionHistorySaysBothWordsOfASharedEdge()
        {
            string older = chart(new[] { lineFrom(1000, word("we", 1000, 1400), word("walk", 1400, 2000)) });
            string newer = chart(new[] { lineFrom(1000, word("we", 1000, 1500), word("walk", 1500, 2000)) });

            var changes = new TypeBeatRuleset().CreateReviewChangeConverter().Compare(new[] { new ReviewChangeDifficulty(beatmap_id, md5, older, newer) });

            Assert.That(changes.Select(c => c.Flag.WordText), Is.EqualTo(new[] { "we", "walk" }));
        }

        // Both edges of the middle word dragged alike; its own subdivision, moved with it, keeps it a whole move.
        [TestCase(false, "word 0:0 end early @1500 \"we\" should end and \"walk\" should start at 00:01:500", "word 0:1 end early @2100 \"walk\" should end and \"on\" should start at 00:02:100")]
        [TestCase(true, "word 0:0 end early @1500", "word 0:1 whole early @1500", "word 0:2 start early @2100")]
        public void TestTwoSharedEdgesMovedAlikeAreAFlagEach(bool subdivided, params string[] expected)
        {
            LyricLine line(double by) => lineFrom(1000, word("we", 1000, 1400 + by),
                word("walk", 1400 + by, 2000 + by, subdivided ? new[] { 1700 + by } : Array.Empty<double>()), word("on", 2000 + by, 2400), word("and", 2400, 2800), word("on", 2800, 3200));

            Assert.That(signatures(convert(new[] { line(0) }, new[] { line(100) })), Is.EqualTo(expected));
        }

        [Test]
        public void TestWordMovedWholeIsOneFlag()
        {
            var up = new[] { lineFrom(1000, word("wanna", 1000, 1600, 1300), word("go", 1700, 2000)) };
            var local = new[] { withWord(up[0], 0, _ => word("wanna", 1040, 1640, 1340)) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "word 0:0 whole early @1040" }));
        }

        [Test]
        public void TestBoundaryMoved()
        {
            var up = new[] { lineFrom(1000, word("wanna", 1000, 1600, 1300), word("go", 1700, 2000)) };
            var local = new[] { withWord(up[0], 0, _ => word("wanna", 1000, 1600, 1350)) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "word 0:0 boundary0 early @1350" }));
        }

        [Test]
        public void TestDifferentPieceCountGivesTheCopysSplit()
        {
            var up = new[] { lineFrom(1000, word("wanna", 1000, 1600, 1300), word("go", 1700, 2000)) };
            var local = new[] { withWord(up[0], 0, _ => split(word("wanna", 1000, 1600, 1200, 1400), 1, 3)) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "word 0:0 whole subdivisions w|an|na" }));
        }

        [Test]
        public void TestOnePieceGivesACount()
        {
            var up = new[] { lineFrom(1000, word("wanna", 1000, 1600, 1300), word("go", 1700, 2000)) };
            var local = new[] { withWord(up[0], 0, _ => word("wanna", 1000, 1600)) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "word 0:0 whole subdivisions #1" }));
        }

        [Test]
        public void TestDifferentLettersGiveTheCopysSplit()
        {
            var up = new[] { lineFrom(1000, split(word("wanna", 1000, 1600, 1300), 2), word("go", 1700, 2000)) };
            var local = new[] { withWord(up[0], 0, _ => split(word("wanna", 1000, 1600, 1300), 3)) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "word 0:0 whole subdivisions wan|na" }));
        }

        [Test]
        public void TestOneWordRetyped()
        {
            var up = new[] { words(1000, "we", "were", "young") };
            var local = new[] { withWord(up[0], 2, w => word("yung", w.StartTime, w.EndTime)) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "word 0:2 whole other Should read \"yung\"" }));
        }

        [Test]
        public void TestTwoTextChangesInALineRewriteTheLine()
        {
            var up = new[] { words(1000, "we", "were", "young") };
            var local = new[] { words(1000, "we", "are", "old") };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "lines 0 other Should read \"we are old\"" }));
        }

        [Test]
        public void TestWordSplitBySpacesRewritesTheLine()
        {
            var up = new[] { lineFrom(1000, word("wanna", 1000, 1600), word("go", 1700, 2000)) };
            var local = new[] { lineFrom(1000, word("wan", 1000, 1300), word("na", 1300, 1600), word("go", 1700, 2000)) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "lines 0 other Should read \"wan na go\"" }));
        }

        [Test]
        public void TestWordRemoved()
        {
            var up = new[] { words(1000, "we", "were", "young") };
            var local = new[] { lineFrom(1000, up[0].Units[0], up[0].Units[2]) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "word 0:1 whole other Remove this word" }));
        }

        [Test]
        public void TestWordAdded()
        {
            var full = words(1000, "we", "were", "young");
            var up = new[] { lineFrom(1000, full.Units[0], full.Units[2]) };
            var local = new[] { full };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "lines 0 other Add \"were\" after \"we\"" }));
        }

        [Test]
        public void TestLineStartMoved()
        {
            var up = new[] { words(1000, "we", "were", "young") };
            var local = new[] { lineFrom(950, up[0].Units.ToArray()) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "lines 0 late @950" }));
        }

        [Test]
        public void TestLineStartAndFirstWordMovedTogetherIsOneFlag()
        {
            var up = new[] { words(1000, "we", "were", "young") };
            var together = new[] { withWord(lineFrom(950, up[0].Units.ToArray()), 0, w => word(w.Text, 950, w.EndTime)) };
            var apart = new[] { withWord(lineFrom(950, up[0].Units.ToArray()), 0, w => word(w.Text, 980, w.EndTime)) };
            var wholeWord = new[] { withWord(lineFrom(950, up[0].Units.ToArray()), 0, w => word(w.Text, 950, w.EndTime - 50)) };

            Assert.That(signatures(convert(up, together)), Is.EqualTo(new[] { "lines 0 late @950" }));
            Assert.That(signatures(convert(up, apart)), Is.EqualTo(new[] { "lines 0 late @950", "word 0:0 start late @980" }));

            // The start is the line's flag; the end, which the line's flag does not say, keeps its own.
            Assert.That(signatures(convert(up, wholeWord)), Is.EqualTo(new[] { "lines 0 late @950", "word 0:0 end late @1250" }));
        }

        [Test]
        public void TestLineEndMoved()
        {
            var up = new[] { words(1000, "we", "were", "young") };
            var local = new[] { lineFrom(1000, 2300, up[0].Units.ToArray()) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "lines 0 early @2300 End of the line should be at 00:02:300" }));
        }

        [Test]
        public void TestRunOfLinesRemoved()
        {
            var up = new[] { words(1000, "one"), words(3000, "two"), words(5000, "three"), words(7000, "four") };
            var local = new[] { up[0], up[3] };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "lines 1+2 other Remove these lines" }));
        }

        [Test]
        public void TestLineAdded()
        {
            var up = new[] { words(1000, "one", "two"), words(5000, "five", "six") };
            var local = new[] { up[0], words(3000, "new", "words"), up[1] };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "lines 0 other Add a line after this one at 00:03:000: \"new words\"" }));
        }

        [Test]
        public void TestLineAddedAtTheStart()
        {
            var up = new[] { words(1000, "one", "two"), words(5000, "five", "six") };
            var local = new[] { words(200, "first"), up[0], up[1] };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "lines 0 other Add a line before this one at 00:00:200: \"first\"" }));
        }

        [Test]
        public void TestLineAddedToADifficultyWithNone()
        {
            var local = new[] { words(1000, "we", "were", "young") };

            Assert.That(signatures(convert(Array.Empty<LyricLine>(), local)),
                Is.EqualTo(new[] { "difficulty other Add a line at 00:01:000: \"we were young\"" }));
        }

        [Test]
        public void TestLineSplit()
        {
            var up = new[] { words(1000, "we", "were", "young") };
            var local = new[] { lineFrom(1000, up[0].Units[0], up[0].Units[1]), lineFrom(1800, up[0].Units[2]) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "lines 0 other Split after \"were\": \"we were\" / \"young\"" }));
        }

        [Test]
        public void TestLinesMerged()
        {
            var full = words(1000, "we", "were", "young");
            var up = new[] { lineFrom(1000, full.Units[0], full.Units[1]), lineFrom(1800, full.Units[2]) };
            var local = new[] { full };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "lines 0+2 other Join into one line: \"we were young\"" }));
        }

        #endregion

        #region Finding the right line

        [Test]
        public void TestIdenticalChorusLinesFlagOnlyTheChangedOne()
        {
            var up = new[] { words(1000, "na", "na", "na"), words(3000, "na", "na", "na"), words(5000, "na", "na", "na") };
            var local = new[] { up[0], withWord(up[1], 1, w => word("na", w.StartTime, w.EndTime - 50)), up[2] };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "word 1:1 end late @3650" }));
        }

        [Test]
        public void TestLineInsertedAboveTheChange()
        {
            var up = new[] { words(1000, "a1", "a2", "a3"), words(3000, "b1", "b2"), words(5000, "c1", "c2", "c3") };
            var local = new[] { up[0], words(2200, "new"), up[1], withWord(up[2], 1, w => word(w.Text, w.StartTime + 50, w.EndTime)) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[]
            {
                "lines 0 other Add a line after this one at 00:02:200: \"new\"",
                "word 2:1 start early @5450",
            }));
        }

        [Test]
        public void TestLineRemovedAboveTheChange()
        {
            var up = new[] { words(1000, "a1", "a2", "a3"), words(3000, "b1", "b2"), words(5000, "c1", "c2", "c3") };
            var local = new[] { up[0], withWord(up[2], 1, w => word(w.Text, w.StartTime + 50, w.EndTime)) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[]
            {
                "lines 1 other Remove this line",
                "word 2:1 start early @5450",
            }));
        }

        #endregion

        #region Grouping by the shift most points share

        [Test]
        public void TestLineMovedAsAWholeIsOneFlag()
        {
            var up = new[] { words(1000, "a1", "a2", "a3"), words(3000, "b1", "b2", "b3"), words(5000, "c1", "c2", "c3") };
            var local = new[] { up[0], TypeBeatEditorOperations.ShiftLine(up[1], 100), up[2] };

            var result = convert(up, local);

            Assert.That(signatures(result), Is.EqualTo(new[] { "lines 1 early @3100 Move this line 100 ms later" }));
        }

        [Test]
        public void TestMostOfALineMovedFlagsTheOddOneOut()
        {
            var up = new[] { words(1000, "a1", "a2", "a3"), words(3000, "b1", "b2", "b3"), words(5000, "c1", "c2", "c3") };
            var moved = TypeBeatEditorOperations.ShiftLine(up[1], 80);
            var local = new[] { up[0], withWord(moved, 1, w => word(w.Text, w.StartTime, up[1].Units[1].EndTime)), up[2] };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[]
            {
                "lines 1 early @3080 Move this line 80 ms later",
                "word 1:1 end late @3700",
            }));
        }

        [Test]
        public void TestShiftAllTimesIsOneDifficultyFlag()
        {
            var up = new[] { words(1000, "a1", "a2", "a3"), words(3000, "b1", "b2", "b3"), words(5000, "c1", "c2", "c3") };
            var editor = new EditorBeatmap(beatmapOf(up, TimingGranularity.Word));

            TypeBeatEditorOperations.ShiftAllTimes(editor, 120);

            var result = convert(chart(up), encode(editor));

            Assert.That(signatures(result), Is.EqualTo(new[] { "difficulty other Move the whole map 120 ms later" }));
        }

        [TestCase(12.5)]
        public void TestShiftAllTimesOnFractionalTimesIsOneDifficultyFlag(double shift)
        {
            // Times off the millisecond grid, as an aligner writes them: every point moves alike, rounding aside.
            var random = new Random(7);
            var up = new LyricLine[6];

            for (int l = 0; l < up.Length; l++)
            {
                double start = 1000 + l * 3000 + random.NextDouble() * 10;
                var units = new TimedUnit[4];

                for (int w = 0; w < units.Length; w++)
                {
                    double from = start + w * 400 + random.NextDouble() * 50;
                    units[w] = word($"w{l}x{w}", Math.Round(from, 3), Math.Round(from + 250 + random.NextDouble() * 30, 3));
                }

                up[l] = lineFrom(units[0].StartTime, units);
            }

            var result = convert(chart(up), edited(up, (editor, _) => TypeBeatEditorOperations.ShiftAllTimes(editor, shift)));

            Assert.That(signatures(result), Has.Exactly(1).Items.And.All.Match(@"^difficulty other Move the whole map 1[23] ms later$"));
        }

        [Test]
        public void TestWholeMapShiftWithThreeOddWords()
        {
            var up = new[] { words(1000, "a1", "a2", "a3"), words(3000, "b1", "b2", "b3"), words(5000, "c1", "c2", "c3") };
            var shifted = up.Select(l => TypeBeatEditorOperations.ShiftLine(l, 120)).ToArray();
            var local = new[]
            {
                withWord(shifted[0], 1, w => word(w.Text, w.StartTime + 30, w.EndTime)),
                withWord(shifted[1], 2, w => word(w.Text, w.StartTime + 30, w.EndTime)),
                withWord(shifted[2], 0, w => word(w.Text, w.StartTime + 30, w.EndTime)),
            };

            // Each odd word's target is where it is in the copy: the upload's time, plus the whole map's 120, plus its own 30.
            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[]
            {
                "difficulty other Move the whole map 120 ms later",
                "word 0:1 start early @1550",
                "word 1:2 start early @3950",
                "word 2:0 start early @5150",
            }));
        }

        [Test]
        public void TestAGroupMoveOfALinesWordsLeavesItsStartAndBackingVocals()
        {
            var up = new[] { words(1000, "we", "were"), withBacking(words(3000, "so", "long", "now"), new BackingVocal("ooh", 3100, 3500)), words(6000, "end") };

            // Every word of the line selected and dragged: the line's start and its backing vocal stay where they are.
            string local = edited(up, (editor, lines) => moveGroup(editor, lines[1], 100));

            Assert.That(signatures(convert(chart(up), local)), Is.EqualTo(new[] { "lines 1 early @3100 Move this line 100 ms later" }));
        }

        [Test]
        public void TestAWordLeftBehindByALineMoveIsJudgedAsTheOwnerSeesIt()
        {
            var up = new[] { words(1000, "we", "were"), words(3000, "so", "long", "now"), words(6000, "end") };

            // The line's words dragged 100 ms later, then one of them 50 ms back: the owner sees it 50 ms early.
            string local = edited(up, (editor, lines) =>
            {
                moveGroup(editor, lines[1], 100);
                TypeBeatEditorOperations.MoveUnit(editor, lines[1], 1, 3450);
            });

            Assert.That(signatures(convert(chart(up), local)), Is.EqualTo(new[]
            {
                "lines 1 early @3100 Move this line 100 ms later",
                "word 1:1 whole early @3450",
            }));
        }

        [Test]
        public void TestWhatNeverVotesIsUnchangedWhetherItStayedOrMovedWithTheLine()
        {
            var middle = withUnromanised(withBacking(words(3000, "so", "long", "now"), new BackingVocal("ooh", 3100, 3500)), new UnromanisedWord(1, "日", 3330, 3370));
            var up = new[] { words(1000, "we", "were"), middle, words(6000, "end") };

            // Its words dragged as a group leave the backing vocal and the unromanised word where they were; the whole line
            // moved takes them along. Neither is a change of its own.
            string grouped = edited(up, (editor, lines) => moveGroup(editor, lines[1], 100));
            var shifted = new[] { up[0], TypeBeatEditorOperations.ShiftLine(up[1], 100), up[2] };

            Assert.That(decodeLines(chart(up))[1].UnromanisedWords, Has.Count.EqualTo(1), "the upload keeps its unromanised word");
            Assert.That(signatures(convert(chart(up), grouped)), Is.EqualTo(new[] { "lines 1 early @3100 Move this line 100 ms later" }));
            Assert.That(signatures(convert(up, shifted)), Is.EqualTo(new[] { "lines 1 early @3100 Move this line 100 ms later" }));

            // Moved some other way, the backing vocal is. Nothing in the editor times an unromanised word.
            var retimed = new[] { up[0], withUnromanised(withBacking(middle, new BackingVocal("ooh", 3150, 3500)), new UnromanisedWord(1, "日", 3340, 3370)), up[2] };

            Assert.That(signatures(convert(up, retimed)), Is.EqualTo(new[] { "lines 1 other Re-time the backing vocals" }));
        }

        [Test]
        public void TestNeighbouringLinesMovedAlikeAreOneFlag()
        {
            var up = Enumerable.Range(0, 6).Select(i => words(1000 + i * 2000, $"a{i}", $"b{i}", $"c{i}")).ToArray();

            // Lines 2 to 4 moved by the same amount, and line 5 by another.
            var local = up.Select((l, i) => i >= 1 && i <= 3 ? TypeBeatEditorOperations.ShiftLine(l, 50) : i == 4 ? TypeBeatEditorOperations.ShiftLine(l, -80) : l).ToArray();

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[]
            {
                "lines 1+3 early @3050 Move these lines 50 ms later",
                "lines 4 late @8920 Move this line 80 ms earlier",
            }));
        }

        [Test]
        public void TestMovingAllButTheFirstLinesIsSaidOnTheLinesThatMoved()
        {
            var up = Enumerable.Range(0, 6).Select(i => words(1000 + i * 2000, $"a{i}", $"b{i}", $"c{i}")).ToArray();
            var local = up.Select((l, i) => i >= 2 ? TypeBeatEditorOperations.ShiftLine(l, 50) : l).ToArray();

            // Most of the map moved, but saying so would ask for the first two lines to come back.
            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "lines 2+4 early @5050 Move these lines 50 ms later" }));
        }

        [Test]
        public void TestALineIsOnlySaidToMoveWhenThatTakesFewerFlags()
        {
            // With its hold's ticks, the first word is most of the second line's times.
            var hold = new WordHold(1, 3100, 3500) { Ticks = new[] { 3200d, 3300d, 3400d } };
            var up = new[] { words(1000, "we", "were"), lineFrom(3000, held(word("wanna", 3000, 3600), hold), word("go", 3800, 4000)), lineFrom(6000, word("ohoho", 6000, 8000)) };

            string oneWord = edited(up, (editor, lines) => TypeBeatEditorOperations.MoveUnit(editor, lines[1], 0, 3100));

            // Half of the last line's times moved by one amount and half by another.
            string bothEnds = edited(up, (editor, lines) =>
            {
                TypeBeatEditorOperations.SetLineStart(editor, lines[2], 5970);
                TypeBeatEditorOperations.SetUnitTiming(editor, lines[2], 0, 5970, 7985);
            });

            Assert.That(signatures(convert(chart(up), oneWord)), Is.EqualTo(new[] { "word 1:0 whole early @3100" }));
            Assert.That(signatures(convert(chart(up), bothEnds)), Is.EqualTo(new[] { "lines 2 late @5970", "word 2:0 end late @7985" }));
        }

        [Test]
        public void TestExactlyHalfTheMapMovedIsNoMapMove()
        {
            // Kept as built: an exact half and half is a tie, and "unchanged" wins it.
            var up = new[] { words(1000, "a1", "a2"), words(3000, "b1", "b2") };
            var local = new[] { TypeBeatEditorOperations.ShiftLine(up[0], 100), up[1] };

            var result = convert(up, local);

            Assert.That(signatures(result), Is.EqualTo(new[] { "lines 0 early @1100 Move this line 100 ms later" }));
        }

        #endregion

        #region What an edit carries along

        [Test]
        public void TestDraggingAWordCarriesItsPauseAndHold()
        {
            var up = new[] { words(1000, "we", "were"), lineFrom(3000, paused(word("wanna", 3000, 3600), new WordPause(3200, 3300, 2)), word("go", 3800, 4000)) };
            var withHold = new[] { words(1000, "we", "were"), lineFrom(3000, held(word("wanna", 3000, 3600), new WordHold(1, 3100, 3350)), word("go", 3800, 4000)) };

            Assert.That(signatures(convert(chart(up), edited(up, (editor, lines) => TypeBeatEditorOperations.MoveUnit(editor, lines[1], 0, 3100)))),
                Is.EqualTo(new[] { "word 1:0 whole early @3100" }));
            Assert.That(signatures(convert(chart(withHold), edited(withHold, (editor, lines) => TypeBeatEditorOperations.MoveUnit(editor, lines[1], 0, 3100)))),
                Is.EqualTo(new[] { "word 1:0 whole early @3100" }));
        }

        [Test]
        public void TestDraggingAWordEdgeDoesNotFlagWhatItClamps()
        {
            var up = new[]
            {
                words(1000, "we", "were"),
                lineFrom(3000, held(word("wanna", 3000, 3600), new WordHold(1, 3100, 3500)), word("go", 3800, 4000)),
                lineFrom(5000, paused(word("gonna", 5000, 5600), new WordPause(5400, 5500, 2)), word("go", 5800, 6000)),
                lineFrom(7000, word("dancing", 7000, 7600, 7300), word("go", 7800, 8000)),
            };

            // The end pulled in: the hold is trimmed to the shorter word, the rest and the cut past it are dropped.
            string local = edited(up, (editor, lines) =>
            {
                TypeBeatEditorOperations.SetUnitTiming(editor, lines[1], 0, 3000, 3400);
                TypeBeatEditorOperations.SetUnitTiming(editor, lines[2], 0, 5000, 5250);
                TypeBeatEditorOperations.SetUnitTiming(editor, lines[3], 0, 7000, 7250);
            });

            Assert.That(signatures(convert(chart(up), local)), Is.EqualTo(new[]
            {
                "word 1:0 end late @3400",
                "word 2:0 end late @5250",
                "word 3:0 end late @7250",
            }));
        }

        [Test]
        public void TestDraggingTheLastWordsEndIsOneFlag()
        {
            var up = new[] { words(1000, "we", "were", "young"), words(4000, "so", "long") };

            // The line's sung end follows its last word.
            string dragged = edited(up, (editor, lines) => TypeBeatEditorOperations.SetUnitTiming(editor, lines[0], 2, 1800, 2250));
            string moved = edited(up, (editor, lines) => TypeBeatEditorOperations.MoveUnit(editor, lines[0], 2, 1900));

            Assert.That(signatures(convert(chart(up), dragged)), Is.EqualTo(new[] { "word 0:2 end early @2250" }));
            Assert.That(signatures(convert(chart(up), moved)), Is.EqualTo(new[] { "word 0:2 whole early @1900" }));
        }

        [Test]
        public void TestMovingALineStartOverThePreviousLineIsOneFlag()
        {
            var up = new[] { words(1000, "we", "were", "young"), words(3000, "so", "long") };

            // The previous line's last word and sung end are cut short where this line now starts.
            string local = edited(up, (editor, lines) => TypeBeatEditorOperations.SetLineStart(editor, lines[1], 2000));

            Assert.That(signatures(convert(chart(up), local)), Is.EqualTo(new[] { "lines 1 late @2000" }));
        }

        [Test]
        public void TestARetypedWordMovedOffItsTimeKeepsItsTiming()
        {
            var up = new[] { words(1000, "we", "were", "young", "now") };

            // "young" (1800 to 2100) retyped and moved to 2110 to 2190, clear of its old time.
            string local = edited(up, (editor, lines) =>
            {
                TypeBeatEditorOperations.SetWordText(editor, lines[0], 2, "yung");
                TypeBeatEditorOperations.SetUnitTiming(editor, lines[0], 2, 2110, 2190);
            });

            Assert.That(signatures(convert(chart(up), local)), Is.EqualTo(new[]
            {
                "word 0:2 start early @2110",
                "word 0:2 end early @2190",
                "word 0:2 whole other Should read \"yung\"",
            }));
        }

        [Test]
        public void TestARetypedWordMovedOffItsTimeInTheFileKeepsItsTiming()
        {
            var up = new[] { words(1000, "we", "were", "young", "now") };

            // "young" (1800 to 2100) retyped and moved clear of its old time, as a file written elsewhere has it.
            Assert.That(signatures(convert(up, new[] { withWord(up[0], 2, _ => word("yung", 2110, 2190)) })), Is.EqualTo(new[]
            {
                "word 0:2 start early @2110",
                "word 0:2 end early @2190",
                "word 0:2 whole other Should read \"yung\"",
            }));

            // Moved over the start of "now" (2200), which the decoder then starts where "yung" ends.
            var overlapping = new[] { withWord(up[0], 2, _ => word("yung", 2150, 2300)) };

            Assert.That(decodeLines(chart(overlapping))[0].Units[3].StartTime, Is.EqualTo(2300));
            Assert.That(signatures(convert(up, overlapping)), Is.EqualTo(new[]
            {
                "word 0:2 start early @2150",
                "word 0:2 end early @2300",
                "word 0:3 start early @2300",
                "word 0:2 whole other Should read \"yung\"",
            }));
        }

        [Test]
        public void TestASplitLineWithItsBackingVocalRetypedSaysBoth()
        {
            var whole = withBacking(words(1000, "we", "were", "young", "so", "long"), new BackingVocal("ooh", 1100, 1400));
            var up = new[] { whole, words(5000, "next") };

            // Split after "young" in a file written elsewhere, and the backing vocal retyped in the first half.
            var local = new[]
            {
                withBacking(lineFrom(1000, whole.Units.Take(3).ToArray()), new BackingVocal("ahh", 1100, 1400)),
                lineFrom(whole.Units[3].StartTime, whole.Units.Skip(3).ToArray()),
                up[1],
            };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[]
            {
                "lines 0 other Backing vocals should read \"ahh\"",
                "lines 0 other Split after \"young\": \"we were young\" / \"so long\"",
            }));
        }

        [Test]
        public void TestASplitOrJoinedLineSaysWhatElseChanged()
        {
            var line = withBacking(withSealGrace(words(1000, "we", "were", "young", "so", "long"), 300), new BackingVocal("ooh", 1100, 1400, 0.25));
            var up = new[] { line, words(5000, "next") };

            // As the editor splits and joins them, backing vocals re-placed against their new lines.
            string split = edited(up, (editor, lines) => TypeBeatEditorOperations.SplitLine(editor, lines[0], 3));
            string splitAndRetimed = edited(up, (editor, lines) =>
            {
                TypeBeatEditorOperations.SplitLine(editor, lines[0], 3);
                TypeBeatEditorOperations.SetBackingVocalTiming(editor, editor.HitObjects.OfType<TypeBeatHitObject>().OrderBy(h => h.StartTime).First(), 0, 1150, 1450);
            });

            Assert.That(signatures(convert(chart(up), split)), Is.EqualTo(new[] { "lines 0 other Split after \"young\": \"we were young\" / \"so long\"" }));
            Assert.That(signatures(convert(chart(up), splitAndRetimed)), Is.EqualTo(new[]
            {
                "lines 0 other Split after \"young\": \"we were young\" / \"so long\"",
                "lines 0 other Re-time the backing vocals",
            }));

            var halves = new[] { withBacking(words(1000, "we", "were"), new BackingVocal("ooh", 1100, 1400)), withBacking(withSealGrace(words(1800, "young"), 200), new BackingVocal("ah", 1900, 2000)) };

            // The joined line takes the second line's seal grace.
            string joined = edited(halves, (editor, lines) => TypeBeatEditorOperations.MergeWithNext(editor, lines[0]));
            string joinedAndRetyped = edited(halves, (editor, lines) =>
            {
                TypeBeatEditorOperations.MergeWithNext(editor, lines[0]);
                TypeBeatEditorOperations.SetBackingVocalText(editor, lines[0], "ooh oh");
            });

            Assert.That(signatures(convert(chart(halves), joined)), Is.EqualTo(new[] { "lines 0+2 other Join into one line: \"we were young\"" }));
            Assert.That(signatures(convert(chart(halves), joinedAndRetyped)), Is.EqualTo(new[]
            {
                "lines 0+2 other Backing vocals should read \"ooh oh\"",
                "lines 0+2 other Join into one line: \"we were young\"",
            }));
        }

        #endregion

        #region Line-timed maps

        [Test]
        public void TestLineTimedMapComparesLinesAndText()
        {
            var up = new[] { words(1000, "we", "were", "young"), words(3000, "so", "long") };
            var local = new[] { withWord(up[0], 2, w => word("yung", w.StartTime, w.EndTime)), lineFrom(2950, up[1].Units.ToArray()) };

            Assert.That(signatures(convert(chart(up, granularity: TimingGranularity.Line), chart(local, granularity: TimingGranularity.Line))), Is.EqualTo(new[]
            {
                "word 0:2 whole other Should read \"yung\"",
                "lines 1 late @2950",
            }));
        }

        [Test]
        public void TestLineTimingToWordTimingIsOneNote()
        {
            var up = new[] { words(1000, "we", "were", "young"), words(3000, "so", "long") };

            Assert.That(signatures(convert(chart(up, granularity: TimingGranularity.Line), chart(up))),
                Is.EqualTo(new[] { "difficulty other Timing should be by word, not by whole line" }));
        }

        #endregion

        #region One flag for each change, where it is

        [Test]
        public void TestPausesAreFlaggedOnTheirWord()
        {
            var up = new[] { words(1000, "we", "were"), lineFrom(3000, word("gone", 3000, 3800), word("now", 4000, 4300)) };
            var line = up[1];

            string added = edited(up, (editor, lines) =>
            {
                TypeBeatEditorOperations.InsertWordPause(editor, lines[1], 0, 3300);
                TypeBeatEditorOperations.SetWordPauseEnd(editor, lines[1], 0, 0, 3500);
            });

            Assert.That(signatures(convert(chart(up), added)), Is.EqualTo(new[] { "word 1:0 whole other \"gone\" should have a pause from 00:03:300 to 00:03:500" }));

            var paused = new[] { up[0], withWord(line, 0, w => ReviewChangeConverterTest.paused(w, new WordPause(3300, 3500, 2))) };
            string moved = edited(paused, (editor, lines) => TypeBeatEditorOperations.SetWordPauseEnd(editor, lines[1], 0, 0, 3450));
            string removed = edited(paused, (editor, lines) => TypeBeatEditorOperations.RemoveWordPause(editor, lines[1], 0, 0));

            Assert.That(signatures(convert(chart(paused), moved)), Is.EqualTo(new[] { "word 1:0 whole other \"gone\"'s pause should be from 00:03:300 to 00:03:450" }));
            Assert.That(signatures(convert(chart(paused), removed)), Is.EqualTo(new[] { "word 1:0 whole other \"gone\" should have no pause" }));
        }

        [Test]
        public void TestOneOfSeveralPausesIsNamed()
        {
            var up = new[] { lineFrom(1000, paused(word("forever", 1000, 3000), new WordPause(1400, 1600, 2), new WordPause(2000, 2200, 4)), word("now", 3200, 3500)) };

            string moved = edited(up, (editor, lines) => TypeBeatEditorOperations.SetWordPauseEnd(editor, lines[0], 0, 1, 2300));
            string removed = edited(up, (editor, lines) => TypeBeatEditorOperations.RemoveWordPause(editor, lines[0], 0, 1));

            Assert.That(signatures(convert(chart(up), moved)), Is.EqualTo(new[] { "word 0:0 whole other \"forever\"'s 2nd pause should be from 00:02:000 to 00:02:300" }));
            Assert.That(signatures(convert(chart(up), removed)), Is.EqualTo(new[] { "word 0:0 whole other \"forever\" should have no pause from 00:02:000 to 00:02:200" }));
        }

        [Test]
        public void TestAPauseBeforeAnotherLetterAlsoSaysWhereTheWordIsCut()
        {
            var up = new[] { lineFrom(1000, word("gone", 1000, 1800), word("now", 2000, 2300)) };

            // The editor would put a pause started here before the "n".
            var local = new[] { withWord(up[0], 0, w => paused(w, new WordPause(1300, 1500, 3))) };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[]
            {
                "word 0:0 whole other \"gone\" should have a pause from 00:01:300 to 00:01:500",
                "word 0:0 whole subdivisions gon|e",
            }));
        }

        [Test]
        public void TestHoldsAreFlaggedOnTheirWord()
        {
            var up = new[] { words(1000, "we", "were"), lineFrom(3000, word("gone", 3000, 3800), word("now", 4000, 4300)) };
            WordHold hold = default;

            string added = edited(up, (editor, lines) => hold = TypeBeatEditorOperations.AddHold(editor, lines[1], 0, null, 3150)!.Value);

            Assert.That(signatures(convert(chart(up), added)), Is.EqualTo(new[]
            {
                $"word 1:0 whole other \"gone\" should be held from {ReviewFlagText.FormatTime(hold.StartTime)} to {ReviewFlagText.FormatTime(hold.EndTime)}",
            }));

            var held = new[] { up[0], withWord(up[1], 0, w => ReviewChangeConverterTest.held(w, new WordHold(1, 3200, 3400))) };
            string moved = edited(held, (editor, lines) => TypeBeatEditorOperations.SetHoldEnd(editor, lines[1], 0, 0, 3500));
            string removed = edited(held, (editor, lines) => TypeBeatEditorOperations.RemoveHold(editor, lines[1], 0, 0));

            Assert.That(signatures(convert(chart(held), moved)), Is.EqualTo(new[] { "word 1:0 whole other \"gone\"'s hold should be from 00:03:200 to 00:03:500" }));
            Assert.That(signatures(convert(chart(held), removed)), Is.EqualTo(new[] { "word 1:0 whole other \"gone\" should not be held" }));
        }

        [Test]
        public void TestAHoldOnAnotherLetterOrWithOtherTicksReadsAsTheLineBoxShowsIt()
        {
            var hold = new WordHold(1, 3200, 3400);
            var up = new[] { words(1000, "we", "were"), lineFrom(3000, held(word("gone", 3000, 3800), hold), word("now", 4000, 4300)) };

            string otherLetter = edited(up, (editor, lines) =>
            {
                TypeBeatEditorOperations.RemoveHold(editor, lines[1], 0, 0);
                TypeBeatEditorOperations.AddHold(editor, lines[1], 0, 2, 0);
            });
            string ticked = edited(up, (editor, lines) => TypeBeatEditorOperations.SetLineBoxText(editor, lines[1], "go=**ne now", false));

            Assert.That(signatures(convert(chart(up), otherLetter)), Has.Length.EqualTo(2).And.Some.EqualTo("word 1:0 whole other Should read \"gon=e\""));
            Assert.That(signatures(convert(chart(up), ticked)), Is.EqualTo(new[] { "word 1:0 whole other Should read \"go=**ne\"" }));
        }

        [Test]
        public void TestMovedTicksSayWhereTheyShouldBe()
        {
            var hold = new WordHold(1, 3200, 3600) { Ticks = new[] { 3300d, 3400d } };
            var up = new[] { words(1000, "we", "were"), lineFrom(3000, held(word("gone", 3000, 3800), hold), word("now", 4000, 4300)) };

            string moved = edited(up, (editor, lines) => TypeBeatEditorOperations.SetHoldTickTime(editor, lines[1], 0, 0, 1, 3450));

            // Dragging the hold keeps its ticks where they were, so that is no change of theirs.
            string dragged = edited(up, (editor, lines) => TypeBeatEditorOperations.SetHoldStart(editor, lines[1], 0, 0, 3220));

            Assert.That(signatures(convert(chart(up), moved)), Is.EqualTo(new[] { "word 1:0 whole other \"gone\"'s hold should have ticks at 00:03:300 and 00:03:450" }));
            Assert.That(signatures(convert(chart(up), dragged)), Is.EqualTo(new[] { "word 1:0 whole other \"gone\"'s hold should be from 00:03:220 to 00:03:600" }));
        }

        [Test]
        public void TestManyMovedTicksAreNotWrittenOut()
        {
            var hold = new WordHold(1, 3200, 5200) { Ticks = Enumerable.Range(1, 9).Select(i => 3200d + i * 200).ToArray() };
            var up = new[] { words(1000, "we", "were"), lineFrom(3000, held(word("gone", 3000, 5400), hold), word("now", 5500, 5900)) };

            string moved = edited(up, (editor, lines) => TypeBeatEditorOperations.SetHoldTickTime(editor, lines[1], 0, 0, 1, 3650));

            Assert.That(signatures(convert(chart(up), moved)), Is.EqualTo(new[] { "word 1:0 whole other Re-time the ticks on \"gone\"'s hold" }));
        }

        [Test]
        public void TestHoldsAreComparedAsAPlayHonoursThem()
        {
            // Runs past its word, so no play honours it: the editor drops it when the map is opened, so its absence is no change.
            var up = new[] { lineFrom(1000, held(word("wanna", 1000, 1600), new WordHold(1, 1150, 1650)), word("go", 1700, 2000)) };
            var dropped = new[] { lineFrom(1000, word("wanna", 1000, 1600), word("go", 1700, 2000)) };

            Assert.That(convert(up, dropped).Flags, Is.Empty);
        }

        [Test]
        public void TestBackingVocalsAreFlaggedOnTheirLine()
        {
            var line = withBacking(words(3000, "so", "long", "now"), new BackingVocal("ooh", 3100, 3500));
            var up = new[] { words(1000, "we", "were"), line, words(6000, "end") };

            string added = edited(up, (editor, lines) => TypeBeatEditorOperations.SetBackingVocalText(editor, lines[2], "ooh ah"));
            string removed = edited(up, (editor, lines) => TypeBeatEditorOperations.SetBackingVocalText(editor, lines[1], null));
            string placed = edited(up, (editor, lines) => TypeBeatEditorOperations.SetBackingVocalAnchor(editor, lines[1], 0, 0.3));

            Assert.That(signatures(convert(chart(up), added)), Is.EqualTo(new[] { "lines 2 other Backing vocals should read \"ooh ah\"" }));
            Assert.That(signatures(convert(chart(up), removed)), Is.EqualTo(new[] { "lines 1 other There should be no backing vocals here" }));
            Assert.That(signatures(convert(chart(up), placed)), Is.EqualTo(new[] { "lines 1 other \"ooh\" should pop up 30% from the left" }));
        }

        [Test]
        public void TestRetimedBackingVocalsAreOneFlagOnTheirLines()
        {
            static LyricLine line(int i, double late = 0) => withBacking(words(1000 + i * 2000, $"a{i}", $"b{i}", $"c{i}"), new BackingVocal("ooh", 1100 + i * 2000 + late, 1500 + i * 2000));

            var up = Enumerable.Range(0, 6).Select(i => i == 2 ? words(5000, "none", "here") : line(i)).ToArray();

            // Lines 2 and 4, with a line between them that has none.
            Assert.That(signatures(convert(up, up.Select((l, i) => i == 1 || i == 3 ? line(i, 40) : l).ToArray())), Is.EqualTo(new[] { "lines 1+3 other Re-time the backing vocals" }));
            Assert.That(signatures(convert(up, up.Select((l, i) => i == 2 ? l : line(i, 40)).ToArray())), Is.EqualTo(new[] { "difficulty other Re-time the backing vocals" }));
        }

        [Test]
        public void TestTheOriginalScriptIsFlaggedOnItsLine()
        {
            var up = new[] { withOriginal(words(1000, "ni", "hon"), "\u65e5 \u672c"), withOriginal(words(3000, "yo", "ru"), "\u591c \u308b"), words(5000, "end") };

            // What the editor's normalisation does on opening: the caption spread onto its words.
            var spread = new[] { withOriginal(lineFrom(1000, withWordOriginal(up[0].Units[0], "\u65e5"), withWordOriginal(up[0].Units[1], "\u672c")), "\u65e5 \u672c"), up[1], up[2] };

            Assert.That(convert(up, spread).Flags, Is.Empty);
            Assert.That(signatures(convert(up, new[] { withOriginal(up[0], "\u65e5\u672c"), up[1], up[2] })),
                Is.EqualTo(new[] { "lines 0 other Original script should read \"\u65e5\u672c\"" }));
            Assert.That(signatures(convert(up, new[] { up[0], words(3000, "yo", "ru"), up[2] })), Is.EqualTo(new[] { "lines 1 other There should be no original script here" }));
        }

        [Test]
        public void TestTheOriginalScriptOfARetypedWordNeedsNoFlagOfItsOwn()
        {
            // Read over the line as "la canción", which the editor changes with the words it is made of.
            var up = new[] { words(1000, "we", "were"), lineFrom(3000, word("la", 3000, 3300), withWordOriginal(word("cancion", 3400, 3900), "canción"), word("mas", 4000, 4400)) };

            string retyped = edited(up, (editor, lines) => TypeBeatEditorOperations.SetWordText(editor, lines[1], 0, "una"));
            string removed = edited(up, (editor, lines) => TypeBeatEditorOperations.SetLineBoxText(editor, lines[1], "la mas", false));
            string respelled = edited(up, (editor, lines) => TypeBeatEditorOperations.SetWordOriginal(editor, lines[1], 1, "canciön", proposeRomanisation: false));

            Assert.That(signatures(convert(chart(up), retyped)), Is.EqualTo(new[] { "word 1:0 whole other Should read \"una\"" }));
            Assert.That(signatures(convert(chart(up), removed)), Is.EqualTo(new[] { "word 1:1 whole other Remove this word" }));
            Assert.That(signatures(convert(chart(up), respelled)), Is.EqualTo(new[] { "lines 1 other Original script should read \"la canciön mas\"" }));
        }

        [Test]
        public void TestAHoldMarkedInTheOriginalScriptIsFlagged()
        {
            var up = new[] { words(1000, "we", "were"), withOriginal(lineFrom(3000, withWordOriginal(word("la", 3000, 3300), "la"), withWordOriginal(word("cancion", 3400, 4900), "canción")), "la canción") };
            string held = edited(up, (editor, lines) => TypeBeatEditorOperations.AddHold(editor, lines[1], 1, 1, 0));
            string marked = edited(up, (editor, lines) =>
            {
                TypeBeatEditorOperations.AddHold(editor, lines[1], 1, 1, 0);
                TypeBeatEditorOperations.SetLineOriginal(editor, lines[1], "la ca=nción");
            });

            Assert.That(signatures(convert(held, marked)), Is.EqualTo(new[] { "lines 1 other Original script should read \"la ca=nción\"" }));
            Assert.That(signatures(convert(marked, held)), Is.EqualTo(new[] { "lines 1 other Original script should read \"la canción\"" }));
            Assert.That(convert(marked, marked).Flags, Is.Empty);
        }

        [Test]
        public void TestTheOriginalScriptAddedToAMapIsOneFlag()
        {
            var up = new[] { words(1000, "ni", "hon"), words(3000, "yo", "ru"), words(5000, "end"), words(7000, "oh") };
            var local = new[] { withOriginal(up[0], "\u65e5 \u672c"), withOriginal(up[1], "\u591c \u308b"), up[2], up[3] };

            Assert.That(signatures(convert(up, local)), Is.EqualTo(new[] { "difficulty other Add the original script" }));

            // On one line, it is that line's.
            Assert.That(signatures(convert(up, new[] { local[0], up[1], up[2], up[3] })), Is.EqualTo(new[] { "lines 0 other Original script should read \"\u65e5 \u672c\"" }));
        }

        #endregion

        #region Settings

        [Test]
        public void TestSettingsAreFlaggedOnTheirFields()
        {
            var up = new[] { words(1000, "we", "were", "young") };

            var result = convert(chart(up, b => b.Metadata.Title = "Song"), chart(up, b =>
            {
                b.Metadata.Title = "Song (TV Size)";
                b.Metadata.Tags = "pop live";
                b.Metadata.PreviewTime = 5000;
                b.Metadata.BackgroundFile = "bg.jpg";
                withBeat(b);
            }));

            // No field sets the preview point.
            Assert.That(signatures(result), Is.EqualTo(new[]
            {
                "setting [Metadata: Title] other Title should be \"Song (TV Size)\"",
                "setting [Metadata: Mapper tags] other Tags should be \"pop live\"",
                "setting [Resources: Background] other Background should be \"bg.jpg\"",
                "difficulty other The preview point should be at 00:05:000",
                "setting [BPM] other The timing points should be 00:00:000 120 BPM",
            }));
        }

        [Test]
        public void TestARomanisedNameIsOnlySaidWhenItIsNotTheNewName()
        {
            var up = new[] { words(1000, "we", "were", "young") };

            string named(string title, string romanised) => chart(up, b =>
            {
                b.Metadata.TitleUnicode = title;
                b.Metadata.Title = romanised;
            });

            Assert.That(signatures(convert(named("Song", "Song"), named("Tune", "Tune"))), Is.EqualTo(new[] { "setting [Metadata: Title] other Title should be \"Tune\"" }));
            Assert.That(signatures(convert(named("\u591c", "Yoru"), named("\u591c", "Night"))),
                Is.EqualTo(new[] { "setting [Metadata: Romanised Title] other Romanised title should be \"Night\"" }));
            Assert.That(signatures(convert(named("Song", "Song"), named("\u591c", "Yoru"))), Is.EqualTo(new[]
            {
                "setting [Metadata: Title] other Title should be \"\u591c\"",
                "setting [Metadata: Romanised Title] other Romanised title should be \"Yoru\"",
            }));
        }

        [Test]
        public void TestASettingIsOnEachDifficultyThatNeedsItUnlessAllDo()
        {
            var first = new[] { words(1000, "we", "were", "young") };
            var second = new[] { words(1000, "we", "young") };

            // A background is each difficulty's own; the song's title is not, whichever copy it was changed in.
            var one = convert(
                (beatmap_id, md5, chart(first), chart(first)),
                (other_beatmap_id, other_md5, chart(second), chart(second, b => (b.Metadata.BackgroundFile, b.Metadata.Title) = ("bg.jpg", "New"))));

            Assert.That(signatures(one), Is.EqualTo(new[] { "setting [Metadata: Title] other Title should be \"New\"", "difficulty other Background should be \"bg.jpg\"" }));
            Assert.That(one.Flags[1].BeatmapId, Is.EqualTo(other_beatmap_id));

            var both = convert(
                (beatmap_id, md5, chart(first), chart(first, b => b.Metadata.BackgroundFile = "bg.jpg")),
                (other_beatmap_id, other_md5, chart(second), chart(second, b => b.Metadata.BackgroundFile = "bg.jpg")));

            Assert.That(signatures(both), Is.EqualTo(new[] { "setting [Resources: Background] other Background should be \"bg.jpg\"" }));

            // One the reviewer has no copy of may be different.
            var missing = convert(
                (beatmap_id, md5, chart(first), null),
                (other_beatmap_id, other_md5, chart(second), chart(second, b => b.Metadata.BackgroundFile = "bg.jpg")));

            Assert.That(signatures(missing), Is.EqualTo(new[] { "difficulty other Background should be \"bg.jpg\"" }));
        }

        #endregion

        #region What was done to many lines at once

        [Test]
        public void TestAnOffsetIsSaidOnceHoweverMuchWasRetimedAfterIt()
        {
            var up = song(8);

            // Most words timed by hand after it, so no amount is shared by half the map.
            string local = edited(up, (editor, lines) =>
            {
                TypeBeatEditorOperations.ShiftAllTimes(editor, 120);

                for (int l = 0; l < 8; l++)
                {
                    for (int w = 0; w < 2; w++)
                        TypeBeatEditorOperations.SetUnitTiming(editor, lines[l], w, lines[l].Line.Units[w].StartTime + 11 + l * 3, lines[l].Line.Units[w].EndTime - 7 - l * 2);
                }
            });

            string[] flags = signatures(convert(chart(up), local));

            Assert.That(flags[0], Is.EqualTo("difficulty other Move the whole map 120 ms later"));
            Assert.That(flags.Skip(1), Has.Exactly(32).Items.And.All.StartsWith("word "));
            Assert.That(flags[1], Is.EqualTo("word 0:0 start early @1131"));
        }

        [Test]
        public void TestAnOffsetTakenBackIsNotSaid()
        {
            var up = song(4);

            string undone = edited(up, (editor, _) =>
            {
                TypeBeatEditorOperations.ShiftAllTimes(editor, 120);
                TypeBeatEditorOperations.ShiftAllTimes(editor, -120);
            });

            // Every line dragged back by hand, which leaves the note behind.
            string dragged = edited(up, (editor, lines) =>
            {
                TypeBeatEditorOperations.ShiftAllTimes(editor, 120);

                foreach (var line in lines)
                    line.Line = TypeBeatEditorOperations.ShiftLine(line.Line, -120);
            });

            Assert.That(convert(chart(up), undone).Flags, Is.Empty);
            Assert.That(convert(chart(up), dragged).Flags, Is.Empty);
        }

        [Test]
        public void TestNotesThatCannotBeReadLeaveTheChangesFlagged()
        {
            var up = song(4);
            string local = edited(up, (editor, _) => TypeBeatEditorOperations.ShiftAllTimes(editor, 120));
            string spoiled = edited(up, (editor, _) =>
            {
                TypeBeatEditorOperations.ShiftAllTimes(editor, 120);
                editor.ReviewEdits = "nothing-this-version-knows";
            });

            Assert.That(spoiled, Is.Not.EqualTo(local));
            Assert.That(signatures(convert(chart(up), spoiled)), Is.EqualTo(signatures(convert(chart(up), local))));
        }

        [Test]
        public void TestSnappingIsOneFlagAndLaterFixesAreExact()
        {
            var up = song(6, offGrid: true);

            string whole = edited(up, (editor, lines) =>
            {
                quantize(editor, lines, 4);
                TypeBeatEditorOperations.SetUnitEnd(editor, lines[3], 1, lines[3].Line.Units[1].StartTime, lines[3].Line.Units[1].EndTime - 45);
            }, withBeat);
            string some = edited(up, (editor, lines) => quantize(editor, new[] { lines[1], lines[2] }, 4), withBeat);
            string one = edited(up, (editor, lines) => quantize(editor, new[] { lines[4] }, 1), withBeat);

            Assert.That(signatures(convert(chart(up, withBeat), whole)), Is.EqualTo(new[] { "difficulty other Snap the whole map to 1/16", "word 3:1 end early @7955" }));
            Assert.That(signatures(convert(chart(up, withBeat), some)), Is.EqualTo(new[] { "lines 1+2 other Snap these lines to 1/16" }));
            Assert.That(signatures(convert(chart(up, withBeat), one)), Is.EqualTo(new[] { "lines 4 other Snap this line to 1/4" }));
        }

        /// <summary>Snapping the whole map moves the line starts too. Snapping every line on its own does not, nor did the whole map before it was noted.</summary>
        [Test]
        public void TestSnappingAsksForTheLineStartsOnlyWhereTheyWereSnapped()
        {
            var up = Enumerable.Range(0, 4).Select(i => lineFrom(1030 + i * 3000, word($"a{i}", 1510 + i * 3000, 1990 + i * 3000), word($"b{i}", 2010 + i * 3000, 2490 + i * 3000))).ToArray();

            string whole = edited(up, (editor, lines) => quantize(editor, lines, 4), withBeat);
            string oneByOne = edited(up, (editor, lines) => eachLine(editor, lines), withBeat);
            string before = edited(up, (editor, lines) =>
            {
                eachLine(editor, lines);
                editor.ReviewEdits = ReviewEditLog.Write(new[] { new ReviewQuantize(4, null) });
            }, withBeat);

            Assert.That(decodeLines(whole).Select(l => l.StartTime), Is.EqualTo(new[] { 1000d, 4000d, 7000d, 10000d }));
            Assert.That(decodeLines(oneByOne).Select(l => l.StartTime), Is.EqualTo(up.Select(l => l.StartTime)));

            foreach (string local in new[] { whole, oneByOne, before })
                Assert.That(signatures(convert(chart(up, withBeat), local)), Is.EqualTo(new[] { "difficulty other Snap the whole map to 1/16" }));

            static void eachLine(EditorBeatmap editor, IReadOnlyList<TypeBeatHitObject> lines)
            {
                foreach (var line in lines)
                    quantize(editor, new[] { line }, 4);
            }
        }

        [Test]
        public void TestNewTimingIsOneFlagAndLaterFixesAreExact()
        {
            var up = song(6);
            var timed = song(6, offGrid: true);

            // As auto timing, tap timing and a timed lyrics file put it in, then a word fixed, then all of it moved.
            string whole = edited(up, (editor, lines) =>
            {
                retime(editor, timed);
                var line = TypeBeatEditorOperations.OrderedLines(editor.HitObjects)[2];
                TypeBeatEditorOperations.SetUnitEnd(editor, line, 1, line.Line.Units[1].StartTime, 5650);
                TypeBeatEditorOperations.ShiftAllTimes(editor, 30);
            });
            string some = edited(up, (editor, _) => retime(editor, up.Select((l, i) => i == 2 || i == 3 ? timed[i] : l).ToArray(), 2, 3));

            Assert.That(signatures(convert(chart(up), whole)), Is.EqualTo(new[] { "difficulty other Re-time the whole map", "word 2:1 end late @5680" }));
            Assert.That(signatures(convert(chart(up), some)), Is.EqualTo(new[] { "lines 2+2 other Re-time these lines" }));
        }

        [Test]
        public void TestReplacingEveryMatchIsOneFlag()
        {
            var up = new[] { words(1000, "i", "love", "you"), words(3000, "you", "and", "me"), words(5000, "only", "you", "know") };

            string everywhere = edited(up, (editor, lines) =>
            {
                replaceAll(editor, lines, new ReviewReplace("you", "u", false, false, false, false));
                TypeBeatEditorOperations.SetWordText(editor, lines[1], 2, "him");
            });
            string words2 = edited(up, (editor, lines) => replaceAll(editor, lines, new ReviewReplace("you", "ya", false, true, false, false)));

            Assert.That(signatures(convert(chart(up), everywhere)), Is.EqualTo(new[]
            {
                "difficulty other Replace \"you\" with \"u\" everywhere",
                "word 1:2 whole other Should read \"him\"",
            }));
            Assert.That(signatures(convert(chart(up), words2)), Is.EqualTo(new[] { "difficulty other Replace the word \"you\" with \"ya\" everywhere" }));
        }

        [Test]
        public void TestEditsAreSaidInTheOrderTheyWereMade()
        {
            var up = song(5, offGrid: true);

            string local = edited(up, (editor, lines) =>
            {
                replaceAll(editor, lines, new ReviewReplace("b", "x", false, false, false, false));
                TypeBeatEditorOperations.ShiftAllTimes(editor, 40);
                quantize(editor, lines, 4);
            }, withBeat);

            Assert.That(signatures(convert(chart(up, withBeat), local)), Is.EqualTo(new[]
            {
                "difficulty other Replace \"b\" with \"x\" everywhere",
                "difficulty other Move the whole map 40 ms later",
                "difficulty other Snap the whole map to 1/16",
            }));
        }

        [Test]
        public void TestWhatWasDoneToEveryDifficultyIsOneFlagOnEach()
        {
            var first = song(3);
            var second = new[] { words(1000, "we", "were", "young"), words(4000, "so", "long") };

            var result = convert(
                (beatmap_id, md5, chart(first), edited(first, (editor, _) => TypeBeatEditorOperations.ShiftAllTimes(editor, 50))),
                (other_beatmap_id, other_md5, chart(second), edited(second, (editor, _) => TypeBeatEditorOperations.ShiftAllTimes(editor, 50))));

            Assert.That(signatures(result), Is.EqualTo(Enumerable.Repeat("difficulty other Move the whole map 50 ms later", 2)));
            Assert.That(result.Flags.Select(f => f.BeatmapId), Is.EqualTo(new long?[] { beatmap_id, other_beatmap_id }));
        }

        /// <summary>A song of <paramref name="lineCount"/> three-word lines two seconds apart, on the beat or <paramref name="offGrid"/> by a different amount at every word.</summary>
        private static LyricLine[] song(int lineCount, bool offGrid = false) => Enumerable.Range(0, lineCount).Select(l =>
            lineFrom(1000 + l * 2000 + (offGrid ? 13 : 0), Enumerable.Range(0, 3).Select(w =>
            {
                double start = 1000 + l * 2000 + w * 500 + (offGrid ? 13 + (l * 7 + w * 11) % 37 : 0);
                return word($"{(char)('a' + w)}{l}", w == 0 ? 1000 + l * 2000 + (offGrid ? 13 : 0) : start, start + 375 + (offGrid ? (l * 5 + w * 3) % 23 : 0));
            }).ToArray())).ToArray();

        private static void quantize(EditorBeatmap editor, IReadOnlyList<TypeBeatHitObject> lines, int grid)
        {
            Assert.That(TypeBeatEditorOperations.QuantizeLines(editor, lines, time => EditorTimingSettings.SnapTo(time, editor.ControlPointInfo, grid)), Is.True);
            ReviewEditLog.Quantized(editor, lines, grid);
        }

        /// <summary>Puts newly timed <paramref name="lines"/> in place of the map's own, of which only those at <paramref name="on"/> were timed (all without).</summary>
        private static void retime(EditorBeatmap editor, IReadOnlyList<LyricLine> lines, params int[] on)
        {
            TypeBeatEditorOperations.ReplaceLines(editor, lines, TimingGranularity.Word);
            ReviewEditLog.Retimed(editor, on.Length > 0 ? on : null);
        }

        private static void replaceAll(EditorBeatmap editor, IReadOnlyList<TypeBeatHitObject> lines, ReviewReplace replace)
        {
            var regex = LyricTextSearch.Compile(replace.Find, replace.MatchCase, replace.WholeWord, useRegex: false)!;

            foreach (var line in lines)
            {
                string box = TypeBeatEditorOperations.LineBoxText(editor, line.Line, replace.Original);
                TypeBeatEditorOperations.SetLineBoxText(editor, line, LyricTextSearch.ReplaceMatches(box, LyricTextSearch.MatchesIn(regex, LyricTextSearch.ShownTextOf(box)),
                    _ => replace.Replacement), replace.Original);
            }

            ReviewEditLog.Replaced(editor, replace);
        }

        #endregion

        #region Fitting the room

        [TestCase(300, 120, 0, 0)]
        [TestCase(100, 100, 10, 0)]
        [TestCase(40, 40, 40, 0)]
        [TestCase(5, 5, 5, 35)]
        public void TestHeavilyRetimedLinesAreAskedForOnceWhenTheFlagsDoNotFit(int room, int expected, int folded, int dropped)
        {
            var up = song(40);
            var local = up.Select(l => rebuilt(l, l.Units.Select((u, w) => word(u.Text, u.StartTime, u.EndTime - 50 - w)).ToArray())).ToArray();

            var result = convert(chart(up), chart(local), room);

            Assert.That((result.Flags.Count, result.Dropped), Is.EqualTo((expected, dropped)));
            Assert.That(signatures(result).Count(s => s.EndsWith("Re-time this line", StringComparison.Ordinal)), Is.EqualTo(folded));
        }

        [Test]
        public void TestOnlyLinesMostlyRetimedAreFolded()
        {
            var up = song(3);
            var local = new[]
            {
                // One word of three, moved at both ends by different amounts.
                withWord(up[0], 1, w => word(w.Text, w.StartTime + 20, w.EndTime - 50)),
                rebuilt(up[1], up[1].Units.Select(u => word(u.Text, u.StartTime, u.EndTime - 50)).ToArray()),
                withWord(up[2], 1, w => word("other", w.StartTime, w.EndTime)),
            };

            Assert.That(signatures(convert(chart(up), chart(local), 4)), Is.EqualTo(new[]
            {
                "word 0:1 start early @1520",
                "word 0:1 end late @1825",
                "lines 1 other Re-time this line",
                "word 2:1 whole other Should read \"other\"",
            }));

            // One room less: the line with one word retimed is still not folded, though that would make the flags fit.
            Assert.That(signatures(convert(chart(up), chart(local), 3)), Has.Member("word 0:1 start early @1520"));
        }

        [Test]
        public void TestAFlagOnASharedEdgeTimesBothItsWords()
        {
            LyricLine line(double first, double second) => lineFrom(1000, word("we", 1000, first), word("walk", first, 2000), word("on", 2100, second), word("by", second, 3000));

            Assert.That(signatures(convert(chart(new[] { line(1400, 2500) }), chart(new[] { line(1500, 2650) }), 1)), Is.EqualTo(new[] { "lines 0 other Re-time this line" }));
        }

        [Test]
        public void TestNoRoomDropsEverything()
        {
            var up = new[] { words(1000, "we", "were", "young") };
            var local = new[] { words(1000, "we", "are", "old") };

            var result = convert(chart(up, b => b.Metadata.Title = "Old"), chart(local, b => b.Metadata.Title = "New"), 0);

            Assert.That(result.Flags, Is.Empty);
            Assert.That(result.Dropped, Is.EqualTo(2));
        }

        #endregion

        #region What the reviewer already said

        [Test]
        public void TestWhatTheReviewerAlreadySaidIsNotWrittenAgain()
        {
            var up = new[] { words(1000, "we", "were", "young"), words(3000, "so", "long") };
            var local = new[] { withWord(up[0], 1, w => word(w.Text, w.StartTime, 1650)), withWord(up[1], 0, w => word(w.Text, 3050, w.EndTime)) };

            string uploaded = chart(up, b => b.Metadata.Title = "Old");
            string edited = chart(local, b =>
            {
                b.Metadata.Title = "New";
                b.Metadata.Artist = "Someone";
            });

            var first = convert(uploaded, edited);

            Assert.That(signatures(first), Is.EqualTo(new[]
            {
                "setting [Metadata: Artist] other Artist should be \"Someone\"",
                "setting [Metadata: Title] other Title should be \"New\"",
                "word 0:1 end late @1650",
                "word 1:0 start early @3050",
            }));

            // As the server sends them back: no checksum.
            var again = convert(300, first.Flags.Skip(1).Take(2).Select(sentCopy).ToArray(), (beatmap_id, md5, uploaded, edited));

            Assert.That(signatures(again), Is.EqualTo(new[]
            {
                "setting [Metadata: Artist] other Artist should be \"Someone\"",
                "word 1:0 start early @3050",
            }));
            Assert.That(again.AlreadySaid, Is.EqualTo(2));
        }

        [Test]
        public void TestANoteSentBeforeWordsWereQuotedIsNotWrittenAgain()
        {
            var up = new[] { words(1000, "we", "were") };
            var local = new[] { withWord(up[0], 1, w => paused(w, new WordPause(w.StartTime + 100, w.StartTime + 200, 1))) };
            var sent = sentCopy(convert(up, local).Flags[0]);

            Assert.That(sent.Text, Does.StartWith("\"were\" should have a pause"));
            sent.Text = sent.Text!.Replace("\"", string.Empty);

            var again = convert(300, new[] { sent }, (beatmap_id, md5, chart(up), chart(local)));

            Assert.That(again.AlreadySaid, Is.EqualTo(1));
        }

        [Test]
        public void TestALineAlreadyAskedForIsNotAskedForAgainWordByWord()
        {
            var up = song(3);
            var local = new[] { up[0], rebuilt(up[1], up[1].Units.Select((u, w) => word(u.Text, u.StartTime, u.EndTime - 50 - w)).ToArray()), withWord(up[2], 0, w => word(w.Text, w.StartTime, w.EndTime - 50)) };

            var folded = convert(chart(up), chart(local), 2);

            Assert.That(signatures(folded), Is.EqualTo(new[] { "lines 1 other Re-time this line", "word 2:0 end late @5325" }));

            var again = convert(300, new[] { sentCopy(folded.Flags[0]) }, (beatmap_id, md5, chart(up), chart(local)));

            Assert.That(signatures(again), Is.EqualTo(new[] { "word 2:0 end late @5325" }));
            Assert.That(again.AlreadySaid, Is.EqualTo(3));
        }

        /// <summary>A flag as the reviewer's sent review has it: a server id, no checksum.</summary>
        private static APIMapReviewFlag sentCopy(APIMapReviewFlag flag) => new APIMapReviewFlag
        {
            Id = 900 + flag.LineIndex.GetValueOrDefault(),
            BeatmapId = flag.BeatmapId,
            Kind = flag.Kind,
            Severity = MapReviewWire.SEVERITY_SUGGESTION,
            Scope = flag.Scope,
            LineIndex = flag.LineIndex,
            LineCount = flag.LineCount,
            UnitIndex = flag.UnitIndex,
            Part = flag.Part,
            BoundaryIndex = flag.BoundaryIndex,
            LineText = flag.LineText,
            WordText = flag.WordText,
            AnchorMs = flag.AnchorMs,
            TargetMs = flag.TargetMs,
            TargetCount = flag.TargetCount,
            TargetSplit = flag.TargetSplit,
            Text = flag.Text,
            SettingScreen = flag.SettingScreen,
            SettingKey = flag.SettingKey,
            SettingLabel = flag.SettingLabel,
            Status = MapReviewWire.STATUS_FIXED,
        };

        #endregion

        #region What is never flagged, and what is always sendable

        [Test]
        public void TestIdenticalTextsGiveNoFlags()
        {
            var up = new[] { words(1000, "we", "were", "young"), lineFrom(3000, word("wanna", 3000, 3600, 3300), word("go", 3700, 4000)) };
            string text = chart(up);

            Assert.That(convert(text, text).Flags, Is.Empty);
            // The other line ending, whichever the encoder wrote: the two texts differ, so they are compared as maps.
            string endings = text.Contains("\r\n", StringComparison.Ordinal) ? text.Replace("\r\n", "\n", StringComparison.Ordinal) : text.Replace("\n", "\r\n", StringComparison.Ordinal);

            Assert.That(endings, Is.Not.EqualTo(text));
            Assert.That(convert(text, endings).Flags, Is.Empty, "a chart that reads the same is the same, whatever its bytes");
        }

        [Test]
        public void TestLongTextIsCutToWhatTheServerKeeps()
        {
            var up = new[] { words(1000, "one"), words(90000, "two") };
            var local = new[] { up[0], words(3000, Enumerable.Repeat("la", 200).ToArray()), up[1] };

            var flag = convert(up, local).Flags.Single();

            Assert.That(flag.Text!.Length, Is.EqualTo(ReviewFlagDetail.MAX_TEXT_LENGTH));
            Assert.That(flag.Text, Does.EndWith("..."));
        }

        [Test]
        public void TestAWordTooLongToFlagIsFlaggedOnItsLine()
        {
            string longWord = new string('a', ReviewAnchors.MAX_WORD_TEXT_LENGTH + 10);
            var up = new[] { lineFrom(1000, word(longWord, 1000, 3000), word("go", 3100, 3400)) };
            var local = new[] { withWord(up[0], 0, w => word(w.Text, w.StartTime, 2900)) };

            var flag = convert(up, local).Flags.Single();

            Assert.That(ReviewFlags.ScopeOf(flag), Is.EqualTo(ReviewFlagScope.Lines));
            Assert.That(flag.Text, Does.EndWith("should end at 00:02:900"));
        }

        /// <summary>
        /// Random edits to real maps: every flag is one the server takes, every word and line anchor resolves exactly where
        /// it was placed on the uploaded lines, and every edit has a flag on the element that was edited.
        /// </summary>
        [TestCase("D4vd - Remember Me (Arcane)")]
        [TestCase("South Arcade - How to get away with Murder")]
        public void TestRandomEditsAreFlaggedOnTheEditedElement(string map)
        {
            Assert.That(TimingJsonLoader.TryLoad(StandaloneMaps.Require(map, "timing.json"), out var loaded), Is.True);

            var granularity = TypeBeatEditorOperations.InferGranularity(loaded);
            string upload = chart(loaded, granularity: granularity);
            var lines = decodeLines(upload);
            bool wordTimed = granularity != TimingGranularity.Line;
            int checkedEdits = 0;
            int checkedWords = 0;

            for (int seed = 0; seed < 8; seed++)
            {
                var random = new Random(seed);
                var edited = lines.Select(l => (LyricLine?)l).ToList();
                var inserted = new Dictionary<int, LyricLine>();
                var expected = new List<(int Line, int Unit)>();

                // One edit to every few lines, so no edit reaches the next one's line.
                for (int l = 1 + random.Next(3); l < lines.Count - 1; l += 3 + random.Next(4))
                {
                    if (edit(random, lines, l, wordTimed, edited, inserted) is int unit)
                        expected.Add((l, unit));
                }

                var local = new List<LyricLine>();

                for (int l = 0; l < edited.Count; l++)
                {
                    if (edited[l] is LyricLine line)
                        local.Add(line);

                    if (inserted.TryGetValue(l, out var added))
                        local.Add(added);
                }

                var flags = convert(upload, chart(local, granularity: granularity)).Flags;

                foreach (var (line, unit) in expected)
                {
                    Assert.That(flags.Any(f => unit >= 0
                            ? f.Scope == MapReviewWire.SCOPE_WORD && f.LineIndex == line && f.UnitIndex == unit
                            : f.Scope == MapReviewWire.SCOPE_LINES && f.LineIndex <= line && line < f.LineIndex + f.LineCount),
                        $"{map}, seed {seed}: no flag on line {line}{(unit >= 0 ? $" word {unit}" : string.Empty)}");
                }

                checkedEdits += expected.Count;
                checkedWords += expected.Count(e => e.Unit >= 0);
            }

            Assert.That(checkedEdits, Is.GreaterThanOrEqualTo(20), "the map gave too few edits to check");
            Assert.That(checkedWords, Is.Positive, "no word was edited");
        }

        /// <summary>
        /// One random edit to line <paramref name="l"/>: the word it touched, -1 when it touched the line, or null when the
        /// line had nothing the edit could safely change.
        /// </summary>
        private static int? edit(Random random, IReadOnlyList<LyricLine> lines, int l, bool wordTimed, List<LyricLine?> edited, Dictionary<int, LyricLine> inserted)
        {
            var line = lines[l];
            var previous = lines[l - 1];
            var next = lines[l + 1];
            bool uniqueText = lines.Count(other => other.RawText == line.RawText) == 1;

            switch (random.Next(7))
            {
                case 0 when line.Units.Count > 0:
                {
                    int unit = random.Next(line.Units.Count);
                    var units = line.Units.ToArray();
                    var old = units[unit];

                    units[unit] = new TimedUnit
                    {
                        Text = old.Text + "x",
                        StartTime = old.StartTime,
                        EndTime = old.EndTime,
                        Source = old.Source,
                        SyllableBoundaries = old.SyllableBoundaries,
                        SyllableSplits = old.SyllableSplits,
                        Pauses = old.Pauses,
                        Original = old.Original,
                        OriginalSplits = old.OriginalSplits,
                    };

                    edited[l] = rebuilt(line, units);
                    return unit;
                }

                case 1 when wordTimed:
                {
                    var candidates = Enumerable.Range(0, line.Units.Count)
                                               .Where(u => line.Units[u].SyllableBoundaries.Count == 0 && line.Units[u].Pauses.Count == 0
                                                           && line.Units[u].Objects.IsEmpty && line.Units[u].EndTime - line.Units[u].StartTime >= 100)
                                               .ToList();

                    if (candidates.Count == 0)
                        return null;

                    int unit = candidates[random.Next(candidates.Count)];
                    edited[l] = withWord(line, unit, w => new TimedUnit
                    {
                        Text = w.Text,
                        StartTime = w.StartTime,
                        EndTime = Math.Round(w.EndTime - (w.EndTime - w.StartTime) * 0.3),
                        Source = w.Source,
                        Original = w.Original,
                        OriginalSplits = w.OriginalSplits,
                    });
                    return unit;
                }

                case 2 when line.StartTime - 20 >= previous.SingEndTime && previous.Units.All(u => u.EndTime <= line.StartTime - 20):
                    edited[l] = lineFrom(line.StartTime - 20, line.SingEndTime, line.Units.ToArray(), line);
                    return -1;

                case 3 when uniqueText:
                    edited[l] = null;
                    return -1;

                case 4 when next.StartTime - line.SingEndTime > 60 && line.Units.All(u => u.EndTime <= line.SingEndTime):
                    edited[l] = TypeBeatEditorOperations.ShiftLine(line, 37);
                    return -1;

                case 5 when next.StartTime - line.SingEndTime >= 1500 && line.Units.All(u => u.EndTime <= line.SingEndTime):
                    inserted[l] = words(line.SingEndTime + 400, "inserted");
                    return -1;

                case 6 when wordTimed:
                {
                    // A subdivision boundary moved halfway back towards the cut (or the word start) before it.
                    var candidates = Enumerable.Range(0, line.Units.Count).SelectMany(u => Enumerable.Range(0, line.Units[u].SyllableBoundaries.Count).Select(b => (Unit: u, Boundary: b)))
                                               .Where(c => line.Units[c.Unit].Pauses.Count == 0 && line.Units[c.Unit].SyllableBoundaries[c.Boundary] - before(line.Units[c.Unit], c.Boundary) >= 40)
                                               .ToList();

                    if (candidates.Count == 0)
                        return null;

                    var (unit, boundary) = candidates[random.Next(candidates.Count)];

                    edited[l] = withWord(line, unit, w =>
                    {
                        var boundaries = w.SyllableBoundaries.ToArray();
                        boundaries[boundary] = Math.Round((before(w, boundary) + boundaries[boundary]) / 2);

                        return new TimedUnit
                        {
                            Text = w.Text,
                            StartTime = w.StartTime,
                            EndTime = w.EndTime,
                            Source = w.Source,
                            SyllableBoundaries = boundaries,
                            SyllableSplits = w.SyllableSplits,
                            Original = w.Original,
                            OriginalSplits = w.OriginalSplits,
                            Objects = w.Objects,
                        };
                    });
                    return unit;
                }

                default:
                    return null;
            }
        }

        /// <summary>Where the piece ending at boundary <paramref name="index"/> starts: the cut before it, or the word's start.</summary>
        private static double before(TimedUnit unit, int index) => index == 0 ? unit.StartTime : unit.SyllableBoundaries[index - 1];

        #endregion

        #region Building charts

        internal static TimedUnit word(string text, double start, double end, params double[] boundaries) => new TimedUnit
        {
            Text = text,
            StartTime = start,
            EndTime = end,
            Source = TimingSource.Explicit,
            SyllableBoundaries = boundaries,
        };

        internal static TimedUnit split(TimedUnit unit, params int[] cuts) => new TimedUnit
        {
            Text = unit.Text,
            StartTime = unit.StartTime,
            EndTime = unit.EndTime,
            Source = unit.Source,
            SyllableBoundaries = unit.SyllableBoundaries,
            SyllableSplits = cuts,
        };

        internal static TimedUnit paused(TimedUnit unit, params WordPause[] pauses) => new TimedUnit
        {
            Text = unit.Text,
            StartTime = unit.StartTime,
            EndTime = unit.EndTime,
            Source = unit.Source,
            SyllableBoundaries = unit.SyllableBoundaries,
            Pauses = pauses,
        };

        internal static TimedUnit held(TimedUnit unit, params WordHold[] holds) => unit.WithObjects(new WordObjects { Holds = holds });

        private static TimedUnit withWordOriginal(TimedUnit unit, string original) => new TimedUnit
        {
            Text = unit.Text,
            StartTime = unit.StartTime,
            EndTime = unit.EndTime,
            Source = unit.Source,
            Original = original,
        };

        private static LyricLine withOriginal(LyricLine line, string original) => new LyricLine
        {
            RawText = line.RawText,
            StartTime = line.StartTime,
            EndTime = line.EndTime,
            SingEndTime = line.SingEndTime,
            Units = line.Units,
            Original = original,
        };

        /// <summary>A line of <paramref name="texts"/> from <paramref name="start"/>: each word 300 ms, 100 ms apart.</summary>
        internal static LyricLine words(double start, params string[] texts) =>
            lineFrom(start, texts.Select((t, i) => word(t, start + i * 400, start + i * 400 + 300)).ToArray());

        internal static LyricLine lineFrom(double start, params TimedUnit[] units) => lineFrom(start, units[^1].EndTime, units);

        internal static LyricLine lineFrom(double start, double singEnd, TimedUnit[] units, LyricLine? keep = null) => new LyricLine
        {
            RawText = string.Join(' ', units.Select(u => u.Text)),
            StartTime = start,
            EndTime = singEnd + 500,
            SingEndTime = singEnd,
            Units = units,
            SealGraceMs = keep?.SealGraceMs ?? 0,
            Original = keep?.Original,
            UnromanisedWords = keep?.UnromanisedWords ?? Array.Empty<UnromanisedWord>(),
            BackingVocals = keep?.BackingVocals ?? Array.Empty<BackingVocal>(),
        };

        private static LyricLine rebuilt(LyricLine line, TimedUnit[] units) => new LyricLine
        {
            RawText = string.Join(' ', units.Select(u => u.Text)),
            StartTime = line.StartTime,
            EndTime = line.EndTime,
            SingEndTime = line.SingEndTime,
            Units = units,
            SealGraceMs = line.SealGraceMs,
            Original = line.Original,
            UnromanisedWords = line.UnromanisedWords,
            BackingVocals = line.BackingVocals,
        };

        internal static LyricLine withWord(LyricLine line, int index, Func<TimedUnit, TimedUnit> change)
        {
            var units = line.Units.ToArray();
            units[index] = change(units[index]);
            return rebuilt(line, units);
        }

        private static LyricLine withSealGrace(LyricLine line, double grace) => new LyricLine
        {
            RawText = line.RawText,
            StartTime = line.StartTime,
            EndTime = line.EndTime,
            SingEndTime = line.SingEndTime,
            Units = line.Units,
            SealGraceMs = grace,
        };

        internal static LyricLine withBacking(LyricLine line, params BackingVocal[] backing) => new LyricLine
        {
            RawText = line.RawText,
            StartTime = line.StartTime,
            EndTime = line.EndTime,
            SingEndTime = line.SingEndTime,
            Units = line.Units,
            SealGraceMs = line.SealGraceMs,
            BackingVocals = backing,
        };

        private static LyricLine withUnromanised(LyricLine line, params UnromanisedWord[] unromanised) => new LyricLine
        {
            RawText = line.RawText,
            StartTime = line.StartTime,
            EndTime = line.EndTime,
            SingEndTime = line.SingEndTime,
            Units = line.Units,
            SealGraceMs = line.SealGraceMs,
            Original = line.Original,
            BackingVocals = line.BackingVocals,
            UnromanisedWords = unromanised,
        };

        private static Beatmap beatmapOf(IReadOnlyList<LyricLine> lines, TimingGranularity granularity)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Artist";
            beatmap.Metadata.Title = "Title";
            beatmap.Metadata.AudioFile = "audio.mp3";

            for (int i = 0; i < lines.Count; i++)
            {
                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = lines[i].StartTime,
                    LineIndex = i,
                    Line = lines[i],
                    Granularity = granularity,
                });
            }

            return beatmap;
        }

        internal static string chart(IReadOnlyList<LyricLine> lines, Action<Beatmap>? setup = null, TimingGranularity granularity = TimingGranularity.Word)
        {
            var beatmap = beatmapOf(lines, granularity);
            setup?.Invoke(beatmap);
            return encode(beatmap);
        }

        private static string encode(IBeatmap beatmap)
        {
            var text = new StringBuilder();

            using (var writer = new StringWriter(text))
                TypeBeatBeatmapEncoder.Encode(beatmap, writer);

            return text.ToString();
        }

        private static IReadOnlyList<LyricLine> decodeLines(string text) => TypeBeatEditorOperations.OrderedLines(decode(text).HitObjects).Select(h => h.Line).ToList();

        /// <summary>The version history's wording: a backing vocal that moved is said even where another one was added beside it.</summary>
        [Test]
        public void TestHistorySaysAMovedBackingVocalBesideAnAddedOne()
        {
            var ooh = new BackingVocal("ooh", 3100, 3300);
            var ah = new BackingVocal("ah", 3400, 3500);
            var hey = new BackingVocal("hey", 3900, 4000);

            Assert.That(notes(true, ooh with { StartTime = 3180, EndTime = 3380 }, ah, hey), Is.EqualTo(new[] { "backing vocals re-timed", "backing vocals are now \"ooh ah hey\"" }));
            Assert.That(notes(true, ooh, ah, hey), Is.EqualTo(new[] { "backing vocals are now \"ooh ah hey\"" }));
            Assert.That(notes(true, ah), Is.EqualTo(new[] { "backing vocals are now \"ah\"" }));
            Assert.That(notes(false, ooh with { StartTime = 3180, EndTime = 3380 }, ah, hey), Is.EqualTo(new[] { "Backing vocals should read \"ooh ah hey\"" }));

            string[] notes(bool history, params BackingVocal[] after)
            {
                var line = words(3000, "so", "long", "now");
                var from = decode(chart(new[] { withBacking(line, ooh, ah), words(6000, "end") }));
                var to = decode(chart(new[] { withBacking(line, after), words(6000, "end") }));

                return ReviewChangeConverter.Convert(from, null, to, null, history).Flags.Select(f => f.Text ?? string.Empty).ToArray();
            }
        }

        internal static Beatmap decode(string text)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
            using var reader = new LineBufferedReader(stream);

            return Decoder.GetDecoder<Beatmap>(reader).Decode(reader);
        }

        /// <summary>
        /// The reviewer's copy as the editor leaves it: the upload of <paramref name="lines"/> opened in an editor beatmap and
        /// changed by <paramref name="edit"/> through the editor's own operations, given its lines in the editor's order. Being
        /// someone else's map, it keeps what was done to many lines at once.
        /// </summary>
        internal static string edited(IReadOnlyList<LyricLine> lines, Action<EditorBeatmap, IReadOnlyList<TypeBeatHitObject>> edit, Action<Beatmap>? setup = null)
        {
            var editor = new EditorBeatmap(decode(chart(lines, setup))) { KeepsReviewEdits = true };

            edit(editor, TypeBeatEditorOperations.OrderedLines(editor.HitObjects).ToList());
            return encode(editor);
        }

        /// <summary>120 BPM from the start of the song, for snapping.</summary>
        internal static void withBeat(Beatmap beatmap) => beatmap.ControlPointInfo.Add(0, new TimingControlPoint { BeatLength = 500 });

        /// <summary>Every word of <paramref name="line"/> selected and dragged <paramref name="deltaMs"/> later.</summary>
        private static void moveGroup(EditorBeatmap editor, TypeBeatHitObject line, double deltaMs)
        {
            var units = line.Line.Units;

            TypeBeatEditorOperations.EditUnitGroup(editor, line, Enumerable.Range(0, units.Count).ToList(), units.Select(u => u.StartTime).ToList(),
                units.Select(u => u.EndTime).ToList(), deltaMs, TypeBeatEditorOperations.UnitGroupEdit.Move);
        }

        #endregion

        #region Converting and checking

        internal static ReviewChangeResult convert(IReadOnlyList<LyricLine> upload, IReadOnlyList<LyricLine> local) => convert(chart(upload), chart(local));

        internal static ReviewChangeResult convert(string upload, string? local, int room = 300) => convert(room, (beatmap_id, md5, upload, local));

        private static ReviewChangeResult convert(params (long Id, string Md5, string Upload, string? Local)[] difficulties) => convert(300, difficulties);

        private static ReviewChangeResult convert(int room, params (long Id, string Md5, string Upload, string? Local)[] difficulties)
            => convert(room, Array.Empty<APIMapReviewFlag>(), difficulties);

        /// <summary>
        /// Converts, and checks what every conversion must give: flags the server takes, unsent and must fix, stamped with
        /// their difficulty, and anchors that resolve exactly where they were placed on the uploaded lines.
        /// </summary>
        private static ReviewChangeResult convert(int room, IReadOnlyList<APIMapReviewFlag> said, params (long Id, string Md5, string Upload, string? Local)[] difficulties)
        {
            var input = new ReviewChangeInput(difficulties.Select(d => new ReviewChangeDifficulty(d.Id, d.Md5, d.Upload, d.Local)).ToList(), room, said);
            var result = new TypeBeatRuleset().CreateReviewChangeConverter().Convert(input);

            Assert.That(result.Flags.Count, Is.LessThanOrEqualTo(Math.Max(0, room)));

            foreach (var flag in result.Flags)
            {
                Assert.That(ReviewFlagDetail.Refusal(flag), Is.Null, signature(flag));
                Assert.That(flag.Severity, Is.EqualTo(MapReviewWire.SEVERITY_MUST_FIX));
                Assert.That(flag.IsDraft, Is.True);

                if (flag.Scope == MapReviewWire.SCOPE_SETTING)
                {
                    Assert.That((flag.BeatmapId, flag.BeatmapMd5), Is.EqualTo(((long?)null, (string?)null)));
                    continue;
                }

                var difficulty = difficulties.Single(d => d.Id == flag.BeatmapId);

                Assert.That(flag.BeatmapMd5, Is.EqualTo(difficulty.Md5.ToLowerInvariant()));

                var scope = ReviewFlags.ScopeOf(flag);

                if (scope != ReviewFlagScope.Word && scope != ReviewFlagScope.Lines)
                    continue;

                var lines = decodeLines(difficulty.Upload);
                int line = flag.LineIndex!.Value;

                Assert.That(ReviewAnchorResolver.Resolve(flag, lines), Is.EqualTo(new ResolvedAnchor(ReviewAnchorState.Exact, line,
                    scope == ReviewFlagScope.Word ? 1 : Math.Min(flag.LineCount!.Value, lines.Count - line), flag.UnitIndex ?? -1, flag.BoundaryIndex ?? -1)), signature(flag));
            }

            return result;
        }

        private static string[] signatures(ReviewChangeResult result) => result.Flags.Select(signature).ToArray();

        /// <summary>A flag in one line: scope, place, part, kind, then its detail.</summary>
        internal static string signature(APIMapReviewFlag flag)
        {
            var parts = new List<string> { flag.Scope };

            if (flag.SettingLabel != null)
                parts.Add($"[{flag.SettingLabel}]");

            if (flag.LineIndex is int line)
            {
                if (flag.UnitIndex is int unit)
                    parts.Add($"{line}:{unit}");
                else
                    parts.Add(flag.LineCount > 1 ? $"{line}+{flag.LineCount}" : $"{line}");
            }

            if (flag.Part != null)
                parts.Add(flag.Part + (flag.BoundaryIndex is int boundary ? boundary.ToString(CultureInfo.InvariantCulture) : string.Empty));

            parts.Add(flag.Kind);

            if (flag.TargetMs is double target)
                parts.Add("@" + target.ToString(CultureInfo.InvariantCulture));

            if (flag.TargetCount is int count)
                parts.Add("#" + count.ToString(CultureInfo.InvariantCulture));

            if (flag.TargetSplit != null)
                parts.Add(flag.TargetSplit);

            if (flag.Text != null)
                parts.Add(flag.Text);

            return string.Join(' ', parts);
        }

        #endregion
    }
}

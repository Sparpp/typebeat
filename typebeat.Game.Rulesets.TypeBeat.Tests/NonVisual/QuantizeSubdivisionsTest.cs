// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class QuantizeSubdivisionsTest
    {
        private const double grid = 125;

        // The bug report: both edges and the cut between them are off the grid.
        [TestCase(1010, 1490, new[] { 1260d }, 1000, 1500, new[] { 1250d })]
        // Only the cut is.
        [TestCase(1000, 1500, new[] { 1260d }, 1000, 1500, new[] { 1250d })]
        // Two nearest the same line: the nearer takes it, the other keeps its place between.
        [TestCase(1000, 1500, new[] { 1200d, 1245d }, 1000, 1500, new[] { 1204.0816, 1250d })]
        // The only line near it is the word's own start.
        [TestCase(1000, 1500, new[] { 1040d }, 1000, 1500, new[] { 1040d })]
        // The start snaps past the cut, which used to lose it.
        [TestCase(1070, 1500, new[] { 1110d }, 1125, 1500, new[] { 1159.8837 })]
        public void TestSubdivisionsSnap(double start, double end, double[] cuts, double newStart, double newEnd, double[] newCuts)
        {
            var map = create(new TimedUnit
            {
                Text = "madasa", StartTime = start, EndTime = end,
                SyllableBoundaries = cuts, SyllableSplits = Enumerable.Range(1, cuts.Length).Select(i => i * 2).ToArray(),
            });

            TypeBeatEditorOperations.QuantizeWords(map, first(map), new[] { 0 }, snap);
            var unit = first(map).Line.Units[0];

            Assert.That((unit.StartTime, unit.EndTime), Is.EqualTo((newStart, newEnd)));
            Assert.That(unit.SyllableBoundaries, Is.EqualTo(newCuts).Within(0.01));
            Assert.That(unit.SyllableSplits, Is.EqualTo(Enumerable.Range(1, cuts.Length).Select(i => i * 2)));
        }

        [Test]
        public void TestAgainChangesNothing()
        {
            var map = create(new TimedUnit { Text = "mada", StartTime = 1010, EndTime = 1490, SyllableBoundaries = new[] { 1260d }, SyllableSplits = new[] { 2 } });

            Assert.That(TypeBeatEditorOperations.QuantizeWords(map, first(map), new[] { 0 }, snap), Is.True);
            Assert.That(TypeBeatEditorOperations.QuantizeWords(map, first(map), new[] { 0 }, snap), Is.False);
        }

        [Test]
        public void TestRestsAndHoldsAreNotCrossed()
        {
            var map = create(
                // The line at 1250 is inside the rest.
                new TimedUnit
                {
                    Text = "madasa", StartTime = 1000, EndTime = 1500, SyllableBoundaries = new[] { 1200d }, SyllableSplits = new[] { 2 },
                    Pauses = new[] { new WordPause(1230, 1300, 4) },
                },
                // The line at 1750 is inside the hold on the first syllable.
                new TimedUnit
                {
                    Text = "mada", StartTime = 1500, EndTime = 2000, SyllableBoundaries = new[] { 1800d }, SyllableSplits = new[] { 2 },
                    Objects = new WordObjects { Holds = new[] { new WordHold(1, 1650, 1790) } },
                });

            TypeBeatEditorOperations.QuantizeWords(map, first(map), new[] { 0, 1 }, snap);
            var units = first(map).Line.Units;

            Assert.That(units[0].SyllableBoundaries, Is.EqualTo(new[] { 1200d }));
            Assert.That(units[0].Pauses, Is.EqualTo(new[] { new WordPause(1230, 1300, 4) }));
            Assert.That(units[1].SyllableBoundaries, Is.EqualTo(new[] { 1800d }));
            Assert.That(HeldWord.UsableHolds(units[1]), Is.EqualTo(new[] { new WordHold(1, 1650, 1790) }));
        }

        /// <summary>
        /// A new hold in a short word starts as early as one may, so a start snapped a few milliseconds later cut into it, and
        /// it was dropped from a word that had only grown.
        /// </summary>
        [Test]
        public void TestAHoldThatStillFitsStays()
        {
            var map = create(new TimedUnit
            {
                Text = "mada", StartTime = 1244, EndTime = 1323,
                Objects = new WordObjects { Holds = new[] { new WordHold(2, 1264, 1303) } },
            });

            Assert.That(HeldWord.UsableHolds(first(map).Line.Units[0]), Has.Count.EqualTo(1));

            TypeBeatEditorOperations.QuantizeWords(map, first(map), new[] { 0 }, snap);
            var unit = first(map).Line.Units[0];

            Assert.That((unit.StartTime, unit.EndTime), Is.EqualTo((1250d, 1375d)));

            var hold = HeldWord.UsableHolds(unit).Single();
            Assert.That(hold.Char, Is.EqualTo(2));
            Assert.That((hold.StartTime - 1250) / 125, Is.EqualTo((1264 - 1244) / 79d).Within(1e-6), "in the same place in the word");
            Assert.That((hold.EndTime - 1250) / 125, Is.EqualTo((1303 - 1244) / 79d).Within(1e-6));
        }

        private static double snap(double time) => Math.Round(time / grid) * grid;

        [Test]
        public void QuantizeAllSnapsLineStartsIndependentlyOfWords()
        {
            var map = new EditorBeatmap(OriginalTextFormatTest.BuildBeatmap(new[]
            {
                line(1040, 1970, 1250, 1750),
                line(1970, 3040, 2250, 2750),
                line(3040, 4000, 3250, 3750),
            }));
            var lines = TypeBeatEditorOperations.OrderedLines(map);

            Assert.That(TypeBeatEditorOperations.QuantizeLines(map, lines, snap), Is.True);
            Assert.That(lines.Select(l => l.Line.StartTime), Is.EqualTo(new[] { 1000d, 2000d, 3000d }));
            Assert.That(lines.Select(l => l.StartTime), Is.EqualTo(new[] { 1000d, 2000d, 3000d }));
            Assert.That(lines.Select(l => l.Line.EndTime), Is.EqualTo(new[] { 2000d, 3000d, 4000d }));
            Assert.That(lines.Select(l => l.Line.Units.Single().StartTime), Is.EqualTo(new[] { 1250d, 2250d, 3250d }));
            Assert.That(TypeBeatEditorOperations.QuantizeLines(map, lines, snap), Is.False);
        }

        [Test]
        public void QuantizeAllMakesRoomForThePreviousWord()
        {
            var map = new EditorBeatmap(OriginalTextFormatTest.BuildBeatmap(new[]
            {
                line(1000, 1970, 1000, 1970),
                line(1970, 3000, 1970, 2500),
            }));
            var lines = TypeBeatEditorOperations.OrderedLines(map);

            TypeBeatEditorOperations.QuantizeLines(map, lines, snap);
            Assert.That(lines[0].Line.Units.Single().EndTime, Is.EqualTo(2000));
            Assert.That(lines[0].Line.EndTime, Is.EqualTo(2000));
            Assert.That(lines[1].Line.StartTime, Is.EqualTo(2000));
            Assert.That(lines[1].Line.Units.Single().StartTime, Is.EqualTo(2000));
        }

        /// <summary>Each line is one word that lasts until the next line, so no line has room to move before the one after it has.</summary>
        [Test]
        public void QuantizeAllSnapsBackToBackLinesInOneGo()
        {
            var map = new EditorBeatmap(OriginalTextFormatTest.BuildBeatmap(new[]
            {
                line(970, 1970, 970, 1970),
                line(1970, 2970, 1970, 2970),
                line(2970, 3970, 2970, 3970),
                line(3970, 5000, 3970, 4500),
            }));
            var lines = TypeBeatEditorOperations.OrderedLines(map);

            TypeBeatEditorOperations.QuantizeLines(map, lines, snap);

            Assert.That(lines.Select(l => l.Line.StartTime), Is.EqualTo(new[] { 1000d, 2000d, 3000d, 4000d }));
            Assert.That(lines.Select(l => l.Line.Units.Single().StartTime), Is.EqualTo(new[] { 1000d, 2000d, 3000d, 4000d }));
            Assert.That(lines.Select(l => l.Line.Units.Single().EndTime), Is.EqualTo(new[] { 2000d, 3000d, 4000d, 4500d }));
        }

        [Test]
        public void QuantizingASelectionLeavesItsLeadInAlone()
        {
            var map = new EditorBeatmap(OriginalTextFormatTest.BuildBeatmap(new[]
            {
                line(1000, 1970, 1000, 1500),
                line(1970, 3000, 2250, 2500),
            }));
            var lines = TypeBeatEditorOperations.OrderedLines(map);

            Assert.That(TypeBeatEditorOperations.QuantizeLines(map, new[] { lines[1] }, snap), Is.False);
            Assert.That(lines[0].Line.EndTime, Is.EqualTo(1970));
            Assert.That(lines[1].Line.StartTime, Is.EqualTo(1970));
        }

        private static LyricLine line(double start, double end, double wordStart, double wordEnd) => new LyricLine
        {
            RawText = "test", StartTime = start, EndTime = end, SingEndTime = wordEnd,
            Units = new[] { new TimedUnit { Text = "test", StartTime = wordStart, EndTime = wordEnd } },
        };

        private static TypeBeatHitObject first(EditorBeatmap map) => map.HitObjects.OfType<TypeBeatHitObject>().Single();

        private static EditorBeatmap create(params TimedUnit[] units) => new EditorBeatmap(OriginalTextFormatTest.BuildBeatmap(new[]
        {
            new LyricLine
            {
                RawText = string.Join(' ', units.Select(u => u.Text)), Units = units,
                StartTime = units[0].StartTime, EndTime = units[^1].EndTime + 1000, SingEndTime = units[^1].EndTime,
            },
        }));
    }
}

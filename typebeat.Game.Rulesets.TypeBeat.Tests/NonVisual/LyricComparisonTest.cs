// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Compare;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class LyricComparisonTest
    {
        [Test]
        public void TestTheSameWordsAreUnchangedHoweverTheLinesBreak()
        {
            var open = new[] { line(1000, 6000, word("green", 1000, 1500), word("apples", 1500, 2000), word("grow", 3000, 3500), word("here", 3500, 4000)) };
            var other = new[]
            {
                line(900, 2500, word("green", 1000, 1500), word("apples", 1500, 2000)),
                line(2500, 5000, word("grow", 3000, 3500), word("here", 3500, 4000)),
            };

            var comparison = new LyricComparison(open, other);

            Assert.Multiple(() =>
            {
                Assert.That(changesOf(comparison), Is.All.EqualTo(WordChange.None));
                Assert.That(comparison.Stops(false), Is.Empty);
                Assert.That(comparison.Lines, Has.Count.EqualTo(1));
                Assert.That(comparison.Lines[0].Open, Is.EqualTo(new[] { 0 }));
                Assert.That(comparison.Lines[0].Other, Is.EqualTo(new[] { 0, 1 }));
                Assert.That(comparison.Lines[0].Changed, Is.False);
            });
        }

        [TestCase(1020, 1500, WordChange.None)]
        [TestCase(1000, 1480, WordChange.None)]
        [TestCase(1060, 1500, WordChange.Other)]
        [TestCase(1000, 1440, WordChange.Other)]
        public void TestSmallShiftsDoNotCount(double start, double end, WordChange expected)
        {
            var comparison = new LyricComparison(new[] { line(1000, 2000, word("green", 1000, 1500)) }, new[] { line(1000, 2000, word("green", start, end)) });

            Assert.That(changesOf(comparison), Is.All.EqualTo(expected));
        }

        /// <summary>The usual way to make an easier difficulty: one freestyle block over exactly the time of the words it replaces.</summary>
        [TestCase("&&&&")]
        [TestCase("&&&&,")]
        [TestCase("&-&-&")]
        public void TestWordsReplacedByAFreestyleBlockAreASwap(string block)
        {
            var open = new[] { line(1000, 4000, word("green", 1000, 1500), word("apples", 1500, 2000), word("grow,", 2000, 2500), word("here", 2500, 3000)) };
            var other = new[] { line(1000, 4000, word("green", 1000, 1500), word(block, 1500, 2500), word("here", 2500, 3000)) };

            var comparison = new LyricComparison(open, other);

            Assert.Multiple(() =>
            {
                Assert.That(comparison.Open.Words.Select(w => w.Change), Is.EqualTo(new[] { WordChange.None, WordChange.Freestyle, WordChange.Freestyle, WordChange.None }));
                Assert.That(comparison.Other.Words.Select(w => w.Change), Is.EqualTo(new[] { WordChange.None, WordChange.Freestyle, WordChange.None }));
                Assert.That(comparison.Lines.Single().Changed);
                Assert.That(comparison.Stops(false), Is.EqualTo(new[] { 1500d }));
                Assert.That(comparison.Stops(true), Is.Empty);
            });
        }

        [Test]
        public void TestAFreestyleBlockThatGrowsOrCoversPartOfAWordIsASwap()
        {
            var open = new[] { line(1000, 9000, word("&&&", 1000, 2000), word("apples", 2000, 2500), word("growing", 5000, 6000)) };
            var other = new[] { line(1000, 9000, word("&&&&", 1000, 2500), word("grow&&", 5000, 6000)) };

            Assert.That(changesOf(new LyricComparison(open, other)), Is.All.EqualTo(WordChange.Freestyle));
        }

        [TestCase("&&&&", 1500, 2700, TestName = "The block ends later")]
        [TestCase("&&&&", 1300, 2500, TestName = "The block starts earlier")]
        [TestCase("pears&&", 1500, 2500, TestName = "Some of the text is new")]
        public void TestAFreestyleBlockWithAnotherDifferenceIsNotASwap(string block, double start, double end)
        {
            var open = new[] { line(1000, 4000, word("apples", 1500, 2000), word("grow", 2000, 2500)) };
            var other = new[] { line(1000, 4000, word(block, start, end)) };

            Assert.That(changesOf(new LyricComparison(open, other)), Is.All.EqualTo(WordChange.Other));
        }

        [Test]
        public void TestHidingSwapsLeavesTheOtherChanges()
        {
            var open = new[] { line(1000, 9000, word("green", 1000, 1500), word("apples", 1500, 2000), word("grow", 3000, 3500), word("over", 5000, 5500), word("there", 5500, 6000)) };
            var other = new[] { line(1000, 9000, word("&&&", 1000, 1500), word("Apples", 1500, 2000), word("grow", 3000, 3500), word("&&", 5000, 5500), word("there", 5500, 6000)) };

            var comparison = new LyricComparison(open, other);

            Assert.Multiple(() =>
            {
                Assert.That(comparison.Open.Words.Select(w => w.Change),
                    Is.EqualTo(new[] { WordChange.Freestyle, WordChange.Other, WordChange.None, WordChange.Freestyle, WordChange.None }));
                Assert.That(comparison.Stops(false), Is.EqualTo(new[] { 1000d, 5000d }), "changes side by side are one stop");
                Assert.That(comparison.Stops(true), Is.EqualTo(new[] { 1500d }));
            });
        }

        [Test]
        public void TestWordsAndLinesOnlyOneSideHas()
        {
            var open = new[]
            {
                line(1000, 3000, word("green", 1000, 1500), word("apples", 1500, 2000)),
                line(3000, 5000, word("oh", 3000, 3500)),
                line(5000, 7000, word("grow", 5000, 5500)),
            };
            var other = new[]
            {
                line(1000, 5000, word("green", 1000, 1500)),
                line(5000, 7000, word("grow", 5000, 5500), word("tall", 5500, 6000)),
            };

            var comparison = new LyricComparison(open, other);

            Assert.Multiple(() =>
            {
                Assert.That(comparison.Open.Words.Select(w => w.Change), Is.EqualTo(new[] { WordChange.None, WordChange.Other, WordChange.Other, WordChange.None }));
                Assert.That(comparison.Other.Words.Select(w => w.Change), Is.EqualTo(new[] { WordChange.None, WordChange.None, WordChange.Other }));
                Assert.That(comparison.Lines.Select(l => (l.Open.Count, l.Other.Count, l.Changed)), Is.EqualTo(new[] { (1, 1, true), (1, 0, true), (1, 1, true) }));
                Assert.That(comparison.Stops(true), Is.EqualTo(new[] { 1500d, 3000d, 5500d }));
            });
        }

        [Test]
        public void TestMarksCount()
        {
            var plain = word("apples", 1000, 2000);
            var cut = word("apples", 1000, 2000, u => u.SyllableBoundaries = new[] { 1500d });
            var cutLater = word("apples", 1000, 2000, u => u.SyllableBoundaries = new[] { 1600d });
            var cutElsewhere = word("apples", 1000, 2000, u =>
            {
                u.SyllableBoundaries = new[] { 1500d };
                u.SyllableSplits = new[] { 4 };
            });
            var rested = word("apples", 1000, 2000, u => u.Pauses = new[] { new WordPause(1400, 1600, 2) });
            var held = word("apples", 1000, 2000, u => u.Holds = new[] { new WordHold(5, 1900, 2000) });

            Assert.Multiple(() =>
            {
                foreach (var marked in new[] { cut, cutLater, cutElsewhere, rested, held })
                {
                    Assert.That(change(plain, marked), Is.EqualTo(WordChange.Other));
                    Assert.That(change(marked, marked), Is.EqualTo(WordChange.None));
                }

                Assert.That(change(cut, cutLater), Is.EqualTo(WordChange.Other));
                Assert.That(change(cut, cutElsewhere), Is.EqualTo(WordChange.Other));

                // A mark on a freestyle block is not a swap.
                Assert.That(change(word("&&", 1000, 2000), word("&&", 1000, 2000, u => u.SyllableBoundaries = new[] { 1500d })), Is.EqualTo(WordChange.Other));
            });

            static WordChange change(TimedUnit open, TimedUnit other)
                => new LyricComparison(new[] { line(1000, 3000, open) }, new[] { line(1000, 3000, other) }).Open.Words.Single().Change;
        }

        [Test]
        public void TestTheOriginalScriptCountsOnlyWhenAskedFor()
        {
            var open = new[] { line(1000, 3000, word("ringo", 1000, 1500, u => u.Original = "りんご")) };
            var other = new[] { line(1000, 3000, word("ringo", 1000, 1500, u => u.Original = "林檎")) };

            Assert.Multiple(() =>
            {
                Assert.That(changesOf(new LyricComparison(open, other)), Is.All.EqualTo(WordChange.None));
                Assert.That(changesOf(new LyricComparison(open, other, originals: true)), Is.All.EqualTo(WordChange.Other));
            });
        }

        [Test]
        public void TestBackingVocalsAreComparedOnTheirOwn()
        {
            var open = new[]
            {
                line(1000, 3000, new[] { word("green", 1000, 1500) }, new BackingVocal("a", 1000, 1200), new BackingVocal("ha", 1200, 1400, Joined: true), new BackingVocal("yes", 1600, 1800)),
                line(3000, 5000, word("apples", 3000, 3500)),
            };
            var other = new[]
            {
                line(1000, 3000, new[] { word("&&", 1000, 1500) }, new BackingVocal("a", 1000, 1200), new BackingVocal("ha", 1200, 1400, Joined: true), new BackingVocal("no", 1600, 1800)),
                line(3000, 5000, word("&&&", 3000, 3500)),
            };

            var comparison = new LyricComparison(open, other, backingVocals: true);

            Assert.Multiple(() =>
            {
                Assert.That(comparison.Open.Words.Select(w => (w.Text, w.Index, w.Change)), Is.EqualTo(new[] { ("aha", 0, WordChange.None), ("yes", 2, WordChange.Other) }));
                Assert.That(comparison.Lines, Has.Count.EqualTo(1), "only lines with backing vocals");
                Assert.That(comparison.Stops(true), Is.EqualTo(new[] { 1600d }));
            });
        }

        [Test]
        public void TestALineWithNothingToTypeGoesByItsText()
        {
            LyricLine untyped(double start, double end, string original) => new LyricLine
            {
                RawText = string.Empty,
                Original = original,
                StartTime = start,
                EndTime = end,
                SingEndTime = end,
                Units = Array.Empty<TimedUnit>(),
            };

            Assert.Multiple(() =>
            {
                Assert.That(changesOf(new LyricComparison(new[] { untyped(1000, 3000, "林檎") }, new[] { untyped(1200, 2500, "林檎") })), Is.All.EqualTo(WordChange.None));
                Assert.That(changesOf(new LyricComparison(new[] { untyped(1000, 3000, "林檎") }, new[] { untyped(1000, 3000, "梨") })), Is.All.EqualTo(WordChange.Other));
                Assert.That(changesOf(new LyricComparison(new[] { untyped(1000, 3000, "林檎") }, Array.Empty<LyricLine>())), Is.All.EqualTo(WordChange.Other));
            });
        }

        private static IEnumerable<WordChange> changesOf(LyricComparison comparison) => comparison.Open.Words.Concat(comparison.Other.Words).Select(w => w.Change);

        private static LyricLine line(double start, double end, params TimedUnit[] words) => line(start, end, words, Array.Empty<BackingVocal>());

        private static LyricLine line(double start, double end, TimedUnit[] words, params BackingVocal[] backing) => new LyricLine
        {
            RawText = string.Join(' ', words.Select(w => w.Text)),
            StartTime = start,
            EndTime = end,
            SingEndTime = end,
            Units = words,
            BackingVocals = backing,
        };

        private sealed class Marks
        {
            public double[] SyllableBoundaries = Array.Empty<double>();
            public int[] SyllableSplits = Array.Empty<int>();
            public WordPause[] Pauses = Array.Empty<WordPause>();
            public WordHold[] Holds = Array.Empty<WordHold>();
            public string? Original;
        }

        private static TimedUnit word(string text, double start, double end, Action<Marks>? mark = null)
        {
            var marks = new Marks();
            mark?.Invoke(marks);

            return new TimedUnit
            {
                Text = text,
                StartTime = start,
                EndTime = end,
                SyllableBoundaries = marks.SyllableBoundaries,
                SyllableSplits = marks.SyllableSplits,
                Pauses = marks.Pauses,
                Original = marks.Original,
                Objects = new WordObjects { Holds = marks.Holds },
            };
        }
    }
}

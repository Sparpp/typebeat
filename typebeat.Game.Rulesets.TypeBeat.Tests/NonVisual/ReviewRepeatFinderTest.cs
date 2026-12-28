// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Screens.Edit.Review;
using static typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual.ReviewChangeConverterTest;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Where else a mapset has the mistake a flag was placed on: on the flag's own difficulty, a, and on another one, b.
    /// </summary>
    [TestFixture]
    public class ReviewRepeatFinderTest
    {
        [SetUp]
        public void SetUp() => LyricBeatmapDecoder.Register();

        #region How a word is split

        [Test]
        public void TestASplitIsFoundOnEveryCopyThatIsSplitTheSame()
        {
            var a = new[] { words(1000, "Didn't", "we"), words(3000, "\"didn't,", "you", "didn't"), lineFrom(5000, word("didn't", 5000, 5300, 5100)) };
            var b = new[] { words(9000, "they", "DIDN'T!", "didnt") };

            var flag = split(a, 0, 0, "Did|n't");

            Assert.That(find(flag, a, b), Is.EqualTo(new[]
            {
                "a word 1:0 whole subdivisions \"did|n't,",
                "a word 1:2 whole subdivisions did|n't",
                "b word 0:1 whole subdivisions DID|N'T!",
            }));
        }

        [Test]
        public void TestACopyCutAtOtherLettersIsLeftAlone()
        {
            TimedUnit wanna(double start, params int[] cuts) => ReviewChangeConverterTest.split(word("wanna", start, start + 300, start + 100), cuts);

            // Cut by the mapper after two letters, after four, and by the game after three.
            var a = new[] { lineFrom(1000, wanna(1000, 2), wanna(1400, 4), wanna(1800), wanna(2200, 2)) };

            Assert.That(find(split(a, 0, 0, "wan|na"), a), Is.EqualTo(new[] { "a word 0:3 whole subdivisions wan|na" }));
            Assert.That(find(split(a, 0, 2, "wann|a"), a), Is.Empty);

            // What is there already is not a mistake.
            Assert.That(find(split(a, 0, 0, "wa|nna"), a), Is.Empty);
        }

        [Test]
        public void TestTheNumberOfPiecesAndNoDetailAreCarriedOver()
        {
            var a = new[] { lineFrom(1000, word("evening", 1000, 1300, 1100), word("evening", 1400, 1700, 1500), word("evening", 1800, 2100)) };

            var pieces = flagOn(a, 0, 0, MapReviewWire.KIND_SUBDIVISIONS);
            pieces.TargetCount = 3;
            Assert.That(find(pieces, a), Is.EqualTo(new[] { "a word 0:1 whole subdivisions #3" }));

            pieces.TargetCount = 2;
            Assert.That(find(pieces, a), Is.Empty);

            Assert.That(find(flagOn(a, 0, 0, MapReviewWire.KIND_SUBDIVISIONS), a), Is.EqualTo(new[] { "a word 0:1 whole subdivisions" }));
        }

        [Test]
        public void TestAPlaceThatHasSuchAFlagIsLeftOut()
        {
            var a = new[] { words(1000, "wanna", "wanna", "wanna") };
            var early = flagOn(a, 0, 2, MapReviewWire.KIND_EARLY);

            Assert.That(find(split(a, 0, 0, "wan|na"), a, said: new[] { split(a, 0, 1, "wann|a"), early }), Is.EqualTo(new[] { "a word 0:2 whole subdivisions wan|na" }));
        }

        #endregion

        #region How it is timed

        // The word starts 300 ms after the one before it, and should start 400 ms after it.
        [TestCase(300, true)]
        [TestCase(290, true)]
        [TestCase(310, true)]
        [TestCase(289, false)]
        [TestCase(311, false)]
        [TestCase(400, false)]
        public void TestAStartIsFoundWhereItIsAsFarFromTheWordBeforeIt(double gap, bool found)
        {
            var a = new[] { chorus(1000), chorus(5000, gap), words(9000, "the", "evening") };

            Assert.That(find(timed(a, 0, 1, MapReviewWire.PART_START, 1400), a), Is.EqualTo(found ? new[] { "a word 1:1 start early @5400" } : Array.Empty<string>()));
        }

        [Test]
        public void TestTheFirstWordOfALineGoesByTheOneAfterIt()
        {
            var a = new[] { chorus(1000), chorus(5000), chorus(9000, 350) };

            Assert.That(find(timed(a, 0, 0, MapReviewWire.PART_WHOLE, 950), a), Is.EqualTo(new[] { "a word 1:0 whole late @4950" }));
        }

        [Test]
        public void TestAnEndGoesByTheWordsLength()
        {
            var a = new[] { chorus(1000), chorus(5000, 200), chorus(9000, 200, 800) };

            // From 1300 to 1900, then from 5200 to 5900 and from 9200 to 9800.
            Assert.That(find(timed(a, 0, 1, MapReviewWire.PART_END, 1950), a), Is.EqualTo(new[] { "a word 2:1 end early @9850" }));
        }

        [Test]
        public void TestACutGoesByItsDistanceFromTheStart()
        {
            LyricLine line(double start, params double[] cuts) => lineFrom(start, word("evening", start, start + 900, cuts.Select(c => start + c).ToArray()), word("falls", start + 900, start + 1200));

            var a = new[] { line(1000, 200, 500), line(5000, 508), line(9000, 200, 600) };

            Assert.That(find(timed(a, 0, 0, MapReviewWire.PART_BOUNDARY, 1550, 1), a), Is.EqualTo(new[] { "a word 1:0 boundary0 early @5550" }));
        }

        [Test]
        public void TestASmallCorrectionIsNotAskedOfACopyThatIsNearlyRight()
        {
            var a = new[] { chorus(1000), chorus(5000, 308), chorus(9000, 292) };

            Assert.That(find(timed(a, 0, 1, MapReviewWire.PART_START, 1312), a), Is.EqualTo(new[] { "a word 2:1 start early @9312" }));
        }

        [Test]
        public void TestATimeInACommentMovesAlong()
        {
            var a = new[] { chorus(1000), chorus(5000) };
            var b = new[] { chorus(1000), chorus(5000) };
            var flag = timed(a, 0, 1, MapReviewWire.PART_START, 1400);

            flag.Text = "on the beat, 00:01:400";
            Assert.That(find(flag, a, b), Is.EqualTo(new[]
            {
                "a word 1:1 start early @5400 on the beat, 00:05:400",
                "b word 0:1 start early @1400 on the beat, 00:01:400",
                "b word 1:1 start early @5400 on the beat, 00:05:400",
            }));

            // Which of two times would move is not known, but at the same moment neither does.
            flag.Text = "00:01:400, as at 00:09:400";
            Assert.That(find(flag, a, b), Is.EqualTo(new[] { "b word 0:1 start early @1400 00:01:400, as at 00:09:400" }));

            flag.TargetMs = null;
            flag.Text = "after the breath";
            Assert.That(find(flag, a), Is.EqualTo(new[] { "a word 1:1 start early after the breath" }));
        }

        [Test]
        public void TestASharedEdgeIsFoundWhereItIsShared()
        {
            var apart = lineFrom(9000, word("the", 9000, 9300), word("evening", 9300, 9900), word("falls", 9950, 10200));
            var a = new[] { chorus(1000), chorus(5000, texts: new[] { "The", "evening,", "Falls" }), apart };

            var flag = timed(a, 0, 1, MapReviewWire.PART_END, 1950);
            flag.Text = "\"evening\" should end and \"falls\" should start at 00:01:950";

            Assert.That(find(flag, a), Is.EqualTo(new[] { "a word 1:1 end early @5950 \"evening,\" should end and \"Falls\" should start at 00:05:950" }));
        }

        [Test]
        public void TestAnotherDifficultyIsFoundByTheMoment()
        {
            var a = new[] { chorus(1000), chorus(5000) };

            // Shorter lines, one of them where only the repeated line of the other difficulty is.
            var b = new[] { words(1306, "evening"), words(5290, "evening"), words(9300, "evening") };

            Assert.That(find(timed(a, 0, 1, MapReviewWire.PART_START, 1400), a, b), Is.EqualTo(new[]
            {
                "a word 1:1 start early @5400",
                "b word 0:0 start early @1400",
                "b word 1:0 start early @5400",
            }));
        }

        [Test]
        public void TestAPlaceWithATimingFlagOnTheSameEdgeIsLeftOut()
        {
            var a = new[] { chorus(1000), chorus(5000), chorus(9000), chorus(13000) };

            var said = new[]
            {
                flagOn(a, 1, 1, MapReviewWire.KIND_LATE),
                timed(a, 2, 1, MapReviewWire.PART_END, 9950),
                split(a, 3, 1, "eve|ning"),
            };

            Assert.That(find(timed(a, 0, 1, MapReviewWire.PART_START, 1400), a, said: said), Is.EqualTo(new[] { "a word 2:1 start early @9400", "a word 3:1 start early @13400" }));
        }

        #endregion

        [Test]
        public void TestNotesAndLinesAreNotLookedFor()
        {
            var a = new[] { words(1000, "wanna", "wanna"), words(3000, "wanna", "wanna") };

            var note = flagOn(a, 0, 0, MapReviewWire.KIND_OTHER);
            note.Text = "listen again";
            Assert.That(find(note, a), Is.Empty);

            var line = ReviewAnchors.CaptureLines(a, 0, 1);
            line.Kind = MapReviewWire.KIND_LATE;
            Assert.That(find(line, a), Is.Empty);
        }

        [Test]
        public void TestTheSameMistakeIsNamedAlike()
        {
            var a = new[] { words(1000, "Wanna", "wanna,", "gonna", "gonna"), chorus(3000), chorus(5000) };

            Assert.That(mistake(split(a, 0, 1, "wan|na,")), Is.EqualTo(mistake(split(a, 0, 0, "Wan|na"))));
            Assert.That(mistake(split(a, 0, 0, "Wann|a")), Is.Not.EqualTo(mistake(split(a, 0, 0, "Wan|na"))));
            Assert.That(mistake(split(a, 0, 2, "gon|na")), Is.Not.EqualTo(mistake(split(a, 0, 0, "Wan|na"))));

            Assert.That(mistake(timed(a, 1, 1, MapReviewWire.PART_START, 3420)), Is.EqualTo(mistake(timed(a, 2, 1, MapReviewWire.PART_WHOLE, 5400))));
            Assert.That(mistake(timed(a, 1, 1, MapReviewWire.PART_START, 3200)), Is.Not.EqualTo(mistake(timed(a, 1, 1, MapReviewWire.PART_START, 3400))));
            Assert.That(mistake(timed(a, 1, 1, MapReviewWire.PART_END, 3950)), Is.Not.EqualTo(mistake(timed(a, 1, 1, MapReviewWire.PART_START, 3400))));

            string mistake(APIMapReviewFlag flag) => search(flag, a, null, null)!.Mistake;
        }

        /// <summary>"the evening falls": "evening" from <paramref name="gap"/> after the line's start to <paramref name="end"/> after it.</summary>
        private static LyricLine chorus(double start, double gap = 300, double end = 900, string[]? texts = null)
        {
            texts ??= new[] { "the", "evening", "falls" };
            return lineFrom(start, word(texts[0], start, start + gap), word(texts[1], start + gap, start + end), word(texts[2], start + end, start + 1200));
        }

        private static APIMapReviewFlag split(IReadOnlyList<LyricLine> lines, int line, int unit, string should)
        {
            var flag = flagOn(lines, line, unit, MapReviewWire.KIND_SUBDIVISIONS);
            flag.TargetSplit = should;
            return flag;
        }

        private static APIMapReviewFlag timed(IReadOnlyList<LyricLine> lines, int line, int unit, string part, double should, int boundary = -1)
        {
            var flag = flagOn(lines, line, unit, string.Empty, part, boundary);
            flag.Kind = ReviewFlags.ToWire(ReviewFlagDetail.SuggestKind(flag.AnchorMs!.Value, should));
            flag.TargetMs = should;
            return flag;
        }

        private static APIMapReviewFlag flagOn(IReadOnlyList<LyricLine> lines, int line, int unit, string kind, string part = MapReviewWire.PART_WHOLE, int boundary = -1)
        {
            var flag = ReviewAnchors.CaptureWord(lines, line, unit, ReviewFlags.ParsePart(part), boundary);
            flag.BeatmapId = 1;
            flag.Kind = kind;
            flag.Severity = MapReviewWire.SEVERITY_SUGGESTION;
            return flag;
        }

        /// <summary>What is found, each as its difficulty and the flag it would get; every flag is also checked to be one the server takes.</summary>
        private static string[] find(APIMapReviewFlag flag, IReadOnlyList<LyricLine> a, IReadOnlyList<LyricLine>? b = null, APIMapReviewFlag[]? said = null)
        {
            var flags = search(flag, a, b, said)?.Flags ?? Array.Empty<APIMapReviewFlag>();

            foreach (var found in flags)
            {
                Assert.That(ReviewFlagDetail.Refusal(found), Is.Null);
                Assert.That((found.Severity, found.BeatmapMd5), Is.EqualTo((flag.Severity, found.BeatmapId == 1 ? "aa" : "bb")));
                Assert.That(ReviewAnchorResolver.Resolve(found, found.BeatmapId == 1 ? a : b!).State, Is.EqualTo(ReviewAnchorState.Exact));
            }

            return flags.Select(f => $"{(f.BeatmapId == 1 ? "a" : "b")} {signature(f)}").ToArray();
        }

        private static ReviewRepeats? search(APIMapReviewFlag flag, IReadOnlyList<LyricLine> a, IReadOnlyList<LyricLine>? b, APIMapReviewFlag[]? said)
        {
            var difficulties = new List<ReviewChangeDifficulty> { new ReviewChangeDifficulty(1, "AA", chart(a), null) };

            // The listing's order, in which the flag's own difficulty need not be the first.
            if (b != null)
                difficulties.Insert(0, new ReviewChangeDifficulty(2, "BB", chart(b), null));

            return new TypeBeatRuleset().CreateReviewChangeConverter().FindRepeats(flag, difficulties, (said ?? Array.Empty<APIMapReviewFlag>()).Append(flag).ToArray());
        }
    }
}

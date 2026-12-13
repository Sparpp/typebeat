// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The server cannot store U+0000, so it refuses any flag text or Won't fix reason carrying one with its own words;
    /// the game refuses the same before sending, and checks a Won't fix reason as the server does.
    /// </summary>
    [TestFixture]
    public class ReviewFlagCharacterTest
    {
        private static readonly LyricLine[] lines =
        {
            new LyricLine
            {
                RawText = "wanna go",
                StartTime = 1000,
                EndTime = 2200,
                SingEndTime = 2000,
                Units = new[]
                {
                    new TimedUnit { Text = "wanna", StartTime = 1000, EndTime = 1600, SyllableBoundaries = new[] { 1300.0 } },
                    new TimedUnit { Text = "go", StartTime = 1600, EndTime = 2000 },
                },
            },
        };

        private static APIMapReviewFlag wordFlag(ReviewFlagKind kind)
        {
            var flag = ReviewAnchors.CaptureWord(lines, 0, 0, ReviewFlagPart.Whole);
            flag.Kind = ReviewFlags.ToWire(kind);
            flag.Severity = MapReviewWire.SEVERITY_MUST_FIX;
            return flag;
        }

        [Test]
        public void TextWithoutTheCharacterIsAccepted()
        {
            var flag = wordFlag(ReviewFlagKind.Other);
            flag.Text = "want to";

            Assert.That(ReviewFlagDetail.Refusal(flag), Is.Null);
        }

        [Test]
        public void EachTextFieldCarryingTheCharacterIsRefused()
        {
            var text = wordFlag(ReviewFlagKind.Other);
            text.Text = "too\0early";

            var split = wordFlag(ReviewFlagKind.Subdivisions);
            split.WordText = "wan\0na";
            split.TargetSplit = "wan|\0na";

            var word = wordFlag(ReviewFlagKind.Early);
            word.WordText = "wan\0na";

            var line = wordFlag(ReviewFlagKind.Early);
            line.LineText = "wanna\0go";

            Assert.Multiple(() =>
            {
                Assert.That(ReviewFlagDetail.Refusal(text), Is.EqualTo(ReviewFlagDetail.INVALID_CHARACTER), "text");
                Assert.That(ReviewFlagDetail.Refusal(split), Is.EqualTo(ReviewFlagDetail.INVALID_CHARACTER), "split");
                Assert.That(ReviewFlagDetail.Refusal(word), Is.EqualTo(ReviewFlagDetail.INVALID_CHARACTER), "word text");
                Assert.That(ReviewFlagDetail.Refusal(line), Is.EqualTo(ReviewFlagDetail.INVALID_CHARACTER), "line text");
            });
        }

        [TestCase("It is sung that way.", true)]
        [TestCase("sung\0that way", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void AWontFixReasonIsCheckedAsTheServerDoes(string? note, bool accepted)
        {
            Assert.That(ReviewFlagDetail.ResolutionNoteRefusal(note), accepted ? Is.Null : Is.Not.Null);
        }

        [Test]
        public void AWontFixReasonHasALengthLimit()
        {
            Assert.That(ReviewFlagDetail.ResolutionNoteRefusal(new string('a', ReviewFlagDetail.MAX_NOTE_LENGTH)), Is.Null);
            Assert.That(ReviewFlagDetail.ResolutionNoteRefusal(new string('a', ReviewFlagDetail.MAX_NOTE_LENGTH + 1)), Is.Not.Null);
        }

        [Test]
        public void AReasonWithTheCharacterIsRefusedInTheServersWords()
        {
            Assert.That(ReviewFlagDetail.ResolutionNoteRefusal("sung\0that way"), Is.EqualTo(ReviewFlagDetail.INVALID_CHARACTER));
        }
    }
}

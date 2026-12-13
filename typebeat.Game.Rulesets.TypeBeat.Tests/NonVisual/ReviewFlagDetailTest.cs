// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using NUnit.Framework;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Which detail a flag can carry, and the game's copy of the server's flag check: every flag a reviewer can place
    /// with its fitting detail passes, and each way of breaking the contract is refused before anything is sent.
    /// </summary>
    [TestFixture]
    public class ReviewFlagDetailTest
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
            new LyricLine
            {
                RawText = "home",
                StartTime = 2200,
                EndTime = 3000,
                SingEndTime = 2800,
                Units = new[] { new TimedUnit { Text = "home", StartTime = 2200, EndTime = 2800 } },
            },
        };

        private static APIMapReviewFlag flag(ReviewFlagKind kind, ReviewFlagScope scope, ReviewFlagPart part = ReviewFlagPart.Whole)
        {
            var flag = scope switch
            {
                ReviewFlagScope.Word => ReviewAnchors.CaptureWord(lines, 0, 0, part, part == ReviewFlagPart.Boundary ? 0 : -1),
                ReviewFlagScope.Lines => ReviewAnchors.CaptureLines(lines, 0, 2),
                ReviewFlagScope.Difficulty => ReviewAnchors.CaptureDifficulty(),
                ReviewFlagScope.Setting => ReviewAnchors.CaptureSetting(MapReviewWire.SCREEN_SETUP, "setup/Resources/Background", "Resources: Background"),
                _ => ReviewAnchors.CaptureSet(),
            };

            flag.Kind = ReviewFlags.ToWire(kind);
            flag.Severity = MapReviewWire.SEVERITY_MUST_FIX;
            return flag;
        }

        [TestCase(ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, false, ReviewDetailInput.Time)]
        [TestCase(ReviewFlagKind.Early, ReviewFlagScope.Lines, ReviewFlagPart.Unknown, false, ReviewDetailInput.Time)]
        [TestCase(ReviewFlagKind.Early, ReviewFlagScope.Difficulty, ReviewFlagPart.Unknown, false, ReviewDetailInput.None)]
        [TestCase(ReviewFlagKind.Late, ReviewFlagScope.Word, ReviewFlagPart.Boundary, true, ReviewDetailInput.Time)]
        [TestCase(ReviewFlagKind.Late, ReviewFlagScope.Set, ReviewFlagPart.Unknown, false, ReviewDetailInput.None)]
        [TestCase(ReviewFlagKind.Subdivisions, ReviewFlagScope.Word, ReviewFlagPart.Whole, false, ReviewDetailInput.Split)]
        [TestCase(ReviewFlagKind.Subdivisions, ReviewFlagScope.Lines, ReviewFlagPart.Unknown, false, ReviewDetailInput.None)]
        [TestCase(ReviewFlagKind.Subdivisions, ReviewFlagScope.Word, ReviewFlagPart.Boundary, false, ReviewDetailInput.Split)]
        [TestCase(ReviewFlagKind.Subdivisions, ReviewFlagScope.Word, ReviewFlagPart.Boundary, true, ReviewDetailInput.Time)]
        [TestCase(ReviewFlagKind.Subdivisions, ReviewFlagScope.Lines, ReviewFlagPart.Unknown, true, ReviewDetailInput.None)]
        [TestCase(ReviewFlagKind.Other, ReviewFlagScope.Word, ReviewFlagPart.Whole, false, ReviewDetailInput.Text)]
        [TestCase(ReviewFlagKind.Other, ReviewFlagScope.Set, ReviewFlagPart.Unknown, false, ReviewDetailInput.Text)]
        [TestCase(ReviewFlagKind.Other, ReviewFlagScope.Difficulty, ReviewFlagPart.Unknown, false, ReviewDetailInput.Text)]
        [TestCase(ReviewFlagKind.Other, ReviewFlagScope.Setting, ReviewFlagPart.Unknown, false, ReviewDetailInput.Text)]
        [TestCase(ReviewFlagKind.Unknown, ReviewFlagScope.Word, ReviewFlagPart.Whole, false, ReviewDetailInput.None)]
        public void TestInputFor(ReviewFlagKind kind, ReviewFlagScope scope, ReviewFlagPart part, bool dragged, ReviewDetailInput expected) =>
            Assert.That(ReviewFlagDetail.InputFor(kind, scope, part, dragged), Is.EqualTo(expected));

        /// <summary>
        /// Every input <see cref="ReviewFlagDetail.InputFor"/> offers can be filled in and passes the check, so the
        /// placing UI never offers a detail the server would refuse.
        /// </summary>
        [Test]
        public void TestEveryOfferedDetailIsAccepted()
        {
            var parts = new[] { ReviewFlagPart.Whole, ReviewFlagPart.Start, ReviewFlagPart.End, ReviewFlagPart.Boundary };
            int checkedFlags = 0;

            foreach (var kind in Enum.GetValues<ReviewFlagKind>())
            {
                if (kind == ReviewFlagKind.Unknown)
                    continue;

                foreach (var scope in new[] { ReviewFlagScope.Word, ReviewFlagScope.Lines, ReviewFlagScope.Difficulty, ReviewFlagScope.Set, ReviewFlagScope.Setting })
                {
                    foreach (var part in scope == ReviewFlagScope.Word ? parts : new[] { ReviewFlagPart.Unknown })
                    {
                        var bare = flag(kind, scope, part);

                        // A part the kind cannot take, and a setting flagged with anything but a note, is refused
                        // whatever the detail.
                        if ((scope == ReviewFlagScope.Word || scope == ReviewFlagScope.Setting) && ReviewFlagDetail.Refusal(bare) != null)
                            continue;

                        foreach (bool dragged in new[] { false, true })
                        {
                            var withDetail = flag(kind, scope, part);

                            switch (ReviewFlagDetail.InputFor(kind, scope, part, dragged))
                            {
                                // A time box takes a comment too, with the time read out of it.
                                case ReviewDetailInput.Time:
                                    withDetail.TargetMs = 1100;
                                    withDetail.Text = "should be at 00:01:100";
                                    break;

                                case ReviewDetailInput.Split: withDetail.TargetSplit = "wa|nna"; break;
                                case ReviewDetailInput.Text: withDetail.Text = "want to"; break;
                            }

                            Assert.That(ReviewFlagDetail.Refusal(withDetail), Is.Null, $"{kind} on {scope} {part}, dragged {dragged}");
                            checkedFlags++;
                        }
                    }
                }
            }

            Assert.That(checkedFlags, Is.GreaterThan(20));
        }

        [TestCase("should be at 00:15:830", 15830)]
        [TestCase("move it to 01:02.5.", 62500)]
        [TestCase("start at 00:15:830, not 00:16:000", 15830)]
        [TestCase("a little soon", null)]
        [TestCase("line 12:30 is fine", null)]
        [TestCase("1200:30:5000", null)]
        public void TestFindTime(string comment, double? expected)
        {
            bool found = ReviewFlagText.FindTime(comment, out double milliseconds);
            Assert.That(found ? milliseconds : (double?)null, Is.EqualTo(expected));
        }

        [TestCase(ReviewFlagKind.Subdivisions, ReviewFlagPart.Start)]
        [TestCase(ReviewFlagKind.Other, ReviewFlagPart.End)]
        [TestCase(ReviewFlagKind.Other, ReviewFlagPart.Boundary)]
        [TestCase(ReviewFlagKind.Subdivisions, ReviewFlagPart.End)]
        public void TestPartsAKindCannotTake(ReviewFlagKind kind, ReviewFlagPart part) =>
            Assert.That(ReviewFlagDetail.Refusal(flag(kind, ReviewFlagScope.Word, part)), Is.Not.Null);

        private static IEnumerable<TestCaseData> refusedFlags()
        {
            TestCaseData data(string name, ReviewFlagKind kind, ReviewFlagScope scope, ReviewFlagPart part, Action<APIMapReviewFlag> breakIt) =>
                new TestCaseData(kind, scope, part, breakIt).SetName($"TestRefused({name})");

            // Enumerations.
            yield return data("unknown kind", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, f => f.Kind = "smudge");
            yield return data("unknown severity", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, f => f.Severity = "");
            yield return data("unknown scope", ReviewFlagKind.Other, ReviewFlagScope.Difficulty, ReviewFlagPart.Unknown, f => f.Scope = "song");

            // Shape by scope.
            yield return data("word without word text", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, f => f.WordText = null);
            yield return data("word without end", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, f => f.WordEndMs = null);
            yield return data("word without part", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, f => f.Part = null);
            yield return data("word with unknown part", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, f => f.Part = "middle");
            yield return data("word with line count", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, f => f.LineCount = 1);
            yield return data("boundary index off a boundary", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, f => f.BoundaryIndex = 0);
            yield return data("boundary without index", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Boundary, f => f.BoundaryIndex = null);
            yield return data("lines without count", ReviewFlagKind.Early, ReviewFlagScope.Lines, ReviewFlagPart.Unknown, f => f.LineCount = null);
            yield return data("lines with a word", ReviewFlagKind.Early, ReviewFlagScope.Lines, ReviewFlagPart.Unknown, f => f.WordText = "wanna");
            yield return data("lines with a part", ReviewFlagKind.Early, ReviewFlagScope.Lines, ReviewFlagPart.Unknown, f => f.Part = MapReviewWire.PART_WHOLE);
            yield return data("difficulty with an anchor", ReviewFlagKind.Other, ReviewFlagScope.Difficulty, ReviewFlagPart.Unknown, f => f.AnchorMs = 0);
            yield return data("set with line text", ReviewFlagKind.Other, ReviewFlagScope.Set, ReviewFlagPart.Unknown, f => f.LineText = "");

            // A setting: a note only, no anchor, its three fields present and valid; and only a setting has them.
            yield return data("setting of the wrong kind", ReviewFlagKind.Other, ReviewFlagScope.Setting, ReviewFlagPart.Unknown, f => f.Kind = MapReviewWire.KIND_EARLY);
            yield return data("setting without a key", ReviewFlagKind.Other, ReviewFlagScope.Setting, ReviewFlagPart.Unknown, f => f.SettingKey = null);
            yield return data("setting without a screen", ReviewFlagKind.Other, ReviewFlagScope.Setting, ReviewFlagPart.Unknown, f => f.SettingScreen = null);
            yield return data("setting on an unknown screen", ReviewFlagKind.Other, ReviewFlagScope.Setting, ReviewFlagPart.Unknown, f => f.SettingScreen = "design");
            yield return data("setting with an empty key", ReviewFlagKind.Other, ReviewFlagScope.Setting, ReviewFlagPart.Unknown, f => f.SettingKey = "");
            yield return data("setting label over 200", ReviewFlagKind.Other, ReviewFlagScope.Setting, ReviewFlagPart.Unknown, f => f.SettingLabel = new string('x', 201));
            yield return data("setting label with NUL", ReviewFlagKind.Other, ReviewFlagScope.Setting, ReviewFlagPart.Unknown, f => f.SettingLabel = "Back\0ground");
            yield return data("setting with an anchor", ReviewFlagKind.Other, ReviewFlagScope.Setting, ReviewFlagPart.Unknown, f => f.AnchorMs = 0);
            yield return data("setting with a time", ReviewFlagKind.Other, ReviewFlagScope.Setting, ReviewFlagPart.Unknown, f => f.TargetMs = 900);
            yield return data("setting fields on a word", ReviewFlagKind.Other, ReviewFlagScope.Word, ReviewFlagPart.Whole, f => f.SettingKey = "setup/Title");
            yield return data("setting fields on the set", ReviewFlagKind.Other, ReviewFlagScope.Set, ReviewFlagPart.Unknown, f => f.SettingScreen = MapReviewWire.SCREEN_SETUP);

            // Detail follows the kind, one at most.
            yield return data("two details", ReviewFlagKind.Subdivisions, ReviewFlagScope.Word, ReviewFlagPart.Whole, f =>
            {
                f.TargetCount = 2;
                f.Text = "two pieces";
            });
            yield return data("time on other", ReviewFlagKind.Other, ReviewFlagScope.Word, ReviewFlagPart.Whole, f => f.TargetMs = 900);
            yield return data("time on a whole difficulty", ReviewFlagKind.Early, ReviewFlagScope.Difficulty, ReviewFlagPart.Unknown, f => f.TargetMs = 900);
            yield return data("time on a whole-word subdivision flag", ReviewFlagKind.Subdivisions, ReviewFlagScope.Word, ReviewFlagPart.Whole, f => f.TargetMs = 900);
            yield return data("count on early", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Whole, f => f.TargetCount = 2);
            yield return data("count on lines", ReviewFlagKind.Subdivisions, ReviewFlagScope.Lines, ReviewFlagPart.Unknown, f => f.TargetCount = 2);
            yield return data("count zero", ReviewFlagKind.Subdivisions, ReviewFlagScope.Word, ReviewFlagPart.Whole, f => f.TargetCount = 0);
            yield return data("count over 64", ReviewFlagKind.Subdivisions, ReviewFlagScope.Word, ReviewFlagPart.Whole, f => f.TargetCount = 65);
            yield return data("split on other", ReviewFlagKind.Other, ReviewFlagScope.Word, ReviewFlagPart.Whole, f => f.TargetSplit = "wa|nna");
            yield return data("split of other letters", ReviewFlagKind.Subdivisions, ReviewFlagScope.Word, ReviewFlagPart.Whole, f => f.TargetSplit = "wo|nna");
            yield return data("split missing a letter", ReviewFlagKind.Subdivisions, ReviewFlagScope.Word, ReviewFlagPart.Whole, f => f.TargetSplit = "wa|nn");
            yield return data("split too long", ReviewFlagKind.Subdivisions, ReviewFlagScope.Word, ReviewFlagPart.Whole, f => f.TargetSplit = "wanna" + new string('|', 64));
            yield return data("text on a whole-difficulty early", ReviewFlagKind.Early, ReviewFlagScope.Difficulty, ReviewFlagPart.Unknown, f => f.Text = "earlier");
            yield return data("text on a whole-word subdivision flag", ReviewFlagKind.Subdivisions, ReviewFlagScope.Word, ReviewFlagPart.Whole, f => f.Text = "wa nna");
            yield return data("comment over 500", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, f => f.Text = new string('x', 501));
            yield return data("empty text", ReviewFlagKind.Other, ReviewFlagScope.Difficulty, ReviewFlagPart.Unknown, f => f.Text = "");
            yield return data("text over 500", ReviewFlagKind.Other, ReviewFlagScope.Difficulty, ReviewFlagPart.Unknown, f => f.Text = new string('x', 501));

            // Ranges.
            yield return data("negative line index", ReviewFlagKind.Early, ReviewFlagScope.Lines, ReviewFlagPart.Unknown, f => f.LineIndex = -1);
            yield return data("unit index over the cap", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, f => f.UnitIndex = 100001);
            yield return data("line count zero", ReviewFlagKind.Early, ReviewFlagScope.Lines, ReviewFlagPart.Unknown, f => f.LineCount = 0);
            yield return data("line count over the cap", ReviewFlagKind.Early, ReviewFlagScope.Lines, ReviewFlagPart.Unknown, f => f.LineCount = 100001);
            yield return data("time not finite", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, f => f.TargetMs = double.NaN);
            yield return data("time before the floor", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, f => f.TargetMs = -60001);
            yield return data("anchor past ten hours", ReviewFlagKind.Early, ReviewFlagScope.Lines, ReviewFlagPart.Unknown, f => f.AnchorMs = 36000001);
            yield return data("empty word", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, f => f.WordText = "");
            yield return data("word over 200", ReviewFlagKind.Early, ReviewFlagScope.Word, ReviewFlagPart.Start, f => f.WordText = new string('a', 201));
            yield return data("line text over 400", ReviewFlagKind.Early, ReviewFlagScope.Lines, ReviewFlagPart.Unknown, f => f.LineText = new string('a', 401));
        }

        [TestCaseSource(nameof(refusedFlags))]
        public void TestRefused(ReviewFlagKind kind, ReviewFlagScope scope, ReviewFlagPart part, Action<APIMapReviewFlag> breakIt)
        {
            var subject = flag(kind, scope, part);

            Assert.That(ReviewFlagDetail.Refusal(subject), Is.Null, "the flag before it is broken");

            breakIt(subject);

            Assert.That(ReviewFlagDetail.Refusal(subject), Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void TestTheLimitsThemselvesAreAccepted()
        {
            var count = flag(ReviewFlagKind.Subdivisions, ReviewFlagScope.Word);
            count.TargetCount = 64;

            var split = flag(ReviewFlagKind.Subdivisions, ReviewFlagScope.Word);
            split.TargetSplit = "|w|a|n|n|a|" + new string('|', 57);

            var text = flag(ReviewFlagKind.Other, ReviewFlagScope.Lines);
            text.Text = new string('x', 500);

            var times = flag(ReviewFlagKind.Early, ReviewFlagScope.Lines);
            times.AnchorMs = -60000;
            times.TargetMs = 36000000;
            times.LineIndex = 100000;
            times.LineCount = 100000;

            var lineText = flag(ReviewFlagKind.Other, ReviewFlagScope.Lines);
            lineText.LineText = string.Empty;

            var setting = flag(ReviewFlagKind.Other, ReviewFlagScope.Setting);
            setting.SettingScreen = MapReviewWire.SCREEN_TIMING;
            setting.SettingKey = new string('k', 200);
            setting.SettingLabel = "x";
            setting.Text = new string('x', 500);

            Assert.Multiple(() =>
            {
                Assert.That(split.TargetSplit, Has.Length.EqualTo("wanna".Length + 63));

                foreach (var subject in new[] { count, split, text, times, lineText, setting })
                    Assert.That(ReviewFlagDetail.Refusal(subject), Is.Null, ReviewFlagText.Describe(subject));
            });
        }

        [TestCase(1000, 900, ReviewFlagKind.Late)]
        [TestCase(1000, 1100, ReviewFlagKind.Early)]
        [TestCase(1000, 1000, ReviewFlagKind.Unknown)]
        public void TestSuggestKind(double current, double target, ReviewFlagKind expected) =>
            Assert.That(ReviewFlagDetail.SuggestKind(current, target), Is.EqualTo(expected));
    }
}

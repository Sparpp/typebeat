// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Review flag wire strings read tolerantly (a value the server adds later reads as unknown and fails nothing),
    /// every known value survives the trip to the wire and back, and a flag reads as one line with its times in the
    /// editor's format.
    /// </summary>
    [TestFixture]
    public class ReviewFlagsTest
    {
        [TestCase(null)]
        [TestCase("")]
        [TestCase("smudge")]
        [TestCase("EARLY")]
        public void TestUnknownStringsReadAsUnknown(string? value)
        {
            Assert.Multiple(() =>
            {
                Assert.That(ReviewFlags.ParseKind(value), Is.EqualTo(ReviewFlagKind.Unknown));
                Assert.That(ReviewFlags.ParseSeverity(value), Is.EqualTo(ReviewFlagSeverity.Unknown));
                Assert.That(ReviewFlags.ParseScope(value), Is.EqualTo(ReviewFlagScope.Unknown));
                Assert.That(ReviewFlags.ParsePart(value), Is.EqualTo(ReviewFlagPart.Unknown));
                Assert.That(ReviewFlags.ParseStatus(value), Is.EqualTo(ReviewFlagStatus.Unknown));
            });
        }

        [Test]
        public void TestKnownValuesRoundTrip()
        {
            Assert.Multiple(() =>
            {
                foreach (var kind in Enum.GetValues<ReviewFlagKind>().Where(v => v != ReviewFlagKind.Unknown))
                    Assert.That(ReviewFlags.ParseKind(ReviewFlags.ToWire(kind)), Is.EqualTo(kind));

                foreach (var severity in Enum.GetValues<ReviewFlagSeverity>().Where(v => v != ReviewFlagSeverity.Unknown))
                    Assert.That(ReviewFlags.ParseSeverity(ReviewFlags.ToWire(severity)), Is.EqualTo(severity));

                foreach (var scope in Enum.GetValues<ReviewFlagScope>().Where(v => v != ReviewFlagScope.Unknown))
                    Assert.That(ReviewFlags.ParseScope(ReviewFlags.ToWire(scope)), Is.EqualTo(scope));

                foreach (var part in Enum.GetValues<ReviewFlagPart>().Where(v => v != ReviewFlagPart.Unknown))
                    Assert.That(ReviewFlags.ParsePart(ReviewFlags.ToWire(part)), Is.EqualTo(part));

                foreach (var status in Enum.GetValues<ReviewFlagStatus>().Where(v => v != ReviewFlagStatus.Unknown))
                    Assert.That(ReviewFlags.ParseStatus(ReviewFlags.ToWire(status)), Is.EqualTo(status));
            });
        }

        [Test]
        public void TestAServerFlagWithAnUnknownKindStillReads()
        {
            var flag = new APIMapReviewFlag { Kind = "smudge", Severity = MapReviewWire.SEVERITY_SUGGESTION, Scope = MapReviewWire.SCOPE_DIFFICULTY, Status = "pending" };

            Assert.Multiple(() =>
            {
                Assert.That(ReviewFlags.KindOf(flag), Is.EqualTo(ReviewFlagKind.Unknown));
                Assert.That(ReviewFlags.StatusOf(flag), Is.EqualTo(ReviewFlagStatus.Unknown));
                Assert.That(ReviewFlagText.Describe(flag), Does.StartWith("Flag, suggestion: the whole difficulty."));
                Assert.That(ReviewAnchorResolver.Resolve(flag, Array.Empty<Beatmaps.LyricLine>()), Is.EqualTo(ResolvedAnchor.Unanchored));
            });
        }

        [Test]
        public void TestDescribe()
        {
            var flag = new APIMapReviewFlag
            {
                Kind = MapReviewWire.KIND_LATE,
                Severity = MapReviewWire.SEVERITY_MUST_FIX,
                Scope = MapReviewWire.SCOPE_WORD,
                LineIndex = 10,
                UnitIndex = 2,
                Part = MapReviewWire.PART_END,
                WordText = "company",
                AnchorMs = 37611,
                TargetMs = 37485,
                Status = MapReviewWire.STATUS_WONT_FIX,
                ResolutionNote = "the singer\r\nholds it",
                Batch = 2,
            };

            Assert.That(ReviewFlagText.Describe(flag),
                Is.EqualTo("Too late, must fix: line 11 \"company\" end. Should be at 00:37:485 (was 00:37:611). Won't fix: the singer holds it. Added later."));
        }

        [TestCase("setup", "Setup: Resources: Background")]
        [TestCase("timing", "Timing: Resources: Background")]
        public void TestASettingFlagIsPlacedByItsScreenAndLabel(string screen, string expected)
        {
            var flag = ReviewAnchors.CaptureSetting(screen, "setup/Resources/Background", "Resources: Background");
            flag.Kind = MapReviewWire.KIND_OTHER;
            flag.Severity = MapReviewWire.SEVERITY_SUGGESTION;
            flag.Text = "too dark";

            Assert.Multiple(() =>
            {
                Assert.That(ReviewFlagText.Place(flag), Is.EqualTo(expected));
                Assert.That(ReviewFlagText.Describe(flag), Is.EqualTo($"Other, suggestion: {expected}. too dark."));
            });
        }

        [Test]
        public void TestTypedTimesReadBackAsFormatted()
        {
            Assert.Multiple(() =>
            {
                Assert.That(ReviewFlagText.TryParseTime(ReviewFlagText.FormatTime(37485), out double formatted), Is.True);
                Assert.That(formatted, Is.EqualTo(37485));
                Assert.That(ReviewFlagText.TryParseTime(" 1:02:300 ", out double typed), Is.True);
                Assert.That(typed, Is.EqualTo(62300));
                Assert.That(ReviewFlagText.TryParseTime("soon", out _), Is.False);
            });
        }

        [TestCase("NaN")]
        [TestCase("Infinity")]
        [TestCase("1e20")]
        [TestCase("36000001")]
        [TestCase("-60001")]
        public void TestTypedTimesNoFlagCanCarryDoNotRead(string typed)
        {
            Assert.That(ReviewFlagText.TryParseTime(typed, out _), Is.False);
        }

        [Test]
        public void TestAnOtherNoteEndsBeforeTheStatus()
        {
            var flag = new APIMapReviewFlag
            {
                Kind = MapReviewWire.KIND_OTHER,
                Severity = MapReviewWire.SEVERITY_SUGGESTION,
                Scope = MapReviewWire.SCOPE_DIFFICULTY,
                Text = "hi there",
                Status = MapReviewWire.STATUS_FIXED,
            };

            Assert.That(ReviewFlagText.Describe(flag), Does.EndWith(" hi there. Fixed."));

            flag.Text = "is this right?";
            Assert.That(ReviewFlagText.Describe(flag), Does.EndWith(" is this right? Fixed."));
        }
    }
}

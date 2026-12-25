// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Rulesets.Judgements;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Scoring;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The two halves the hit error meter reads, pinned without a meter: a result's
    /// <see cref="JudgementResult.TimeOffset"/> (where its tick lands) and the hit windows (where the
    /// coloured bands are drawn). Both must describe what the engine judged, not the default ladder
    /// and the cell's point target.
    /// </summary>
    [TestFixture]
    public class HitErrorOffsetTest
    {
        private static JudgementResult resultAt(double startTime, double rawTime)
        {
            var charObject = new TypeBeatCharObject { StartTime = startTime };
            charObject.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty());

            return new JudgementResult(charObject, charObject.CreateJudgement())
            {
                Type = HitResult.Great,
                RawTime = rawTime,
            };
        }

        [Test]
        public void AJudgedOffsetReplacesTheDistanceFromTheObject()
        {
            // A press 400 ms after the cell's point target that the engine graded dead on (inside the
            // sung span): the tick belongs at 0, where the Great it scored is.
            var result = resultAt(1000, 1400);
            result.JudgedTimeOffset = 0;

            Assert.That(result.TimeOffset, Is.EqualTo(0));
            Assert.That(result.TimeAbsolute, Is.EqualTo(1400), "the real judgement time is untouched");
        }

        [Test]
        public void AJudgedOffsetIsClampedLikeTheRawOne()
        {
            var result = resultAt(1000, 1000);
            result.JudgedTimeOffset = 5000;

            Assert.That(result.TimeOffset, Is.EqualTo(result.HitObject.MaximumJudgementOffset));
        }

        [Test]
        public void ResettingAResultClearsItsJudgedOffset()
        {
            var result = resultAt(1000, 1400);
            result.JudgedTimeOffset = -250;

            result.Reset();

            Assert.That(result.JudgedTimeOffset, Is.Null);
            Assert.That(result.TimeOffset, Is.EqualTo(0));
        }

        [Test]
        public void OnlyThePressesThatMeasureTheOffsetSaySo()
        {
            // "beautiful day": three syllables and a word without any. The 't' is wrong at first.
            var line = new LyricLine
            {
                RawText = "beautiful day", StartTime = 1000, EndTime = 60000, SingEndTime = 5000,
                Units = new[]
                {
                    new TimedUnit { Text = "beautiful", StartTime = 1000, EndTime = 4000, SyllableBoundaries = new[] { 2000.0, 3000.0 }, SyllableSplits = new[] { 4, 6 } },
                    new TimedUnit { Text = "day", StartTime = 4000, EndTime = 5000 },
                },
            };
            var engine = new TypingEngine(new LyricBeatmap
            {
                Metadata = new LyricBeatmapMetadata { Artist = "Test", Title = "Song", FolderPath = @"X:\nowhere", AudioFileName = "a.mp3" },
                Lines = new[] { line },
                Granularity = TimingGranularity.Word,
            })
            {
                SyllableTiming = true, CharTimedStretch = true, FirstCharTiming = true, AuthoredSyllablesOnly = true, AlignSubdivisionTargets = true,
            };

            var measuring = new List<int>();
            engine.CharJudged += j =>
            {
                if (j.MeasuresOffset) measuring.Add(j.CellIndex);
            };

            engine.Update(1000);

            foreach (char key in "beaux\btiful day")
                Assert.That(key == '\b' ? engine.ProcessBackspace() : engine.ProcessKey(key, 1000), Is.True, $"'{key}'");

            Assert.That(measuring, Is.EqualTo(new[] { 0, 6, 10 }), "the 'b', the 'f' and the 'd', not the corrected 't' nor a letter further in");
        }

        [Test]
        public void HitWindowsFollowTheirSource()
        {
            var windows = new TypeBeatHitWindows();

            Assert.That(windows.WindowFor(HitResult.Great), Is.EqualTo(SyncWindows.Default.GreatLate), "the default ladder with no source");

            var doubled = SyncWindows.Default.Scaled(2);
            windows.WindowsSource = () => doubled;

            Assert.That(windows.WindowFor(HitResult.Great), Is.EqualTo(doubled.GreatLate));
            Assert.That(windows.WindowFor(HitResult.Ok), Is.EqualTo(doubled.OkLate));
            Assert.That(windows.WindowFor(HitResult.Meh), Is.EqualTo(doubled.MehLate));
            Assert.That(windows.WindowFor(HitResult.Miss), Is.EqualTo(doubled.MehLate));
        }
    }
}

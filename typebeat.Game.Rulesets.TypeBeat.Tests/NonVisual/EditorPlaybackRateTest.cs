// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Audio;
using osu.Framework.Bindables;
using osu.Framework.Timing;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.GameplayTest;
using typebeat.Game.Screens.Play;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class EditorPlaybackRateTest
    {
        [Test]
        public void EditorOwnsItsPlaybackTempoWhenTheControlsAreRecreated()
        {
            using var clock = new EditorClock();
            clock.PlaybackRate.Value = 0.5;
            Assert.That(clock.AudioAdjustments.AggregateTempo.Value, Is.EqualTo(0.5));
            clock.ResetSpeedAdjustments();
            Assert.That(clock.PlaybackRate.Value, Is.EqualTo(1));
            Assert.That(clock.AudioAdjustments.AggregateTempo.Value, Is.EqualTo(1));
            clock.PlaybackRate.Value = 0.75;
            Assert.That(clock.AudioAdjustments.AggregateTempo.Value, Is.EqualTo(0.75), "reset retains the owned playback adjustment");
        }

        [TestCase(0.25, 1, 4)]
        [TestCase(1, 1, 13)]
        [TestCase(0.5, 0.75, 5)]
        [TestCase(1, 1.5, 19)]
        public void EditorWpmUsesThePlaybackTempoAndRetainsOrdinaryRateMods(double editorRate, double modRate, int pressesInTheWindow)
        {
            using var clock = new GameplayClockContainer(new StopwatchClock(), applyOffsets: false, requireDecoupling: false);
            var editorAdjustment = new BindableDouble(editorRate);
            clock.AdjustmentsFromPlayback.AddAdjustment(AdjustableProperty.Tempo, editorAdjustment);
            if (modRate < 1)
                new TypeBeatModHalfTime().ApplyToTrack(clock.AdjustmentsFromMods);
            else if (modRate > 1)
                new TypeBeatModDoubleTime().ApplyToTrack(clock.AdjustmentsFromMods);

            Assert.That(clock.GetTrueGameplayRate(), Is.EqualTo(modRate).Within(1e-6));
            var playback = new EditorTestPlayback(editorRate);

            // The presses of the last five REAL seconds, so the count is the rate: 400 beatmap ms apart is
            // 1600 real ms at 0.25x and 267 at 1.5x. Applying the editor tempo twice would count fewer.
            Assert.That(rollingWpmAt(playback.GetRateForStatistics(clock)), Is.EqualTo(pressesInTheWindow * 2.4).Within(1e-8));
        }

        [TestCase(0.25, 1)]
        [TestCase(1, 1)]
        [TestCase(2, 1)]
        [TestCase(0.5, 0.75)]
        [TestCase(0.5, 1.5)]
        public void EditorPpUsesThePlaybackTempoForDifficultyAndShortMapPenalty(double editorRate, double modRate)
        {
            var playback = new EditorTestPlayback(editorRate);
            var source = Enumerable.Range(0, 8).Select(i => new LyricLine
            {
                RawText = "flame river cider amber",
                StartTime = i * 4000, EndTime = i * 4000 + 4000, SingEndTime = i * 4000 + 4000,
                Units = new[] { "flame", "river", "cider", "amber" }.Select((text, j) => new TimedUnit
                {
                    Text = text, StartTime = i * 4000 + j * 1000, EndTime = i * 4000 + (j + 1) * 1000,
                }).ToArray(),
            }).ToArray();
            var map = new TypeBeatBeatmap
            {
                HitObjects = source.Select(line => new TypeBeatHitObject { Line = line }).ToList(),
            };
            IReadOnlyList<Mod> mods = modRate < 1 ? new Mod[] { new TypeBeatModHalfTime() }
                : modRate > 1 ? new Mod[] { new TypeBeatModDoubleTime() } : System.Array.Empty<Mod>();
            double expectedRate = modRate * editorRate;
            var preview = PerformancePointsDisplay.DifficultyFor(map, mods, requireRankedMap: false, playbackRate: playback.StatisticsRate)!.Value;
            var expected = LyricDifficulty.ComputeDetail(source, expectedRate);
            Assert.That(preview.Stars, Is.EqualTo(expected.Stars).Within(1e-12));
            Assert.That(preview.DifficultCharacters, Is.EqualTo(expected.DifficultCharacters).Within(1e-12));
            double duration = PerformancePoints.PlayedDurationFor(source, mods) / playback.StatisticsRate;
            Assert.That(duration, Is.EqualTo(32 / expectedRate).Within(1e-12));
            var counts = new PerformancePoints.NoteCounts(160, 0, 0) { DifficultCharacters = preview.DifficultCharacters };
            var expectedCounts = counts with { DifficultCharacters = expected.DifficultCharacters };
            Assert.That(PerformancePoints.ForPlay(preview.Stars, counts, 1, 160, mods, duration),
                Is.EqualTo(PerformancePoints.ForPlay(expected.Stars, expectedCounts, 1, 160, mods, 32 / expectedRate)).Within(1e-12));

            // An editor preview must not alter the price of actual gameplay or finished scores.
            Assert.That(PerformancePointsDisplay.StarRatingFor(map, mods, requireRankedMap: false),
                Is.EqualTo(LyricDifficulty.Compute(source, modRate)).Within(1e-12));
        }

        [Test]
        public void EditorPreviewPricesUnrankedModsAndStillRejectsRankedCustomRates()
        {
            var map = new TypeBeatBeatmap();
            var customRate = new TypeBeatModDoubleTime();
            customRate.SpeedChange.Value = 1.25;
            Assert.That(PerformancePointsDisplay.DifficultyFor(map, new Mod[] { customRate }, requireRankedMap: false, playbackRate: 0.8), Is.Null);
            Assert.That(PerformancePointsDisplay.DifficultyFor(map, new Mod[] { new TypeBeatModAutoplay() }, requireRankedMap: false, playbackRate: 0.5), Is.Not.Null);
        }

        [Test]
        public void VerySlowPreviewBeyondTheRatingDurationLimitDoesNotCrashTheCounter()
        {
            var line = new LyricLine
            {
                RawText = "hello", StartTime = 0, EndTime = 120000, SingEndTime = 120000,
                Units = new[] { new TimedUnit { Text = "hello", StartTime = 0, EndTime = 120000 } },
            };
            var map = new TypeBeatBeatmap
            {
                HitObjects = new List<TypeBeatHitObject> { new TypeBeatHitObject { Line = line } },
            };
            Assert.That(PerformancePointsDisplay.DifficultyFor(map, null, requireRankedMap: false, playbackRate: 0.06), Is.Null);
            Assert.That(PerformancePointsDisplay.StarRatingFor(map, null, requireRankedMap: false), Is.Not.Null);
        }

        [Test]
        public void HalfTimeBeyondTheRatingDurationLimitDoesNotCrashTheCounter()
        {
            const double end = 1500 * 1000; // 25 minutes, and over 33 with the mod.
            var line = new LyricLine
            {
                RawText = "hello", StartTime = 0, EndTime = end, SingEndTime = end,
                Units = new[] { new TimedUnit { Text = "hello", StartTime = 0, EndTime = end } },
            };
            var map = new TypeBeatBeatmap
            {
                HitObjects = new List<TypeBeatHitObject> { new TypeBeatHitObject { Line = line } },
            };
            Assert.That(PerformancePointsDisplay.DifficultyFor(map, null, requireRankedMap: false), Is.Not.Null);
            Assert.That(PerformancePointsDisplay.DifficultyFor(map, new Mod[] { new TypeBeatModHalfTime() }, requireRankedMap: false), Is.Null);
        }

        /// <summary>The HUD's WPM after twenty presses 400 beatmap ms apart, played at <paramref name="rate"/>.</summary>
        private static double rollingWpmAt(double rate)
        {
            const string letters = "abcdefghijklmnopqrst";

            var engine = new TypingEngine(new LyricBeatmap
            {
                Metadata = new LyricBeatmapMetadata { Artist = "Test", Title = "Rate", FolderPath = "", AudioFileName = "" },
                Granularity = TimingGranularity.Line,
                Lines = new[]
                {
                    new LyricLine
                    {
                        RawText = letters, StartTime = 1000, EndTime = 20000, SingEndTime = 9000,
                        Units = new[] { new TimedUnit { Text = letters, StartTime = 1000, EndTime = 9000 } },
                    },
                },
            });

            engine.Update(0, rate);

            for (int i = 0; i < letters.Length; i++)
            {
                engine.Update(1000 + i * 400, rate);
                Assert.That(engine.ProcessKey(letters[i], 1000 + i * 400), Is.True);
            }

            return engine.LiveRollingWpm;
        }
    }
}

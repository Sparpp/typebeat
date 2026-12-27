// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Audio.Track;
using typebeat.Game.Audio;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class SongEnergyTest
    {
        /// <summary>
        /// A minute with a drum every half a second, that is quiet in the first half and loud with harder drums in the second.
        /// </summary>
        private static Waveform.Point drums(int time)
        {
            bool loud = time >= 30000;
            bool hit = time % 500 < 60;

            return sound(loud ? 1 : 0.1f, hit ? loud ? 4 : 0.6f : 0);
        }

        [Test]
        public void TestHitsAreInTheIntensePart()
        {
            var energy = energyOf(drums);

            Assert.That(energy.Hits, Is.Not.Empty);
            Assert.That(energy.Hits.Select(h => h.Time), Is.All.GreaterThanOrEqualTo(29900));
            Assert.That(energy.Hits.Select(h => h.Time % 500), Is.All.LessThanOrEqualTo(60));
            Assert.That(energy.IntensityAt(45000), Is.GreaterThan(energy.IntensityAt(15000)));
        }

        [Test]
        public void TestLoudnessOfTheFileDoesNotMatter()
        {
            var energy = energyOf(drums);
            var quieter = energyOf(time => scaled(drums(time), 0.05f));

            Assert.That(quieter.Hits.Select(h => h.Time), Is.EqualTo(energy.Hits.Select(h => h.Time)));
            Assert.That(quieter.IntensityAt(45000), Is.EqualTo(energy.IntensityAt(45000)).Within(0.01));
        }

        [Test]
        public void TestCalmSongHasNone()
        {
            // Notes of a piano: mostly in the middle, with neither bass nor treble to them.
            var energy = energyOf(time => new Waveform.Point { MidIntensity = 1 + (time % 1000 < 60 ? 3 : 0), HighIntensity = 0.05f });

            Assert.That(energy.Hits, Is.Empty);
            Assert.That(Enumerable.Range(0, 60).Select(i => energy.IntensityAt(i * 1000)), Is.All.Zero);
        }

        [Test]
        public void TestSilenceAndNoSongAtAll()
        {
            Assert.That(energyOf(_ => default).Hits, Is.Empty);
            Assert.That(new SongEnergy(Array.Empty<Waveform.Point>(), 0).Hits, Is.Empty);
        }

        private static SongEnergy energyOf(Func<int, Waveform.Point> soundAt) => new SongEnergy(Enumerable.Range(0, 60000).Select(soundAt).ToArray(), 60000);

        private static Waveform.Point sound(float level, float drum) => new Waveform.Point
        {
            LowIntensity = level / 2 + drum,
            MidIntensity = level + drum,
            HighIntensity = level / 2 + drum,
        };

        private static Waveform.Point scaled(Waveform.Point point, float by) => new Waveform.Point
        {
            LowIntensity = point.LowIntensity * by,
            MidIntensity = point.MidIntensity * by,
            HighIntensity = point.HighIntensity * by,
        };
    }
}

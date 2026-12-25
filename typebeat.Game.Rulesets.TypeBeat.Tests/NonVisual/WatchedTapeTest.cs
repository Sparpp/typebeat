// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Replays;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Scoring;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// A stored Conductor run as it is watched: the song has to pass the keys at the pace they were typed at, wherever the
    /// watcher has seeked to. Everything here is simulated frame by frame, so nothing depends on the machine.
    /// </summary>
    [TestFixture]
    public class WatchedTapeTest
    {
        private const double anchor = -2000;

        /// <summary>
        /// A player who stops for a few seconds in the middle of a line leaves the tape at rest. The watched song has to
        /// come to rest at the same place: short of it, it takes seconds more to reach the next key, and past it that key
        /// is typed while the player still waited. The song only follows a new speed after a delay, as real audio does.
        /// </summary>
        [Test]
        public void TestStopsLastAsLongAsTheyDid([Values] bool adjustPitch, [Values(4, 1000.0 / 60, 40)] double frameMs, [Values(0, 20)] double audioDelayMs)
        {
            var watch = new Watch(map(new string('a', 60), "bc"), typing(60, 180, (15, 1500), (30, 4000), (45, 2500)), adjustPitch) { AudioDelayMs = audioDelayMs };

            for (int i = 0; i < watch.Keys.Count; i++)
            {
                double at = watch.RunUntil(watch.Keys[i].Time, frameMs);
                Assert.That(at, Is.EqualTo(watch.Stamps[i]).Within(400), $"key {i}");
            }
        }

        [Test]
        public void TestSeekingGoesOnAtTheSpeedOfThatPlace()
        {
            var watch = new Watch(map("abc", "def"), new[] { (4000.0, 'a'), (4500, 'b'), (5000, 'c'), (62000, 'd'), (62500, 'e'), (63000, 'f') });

            watch.RunFor(10000);

            foreach (double target in new[] { 30000.0, 25000, 27000, 24500, 45000 })
            {
                watch.SeekTo(target);
                double from = watch.Song;
                Assert.That(from, Is.EqualTo(target).Within(50));
                watch.RunFor(1000);
                Assert.That(watch.Song - from, Is.EqualTo(1000).Within(50), $"after going to {target}");
            }

            // Past the last key the song plays out.
            watch.SeekTo(70000);
            watch.RunFor(1000);
            Assert.That(watch.Song, Is.EqualTo(71000).Within(50));

            // And from there back into what was typed.
            watch.SeekTo(30000);
            watch.RunFor(1000);
            Assert.That(watch.Song, Is.EqualTo(31000).Within(50));
        }

        [Test]
        public void TestPausingHoldsTheTape()
        {
            var watch = new Watch(map("abc", "def"), new[] { (4000.0, 'a'), (4500, 'b'), (5000, 'c'), (62000, 'd'), (62500, 'e'), (63000, 'f') });

            watch.RunFor(10000);
            double song = watch.Song;
            watch.PauseFor(15000);
            watch.RunFor(1000);
            Assert.That(watch.Song - song, Is.EqualTo(1000).Within(50));
        }

        /// <summary>Every position leads back to the moment it was reached, also in the middle of a stop.</summary>
        [Test]
        public void TestRecordedTapeIsReadBothWays()
        {
            var watch = new Watch(map(new string('a', 60), "bc"), typing(60, 180, (15, 1500), (30, 4000)));
            var tape = watch.Replay.Tape;

            Assert.That(tape.LengthMs, Is.EqualTo(watch.Stamps.Last()));

            for (double wall = -500; wall < tape.LengthMs; wall += 7.3)
                Assert.That(tape.WallAt(tape.At(wall).PositionMs), Is.EqualTo(wall).Within(0.01));

            for (int i = 0; i < watch.Keys.Count; i++)
                Assert.That(tape.At(watch.Stamps[i]).PositionMs, Is.EqualTo(watch.Keys[i].Time).Within(0.7), $"key {i}");
        }

        /// <summary>Keys every <paramref name="gap"/> ms from the first line's cue on, with a longer stop before some of them.</summary>
        private static (double, char)[] typing(int count, double gap, params (int key, double length)[] stops)
        {
            var keys = new (double, char)[count];
            double at = 3000;

            for (int i = 0; i < count; i++)
            {
                at += gap + stops.Where(s => s.key == i).Sum(s => s.length);
                keys[i] = (at, 'a');
            }

            return keys;
        }

        /// <summary>One line sung at 180 ms a letter from 2 s on, and one after a minute.</summary>
        private static TypeBeatBeatmap map(string first, string second)
        {
            var result = new TypeBeatBeatmap();
            double sung = first.Length * 180;

            result.HitObjects.Add(line(first, 0, 0, 2000 + sung + 2000, 2000, 2000 + sung));
            result.HitObjects.Add(line(second, 1, 2000 + sung + 2000, 80000, 60000, 62000));

            foreach (var hitObject in result.HitObjects)
                hitObject.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty(), CancellationToken.None);

            return result;
        }

        private static TypeBeatHitObject line(string text, int index, double start, double end, double sungFrom, double sungTo) => new TypeBeatHitObject
        {
            StartTime = start, LineIndex = index, Granularity = TimingGranularity.Word,
            Line = new LyricLine
            {
                RawText = text, StartTime = start, EndTime = end, SingEndTime = sungTo,
                Units = new[] { new TimedUnit { Text = text, StartTime = sungFrom, EndTime = sungTo } },
            },
        };

        /// <summary>A run being watched: a song driven at the commanded rate, with the watched engine beside it.</summary>
        private class Watch
        {
            public readonly PuppeteerReplayTransform.LiveDerivation Replay;

            /// <summary>The run's keys at the times they play at, and when each was typed, both without the header.</summary>
            public readonly List<TypeBeatReplayFrame> Keys;

            public readonly double[] Stamps;

            public double Song = anchor;

            /// <summary>How long a commanded speed takes to be heard.</summary>
            public double AudioDelayMs;

            private readonly WatchedTape tape;
            private readonly TypingEngine engine;
            private readonly ReplayFeedCursor feed = new ReplayFeedCursor();

            private double wall;
            private double rate = 1;
            private double heardRate = 1;
            private readonly Queue<(double at, double rate)> commands = new Queue<(double, double)>();

            public Watch(TypeBeatBeatmap map, (double at, char character)[] keys, bool adjustPitch = false)
            {
                var mods = new Mod[] { new TypeBeatModPuppeteer { AdjustPitch = { Value = adjustPitch } } };

                var stored = new Replay();
                stored.Frames.Add(TypeBeatReplayFrame.CreateConfigFrame(anchor, true, true, true, true, true, true, flexibleLines: true, boundedRush: true, firstCharTiming: true, wallClockFrames: true));
                stored.Frames.AddRange(keys.Select(k => new TypeBeatReplayFrame(anchor + k.at, k.character)));

                Replay = PuppeteerReplayTransform.DerivedLive(map, mods, stored);
                while (!Replay.Replay.HasReceivedAllFrames)
                    Replay.Pump();

                Keys = Replay.Replay.Frames.Cast<TypeBeatReplayFrame>().Skip(1).ToList();
                Stamps = keys.Select(k => k.at).ToArray();
                tape = new WatchedTape(Replay, TypeBeatModPuppeteer.TuningFor(mods));
                engine = TypeBeatReplayScorer.CreateEngine(map, map.HitObjects.OfType<TypeBeatHitObject>().ToList(), mods, RateWindowRule.ScaledByRate);
            }

            /// <summary>Watch until the song is at <paramref name="time"/> and say how long into the run that was.</summary>
            public double RunUntil(double time, double frameMs = 1000.0 / 60)
            {
                while (Song < time && wall < 200000)
                    frame(frameMs);

                return wall;
            }

            public void RunFor(double wallMs)
            {
                for (double end = wall + wallMs; wall < end;)
                    frame(10);
            }

            /// <summary>A paused replay goes on being updated.</summary>
            public void PauseFor(double wallMs)
            {
                for (double ms = 0; ms < wallMs; ms += 10)
                    update(10, false, running: false);
            }

            /// <summary>The song moves to another time as frame stability walks it there: in small steps that take next to no time.</summary>
            public void SeekTo(double time)
            {
                while (Song != time)
                {
                    Song = time > Song ? Math.Min(time, Song + 1000.0 / 60) : Math.Max(time, Song - 1000.0 / 60);
                    update(0.1, Song != time);
                }
            }

            private void frame(double ms)
            {
                commands.Enqueue((wall + AudioDelayMs, rate));

                double end = wall + ms;

                while (commands.TryPeek(out var command) && command.at < end)
                {
                    Song += heardRate * (command.at - wall);
                    wall = command.at;
                    heardRate = commands.Dequeue().rate;
                }

                Song += heardRate * (end - wall);
                wall = end;
                update(ms, false);
            }

            private void update(double ms, bool catchingUp, bool running = true)
            {
                rate = TypeBeatModPuppeteer.CommandedFrequency(tape.Advance(Song, ms, running, catchingUp, engine), Song);

                if (feed.Advance(engine, Replay.Replay.Frames, Song, 1, clockSettled: !catchingUp))
                    engine.Update(Song);
            }
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Replays;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Scoring.Legacy;
using typebeat.Game.Tests.Beatmaps;
using osuTK.Input;
using Assert = NUnit.Framework.Legacy.ClassicAssert;
using CollectionAssert = NUnit.Framework.Legacy.CollectionAssert;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The KEY frames (<see cref="TypeBeatReplayFrame.KEY_DOWN"/> 0x05 and
    /// <see cref="TypeBeatReplayFrame.KEY_UP"/> 0x06) that put the keyboard itself into a replay: their
    /// legacy mapping, the run-local key numbering and time ordering of <see cref="ReplayKeyFrames"/>,
    /// and the property everything else rests on, that a replay carrying them re-derives exactly as
    /// the same replay without them. The recorder writing them for real key presses is
    /// <c>TestSceneTypeBeatReplayRecording</c>'s.
    /// </summary>
    [TestFixture]
    public class ReplayKeyFramesTest
    {
        /// <summary>Cell i of <see cref="line_chars"/> is targeted at 1000 + 100 * i.</summary>
        private const string line_chars = "abcdefghij";

        [TestCase(true, 5)]
        [TestCase(false, 6)]
        public void KeyFrameLegacyMappingRoundTrips(bool down, int mouseX)
        {
            var frame = TypeBeatReplayFrame.CreateKeyFrame(1234, down, 7);

            var legacy = frame.ToLegacy(new Beatmap());

            Assert.AreEqual(mouseX, legacy.MouseX);
            Assert.AreEqual(7, legacy.MouseY, "MouseY is the key number");
            Assert.AreEqual(ReplayButtonState.None, legacy.ButtonState);
            Assert.AreEqual(1234, legacy.Time);

            var decoded = new TypeBeatReplayFrame();
            decoded.FromLegacy(legacy, new Beatmap());

            Assert.AreEqual(down, decoded.IsKeyDown);
            Assert.AreEqual(!down, decoded.IsKeyUp);
            Assert.AreEqual(7, decoded.KeyNumber);
            Assert.AreEqual(0, ReplayEraBits.Encode(decoded, EraWord.Config), "the key number is not read as a flags word");
            Assert.AreEqual(0, ReplayEraBits.Encode(decoded, EraWord.ConfigExtended));
        }

        [Test]
        public void OtherFramesCarryNoKeyNumber()
        {
            Assert.AreEqual(0, new TypeBeatReplayFrame(1000, 'a').ToLegacy(new Beatmap()).MouseY);
            Assert.AreEqual(0, new TypeBeatReplayFrame(1000, TypeBeatReplayFrame.RELEASE).ToLegacy(new Beatmap()).MouseY);
        }

        /// <summary>The whole stream through the real <see cref="LegacyScoreEncoder"/> and <see cref="LegacyScoreDecoder"/>.</summary>
        [Test]
        public void KeyFramesSurviveTheOsrFormatInOrder()
        {
            var map = beatmap();
            var replay = replayOf(withKeyFrames: true);

            var decoded = encodeAndDecode(map, replay).Replay.Frames.Cast<TypeBeatReplayFrame>().ToList();
            var original = replay.Frames.Cast<TypeBeatReplayFrame>().ToList();

            Assert.AreEqual(original.Count, decoded.Count, "every frame survives");

            for (int i = 0; i < original.Count; i++)
            {
                Assert.AreEqual(original[i].Character, decoded[i].Character, $"frame {i}");
                Assert.AreEqual(original[i].Time, decoded[i].Time, $"frame {i}");
                Assert.AreEqual(original[i].KeyNumber, decoded[i].KeyNumber, $"frame {i}");
            }

            Assert.IsTrue(decoded[0].IsConfig && decoded[0].AllowWrongInput);
            Assert.IsTrue(decoded[1].IsConfigExtended);
        }

        [Test]
        public void KeysAreNumberedInOrderOfFirstPressForTheRun()
        {
            var keys = new ReplayKeyFrames();

            Assert.AreEqual(1, keys.NumberOf(Key.Z));
            Assert.AreEqual(2, keys.NumberOf(Key.A));
            Assert.AreEqual(1, keys.NumberOf(Key.Z), "the same key keeps its number");
            Assert.AreEqual(0, keys.NumberOf(Key.Unknown), "an unknown key is 0");
            Assert.AreEqual(3, keys.NumberOf(Key.LShift), "and takes no number from the run");
            Assert.AreEqual(2, keys.NumberOf(Key.A));

            Assert.AreEqual(1, new ReplayKeyFrames().NumberOf(Key.A), "a new run numbers from 1 again");
        }

        [Test]
        public void KeyFramesComeOutInEventOrderWithTheirNumbers()
        {
            var keys = new ReplayKeyFrames();

            keys.Down(Key.LShift, 100, null);
            keys.Down(Key.A, 110, null);
            keys.Up(Key.A, 150, null);
            keys.Up(Key.LShift, 160, null);
            keys.Down(Key.A, 200, null);

            var taken = keys.TakeAll();

            Assert.AreEqual(new[] { true, true, false, false, true }, taken.Select(f => f.Down).ToArray());
            Assert.AreEqual(new[] { 1, 2, 2, 1, 2 }, taken.Select(f => f.KeyNumber).ToArray());
            Assert.AreEqual(new double[] { 100, 110, 150, 160, 200 }, taken.Select(f => f.Time).ToArray());
            Assert.AreEqual(new long[] { 1, 2, 3, 4, 5 }, taken.Select(f => f.Order).ToArray());
            Assert.AreEqual(5, keys.LastOrder);
            Assert.AreEqual(0, keys.PendingCount);
        }

        [Test]
        public void AKeyThatNeverWentDownInTheRunWritesNoUpFrame()
        {
            var keys = new ReplayKeyFrames();

            keys.Up(Key.Q, 100, null);
            Assert.AreEqual(0, keys.PendingCount);
            Assert.AreEqual(0, keys.LastOrder, "and takes no place in the order");

            keys.Down(Key.Q, 200, null);
            keys.Up(Key.Q, 250, null);
            keys.Up(Key.Q, 300, null);

            Assert.AreEqual(new[] { true, false }, keys.TakeAll().Select(f => f.Down).ToArray(), "one up for one down");
        }

        /// <summary>
        /// The hold-back: a press still waiting for its text commit will be written at its own (earlier)
        /// time, right after its own key's down frame, so key frames that belong after it wait for it, in
        /// order, on whichever axis the run is stamped on.
        /// </summary>
        [Test]
        public void KeyFramesThatBelongAfterAWaitingPressWaitInOrder()
        {
            var keys = new ReplayKeyFrames();

            keys.Down(Key.A, 100, 5100);
            long pressA = keys.LastOrder;
            keys.Up(Key.A, 100, 5100);
            keys.Down(Key.B, 110, 5110);
            keys.Up(Key.B, 120, 5120);

            Assert.AreEqual(new long[] { 1 }, keys.TakeBefore(100, pressA, false).Select(f => f.Order).ToArray(),
                "A's own down comes before its character, and its up, at the same time, after it");
            Assert.AreEqual(0, keys.TakeBefore(100, pressA, false).Count);
            Assert.AreEqual(3, keys.PendingCount);

            Assert.AreEqual(new long[] { 2 }, keys.TakeBefore(105, pressA, false).Select(f => f.Order).ToArray(), "an earlier stamp comes first whatever its place");

            Assert.AreEqual(0, keys.TakeBefore(120, keys.LastOrder, true).Count, "on the wall axis the wall stamps are compared");
            Assert.AreEqual(new double[] { 5110 }, keys.TakeBefore(5110, keys.LastOrder, true).Select(f => f.WallStamp!.Value).ToArray());
            Assert.AreEqual(new double[] { 120 }, keys.TakeAll().Select(f => f.Time).ToArray());
        }

        /// <summary>
        /// The property the frames exist under: interleaving key frames into a replay (a down ahead of
        /// every keystroke, an up after it, a held modifier, a key nobody typed with, and an up frame
        /// long after the run's last keystroke) changes NOTHING the replay re-derives to, through the
        /// headless scorer and through the engine feed alike.
        /// </summary>
        [Test]
        public void AReplayWithKeyFramesReDerivesExactlyAsWithout()
        {
            var map = beatmap();

            var plain = replayOf(withKeyFrames: false);
            var withKeys = replayOf(withKeyFrames: true);

            Assert.Greater(withKeys.Frames.Count, plain.Frames.Count + 20, "non-vacuity: the replay really carries key frames");

            var expected = TypeBeatReplayScorer.Score(map, Array.Empty<Mod>(), plain, TypoRule.Deferred, ComboRestoreRule.OnFix);
            var actual = TypeBeatReplayScorer.Score(map, Array.Empty<Mod>(), withKeys, TypoRule.Deferred, ComboRestoreRule.OnFix);

            Assert.AreEqual(expected.MaxCombo, actual.MaxCombo);
            Assert.AreEqual(expected.TotalScore, actual.TotalScore);
            Assert.AreEqual(expected.TotalScoreWithoutMods, actual.TotalScoreWithoutMods);
            Assert.AreEqual(expected.Accuracy, actual.Accuracy);
            Assert.AreEqual(expected.Completion, actual.Completion);
            Assert.AreEqual(expected.Rank, actual.Rank);
            CollectionAssert.AreEquivalent(expected.Statistics, actual.Statistics);
            CollectionAssert.AreEquivalent(expected.MaximumStatistics, actual.MaximumStatistics);
            Assert.AreEqual(0, actual.UnconsumedFrames);

            // Non-vacuity on the run itself: the typo really cost something.
            Assert.AreEqual(1, expected.Mistypes);

            // The engine feed the watch path rebuilds with, to a time past the run, frame for frame.
            var fedPlain = new TypingEngine(lyricMap());
            var fedWithKeys = new TypingEngine(lyricMap());

            ReplayEngineFeed.RebuildTo(fedPlain, plain.Frames, 5000);
            ReplayEngineFeed.RebuildTo(fedWithKeys, withKeys.Frames, 5000);

            Assert.AreEqual(fedPlain.MaxCombo, fedWithKeys.MaxCombo);
            Assert.AreEqual(fedPlain.Mistypes, fedWithKeys.Mistypes);
            Assert.AreEqual(fedPlain.LiveAccuracy, fedWithKeys.LiveAccuracy);
            Assert.AreEqual(fedPlain.LiveRollingWpm, fedWithKeys.LiveRollingWpm);
            CollectionAssert.AreEquivalent(fedPlain.BuildResults().Counts, fedWithKeys.BuildResults().Counts);

            for (int i = 0; i < line_chars.Length; i++)
            {
                var p = fedPlain.Lines[0].Cells[i];
                var k = fedWithKeys.Lines[0].Cells[i];

                Assert.AreEqual(p.State, k.State, $"cell {i}");
                Assert.AreEqual(p.TypedChar, k.TypedChar, $"cell {i}");
                Assert.AreEqual(p.JudgedDelta, k.JudgedDelta, $"cell {i}");
            }
        }

        /// <summary>
        /// One run: the header, every cell of the line typed near its target with one typo fixed by a
        /// backspace, and (with <paramref name="withKeyFrames"/>) the key frames a keyboard would have
        /// made around those keystrokes.
        /// </summary>
        private static Replay replayOf(bool withKeyFrames)
        {
            var keys = new ReplayKeyFrames();
            var frames = new List<TypeBeatReplayFrame>
            {
                TypeBeatReplayFrame.CreateConfigFrame(900, allowWrongInput: true, syllableTiming: true, flexibleLines: true, boundedRush: true),
                TypeBeatReplayFrame.CreateExtendedConfigFrame(900, inputEra2: true, earlyFinish: true, keyTimeJudgement: true),
            };

            void key(bool down, Key k, double time)
            {
                if (!withKeyFrames)
                    return;

                if (down)
                    keys.Down(k, time, null);
                else
                    keys.Up(k, time, null);

                frames.AddRange(keys.TakeAll().Select(f => TypeBeatReplayFrame.CreateKeyFrame(f.Time, f.Down, f.KeyNumber)));
            }

            void press(Key k, char c, double time)
            {
                key(true, k, time);
                frames.Add(new TypeBeatReplayFrame(time, c));
                key(false, k, time + 15);
            }

            // A key nobody typed with, before the line, and a modifier held across the first press.
            key(true, Key.Escape, 920);
            key(false, Key.Escape, 960);
            key(true, Key.LShift, 990);

            for (int i = 0; i < line_chars.Length; i++)
            {
                double time = 1000 + (100 * i) + (i % 3 == 0 ? 30 : -20);

                if (i == 1)
                    key(false, Key.LShift, time - 5);

                if (i == 4)
                {
                    press(Key.Q, 'q', time);

                    key(true, Key.BackSpace, time + 20);
                    frames.Add(new TypeBeatReplayFrame(time + 20, TypeBeatReplayFrame.BACKSPACE));
                    key(false, Key.BackSpace, time + 25);

                    time += 30;
                }

                press(Key.A + (line_chars[i] - 'a'), line_chars[i], time);
            }

            // Held long past the last keystroke, and let go there.
            key(true, Key.Space, 2100);
            key(false, Key.Space, 4000);

            // A recorded stream is in time order (the .osr decoder drops a frame that goes back in time).
            Assert.IsTrue(frames.Zip(frames.Skip(1)).All(pair => pair.First.Time <= pair.Second.Time), "the scripted stream is in time order");

            var replay = new Replay();
            replay.Frames.AddRange(frames);
            return replay;
        }

        private static LyricLine lyricLine() => new LyricLine
        {
            RawText = line_chars,
            StartTime = 1000,
            EndTime = 3000,
            SingEndTime = 2000,
            Units = new[] { new TimedUnit { Text = line_chars, StartTime = 1000, EndTime = 2000 } },
        };

        private static LyricBeatmap lyricMap() => new LyricBeatmap
        {
            Metadata = new LyricBeatmapMetadata { Artist = "Test", Title = "Song", FolderPath = @"X:\nowhere", AudioFileName = "a.mp3" },
            Lines = new[] { lyricLine() },
            Granularity = TimingGranularity.Line,
        };

        private static TypeBeatBeatmap beatmap()
        {
            var map = new TypeBeatBeatmap();
            map.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            map.HitObjects.Add(new TypeBeatHitObject { StartTime = 1000, LineIndex = 0, Line = lyricLine(), Granularity = TimingGranularity.Line });

            foreach (var hitObject in map.HitObjects)
                hitObject.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty(), CancellationToken.None);

            return map;
        }

        private static Score encodeAndDecode(TypeBeatBeatmap map, Replay replay)
        {
            var working = new TestWorkingBeatmap(map);

            var score = new Score
            {
                ScoreInfo = new ScoreInfo
                {
                    Ruleset = map.BeatmapInfo.Ruleset,
                    BeatmapInfo = map.BeatmapInfo,
                    User = new APIUser { Username = "Player" },
                    Date = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero),
                },
                Replay = replay,
            };

            using (var stream = new MemoryStream())
            {
                new LegacyScoreEncoder(score, map).Encode(stream, leaveOpen: true);
                stream.Position = 0;
                return new SingleBeatmapDecoder(working).Parse(stream);
            }
        }

        private sealed class SingleBeatmapDecoder(WorkingBeatmap beatmap) : LegacyScoreDecoder
        {
            protected override Ruleset GetRuleset(int rulesetId) => new TypeBeatRuleset();

            protected override WorkingBeatmap GetBeatmap(string md5Hash) => beatmap;
        }
    }
}

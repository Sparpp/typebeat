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
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Scoring.Legacy;
using typebeat.Game.Screens.Play.Danmu;
using typebeat.Game.Tests.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The danmu box in a replay (its five frame kinds, what an edit of its text records and what playing the frames makes of
    /// the box), what a danmu may hold, and which lane a danmu takes.
    /// </summary>
    [TestFixture]
    public class DanmuTest
    {
        /// <summary>Each expected frame is "+x" for x added, or "cut n" for a cut to n units.</summary>
        [TestCase("", "ab", "+a +b", TestName = "typing from empty adds each unit")]
        [TestCase("abc", "ab", "cut2", TestName = "a backspace cuts")]
        [TestCase("abc", "abd", "cut2 +d", TestName = "an edit in the middle cuts to the common part and adds")]
        [TestCase("abc", "", "cut0", TestName = "clearing cuts to nothing")]
        [TestCase("ab", "ab", "", TestName = "no change records nothing")]
        public void AnEditIsACutThenAddedUnits(string from, string to, string expected)
        {
            string written = string.Join(' ', DanmuTape.EditFrames(from, to).Select(f => f.Kind == DanmuFrameKind.Cut ? $"cut{f.Value}" : $"+{(char)f.Value}"));
            Assert.That(written, Is.EqualTo(expected));
        }

        [Test]
        public void PlayingTheFramesOfEditsRebuildsTheText()
        {
            string[] states = { "h", "he", "hel", "help", "hel", "hello", "héllo", "", "你好", "你好 world" };
            var tape = new DanmuTape();
            string last = string.Empty;

            tape.Apply(DanmuFrameKind.Open, 0, 100);

            foreach (string state in states)
            {
                foreach (var (kind, value) in DanmuTape.EditFrames(last, state))
                    tape.Apply(kind, value, 200);

                Assert.That(tape.Text, Is.EqualTo(state));
                last = state;
            }

            Assert.That(tape.Apply(DanmuFrameKind.Send, 0, 300), Is.EqualTo("你好 world"));
            Assert.That(tape.IsOpen, Is.False);
            Assert.That(tape.Text, Is.Empty);
        }

        [Test]
        public void ACancelSendsNothingAndTypingIntoAShutBoxDoesNothing()
        {
            var tape = new DanmuTape();

            tape.Apply(DanmuFrameKind.Char, 'a', 0);
            Assert.That(tape.Text, Is.Empty);

            tape.Apply(DanmuFrameKind.Open, 0, 10);
            tape.Apply(DanmuFrameKind.Char, 'a', 20);
            Assert.That(tape.Apply(DanmuFrameKind.Cancel, 0, 30), Is.Null);
            Assert.That(tape.IsOpen, Is.False);

            tape.Apply(DanmuFrameKind.Open, 0, 40);
            Assert.That(tape.Text, Is.Empty, "a box opens empty");
            Assert.That(tape.Apply(DanmuFrameKind.Send, 0, 50), Is.Null, "an empty box sends nothing");
        }

        [Test]
        public void TheFramesAreNoInputToThePlay()
        {
            foreach (var kind in Enum.GetValues<DanmuFrameKind>())
            {
                var frame = TypeBeatReplayFrame.CreateDanmuFrame(1000, kind, 'x');

                Assert.That(frame.IsStep, Is.False, kind.ToString());
                Assert.That(frame.IsDanmu, Is.True, kind.ToString());
                Assert.That(((IDanmuReplayFrame)frame).DanmuKind, Is.EqualTo(kind));
            }

            Assert.That(new TypeBeatReplayFrame(1000, 'a').IsDanmu, Is.False);
            Assert.That(((IDanmuReplayFrame)new TypeBeatReplayFrame(1000, 'a')).DanmuKind, Is.Null);
        }

        /// <summary>The engine makes exactly the calls with the box's frames in the stream that it makes without them.</summary>
        [Test]
        public void TheEngineIgnoresThem()
        {
            var with = replayOf(withDanmu: true).Frames.Cast<TypeBeatReplayFrame>().ToList();
            var without = replayOf(withDanmu: false).Frames.Cast<TypeBeatReplayFrame>().ToList();

            var engineWith = engine();
            var engineWithout = engine();

            foreach (var frame in with)
                ReplayEngineFeed.Apply(engineWith, frame);

            foreach (var frame in without)
                ReplayEngineFeed.Apply(engineWithout, frame);

            Assert.That(engineWith.CaretIndex, Is.EqualTo(engineWithout.CaretIndex));
            Assert.That(engineWith.Lines[0].Cells.Select(c => c.State), Is.EqualTo(engineWithout.Lines[0].Cells.Select(c => c.State)));
            Assert.That(engineWith.Mistypes, Is.EqualTo(engineWithout.Mistypes));
        }

        [TestCase(DanmuFrameKind.Open, 0)]
        [TestCase(DanmuFrameKind.Char, 'a')]
        [TestCase(DanmuFrameKind.Char, 0xFFFF)]
        [TestCase(DanmuFrameKind.Char, 0x4F60)]
        [TestCase(DanmuFrameKind.Cut, 29)]
        [TestCase(DanmuFrameKind.Send, 0)]
        [TestCase(DanmuFrameKind.Cancel, 0)]
        public void EachKindRoundTripsThroughTheLegacyFrame(DanmuFrameKind kind, int value)
        {
            var frame = TypeBeatReplayFrame.CreateDanmuFrame(1234, kind, value);
            var legacy = frame.ToLegacy(new Beatmap());

            Assert.That(legacy.MouseX, Is.EqualTo((int)kind));
            Assert.That(legacy.MouseY, Is.EqualTo(value));

            var decoded = new TypeBeatReplayFrame();
            decoded.FromLegacy(legacy, new Beatmap());

            Assert.That(decoded.Character, Is.EqualTo((char)kind));
            Assert.That(decoded.DanmuValue, Is.EqualTo(value));
            Assert.That(decoded.IsStep, Is.False);
        }

        /// <summary>
        /// A box opened late in a long song: the .osr decoder refuses a whole replay with a value past 131072 in it, so nothing
        /// the box writes may carry the song's time.
        /// </summary>
        [Test]
        public void ABoxOpenedLateInALongSongSurvivesTheOsrFormat()
        {
            var map = beatmap();
            var replay = replayOf(withDanmu: true, danmuAt: 200_000);

            var original = replay.Frames.Cast<TypeBeatReplayFrame>().ToList();
            var decoded = encodeAndDecode(map, replay).Replay.Frames.Cast<TypeBeatReplayFrame>().ToList();

            Assert.That(decoded.Count, Is.EqualTo(original.Count), "every frame survives");

            for (int i = 0; i < original.Count; i++)
            {
                Assert.That(decoded[i].Character, Is.EqualTo(original[i].Character), $"frame {i}");
                Assert.That(decoded[i].Time, Is.EqualTo(original[i].Time), $"frame {i}");
                Assert.That(decoded[i].DanmuValue, Is.EqualTo(original[i].DanmuValue), $"frame {i}");
            }

            var tape = new DanmuTape();
            string? sent = null;

            foreach (var frame in decoded.Where(f => f.IsDanmu))
                sent ??= tape.Apply((DanmuFrameKind)frame.Character, frame.DanmuValue, frame.Time);

            Assert.That(sent, Is.EqualTo("hi 你好"));
        }

        [TestCase('a', true)]
        [TestCase(' ', true)]
        [TestCase('é', true)]
        [TestCase('ж', true)]
        [TestCase('你', true)]
        [TestCase('가', true)]
        [TestCase('ก', true)]
        [TestCase('ア', true)]
        [TestCase('\u05D0', false, TestName = "Hebrew is refused")]
        [TestCase('\u0627', false, TestName = "Arabic is refused")]
        [TestCase('\uD83D', false, TestName = "half of an emoji is refused")]
        [TestCase('\n', false, TestName = "a line break is refused")]
        [TestCase('\u200B', false, TestName = "a format character is refused")]
        public void OnlyWhatTheGameDrawsMayBeTyped(char c, bool allowed) => Assert.That(DanmuText.IsDrawable(c), Is.EqualTo(allowed));

        [Test]
        public void TheRangesAscendWithoutOverlapping()
        {
            for (int i = 0; i < DanmuText.DRAWABLE.Length; i++)
            {
                Assert.That(DanmuText.DRAWABLE[i].First, Is.LessThanOrEqualTo(DanmuText.DRAWABLE[i].Last));

                if (i > 0)
                    Assert.That(DanmuText.DRAWABLE[i].First, Is.GreaterThan(DanmuText.DRAWABLE[i - 1].Last + 1));
            }

            Assert.That(DanmuText.DRAWABLE[^1].Last, Is.LessThanOrEqualTo(0xFFFF), "nothing outside the Basic Multilingual Plane");
        }

        [Test]
        public void TheTextIsFoldedAndCountedAsTheServerDoes()
        {
            Assert.That(DanmuText.Fold("  a\tb  "), Is.EqualTo("a b"));
            Assert.That(DanmuText.IsValid("   "), Is.False, "blank");
            Assert.That(DanmuText.IsValid(new string('a', DanmuText.MAX_LENGTH)), Is.True);
            Assert.That(DanmuText.IsValid(new string('a', DanmuText.MAX_LENGTH + 1)), Is.False);
            Assert.That(DanmuText.IsValid(new string('你', DanmuText.MAX_LENGTH)), Is.True, "code points, not bytes");
            Assert.That(DanmuText.IsValid("a\u05D0"), Is.False);
        }

        [Test]
        public void LanesFitTheBand()
        {
            Assert.That(DanmuLanes.Count(125, 125 + DanmuLanes.LANE_HEIGHT * 4 - 1), Is.EqualTo(3));
            Assert.That(DanmuLanes.Count(125, 125 + DanmuLanes.LANE_HEIGHT * 4), Is.EqualTo(4));
            Assert.That(DanmuLanes.Count(125, 140), Is.Zero, "no room for one lane");
            Assert.That(DanmuLanes.Count(125, 100), Is.Zero, "the stack above the band's top");
        }

        [Test]
        public void ADanmuTakesTheLowestLaneItsLastDanmuHasClearedOrIsSkipped()
        {
            // Lane 0's last danmu is clear of the entry by more than the gap, lane 1's not yet.
            float?[] clearance = { 10, 100, null };

            Assert.That(DanmuLanes.Choose(3, l => clearance[l], 0), Is.EqualTo(1), "lane 0 is not clear yet");
            Assert.That(DanmuLanes.Choose(3, l => new float?[] { 10, 20, null }[l], 0), Is.EqualTo(2), "the empty lane");
            Assert.That(DanmuLanes.Choose(2, l => new float?[] { 10, 20 }[l], 0), Is.Null, "no free lane: skipped");
            Assert.That(DanmuLanes.Choose(1, _ => 100, 70), Is.Null, "the new one entered when the old one had not yet cleared");
            Assert.That(DanmuLanes.Choose(1, _ => 100, 60), Is.EqualTo(0));
            Assert.That(DanmuLanes.Choose(0, _ => null, 0), Is.Null, "no lanes at all");
        }

        private const string line_chars = "abcdef";

        private static Replay replayOf(bool withDanmu, double danmuAt = 1500)
        {
            var frames = new List<TypeBeatReplayFrame>
            {
                TypeBeatReplayFrame.CreateConfigFrame(1000, allowWrongInput: true),
                TypeBeatReplayFrame.CreateExtendedConfigFrame(1000),
                TypeBeatReplayFrame.CreateThirdConfigFrame(1000),
                new TypeBeatReplayFrame(1200, 'a'),
            };

            if (withDanmu)
            {
                frames.Add(TypeBeatReplayFrame.CreateDanmuFrame(danmuAt, DanmuFrameKind.Open, 0));

                foreach (var (kind, value) in DanmuTape.EditFrames(string.Empty, "hi 你好"))
                    frames.Add(TypeBeatReplayFrame.CreateDanmuFrame(danmuAt + 10, kind, value));

                frames.Add(TypeBeatReplayFrame.CreateDanmuFrame(danmuAt + 20, DanmuFrameKind.Send, 0));
            }

            frames.Add(new TypeBeatReplayFrame(Math.Max(1800, danmuAt + 30), 'b'));

            var replay = new Replay();
            replay.Frames.AddRange(frames);
            return replay;
        }

        private static TypingEngine engine() => new TypingEngine(new LyricBeatmap
        {
            Metadata = new LyricBeatmapMetadata { Artist = "Test", Title = "Song", FolderPath = @"X:\nowhere", AudioFileName = "a.mp3" },
            Lines = new[] { lyricLine() },
            Granularity = TimingGranularity.Line,
        });

        private static LyricLine lyricLine() => new LyricLine
        {
            RawText = line_chars,
            StartTime = 1000,
            EndTime = 3000,
            SingEndTime = 2000,
            Units = new[] { new TimedUnit { Text = line_chars, StartTime = 1000, EndTime = 2000 } },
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
                    Date = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero),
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

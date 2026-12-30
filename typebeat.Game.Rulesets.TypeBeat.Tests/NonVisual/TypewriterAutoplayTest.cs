// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using typebeat.Game.Utils;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Scoring;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class TypewriterAutoplayTest
    {
        [TestCase(BeatmapLanguage.English, "ab cd", "ab cd", false)]
        [TestCase(BeatmapLanguage.English, "day", "day", true)]
        [TestCase(BeatmapLanguage.Chinese, "mo ming qi miao", "莫 名 其 妙", false)]
        [TestCase(BeatmapLanguage.Japanese, "ten", "天", false)]
        [TestCase(BeatmapLanguage.Japanese, "tsuki", "月", false)]
        public void EnterFollowsTheCompleteReading(BeatmapLanguage language, string text, string source, bool held)
        {
            var words = text.Split(' ');
            var originals = source.Split(' ');
            var map = OriginalTextFormatTest.BuildBeatmap(Enumerable.Range(0, 3).Select(i => new LyricLine
            {
                RawText = text, Original = source.Replace(" ", ""),
                StartTime = i * 4000, EndTime = (i + 1) * 4000, SingEndTime = i * 4000 + 3600,
                Units = words.Select((word, j) => new TimedUnit
                {
                    Text = word, Original = originals[j],
                    StartTime = i * 4000 + j * 800 + 400, EndTime = i * 4000 + j * 800 + 1200,
                    Objects = held ? new WordObjects { Holds = new[] { new WordHold(2, i * 4000 + 950, i * 4000 + 1200) } } : new WordObjects(),
                }).ToArray(),
            }).ToArray());
            map.BeatmapInfo.Metadata.Language = language;
            var auto = new TypeBeatModAutoplay();
            var mods = new System.Collections.Generic.List<Mod> { auto, new TypeBeatModTypewriter() };
            if (language != BeatmapLanguage.English)
            {
                var pg = new TypeBeatModPolyglot();
                pg.ApplyToBeatmap(map);
                mods.Add(pg);
            }

            Assert.That(ModUtils.CheckCompatibleSet(mods.ToArray()), Is.True);
            foreach (var hit in map.HitObjects)
                hit.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty());

            var replay = auto.CreateReplayData(map, mods).Replay;
            var frames = replay.Frames.Cast<TypeBeatReplayFrame>().ToArray();
            Assert.That(frames.Select(f => f.Time), Is.Ordered);
            Assert.That(frames.Count(f => f.IsEnter), Is.EqualTo(2));
            var engine = TypeBeatReplayScorer.CreateEngine(map, map.HitObjects.OfType<TypeBeatHitObject>().ToArray(), mods, RateWindowRule.ScaledByRate);
            int line = 0;
            foreach (var frame in frames)
            {
                engine.Update(frame.Time);
                if (frame.IsEnter)
                {
                    Assert.That(engine.ActiveLineIndex, Is.EqualTo(line));
                    if (held)
                        Assert.That(frame.Time, Is.EqualTo(line * 4000 + 1200));
                    line++;
                    Assert.That(engine.IsLineComplete, Is.True);
                    Assert.That(engine.ActiveHold, Is.Null);
                }

                ReplayEngineFeed.Apply(engine, frame);
                if (frame.IsEnter)
                    Assert.That(engine.ActiveLineIndex, Is.EqualTo(line));
            }

            if (held)
            {
                Assert.That(engine.ActiveHold, Is.Not.Null);
                Assert.That(engine.IsFinished, Is.False);
                engine.Update(9200); // The final hold ends 1200 ms into the third line.
            }
            else
                engine.Update(frames[^1].Time + 1);

            Assert.That(engine.IsFinished, Is.True);
            var account = TypeBeatReplayScorer.Score(map, mods, replay, TypoRule.Deferred, ComboRestoreRule.OnFix);
            Assert.That(account.Accuracy, Is.EqualTo(1));
        }
    }
}

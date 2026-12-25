// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Testing;
using typebeat.Game.Replays;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Scoring;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>Combo, score and health after seeking back in a watched replay are what they are without a seek.</summary>
    public partial class TestSceneTypeBeatReplayControls
    {
        private const string sung_words = "hello wonderful day my friend";

        /// <summary>What the second and third of five lines were typed as; the others are typed right.</summary>
        [TestCase("hello wonderful day my friend", "hello wonderful day my friend", TestName = "TestAccountAfterSeekingBack(clean)")]
        [TestCase("hello wonxerful day my friend", "hexlo wonderful day my friend", TestName = "TestAccountAfterSeekingBack(typos left)")]
        [TestCase("hello wonx<derful day my friend", "hex<llo wonderful day my friend", TestName = "TestAccountAfterSeekingBack(typos fixed)")]
        [TestCase("hello w day my friend", "hello wonderful day my friend", TestName = "TestAccountAfterSeekingBack(skipped word)")]
        [TestCase("hello wonderful day", "hello wonderful day my friend", TestName = "TestAccountAfterSeekingBack(letters missed)")]
        [TestCase("hello w day mx<y frixnd", "hexxo w day my", TestName = "TestAccountAfterSeekingBack(everything)")]
        public void TestAccountAfterSeekingBack(string second, string third)
        {
            double[] stops = { 4500, 9800, 12500, 17005, 20500, 27000, 38000 };
            var watchedStraight = new Dictionary<double, string>();

            AddStep("map", () => map = fiveLines());
            watch(() => typedReplay(second, third));

            foreach (double stop in stops)
            {
                seekTo(stop);
                AddStep("note the account", () => watchedStraight[stop] = account());
            }

            foreach (double stop in new double[] { 20500, 12500, 20500, 12500, 20500, 12500, 27000, 9800, 17005, 4500, 38000, 17005, 9800, 4500, 27000, 12500, 38000 })
            {
                seekTo(stop);
                AddAssert("the account watched straight through", account, () => Is.EqualTo(watchedStraight[stop]));
            }

            endsOnTheScoredAccount();
        }

        /// <summary>
        /// The clock steps over the end of a line, so what the line's end missed is judged a little after it. A seek to
        /// between the two takes those results back, and they are judged again.
        /// </summary>
        [Test]
        public void TestSeekingBackToJustAfterALineEndKeepsItsMisses()
        {
            double judgedAt = 0;

            AddStep("map", () => map = fiveLines());
            watch(() => typedReplay("hello wonderful day", sung_words));
            AddStep("note when the second line ends", () => watched.Engine.LineSealed += result =>
            {
                if (result.LineIndex == 1 && judgedAt == 0)
                    judgedAt = watched.FrameStableClock.CurrentTime;
            });

            seekTo(19000);
            AddAssert("judged after its end", () => judgedAt, () => Is.GreaterThan(watched.Engine.Lines[1].EndTime + TypingEngine.FLETCHER_DRAG_GRACE_MS + 1.5));

            AddStep("seek to just before", () => watcher.Seek(judgedAt - 1));
            AddUntilStep("there", () => Math.Abs(watched.FrameStableClock.CurrentTime - (judgedAt - 1)) < 0.5);
            endsOnTheScoredAccount();
        }

        private void endsOnTheScoredAccount()
        {
            seekTo(43000);
            AddAssert("complete", () => watcher.GameplayState.ScoreProcessor.HasCompleted.Value);
            AddAssert("the account the scorer gives the replay", () =>
            {
                var score = watcher.GameplayState.Score.ScoreInfo;
                return (score.MaxCombo, score.TotalScore, score.Accuracy, counts(score.Statistics));
            }, () =>
            {
                var scored = TypeBeatReplayScorer.Score(watcher.GameplayState.Beatmap, Array.Empty<Mod>(), watcher.GameplayState.Score.Replay, TypoRule.Deferred, ComboRestoreRule.OnFix);
                return Is.EqualTo((scored.MaxCombo, scored.TotalScore, scored.Accuracy, counts(scored.Statistics)));
            });
            AddAssert("not failed", () => watcher.GameplayState.HealthProcessor.HasFailed, () => Is.False);
        }

        private string account()
        {
            var score = watcher.GameplayState.ScoreProcessor;
            var health = watcher.GameplayState.HealthProcessor;
            return $"combo {score.Combo.Value} (engine {watched.Engine.Combo}), max {score.HighestCombo.Value}, total {score.TotalScore.Value}, accuracy {score.Accuracy.Value:N6}, "
                   + $"judged {score.JudgedHits}, {counts(score.Statistics)}, health {health.Health.Value:N6}, failed {health.HasFailed}";
        }

        private static string counts(IReadOnlyDictionary<HitResult, int> statistics)
            => string.Join(' ', statistics.Where(s => s.Value != 0).OrderBy(s => s.Key).Select(s => $"{s.Key}={s.Value}"));

        private static LyricLine[] fiveLines() => Enumerable.Range(0, 5).Select(i => new LyricLine
        {
            RawText = sung_words, StartTime = i * 8000, EndTime = (i + 1) * 8000, SingEndTime = i * 8000 + 7000,
            Units = sung_words.Split(' ').Select((w, k) => new TimedUnit { Text = w, StartTime = i * 8000 + 2000 + k * 1000, EndTime = i * 8000 + 3000 + k * 1000 }).ToArray(),
        }).ToArray();

        /// <summary>
        /// Types each word from where it is sung, 80 ms a key; a less-than sign erases one. Each line's typing starts once
        /// the grace an unfinished line before it has is over.
        /// </summary>
        private static Replay typedReplay(string second, string third)
        {
            var keys = new List<(double, char)>();

            for (int i = 0; i < 5; i++)
            {
                string[] words = (i == 1 ? second : i == 2 ? third : sung_words).Split(' ');

                for (int k = 0; k < words.Length; k++)
                {
                    string typed = k < words.Length - 1 ? words[k] + ' ' : words[k];
                    for (int c = 0; c < typed.Length; c++)
                        keys.Add((i * 8000 + 2000 + k * 1000 + c * 80, typed[c] == '<' ? TypeBeatReplayFrame.BACKSPACE : typed[c]));
                }
            }

            var result = new Replay();
            result.Frames.Add(TypeBeatReplayFrame.CreateConfigFrame(0, true, true, true, true, true, true, flexibleLines: true, boundedRush: true, firstCharTiming: true,
                backDatedSealBreak: true, losslessSkipReclaim: true, foldsDisplacedClaim: true));
            result.Frames.AddRange(keys.Select(k => new TypeBeatReplayFrame(k.Item1, k.Item2)));
            return result;
        }
    }
}

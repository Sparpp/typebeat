// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Scoring;
using typebeat.Game.Tests.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class PolyglotFullComboTest
    {
        [Test]
        public void FullComboOfAJapanesePolyglotPlayIsItsShortestSpelling()
        {
            Assert.Multiple(() =>
            {
                foreach (var language in new[] { BeatmapLanguage.Japanese, BeatmapLanguage.Unspecified, BeatmapLanguage.Other, BeatmapLanguage.Instrumental })
                {
                    Assert.That(fullCombo(language, "ちょう", 6), Is.EqualTo(4), $"{language}, six keys for three characters");
                    Assert.That(fullCombo(language, "ちょう", 3), Is.EqualTo(3), $"{language}, a score that counted the characters");
                    Assert.That(fullCombo(language, "ちょう", 6, known: false), Is.EqualTo(6), $"{language}, a map that is not here");
                }

                Assert.That(fullCombo(BeatmapLanguage.Japanese, "ちょう", 5, new TypeBeatModDoubleTime()), Is.EqualTo(5), "without Polyglot the score is asked alone");
                Assert.That(fullCombo(BeatmapLanguage.Russian, "чоу", 3), Is.EqualTo(3), "another language");
                Assert.That(fullCombo(BeatmapLanguage.Unspecified, "чоу", 3), Is.EqualTo(3), "another language that is not named");
            });
        }

        /// <summary>The maximum combo shown for a play of one word with <paramref name="keys"/> keys in its maximum statistics, on the map as it is rated.</summary>
        private static int fullCombo(BeatmapLanguage language, string original, int keys, Mod? mod = null, bool known = true)
        {
            var ruleset = new TypeBeatRuleset();
            var map = new TypeBeatBeatmap { BeatmapInfo = { Ruleset = ruleset.RulesetInfo } };
            map.BeatmapInfo.Metadata.Language = language;
            map.HitObjects.Add(new TypeBeatHitObject
            {
                Granularity = TimingGranularity.Word,
                Line = new LyricLine
                {
                    RawText = "chou", Original = original, StartTime = 0, EndTime = 4000, SingEndTime = 2000,
                    Units = new[] { new TimedUnit { Text = "chou", Original = original, StartTime = 1000, EndTime = 2000 } },
                },
            });

            Mod[] mods = { mod ?? new TypeBeatModPolyglot() };
            var attributes = known ? ruleset.CreateDifficultyCalculator(new TestWorkingBeatmap(map)).Calculate(mods) : null;

            return ruleset.GetMaximumAchievableCombo(new ScoreInfo(map.BeatmapInfo, ruleset.RulesetInfo)
            {
                Mods = mods,
                MaximumStatistics = new Dictionary<HitResult, int> { [HitResult.Great] = keys },
            }, attributes);
        }
    }
}

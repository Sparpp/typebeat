// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using osu.Framework.Platform;
using Realms;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Scoring.Legacy;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Local totals from before the 300000/700000 weighting go onto it, and onto today's Half Time price, once.
    /// </summary>
    [TestFixture]
    public class OldScoreWeightingTest
    {
        private const string old_client = "2026.1003.1";
        private const int old_version = 30000018;

        private static readonly BeatmapDifficulty difficulty = new BeatmapDifficulty();

        [TestCase(1, 1, 1)]
        [TestCase(0.9, 0.5, 1)]
        [TestCase(0.8, 0.05, 0.4)]
        public void AnOldTotalBecomesWhatTheSamePlayTotalsToday(double accuracy, double comboProgress, double accuracyProgress)
        {
            var score = play(accuracy, comboProgress, accuracyProgress);

            StandardisedScoreMigrationTools.UpdateToAccuracyWeighting(score, difficulty);

            double today = TypeBeatScoreProcessor.COMBO_PORTION_MAX * accuracy * comboProgress
                           + TypeBeatScoreProcessor.ACCURACY_PORTION_MAX * Math.Pow(accuracy, 5) * accuracyProgress;

            Assert.That(score.TotalScoreWithoutMods, Is.EqualTo(today).Within(1));
            Assert.That(score.TotalScore, Is.EqualTo(score.TotalScoreWithoutMods));
        }

        [Test]
        public void HalfTimeIsPaidAtTodaysPrice()
        {
            var score = play(0.9, 0.5, 1);
            score.Mods = new Mod[] { new TypeBeatModHalfTime() };
            score.TotalScore = (long)Math.Round(score.TotalScoreWithoutMods * 0.55);

            StandardisedScoreMigrationTools.UpdateToAccuracyWeighting(score, difficulty);

            Assert.That(score.TotalScore, Is.EqualTo(score.TotalScoreWithoutMods * 0.25).Within(1));
        }

        [TestCase("2026.1005.0", old_version)]
        [TestCase("2026.1224.0", LegacyScoreEncoder.LATEST_VERSION)]
        [TestCase(old_client, LegacyScoreEncoder.LATEST_VERSION)]
        public void ATotalOnTodaysWeightingStays(string client, int version)
        {
            var score = play(0.9, 0.5, 1);
            score.ClientVersion = client;
            score.TotalScoreVersion = version;
            long total = score.TotalScore;

            StandardisedScoreMigrationTools.UpdateToAccuracyWeighting(score, difficulty);

            Assert.That(score.TotalScore, Is.EqualTo(total));
            Assert.That(score.TotalScoreWithoutMods, Is.EqualTo(total));
        }

        [TestCase("2026.722.1", 12, true)]
        [TestCase("2026.1004.2", 12, true)]
        [TestCase("2026.1005.0", 9, false)]
        [TestCase("2027.102.0", 9, false)]
        [TestCase("local release", 9, true)]
        [TestCase("local release", 12, false)]
        [TestCase("", 9, true)]
        public void TheClientSaysWhichWeightingAndTheDateWhereItDoesNot(string client, int month, bool expected)
        {
            var score = new ScoreInfo { ClientVersion = client, Date = new DateTimeOffset(2026, month, 20, 0, 0, 0, TimeSpan.Zero) };

            Assert.That(StandardisedScoreMigrationTools.PredatesAccuracyWeighting(score), Is.EqualTo(expected));
        }

        [Test]
        public void TheUpgradeHandsImportedOldScoresToTheConversion()
        {
            string directory = Path.Combine(Path.GetTempPath(), "typebeat-old-scores-" + Guid.NewGuid().ToString("N"));

            try
            {
                using var context = new SynchronousRealmTestContext();
                var storage = new NativeStorage(directory);
                const string filename = "client.realm";

                Guid imported = Guid.Empty, recent = Guid.Empty;

                using (var realm = Realm.GetInstance(new RealmConfiguration(storage.GetFullPath(filename, true)) { SchemaVersion = 72 }))
                {
                    realm.Write(() =>
                    {
                        var ruleset = realm.Add(new RulesetInfo("typebeat", "type!beat", "typebeat.Game.Rulesets.TypeBeat.TypeBeatRuleset, typebeat.Game.Rulesets.TypeBeat", 0));
                        var beatmap = realm.Add(new BeatmapInfo(ruleset));
                        imported = add(old_client);
                        recent = add("2026.1224.0");

                        Guid add(string client) => realm.Add(new ScoreInfo(beatmap, ruleset) { ClientVersion = client }).ID;
                    });
                }

                using (var access = new RealmAccess(storage, filename))
                {
                    Assert.That(access.Run(r => r.Find<ScoreInfo>(imported)!.TotalScoreVersion), Is.EqualTo(old_version));
                    Assert.That(access.Run(r => r.Find<ScoreInfo>(recent)!.TotalScoreVersion), Is.EqualTo(LegacyScoreEncoder.LATEST_VERSION));
                }
            }
            finally
            {
                try
                {
                    Directory.Delete(directory, true);
                }
                catch
                {
                    // a leftover temp directory is not worth failing a test over.
                }
            }
        }

        /// <summary>A play of 100 characters totalled as the clients before the change did it.</summary>
        private static ScoreInfo play(double accuracy, double comboProgress, double accuracyProgress)
        {
            long total = (long)Math.Round(500000 * accuracy * comboProgress + 500000 * Math.Pow(accuracy, 5) * accuracyProgress);

            return new ScoreInfo(ruleset: new TypeBeatRuleset().RulesetInfo)
            {
                ClientVersion = old_client,
                TotalScoreVersion = old_version,
                Accuracy = accuracy,
                TotalScore = total,
                TotalScoreWithoutMods = total,
                Statistics = new Dictionary<HitResult, int> { [HitResult.Great] = (int)Math.Round(100 * accuracyProgress), [HitResult.IgnoreHit] = 7 },
                MaximumStatistics = new Dictionary<HitResult, int> { [HitResult.Great] = 100, [HitResult.IgnoreHit] = 7 },
            };
        }
    }
}

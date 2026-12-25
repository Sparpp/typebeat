// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Extensions;
using osu.Framework.Platform;
using Realms;
using typebeat.Game.Beatmaps;
using typebeat.Game.Collections;
using typebeat.Game.Database;
using typebeat.Game.Graphics.Carousel;
using typebeat.Game.Localisation;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Screens.Select;
using typebeat.Game.Screens.Select.Filter;
using typebeat.Game.Tests.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Backlog 335: a difficulty's target WPM and whether it declares an intro beatdrop are STORED on its realm row
    /// (<see cref="StoredBeatmapFacts"/>, realm schema 59) so song select can group the whole library by them without
    /// decoding. Pins the migration, the computation, and the two groupings built on them.
    /// </summary>
    [TestFixture]
    public class StoredBeatmapFactsTest
    {
        // ---- storage ----

        [Test]
        public void ANewRowIsUnprocessed()
        {
            var beatmap = new BeatmapInfo();

            Assert.Multiple(() =>
            {
                Assert.That(beatmap.TargetWpm, Is.EqualTo(-1));
                Assert.That(beatmap.AverageWpm, Is.EqualTo(-1));
                Assert.That(beatmap.FreestylePercentage, Is.EqualTo(-1));
                Assert.That(beatmap.HasIntroBeatdrop, Is.False);
                Assert.That(StoredBeatmapFacts.IsProcessed(beatmap), Is.False);
            });
        }

        /// <param name="fromSchema">The schema the realm was last written with.</param>
        /// <param name="expectedTarget">The target WPM after the upgrade, stored as 120 before it. Only the upgrades to schema 59
        /// and 60 take it away; a newer realm keeps it and waits for what came later.</param>
        /// <param name="expectedAverage">The same for the average WPM, stored as 90 and taken away by every upgrade up to schema 69.</param>
        [TestCase(58, StoredBeatmapFacts.UNPROCESSED, StoredBeatmapFacts.UNPROCESSED)]
        [TestCase(68, 120, StoredBeatmapFacts.UNPROCESSED)]
        [TestCase(69, 120, 90)]
        public void AnUpgradeMarksWhatARowHasNoFigureForYet(int fromSchema, double expectedTarget, double expectedAverage)
        {
            using var context = new SynchronousRealmTestContext();
            string directory = Path.Combine(Path.GetTempPath(), "typebeat-facts-migration-" + Guid.NewGuid().ToString("N"));
            const string filename = "client.realm";

            try
            {
                var storage = new NativeStorage(directory);
                Guid id = Guid.Empty;

                using (var realm = Realm.GetInstance(new RealmConfiguration(storage.GetFullPath(filename, true)) { SchemaVersion = (ulong)fromSchema }))
                {
                    realm.Write(() =>
                    {
                        var ruleset = realm.Add(new RulesetInfo("typebeat", "type!beat", "typebeat.Game.Rulesets.TypeBeat.TypeBeatRuleset, typebeat.Game.Rulesets.TypeBeat", 0));
                        var set = new BeatmapSetInfo();

                        // What realm hands a column that did not exist in the file: the type's own default,
                        // which for a double is 0 and would read as "processed, nothing typeable".
                        var beatmap = new BeatmapInfo(ruleset, new BeatmapDifficulty(), new BeatmapMetadata()) { BeatmapSet = set, TargetWpm = 120, AverageWpm = 90, FreestylePercentage = 0 };
                        set.Beatmaps.Add(beatmap);

                        realm.Add(set);
                        id = beatmap.ID;
                    });
                }

                using (var access = new RealmAccess(storage, filename))
                {
                    var (target, average, freestyle, beatdrop) = access.Run(r =>
                    {
                        var b = r.Find<BeatmapInfo>(id)!;
                        return (b.TargetWpm, b.AverageWpm, b.FreestylePercentage, b.HasIntroBeatdrop);
                    });

                    Assert.Multiple(() =>
                    {
                        Assert.That(target, Is.EqualTo(expectedTarget));
                        Assert.That(average, Is.EqualTo(expectedAverage));
                        Assert.That(freestyle, Is.EqualTo(StoredBeatmapFacts.UNPROCESSED), "the migration marks the row for the background pass");
                        Assert.That(beatdrop, Is.False);
                    });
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

        // ---- computation ----

        [TestCase(0, "hello there")]
        [TestCase(100, "&&&&& &&&&&")]
        [TestCase(100, "&&&&&")]
        [TestCase(25, "ab, && c-d 12")]
        [TestCase(50, "&&&&&", "words")]
        [TestCase(0)]
        public void FreestyleIsItsShareOfTheCharactersTyped(double expected, params string[] lines)
            => Assert.That(TypeBeatBeatmap.FreestylePercentageOf(lines.Select(l => new LyricLine { RawText = l, StartTime = 0, EndTime = 1000, SingEndTime = 1000, Units = Array.Empty<TimedUnit>() })), Is.EqualTo(expected));

        [Test]
        public void ComputeReadsTheHeadlineTargetAndTheBeatdrop()
        {
            var plain = map(beatdrop: null);
            var dropped = map(beatdrop: 4000);

            var plainFacts = StoredBeatmapFacts.Compute(new TestWorkingBeatmap(plain));
            var droppedFacts = StoredBeatmapFacts.Compute(new TestWorkingBeatmap(dropped));

            double headline = map(beatdrop: null).GetTypingPace()!.TargetWpm;
            double average = map(beatdrop: null).GetTypingPace()!.AverageWpm;

            Assert.Multiple(() =>
            {
                Assert.That(headline, Is.GreaterThan(0), "the fixture must have a pace to measure");
                Assert.That(plainFacts.TargetWpm, Is.EqualTo(headline).Within(1e-9), "the stored figure is the wedge's rate 1.0 headline");
                Assert.That(droppedFacts.TargetWpm, Is.EqualTo(headline).Within(1e-9), "a beatdrop is not map content");
                Assert.That(average, Is.GreaterThan(0));
                Assert.That(average, Is.Not.EqualTo(headline).Within(1), "the fixture must tell the two apart");
                Assert.That(plainFacts.AverageWpm, Is.EqualTo(average).Within(1e-9), "and the average is the wedge's");
                Assert.That(plainFacts.HasIntroBeatdrop, Is.False);
                Assert.That(droppedFacts.HasIntroBeatdrop, Is.True);
            });
        }

        [Test]
        public void AMapWithNothingTypeableIsProcessedAtZero()
        {
            var empty = new TypeBeatBeatmap { BeatmapInfo = { Ruleset = new TypeBeatRuleset().RulesetInfo } };

            var facts = StoredBeatmapFacts.Compute(new TestWorkingBeatmap(empty));

            // 0, not -1: a genuinely paceless map must not be re-queued on every startup.
            Assert.That(facts.TargetWpm, Is.EqualTo(0));
            Assert.That(facts.AverageWpm, Is.EqualTo(0));
        }

        [Test]
        public void AnyIntroBeatdropTrustsOnlyProcessedRows()
        {
            BeatmapInfo row(double wpm, bool drop) => new BeatmapInfo { TargetWpm = wpm, HasIntroBeatdrop = drop };

            Assert.Multiple(() =>
            {
                Assert.That(StoredBeatmapFacts.AnyIntroBeatdrop(new[] { row(100, false), row(90, true) }), Is.True);
                Assert.That(StoredBeatmapFacts.AnyIntroBeatdrop(new[] { row(100, false), row(0, false) }), Is.False);
                Assert.That(StoredBeatmapFacts.AnyIntroBeatdrop(new[] { row(100, false), row(-1, false) }), Is.Null, "an unprocessed row leaves it open");
                Assert.That(StoredBeatmapFacts.AnyIntroBeatdrop(new[] { row(-1, true) }), Is.Null, "an unprocessed row's bool is not trusted");
                Assert.That(StoredBeatmapFacts.AnyIntroBeatdrop(new[] { row(-1, false), row(120, true) }), Is.True, "a processed beatdrop settles it");
            });
        }

        // ---- group by WPM ----

        [TestCase(59.4, "Under 60 WPM")]
        [TestCase(59.9, "60 to 80 WPM")] // the wedge shows it as "60 WPM", so it groups there
        [TestCase(60, "60 to 80 WPM")]
        [TestCase(80, "80 to 100 WPM")]
        [TestCase(199.4, "180 to 200 WPM")]
        [TestCase(199.5, "200 WPM and over")]
        [TestCase(200, "200 WPM and over")]
        [TestCase(0, "Unknown")]
        public void WpmBucketEdges(double targetWpm, string expected)
            => Assert.That(title(BeatmapCarouselFilterGrouping.DefineGroupByWpm(targetWpm).Single()), Is.EqualTo(expected));

        [Test]
        public void WpmGroupsAreOrderedSlowestFirstWithUnknownLast()
        {
            double[] figures = { -1, 250, 40, 150, 70, 199 };

            var orders = figures.Select(f => BeatmapCarouselFilterGrouping.DefineGroupByWpm(f).Single().Order).ToList();

            Assert.That(figures.OrderBy(f => orders[Array.IndexOf(figures, f)]), Is.EqualTo(new double[] { 40, 70, 150, 199, 250, -1 }));
        }

        [Test]
        public void WpmGroupingIsPerDifficulty()
        {
            var set = new BeatmapSetInfo();
            var easy = difficulty(set, 55, false);
            var hard = difficulty(set, 145, false);
            var unprocessed = difficulty(set, -1, false);

            var groups = run(GroupMode.Wpm, set);

            string under60 = BeatmapCarouselFilterGroupingStrings.UnderWpm(60).ToString();
            string from140 = BeatmapCarouselFilterGroupingStrings.RangeWpm(140, 160).ToString();
            string unknown = BeatmapCarouselFilterGroupingStrings.UnknownWpm.ToString();

            Assert.Multiple(() =>
            {
                Assert.That(groupOf(groups, easy), Is.EqualTo(under60));
                Assert.That(groupOf(groups, hard), Is.EqualTo(from140));
                Assert.That(groupOf(groups, unprocessed), Is.EqualTo(unknown));
                Assert.That(groups.Keys, Is.EqualTo(new[] { under60, from140, unknown }), "slowest first, unknown last");
            });
        }

        // ---- group by enabled on intro ----

        // The first group is the intro's own candidacy rule; the sets it excludes split by whether there
        // was ever an intro to turn off (an authored beatdrop) or not.
        [TestCase(null, true, IntroGroup.Enabled)]
        [TestCase(null, false, IntroGroup.NoIntroSet)]
        [TestCase(true, false, IntroGroup.Enabled)]
        [TestCase(false, true, IntroGroup.NotOnIntro)]
        [TestCase(false, false, IntroGroup.NoIntroSet)]
        public void EnabledOnIntroIsTheIntrosOwnRule(bool? inclusion, bool anyBeatdrop, IntroGroup expected)
        {
            var set = new BeatmapSetInfo { IntroPoolInclusion = inclusion };
            difficulty(set, 100, false);
            difficulty(set, 120, anyBeatdrop);

            string group = title(BeatmapCarouselFilterGrouping.DefineGroupByIntro(set).Single());
            bool candidate = IntroBeatdropPool.IsCandidate(inclusion, anyBeatdrop);

            Assert.Multiple(() =>
            {
                Assert.That(group, Is.EqualTo(titleOf(expected)));
                Assert.That(group == titleOf(IntroGroup.Enabled), Is.EqualTo(candidate), "the first group is the intro's own rule");
                Assert.That(IntroBeatdropPool.StoredCandidacy(inclusion, set.Beatmaps), Is.EqualTo(candidate), "and the intro's decode-free pre-check agrees");
            });
        }

        [Test]
        public void EnabledOnIntroReadsAnUnprocessedRowAsNoBeatdrop()
        {
            var set = new BeatmapSetInfo();
            difficulty(set, -1, true);

            Assert.Multiple(() =>
            {
                Assert.That(title(BeatmapCarouselFilterGrouping.DefineGroupByIntro(set).Single()), Is.EqualTo(titleOf(IntroGroup.NoIntroSet)));
                Assert.That(IntroBeatdropPool.StoredCandidacy(null, set.Beatmaps), Is.Null, "the intro decodes it instead");
            });
        }

        [Test]
        public void EnabledOnIntroGroupsWholeSetsEnabledFirst()
        {
            var inPool = new BeatmapSetInfo();
            var inPoolEasy = difficulty(inPool, 60, false);
            var inPoolHard = difficulty(inPool, 150, true);

            var outOfPool = new BeatmapSetInfo { IntroPoolInclusion = false };
            var outOfPoolOnly = difficulty(outOfPool, 90, true);

            var neverStamped = new BeatmapSetInfo();
            var neverStampedOnly = difficulty(neverStamped, 90, false);

            var groups = run(GroupMode.EnabledOnIntro, neverStamped, outOfPool, inPool);

            Assert.Multiple(() =>
            {
                Assert.That(groupOf(groups, inPoolEasy), Is.EqualTo(titleOf(IntroGroup.Enabled)), "a set's difficulties land together");
                Assert.That(groupOf(groups, inPoolHard), Is.EqualTo(titleOf(IntroGroup.Enabled)));
                Assert.That(groupOf(groups, outOfPoolOnly), Is.EqualTo(titleOf(IntroGroup.NotOnIntro)));
                Assert.That(groupOf(groups, neverStampedOnly), Is.EqualTo(titleOf(IntroGroup.NoIntroSet)));
                Assert.That(groups.Keys, Is.EqualTo(new[] { titleOf(IntroGroup.Enabled), titleOf(IntroGroup.NotOnIntro), titleOf(IntroGroup.NoIntroSet) }));
            });
        }

        // ---- group by language ----

        [TestCase(BeatmapLanguage.English, "English")]
        [TestCase(BeatmapLanguage.Japanese, "Japanese")]
        [TestCase(BeatmapLanguage.Unspecified, "No language set")]
        public void LanguageGroupsAreTitledAsTheEditorTitlesThem(BeatmapLanguage language, string expected)
            => Assert.That(title(BeatmapCarouselFilterGrouping.DefineGroupByLanguage(language).Single()), Is.EqualTo(expected));

        [Test]
        public void LanguageGroupsFollowTheEditorsOrderWithUnsetLast()
        {
            var groups = Enum.GetValues<BeatmapLanguage>().OrderBy(l => BeatmapCarouselFilterGrouping.DefineGroupByLanguage(l).Single().Order).ToList();
            var orders = groups.Select(l => BeatmapCarouselFilterGrouping.DefineGroupByLanguage(l).Single().Order).ToList();

            // Older maps can carry these two, which the editor no longer offers.
            var retired = new[] { BeatmapLanguage.LowGerman, BeatmapLanguage.SwissGerman };

            Assert.Multiple(() =>
            {
                Assert.That(orders, Is.Unique, "one group per language");
                Assert.That(groups.Except(retired).SkipLast(1), Is.EqualTo(BeatmapLanguageExtensions.DisplayOrder));
                Assert.That(groups.SkipLast(3).TakeLast(2), Is.EqualTo(retired), "behind the ones it names, before Instrumental and Other");
                Assert.That(groups.Last(), Is.EqualTo(BeatmapLanguage.Unspecified));
                Assert.That(Enum.GetValues<BeatmapLanguage>().Select(l => typebeat.Game.Screens.Select.Legacy.BeatmapCarouselFilterGrouping.DefineGroupByLanguage(l).Single()),
                    Is.EqualTo(Enum.GetValues<BeatmapLanguage>().Select(l => BeatmapCarouselFilterGrouping.DefineGroupByLanguage(l).Single())), "the older song select groups the same way");
            });
        }

        [Test]
        public void GroupByLanguageReadsEachDifficultysOwnDeclaration()
        {
            var english = new BeatmapSetInfo();
            var englishEasy = difficulty(english, 60, false, BeatmapLanguage.English);
            var koreanHard = difficulty(english, 150, false, BeatmapLanguage.Korean);

            var japanese = new BeatmapSetInfo();
            var japaneseOnly = difficulty(japanese, 90, false, BeatmapLanguage.Japanese);

            var unset = new BeatmapSetInfo();
            var unsetOnly = difficulty(unset, 90, false);

            var groups = run(GroupMode.Language, unset, japanese, english);

            Assert.Multiple(() =>
            {
                Assert.That(groupOf(groups, englishEasy), Is.EqualTo("English"));
                Assert.That(groupOf(groups, koreanHard), Is.EqualTo("Korean"));
                Assert.That(groupOf(groups, japaneseOnly), Is.EqualTo("Japanese"));
                Assert.That(groupOf(groups, unsetOnly), Is.EqualTo(BeatmapCarouselFilterGroupingStrings.NoLanguageSet.ToString()));
                Assert.That(groups.Keys, Is.EqualTo(new[] { "English", "Japanese", "Korean", BeatmapCarouselFilterGroupingStrings.NoLanguageSet.ToString() }), "editor order, unset last");
            });
        }

        // ---- sort by WPM ----

        [Test]
        public void SortByWpmOrdersSetsByTheirFastestDifficulty()
        {
            var slow = new BeatmapSetInfo();
            difficulty(slow, 70, false);

            var fast = new BeatmapSetInfo();
            difficulty(fast, 50, false);
            difficulty(fast, 180, false);

            var unknown = new BeatmapSetInfo();
            difficulty(unknown, -1, false);

            var sorting = new BeatmapCarouselFilterSorting(() => new FilterCriteria { Sort = SortMode.Wpm });
            var sorted = sorting.Run(new[] { fast, unknown, slow }.SelectMany(s => s.Beatmaps).Select(b => new CarouselItem(b)).ToList(), CancellationToken.None)
                                .GetResultSafely()
                                .Select(i => ((BeatmapInfo)i.Model).BeatmapSet)
                                .Distinct()
                                .ToList();

            Assert.That(sorted, Is.EqualTo(new[] { unknown, slow, fast }));
        }

        // ---- helpers ----

        private static TypeBeatBeatmap map(double? beatdrop)
        {
            var beatmap = new TypeBeatBeatmap
            {
                BeatmapInfo = { Ruleset = new TypeBeatRuleset().RulesetInfo },
                IntroBeatdropTime = beatdrop,
            };

            for (int i = 0; i < 12; i++)
            {
                double at = i * 2000;
                // The second half is sung twice as fast, so that the target and the average differ.
                double word = i < 6 ? 400 : 200;
                var units = new List<TimedUnit>();

                for (int w = 0; w < 4; w++)
                    units.Add(new TimedUnit { Text = "flame", StartTime = at + w * word, EndTime = at + (w + 1) * word });

                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = at,
                    Granularity = TimingGranularity.Line,
                    LineIndex = i,
                    Line = new LyricLine
                    {
                        RawText = string.Join(' ', units.Select(u => u.Text)),
                        StartTime = at,
                        EndTime = at + 1800,
                        SingEndTime = at + 1800,
                        Units = units,
                    },
                });
            }

            return beatmap;
        }

        private static BeatmapInfo difficulty(BeatmapSetInfo set, double targetWpm, bool hasIntroBeatdrop, BeatmapLanguage language = BeatmapLanguage.Unspecified)
        {
            var beatmap = new BeatmapInfo(new TypeBeatRuleset().RulesetInfo, new BeatmapDifficulty(), new BeatmapMetadata { Language = language })
            {
                BeatmapSet = set,
                DifficultyName = $"{targetWpm} WPM",
                TargetWpm = targetWpm,
                HasIntroBeatdrop = hasIntroBeatdrop,
            };

            set.Beatmaps.Add(beatmap);
            return beatmap;
        }

        /// <summary>Runs the real grouping filter and returns each group's title, in carousel order, with its difficulties.</summary>
        private static Dictionary<string, List<BeatmapInfo>> run(GroupMode mode, params BeatmapSetInfo[] sets)
        {
            var grouping = new BeatmapCarouselFilterGrouping
            {
                GetCriteria = () => new FilterCriteria { Group = mode },
                GetCollections = () => new List<BeatmapCollection>(),
                GetLocalUserTopRanks = _ => new Dictionary<Guid, ScoreRank>(),
                GetFavouriteBeatmapSets = () => new HashSet<int>(),
            };

            var items = sets.SelectMany(s => s.Beatmaps).Select(b => new CarouselItem(b)).ToList();
            var result = grouping.Run(items, CancellationToken.None).GetResultSafely();

            var groups = new Dictionary<string, List<BeatmapInfo>>();
            List<BeatmapInfo>? current = null;

            foreach (var item in result)
            {
                switch (item.Model)
                {
                    case GroupDefinition group:
                        groups[title(group)] = current = new List<BeatmapInfo>();
                        break;

                    case GroupedBeatmap grouped:
                        current!.Add(grouped.Beatmap);
                        break;
                }
            }

            return groups;
        }

        private static string groupOf(Dictionary<string, List<BeatmapInfo>> groups, BeatmapInfo beatmap)
            => groups.Single(g => g.Value.Contains(beatmap)).Key;

        private static string title(GroupDefinition group) => group.Title.ToString();

        public enum IntroGroup
        {
            Enabled,
            NotOnIntro,
            NoIntroSet,
        }

        private static string titleOf(IntroGroup group) => (group switch
        {
            IntroGroup.Enabled => BeatmapCarouselFilterGroupingStrings.EnabledOnIntro,
            IntroGroup.NotOnIntro => BeatmapCarouselFilterGroupingStrings.NotOnIntro,
            _ => BeatmapCarouselFilterGroupingStrings.NoIntroSet,
        }).ToString();
    }
}

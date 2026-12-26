// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Beatmaps;
using typebeat.Game.Tests.Visual;
using Classic = typebeat.Game.Screens.Select.Legacy;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public partial class TestSceneSongSelectDifficultyMetrics : OsuTestScene
    {
        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        [Resolved]
        private AudioManager audio { get; set; } = null!;

        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Purple);

        [Cached(typeof(IBindable<SongSelect.BeatmapSetLookupResult>))]
        private readonly Bindable<SongSelect.BeatmapSetLookupResult> onlineLookupResult = new Bindable<SongSelect.BeatmapSetLookupResult>();

        [Cached(typeof(IBindable<Classic.SongSelect.BeatmapSetLookupResult>))]
        private readonly Bindable<Classic.SongSelect.BeatmapSetLookupResult> classicLookupResult = new Bindable<Classic.SongSelect.BeatmapSetLookupResult>();

        // The song info panel's width on a 16:9 screen, 1440 units wide: the left wing is 460/1366 of that, and reaches out of the screen at its side.
        private const float panel_width = 1440 * 460f / 1366 + SongSelect.CORNER_RADIUS_HIDE_OFFSET;

        private BeatmapTitleWedge.DifficultyDisplay display = null!;
        private BeatmapMetadataWedge metadata = null!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        [Test]
        public void TestHardRockRefreshesRhythmWithoutChangingRate()
        {
            string plain = string.Empty;
            string hardRock = string.Empty;
            AddStep("show map metrics", () =>
            {
                SelectedMods.Value = Array.Empty<Mod>();
                var map = new TypeBeatBeatmap
                {
                    BeatmapInfo = new BeatmapInfo { Ruleset = Ruleset.Value, DifficultyName = "Metric test" },
                };
                double start = 0;
                for (int i = 0; i < 16; i++)
                {
                    double span = i % 2 == 0 ? 320 : 520;
                    var line = new LyricLine
                    {
                        RawText = "The bad-cat sat.",
                        StartTime = start,
                        EndTime = start + span,
                        SingEndTime = start + span,
                        Units = new[] { new TimedUnit { Text = "The bad-cat sat.", StartTime = start, EndTime = start + span } },
                    };
                    map.HitObjects.Add(new TypeBeatHitObject { Line = line, LineIndex = i, StartTime = start });
                    start += span;
                }
                Beatmap.Value = CreateWorkingBeatmap(map);
                Child = new Container
                {
                    Width = panel_width,
                    AutoSizeAxes = Axes.Y,
                    Child = display = new BeatmapTitleWedge.DifficultyDisplay(),
                };
            });
            AddUntilStep("rhythm row loaded", () => metric("Rhythm")?.Value.Content != null);
            AddAssert("Complexity replaces Typability", () => metric("Complexity") != null && metric("Typability") == null);
            AddAssert("Rhythm sits to the right of Complexity", () => metric("Rhythm")!.ScreenSpaceDrawQuad.AABBFloat.Left
                > metric("Complexity")!.ScreenSpaceDrawQuad.AABBFloat.Left);
            AddAssert("all five on one line", () => display.ChildrenOfType<BeatmapTitleWedge.StatisticDifficulty>().Select(s => s.Y).ToArray(), () => Is.EqualTo(new float[5]));
            AddStep("remember baseline", () => plain = metric("Rhythm")!.Value.Content!);
            AddStep("enable HR at 1x", () => SelectedMods.Value = new Mod[] { new TypeBeatModHardRock() });
            AddUntilStep("rhythm refreshes for HR", () => metric("Rhythm")!.Value.Content != plain);
            AddAssert("HR shows greater rhythm", () => number(metric("Rhythm")!.Value.Content!) > number(plain));
            AddStep("remember HR", () => hardRock = metric("Rhythm")!.Value.Content!);
            AddStep("remove HR at 1x", () => SelectedMods.Value = Array.Empty<Mod>());
            AddUntilStep("baseline restored", () => metric("Rhythm")!.Value.Content == plain);
            AddStep("rapid same-rate HR changes", () =>
            {
                SelectedMods.Value = new Mod[] { new TypeBeatModHardRock() };
                SelectedMods.Value = Array.Empty<Mod>();
                SelectedMods.Value = new Mod[] { new TypeBeatModHardRock() };
            });
            AddUntilStep("latest HR reading wins", () => metric("Rhythm")!.Value.Content == hardRock);
            AddStep("restore no mods", () => SelectedMods.Value = Array.Empty<Mod>());
            AddUntilStep("baseline returns after rapid changes", () => metric("Rhythm")!.Value.Content == plain);
        }

        [Test]
        public void TestStatisticsOfTheMapBeforeAreNotKept([Values] bool classic)
        {
            Drawable shown = null!;

            AddStep("show a map", () =>
            {
                SelectedMods.Value = Array.Empty<Mod>();
                var map = new TypeBeatBeatmap { BeatmapInfo = { Ruleset = new TypeBeatRuleset().RulesetInfo } };
                var line = new LyricLine
                {
                    RawText = "hello", StartTime = 0, EndTime = 2000, SingEndTime = 2000,
                    Units = new[] { new TimedUnit { Text = "hello", StartTime = 0, EndTime = 2000 } },
                };
                map.HitObjects.Add(new TypeBeatHitObject { Line = line, StartTime = 0 });
                Beatmap.Value = CreateWorkingBeatmap(map);
                Child = new Container
                {
                    Width = panel_width, AutoSizeAxes = Axes.Y,
                    Child = shown = classic ? new Game.Screens.Select.Legacy.BeatmapTitleWedge.DifficultyDisplay() : new BeatmapTitleWedge.DifficultyDisplay(),
                };
            });
            AddUntilStep("its words are shown", words, () => Is.EqualTo("1"));
            AddStep("select one that cannot be read", () => Beatmap.Value = new UnplayableWorkingBeatmap(new TypeBeatBeatmap { BeatmapInfo = { Ruleset = new TypeBeatRuleset().RulesetInfo } }, audio));
            AddUntilStep("they are gone", words, () => Is.Null);

            // What the player sees as the number of words, null when the row is not on screen.
            string? words() => classic
                ? shown.ChildrenOfType<Game.Screens.Select.Legacy.BeatmapTitleWedge.StatisticDifficulty>().Where(visible).SingleOrDefault(s => s.Value.Label.ToString() == "Words")?.Value.Content
                : shown.ChildrenOfType<BeatmapTitleWedge.StatisticDifficulty>().Where(visible).SingleOrDefault(s => s.Value.Label.ToString() == "Words")?.Value.Content;

            bool visible(Drawable drawable)
            {
                for (Drawable? d = drawable; d != null && d != shown; d = d.Parent)
                {
                    if (d.Alpha == 0)
                        return false;
                }

                return true;
            }
        }

        private class UnplayableWorkingBeatmap : TestWorkingBeatmap
        {
            public UnplayableWorkingBeatmap(IBeatmap beatmap, AudioManager audio)
                : base(beatmap, audioManager: audio)
            {
            }

            public override IBeatmap GetPlayableBeatmap(IRulesetInfo ruleset, IReadOnlyList<Mod> mods, CancellationToken token) => throw new InvalidOperationException("test");
        }

        [Test]
        public void TestPolyglotPaceRefreshesForModCombinationsAndLiveRateChanges()
        {
            AddStep("show Japanese map metrics", () =>
            {
                SelectedMods.Value = Array.Empty<Mod>();
                var map = new TypeBeatBeatmap();
                map.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
                map.Metadata.Language = BeatmapLanguage.Japanese;
                var line = new LyricLine
                {
                    RawText = string.Concat(Enumerable.Repeat("shi!", 20)), StartTime = 0, EndTime = 6000, SingEndTime = 6000,
                    Units = new[] { new TimedUnit
                    {
                        Text = string.Concat(Enumerable.Repeat("shi!", 20)), Original = string.Concat(Enumerable.Repeat("し！", 20)),
                        StartTime = 0, EndTime = 6000,
                    } },
                };
                map.HitObjects.Add(new TypeBeatHitObject { Line = line, StartTime = 0 });
                Beatmap.Value = CreateWorkingBeatmap(map);
                Child = new FillFlowContainer
                {
                    Width = 700, AutoSizeAxes = Axes.Y, Direction = FillDirection.Vertical,
                    Children = new Drawable[]
                    {
                        display = new BeatmapTitleWedge.DifficultyDisplay(),
                        metadata = new BeatmapMetadataWedge(),
                    },
                };
                metadata.Show();
            });
            AddUntilStep("nomod average loaded on both panels", () => metric("Average WPM")?.Value.Content == "120" && paceValues().LastOrDefault() == "120 WPM");
            foreach (var selection in new (Mod[] Mods, string Average)[]
            {
                (new Mod[] { new TypeBeatModLiterate() }, "160"),
                (new Mod[] { new TypeBeatModLiterate(), new TypeBeatModPolyglot() }, "120"),
                (new Mod[] { new TypeBeatModPolyglot() }, "80"),
                (new Mod[] { new TypeBeatModLiterate() }, "160"),
                (Array.Empty<Mod>(), "120"),
            })
            {
                AddStep("select " + string.Join("+", selection.Mods.Select(mod => mod.Acronym)), () => SelectedMods.Value = selection.Mods);
                AddUntilStep("both averages refresh to " + selection.Average, () => metric("Average WPM")?.Value.Content == selection.Average
                    && paceValues().LastOrDefault() == selection.Average + " WPM");
            }
            var rateMod = new TypeBeatModDoubleTime();
            AddStep("select Polyglot and custom rate", () => SelectedMods.Value = new Mod[] { new TypeBeatModPolyglot(), rateMod });
            AddUntilStep("1.5x loaded", () => metric("Average WPM")?.Value.Content == "120" && paceValues().LastOrDefault() == "120 WPM");
            string[] previousPace = Array.Empty<string>();
            foreach (double rate in new[] { 1.25, 1.75 })
            {
                AddStep("adjust rate to " + rate, () =>
                {
                    previousPace = paceValues();
                    rateMod.SpeedChange.Value = rate;
                });
                AddUntilStep("all pace figures refresh live", () => paceValues().Length == 3
                    && paceValues().Zip(previousPace).All(pair => pair.First != pair.Second)
                    && paceValues().Last() == (80 * rate).ToString("0") + " WPM"
                    && metric("Average WPM")?.Value.Content == (80 * rate).ToString("0")
                    && metric("Target WPM")?.Value.Content + " WPM" == paceValues()[1]);
            }
            AddStep("restore no mods", () => SelectedMods.Value = Array.Empty<Mod>());
        }

        /// <summary>
        /// The map is converted in the background, and a rate chosen meanwhile is read off it, not off the one shown before.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TestARateChosenWhileTheNextMapLoadsIsReadOffThatMap(bool classic)
        {
            SlowWorkingBeatmap next = null!;

            AddStep("show a map", () =>
            {
                SelectedMods.Value = Array.Empty<Mod>();
                Beatmap.Value = CreateWorkingBeatmap(oneLine(6000));

                VisibilityContainer wedge = classic ? new Classic.BeatmapMetadataWedge() : new BeatmapMetadataWedge();
                Child = new Container { Width = 700, AutoSizeAxes = Axes.Y, Child = wedge };
                wedge.Show();
            });
            AddUntilStep("its average", average, () => Is.EqualTo("120 WPM"));

            AddStep("select one that takes long to load", () => Beatmap.Value = next = new SlowWorkingBeatmap(oneLine(12000), Audio));
            AddUntilStep("it is loading", () => next.Asked.IsSet);
            AddStep("select double time", () => SelectedMods.Value = new Mod[] { new TypeBeatModDoubleTime() });
            AddWaitStep("wait", 10);
            AddStep("it has loaded", () => next.Loaded.Set());
            AddUntilStep("its average at that rate", average, () => Is.EqualTo("90 WPM"));

            AddStep("restore no mods", () => SelectedMods.Value = Array.Empty<Mod>());

            string? average() => this.ChildrenOfType<OsuSpriteText>().Select(t => t.Text.ToString()).LastOrDefault(t => t.EndsWith(" WPM", StringComparison.Ordinal));

            static TypeBeatBeatmap oneLine(double length)
            {
                string text = string.Concat(Enumerable.Repeat("test ", 12)).Trim() + "s";
                var map = new TypeBeatBeatmap();
                map.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
                map.HitObjects.Add(new TypeBeatHitObject
                {
                    Line = new LyricLine
                    {
                        RawText = text, StartTime = 0, EndTime = length, SingEndTime = length,
                        Units = new[] { new TimedUnit { Text = text, StartTime = 0, EndTime = length } },
                    },
                });
                return map;
            }
        }

        private class SlowWorkingBeatmap : TestWorkingBeatmap
        {
            public readonly ManualResetEventSlim Asked = new ManualResetEventSlim();
            public readonly ManualResetEventSlim Loaded = new ManualResetEventSlim();

            public SlowWorkingBeatmap(IBeatmap beatmap, AudioManager audio)
                : base(beatmap, audioManager: audio)
            {
            }

            public override IBeatmap GetPlayableBeatmap(IRulesetInfo ruleset, IReadOnlyList<Mod> mods, CancellationToken token)
            {
                Asked.Set();
                Loaded.Wait(20000);
                return base.GetPlayableBeatmap(ruleset, mods, CancellationToken.None);
            }
        }

        [Test]
        public void TestLanguageIsTheFirstMapperTag()
        {
            showTags("map with a language and tags", BeatmapLanguage.Japanese, "edm synth");
            AddUntilStep("language leads the tags", () => tagItems().SequenceEqual(new[] { "Japanese", "edm", "synth" }));
            showTags("map without a language", BeatmapLanguage.Unspecified, "edm synth");
            AddUntilStep("only the tags", () => tagItems().SequenceEqual(new[] { "edm", "synth" }));
            showTags("map with a language only", BeatmapLanguage.Japanese, string.Empty);
            AddUntilStep("only the language", () => tagItems().SequenceEqual(new[] { "Japanese" }));
        }

        [Test]
        public void TestTagsAndPaceStayDroppedDownAcrossMaps()
        {
            float open = 0;
            AddStep("as on a first visit", () => config.GetBindable<bool>(OsuSetting.SongSelectMetadataExpanded).SetDefault());
            showTags("map", BeatmapLanguage.Japanese, "edm synth");
            AddUntilStep("tags loaded", () => tagItems().Length == 3);
            AddUntilStep("open at first, tags reachable", tagsReachable);
            AddStep("close", () =>
            {
                open = metadata.DrawHeight;
                metadata.ChildrenOfType<BeatmapMetadataWedge.DropdownButton>().Single().TriggerClick();
            });
            AddUntilStep("closed, tags take no clicks", () => metadata.DrawHeight < open && !tagsReachable());
            AddStep("select another map", () => Beatmap.Value = workingWith(BeatmapLanguage.Unspecified, "jazz"));
            AddUntilStep("its tags are shown", () => tagItems().SequenceEqual(new[] { "jazz" }));
            AddAssert("still closed", () => !tagsReachable());
            AddStep("open", () => metadata.ChildrenOfType<BeatmapMetadataWedge.DropdownButton>().Single().TriggerClick());
            AddUntilStep("open again", () => metadata.DrawHeight == open && tagsReachable());
        }

        [Test]
        public void TestTheDropdownComesBackAsItWasLeft()
        {
            AddStep("as on a first visit", () => config.GetBindable<bool>(OsuSetting.SongSelectMetadataExpanded).SetDefault());
            showTags("map", BeatmapLanguage.Japanese, "edm synth");
            AddUntilStep("open", tagsReachable);
            AddStep("close it", () => metadata.ChildrenOfType<BeatmapMetadataWedge.DropdownButton>().Single().TriggerClick());
            AddUntilStep("closed", () => !tagsReachable());
            showTags("map again, as on the next visit", BeatmapLanguage.Japanese, "edm synth");
            AddUntilStep("tags loaded", () => tagItems().Length == 3);
            AddAssert("still closed", () => !tagsReachable());
            AddStep("open it", () => metadata.ChildrenOfType<BeatmapMetadataWedge.DropdownButton>().Single().TriggerClick());
            AddUntilStep("open", tagsReachable);
            showTags("map once more", BeatmapLanguage.Japanese, "edm synth");
            AddUntilStep("tags loaded", () => tagItems().Length == 3);
            AddUntilStep("open as it was left", tagsReachable);
        }

        // Whether a click on the middle of the first tag would reach it, through every container that clips it.
        private bool tagsReachable()
        {
            Drawable tag = metadata.ChildrenOfType<OsuHoverContainer>().First(c => c.ChildrenOfType<OsuSpriteText>().Any());
            var centre = tag.ScreenSpaceDrawQuad.Centre;

            for (CompositeDrawable? parent = tag.Parent; parent != null && parent != metadata; parent = parent.Parent)
            {
                if (parent is Container { Masking: true } && !parent.ReceivePositionalInputAt(centre))
                    return false;
            }

            return true;
        }

        private void showTags(string description, BeatmapLanguage language, string tags) => AddStep($"show {description}", () =>
        {
            SelectedMods.Value = Array.Empty<Mod>();
            Beatmap.Value = workingWith(language, tags);
            Child = new Container { Width = 700, AutoSizeAxes = Axes.Y, Child = metadata = new BeatmapMetadataWedge() };
            metadata.Show();
        });

        private WorkingBeatmap workingWith(BeatmapLanguage language, string tags)
        {
            var map = new TypeBeatBeatmap();
            map.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            map.Metadata.Language = language;
            map.Metadata.Tags = tags;
            return CreateWorkingBeatmap(map);
        }

        private string[] tagItems() => metadata.ChildrenOfType<OsuHoverContainer>().SelectMany(c => c.ChildrenOfType<OsuSpriteText>())
            .Select(t => t.Text.ToString()).ToArray();

        private string[] paceValues() => metadata.ChildrenOfType<BeatmapMetadataWedge.TypingPaceDisplay>()
            .SelectMany(p => p.ChildrenOfType<OsuSpriteText>()).Select(t => t.Text.ToString()).Where(t => t.EndsWith(" WPM", StringComparison.Ordinal)).ToArray();

        private BeatmapTitleWedge.StatisticDifficulty? metric(string label)
            => display?.ChildrenOfType<BeatmapTitleWedge.StatisticDifficulty>().SingleOrDefault(s => s.Value.Label.ToString() == label);

        private static double number(string text) => double.Parse(text, CultureInfo.InvariantCulture);
    }
}

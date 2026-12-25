// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input.Events;
using osu.Framework.Input.States;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Mods;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Tests.Beatmaps;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The per-beatmap availability hook (backlog 331) in the mod select overlay song select uses: on a
    /// map with no original-script lyrics the Polyglot panel is still shown, marked unavailable, and a
    /// click does not select it; on a map with originals it selects like any other mod.
    /// </summary>
    public partial class TestScenePolyglotModSelect : OsuTestScene
    {
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Green);

        private UserModSelectOverlay overlay = null!;

        private static IBeatmap beatmap(RulesetInfo ruleset, bool withOriginals)
        {
            var map = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };
            map.BeatmapInfo.Ruleset = ruleset;

            var line = new LyricLine
            {
                RawText = "privet",
                StartTime = 0,
                EndTime = 2000,
                SingEndTime = 2000,
                Units = new[] { new TimedUnit { Text = "privet", StartTime = 0, EndTime = 2000, Original = withOriginals ? "привет" : null } },
            };

            map.HitObjects.Add(new TypeBeatHitObject { StartTime = 0, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word });
            return map;
        }

        private void create(bool withOriginals)
        {
            AddStep("create overlay", () =>
            {
                SelectedMods.Value = Array.Empty<Mod>();
                Ruleset.Value = new TypeBeatRuleset().RulesetInfo;
                Beatmap.Value = CreateWorkingBeatmap(beatmap(Ruleset.Value, withOriginals));

                Child = overlay = new UserModSelectOverlay
                {
                    RelativeSizeAxes = Axes.Both,
                    State = { Value = Visibility.Visible },
                    Beatmap = { Value = Beatmap.Value },
                    SelectedMods = { BindTarget = SelectedMods },
                };
            });

            AddUntilStep("polyglot panel loaded", () => polyglotPanel != null);
        }

        private ModPanel? polyglotPanel => overlay.ChildrenOfType<ModPanel>().SingleOrDefault(p => p.Mod is TypeBeatModPolyglot);

        private ModState polyglotState => overlay.AllAvailableMods.Single(s => s.Mod is TypeBeatModPolyglot);

        [Test]
        public void TestRankingFollowsTheLanguageWhenChangingMaps()
        {
            ModSelectFooterContent footer = null!;
            create(withOriginals: true);
            AddStep("create ranking footer", () =>
            {
                footer = (ModSelectFooterContent)overlay.CreateFooterContent();
                Add(footer);
                footer.Show();
            });
            AddStep("select Polyglot", () => polyglotPanel!.TriggerClick());
            AddUntilStep("selected", () => SelectedMods.Value.Any(m => m is TypeBeatModPolyglot));
            AddUntilStep("ranking footer loaded", () => footer.ChildrenOfType<RankingInformationDisplay>().Any());
            foreach (var language in new[] { BeatmapLanguage.Japanese, BeatmapLanguage.Chinese, BeatmapLanguage.Russian, BeatmapLanguage.Korean, BeatmapLanguage.French })
            {
                AddStep("switch to " + language, () =>
                {
                    var map = beatmap(Ruleset.Value, withOriginals: true);
                    map.BeatmapInfo.Metadata.Language = language;
                    Beatmap.Value = CreateWorkingBeatmap(map);
                    overlay.Beatmap.Value = Beatmap.Value;
                });
                AddUntilStep("ranking reflects " + language, () => footer.ChildrenOfType<RankingInformationDisplay>().Single().Ranked.Value
                    == (language is not (BeatmapLanguage.Chinese or BeatmapLanguage.Korean)));
                AddAssert("Polyglot stays selected", () => SelectedMods.Value.Any(m => m is TypeBeatModPolyglot));
            }
        }

        /// <summary>
        /// Song select changes the map with the panel closed. Whether the map has originals takes reading it, which is not worth waiting for then.
        /// </summary>
        [Test]
        public void TestMapIsNotReadWhileThePanelIsClosed()
        {
            CountingWorkingBeatmap working = null!;
            create(withOriginals: true);

            AddStep("close it", () => overlay.Hide());
            AddStep("change map", () => overlay.Beatmap.Value = working = new CountingWorkingBeatmap(beatmap(Ruleset.Value, withOriginals: false)));
            AddAssert("map was not read", () => working.Reads, () => Is.Zero);
            AddStep("open it", () => overlay.Show());
            AddAssert("marked unavailable", () => !polyglotState.AvailableForBeatmap.Value);
        }

        private class CountingWorkingBeatmap : TestWorkingBeatmap
        {
            public int Reads;

            public CountingWorkingBeatmap(IBeatmap beatmap)
                : base(beatmap)
            {
            }

            protected override IBeatmap GetBeatmap()
            {
                Reads++;
                return base.GetBeatmap();
            }
        }

        [Test]
        public void TestUnavailableOnAMapWithoutOriginals()
        {
            create(withOriginals: false);

            AddAssert("marked unavailable", () => !polyglotState.AvailableForBeatmap.Value);
            AddAssert("still shown", () => polyglotState.Visible);
            AddStep("click it", () => polyglotPanel!.TriggerClick());
            AddAssert("not selected", () => !SelectedMods.Value.Any(m => m is TypeBeatModPolyglot));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestEnterInTheSearchOnlySelectsAnAvailableMod(bool withOriginals)
        {
            create(withOriginals);

            AddStep("select Shorthand", () => overlay.AllAvailableMods.Single(s => s.Mod is TypeBeatModShorthand).Active.Value = true);
            AddUntilStep("selected", () => SelectedMods.Value.Any(m => m is TypeBeatModShorthand));
            AddStep("search for Polyglot", () => overlay.SearchTerm = "polyglot");
            AddUntilStep("its panel is the match", () => polyglotState.Preselected.Value);
            AddStep("press Enter", () => overlay.OnPressed(new KeyBindingPressEvent<GlobalAction>(new InputState(), GlobalAction.Select)));

            if (withOriginals)
                AddUntilStep("Polyglot took its place", () => SelectedMods.Value.Single() is TypeBeatModPolyglot);
            else
            {
                AddWaitStep("let the selection settle", 3);
                AddAssert("Polyglot is not selected", () => !polyglotState.Active.Value);
                AddAssert("Shorthand still is", () => SelectedMods.Value.Single() is TypeBeatModShorthand);
            }
        }

        [Test]
        public void TestAvailableOnAMapWithOriginals()
        {
            create(withOriginals: true);

            AddAssert("marked available", () => polyglotState.AvailableForBeatmap.Value);
            AddStep("click it", () => polyglotPanel!.TriggerClick());
            AddUntilStep("selected", () => SelectedMods.Value.Any(m => m is TypeBeatModPolyglot));
        }
    }
}

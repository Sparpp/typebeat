// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using NUnit.Framework;
using osu.Framework.Graphics;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// What the live pp counter itself shows before the first judgement: a number, or the dash.
    /// </summary>
    public partial class TestSceneTypeBeatPpCounter : OsuTestScene
    {
        private TypeBeatPpCounter counter = null!;

        [TestCase(BeatmapOnlineStatus.None)]
        [TestCase(BeatmapOnlineStatus.WIP)]
        [TestCase(BeatmapOnlineStatus.Loved)]
        [TestCase(BeatmapOnlineStatus.Ranked)]
        public void TestTheNumberShowsWhateverTheMapStatus(BeatmapOnlineStatus status)
        {
            create(status);
            AddAssert("shows a number", () => counter.DisplayedText == "0");
        }

        [TestCase(BeatmapOnlineStatus.Ranked)]
        [TestCase(BeatmapOnlineStatus.Pending)]
        public void TestUnrankedModShowsTheDash(BeatmapOnlineStatus status)
        {
            create(status, new TypeBeatModLiterate(), new TypeBeatModMashing());
            AddAssert("shows the dash", () => counter.DisplayedText == TypeBeatHudOverlay.INELIGIBLE_TEXT);
        }

        private void create(BeatmapOnlineStatus status, params Mod[] mods)
        {
            AddStep("create counter", () => Child = new DependencyProvidingContainer
            {
                RelativeSizeAxes = Axes.Both,
                CachedDependencies = new (Type, object)[]
                {
                    (typeof(IBeatmap), PerformancePointsHudTest.playable(status)),
                    (typeof(IReadOnlyList<Mod>), mods),
                },
                Child = counter = new TypeBeatPpCounter(),
            });
            AddUntilStep("loaded", () => counter.IsLoaded);
        }
    }
}

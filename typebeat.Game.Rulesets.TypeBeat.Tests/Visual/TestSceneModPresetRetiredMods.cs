// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using typebeat.Game.Database;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Mods;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A preset can name a mod that has left the game since. A play with it would not be submitted, and nothing in the mod screen turns it off.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneModPresetRetiredMods : OsuTestScene
    {
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Green);

        private ModPresetPanel panel = null!;

        [Test]
        public void TestTheOtherModsAreApplied()
        {
            showPreset(new TypeBeatModLegacyFletcher(), new TypeBeatModFlashlight());

            AddStep("pick it", () => panel.Toggle());
            AddAssert("only the mod of today is on", () => SelectedMods.Value.Single(), Is.InstanceOf<TypeBeatModFlashlight>);
            AddAssert("the preset shows as picked", () => panel.Active.Value);

            AddStep("pick it again", () => panel.Toggle());
            AddAssert("no mod is on", () => SelectedMods.Value, () => Is.Empty);
        }

        [Test]
        public void TestAPresetWithNothingLeftIsNeverPicked()
        {
            showPreset(new TypeBeatModLegacyFletcher());

            AddAssert("not picked without mods", () => !panel.Active.Value);
            AddStep("pick it", () => panel.Toggle());
            AddAssert("no mod is on", () => SelectedMods.Value, () => Is.Empty);
        }

        private void showPreset(params Mod[] mods) => AddStep("show the preset", () =>
        {
            SelectedMods.Value = Array.Empty<Mod>();
            Child = panel = new ModPresetPanel(new ModPreset { Name = "old", Ruleset = new TypeBeatRuleset().RulesetInfo, Mods = mods }.ToLiveUnmanaged());
        });
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Settings;
using typebeat.Game.Overlays.Settings.Sections;
using typebeat.Game.Overlays.Settings.Sections.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Backlog 479: the ruleset's settings live inside Settings &gt; Gameplay rather than in a
    /// "Gameplay -&gt; type!beat" section and sidebar entry of their own, and the visual feedback and
    /// timing tint controls left Experimental for them. Checked on the real overlay: where each control
    /// ends up, and that navigation and the search still reach them there.
    /// </summary>
    public partial class TestSceneSettingsGameplayHome : OsuTestScene
    {
        private SettingsOverlay settings = null!;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("open the settings", () =>
            {
                Child = settings = new SettingsOverlay
                {
                    State = { Value = Visibility.Visible },
                };
            });

            AddUntilStep("sections loaded", () => settings.SectionsContainer.Any() && settings.ChildrenOfType<TypeBeatSettingsSubsection>().SingleOrDefault()?.IsLoaded == true);
            AddUntilStep("sidebar loaded", () => settings.ChildrenOfType<SidebarIconButton>().Count() == settings.SectionsContainer.Children.Count);
        }

        [Test]
        public void TestShowAtControlReachesTheRulesetSettingsInGameplay()
        {
            AddStep("scroll away to the bottom", () => settings.SectionsContainer.ScrollTo(settings.SectionsContainer.Last()));
            AddUntilStep("away from Gameplay", () => settings.CurrentSection.Value != gameplay);

            AddStep("show the ruleset's settings", () => settings.ShowAtControl<TypeBeatSettingsSubsection>());
            AddUntilStep("Gameplay is the current section", () => settings.CurrentSection.Value == gameplay);
        }

        [Test]
        public void TestShowAtControlStillReachesExperimental()
        {
            AddStep("show Experimental", () => settings.ShowAtControl<ExperimentalSection>());
            AddUntilStep("Experimental is the current section", () => settings.CurrentSection.Value == experimental);
        }

        [Test]
        public void TestSearchFindsAMovedControlUnderGameplay()
        {
            search("sync metric");

            AddUntilStep("the sync metric shows", () => shown(control("Show sync metric")));
            AddUntilStep("inside Gameplay", () => shown(gameplay) && control("Show sync metric").FindClosestParent<SettingsSection>() == gameplay);
            AddUntilStep("Experimental has nothing to show", () => !shown(experimental));

            search("tint typed");

            AddUntilStep("the timing tint switch shows", () => shown(control(TypeBeatSettingsSubsection.TIMING_TINT_CAPTION)));
            AddUntilStep("and its unmatched sibling hides", () => !shown(control(TypeBeatSettingsSubsection.TIMING_TINT_LATE_COLOUR_CAPTION)));
        }

        [Test]
        public void TestSearchingTheRulesetNameShowsItsSettings()
        {
            search(new TypeBeatRuleset().RulesetInfo.Name);

            AddUntilStep("the ruleset's settings show in Gameplay", () => shown(gameplay) && shown(control("Space to skip current word")) && shown(control("Show sync metric")));
        }

        private GameplaySection gameplay => settings.SectionsContainer.OfType<GameplaySection>().Single();

        private ExperimentalSection experimental => settings.SectionsContainer.OfType<ExperimentalSection>().Single();

        // The key binding sub-panel is a SettingsPanel with a search box of its own.
        private void search(string term) => AddStep($"search '{term}'", () => settings.ChildrenOfType<SettingsSearchTextBox>().Single(t => t.FindClosestParent<SettingsPanel>() == settings).Current.Value = term);

        /// <summary>The settings row for <paramref name="caption"/>, wherever it is.</summary>
        private Drawable control(string caption) => settings.ChildrenOfType<SettingsItemV2>().Single(i => i.Control.FilterTerms.Any(t => t.ToString() == caption));

        /// <summary>Present itself and through every parent up to the overlay.</summary>
        private bool shown(Drawable drawable)
        {
            for (Drawable? d = drawable; d != null && d != settings; d = d.Parent)
            {
                if (!d.IsPresent)
                    return false;
            }

            return true;
        }
    }
}

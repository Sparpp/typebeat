// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Overlays.Settings;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Pins the contents of Settings &gt; Experimental. The section itself holds nothing: it loops the
    /// available rulesets asking each for <c>CreateExperimentalSettings()</c>, so a ruleset that stops
    /// answering leaves an empty section on screen rather than failing anywhere. These assertions are
    /// what makes that silent, and dropping one of the controls, loud.
    ///
    /// The controls are built through <c>BuildControls</c> rather than by loading the subsection: the
    /// dependency loader needs a game host, and all this needs to know is which controls exist.
    /// </summary>
    [TestFixture]
    public class ExperimentalSettingsTest
    {
        [Test]
        public void TypeBeatAnswersTheExperimentalSettingsHook()
        {
            var ruleset = new TypeBeatRuleset();

            Assert.That(ruleset.CreateExperimentalSettings(), Is.InstanceOf<TypeBeatExperimentalSettingsSubsection>(),
                "the Experimental section is empty unless the ruleset hands it a subsection");
        }

        /// <summary>The keyboard hitsounds switch lives in Settings > Audio, per character by default, bound to its setting.</summary>
        [Test]
        public void TheAudioSubsectionHoldsTheKeyboardHitsounds()
        {
            var ruleset = new TypeBeatRuleset();
            var subsection = (TypeBeatAudioSettingsSubsection)ruleset.CreateAudioSettings()!;

            using (var config = new TypeBeatRulesetConfigManager(null, ruleset.RulesetInfo))
            {
                var hitsounds = subsection.BuildControls(config).OfType<SettingsItemV2>().Select(c => c.Control)
                                          .OfType<FormTriStateSwitch<KeyboardHitsoundMode>>().Single();

                Assert.That(hitsounds.Current.Value, Is.EqualTo(KeyboardHitsoundMode.PerCharacter));
                hitsounds.Current.Value = KeyboardHitsoundMode.Off;
                Assert.That(config.Get<KeyboardHitsoundMode>(TypeBeatRulesetSetting.KeyboardHitsoundMode), Is.EqualTo(KeyboardHitsoundMode.Off));
            }
        }

        /// <summary>
        /// Everything still on trial in the section: the local auto-aligner's high-accuracy tier (its
        /// on/off switch was hidden by backlog 381 and deleted by backlog 413, so it must NOT be
        /// listed) and the two install buttons.
        ///
        /// <para>Everything else that used to be listed here settled and moved to the ruleset's own
        /// settings in Settings &gt; Gameplay: the four typing behaviours first, then (backlog 479) the
        /// sync metric, pace bar reveal, judgement-coloured bars, the push warning edges and the
        /// timing tint, pinned by <c>TypeBeatSettingsTest</c>.</para>
        /// </summary>
        [Test]
        public void TheOnTrialSettingsAreAllPresent()
        {
            var ruleset = new TypeBeatRuleset();
            var subsection = (TypeBeatExperimentalSettingsSubsection)ruleset.CreateExperimentalSettings()!;

            using (var config = new TypeBeatRulesetConfigManager(null, ruleset.RulesetInfo))
            {
                var controls = subsection.BuildControls(config);

                Assert.That(controls.OfType<SettingsItemV2>().Select(c => c.Control).OfType<FormCheckBox>().Select(c => c.Caption.ToString()), Is.EqualTo(new[]
                {
                    TypeBeatExperimentalSettingsSubsection.HIGH_QUALITY_CAPTION,
                }), "backlog 413 deleted the 'Use local auto-aligner' switch: the install is the opt-in");

                // The keyboard hitsounds settled into Settings > Audio.
                Assert.That(controls.OfType<SettingsItemV2>().Select(c => c.Control).OfType<FormTriStateSwitch<KeyboardHitsoundMode>>(), Is.Empty);

                Assert.That(controls.OfType<SettingsCheckbox>(), Is.Empty, "all experimental toggles use the shared form UI");

                // OFF: the full tier makes every import about four times slower, a cost the
                // player opts into.
                var qualityCheckbox = controls.OfType<SettingsItemV2>().Select(c => c.Control).OfType<FormCheckBox>()
                                              .Single(c => c.Caption.ToString() == TypeBeatExperimentalSettingsSubsection.HIGH_QUALITY_CAPTION);

                Assert.That(qualityCheckbox.Current.Value, Is.False);

                // Bound to the setting the importer reads, not to a copy: ticking it reaches config.
                qualityCheckbox.Current.Value = true;
                Assert.That(config.Get<bool>(TypeBeatRulesetSetting.LocalAlignerHighQuality), Is.True);

                var buttons = controls.OfType<Container>().Select(c => c.Child).OfType<FormButton>().ToArray();

                // ILocalAlignerManager is resolved CanBeNull and is absent here, exactly as it is in a
                // headless scene: the buttons must go dead rather than throw on a click nothing services.
                Assert.That(buttons, Has.Length.EqualTo(2), "the two install buttons");
                Assert.That(buttons.All(b => !b.Enabled.Value), Is.True);
            }
        }
    }
}

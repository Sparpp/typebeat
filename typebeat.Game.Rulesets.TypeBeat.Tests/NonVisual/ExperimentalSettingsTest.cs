// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Overlays.Settings;
using typebeat.Game.Overlays.Settings.Sections;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.ImportLyrics;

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

        /// <summary>
        /// Backlog 479: the "Visual feedback" and "Timing tint" groups settled and moved to the
        /// ruleset's own settings in Settings &gt; Gameplay. What is left here is the "Lyric timing"
        /// group and the "Sound" group (the keyboard hitsounds, on trial), and none of the moved
        /// controls may come back (their home is pinned by
        /// <c>TypeBeatSettingsTest.TheSettingsMovedFromExperimentalKeepTheirWiring</c>).
        /// </summary>
        [Test]
        public void OnlyLyricTimingAndSoundAreLeftHere()
        {
            var ruleset = new TypeBeatRuleset();
            var subsection = (TypeBeatExperimentalSettingsSubsection)ruleset.CreateExperimentalSettings()!;

            using (var config = new TypeBeatRulesetConfigManager(null, ruleset.RulesetInfo))
            {
                var controls = subsection.BuildControls(config);

                Assert.That(controls.OfType<OsuSpriteText>().Select(t => t.Text.ToString()), Is.EqualTo(new[] { LocalAlignerVersion.SETTINGS_HEADING, TypeBeatExperimentalSettingsSubsection.SOUND_HEADING }));

                var terms = controls.OfType<SettingsItemV2>().SelectMany(c => c.Control.FilterTerms).Select(t => t.ToString()).ToArray();

                foreach (string caption in new[]
                         {
                             "Show sync metric",
                             "Pace bar reveal",
                             "Colour typed-letter bars by judgement",
                             "Red screen edges before forced line changes",
                             TypeBeatSettingsSubsection.TIMING_TINT_CAPTION,
                             TypeBeatSettingsSubsection.TIMING_TINT_MIN_CAPTION,
                             TypeBeatSettingsSubsection.TIMING_TINT_MAX_CAPTION,
                             TypeBeatSettingsSubsection.TIMING_TINT_EARLY_COLOUR_CAPTION,
                             TypeBeatSettingsSubsection.TIMING_TINT_LATE_COLOUR_CAPTION,
                         })
                {
                    Assert.That(terms, Does.Not.Contain(caption), $"'{caption}' moved to Settings > Gameplay");
                }
            }
        }

        /// <summary>
        /// Everything still on trial in the section: the local auto-aligner's high-accuracy tier (its
        /// on/off switch was hidden by backlog 381 and deleted by backlog 413, so it must NOT be
        /// listed) and the two install buttons. Pinned by their labels because that is the only thing
        /// a player sees.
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

                // Backlog 499: the keyboard hitsounds are a three-way switch, off by default, bound to the
                // setting KeyboardHitsounds reads.
                var hitsounds = controls.OfType<SettingsItemV2>().Select(c => c.Control).OfType<FormTriStateSwitch<KeyboardHitsoundMode>>().Single();

                Assert.That(hitsounds.Caption.ToString(), Is.EqualTo(TypeBeatExperimentalSettingsSubsection.KEYBOARD_HITSOUNDS_CAPTION));
                Assert.That(hitsounds.Current.Value, Is.EqualTo(KeyboardHitsoundMode.Off));
                Assert.That(TriStateSwitch<KeyboardHitsoundMode>.VALUES, Is.EqualTo(new[] { KeyboardHitsoundMode.Off, KeyboardHitsoundMode.PerSyllable, KeyboardHitsoundMode.PerCharacter }),
                    "left to right: off, per syllable, per character");
                hitsounds.Current.Value = KeyboardHitsoundMode.PerCharacter;
                Assert.That(config.Get<KeyboardHitsoundMode>(TypeBeatRulesetSetting.KeyboardHitsoundMode), Is.EqualTo(KeyboardHitsoundMode.PerCharacter));

                Assert.That(controls.OfType<SettingsCheckbox>(), Is.Empty, "all experimental toggles use the shared form UI");

                // OFF: the full tier makes every import about four times slower, a cost the
                // player opts into.
                var qualityCheckbox = controls.OfType<SettingsItemV2>().Select(c => c.Control).OfType<FormCheckBox>()
                                              .Single(c => c.Caption.ToString() == TypeBeatExperimentalSettingsSubsection.HIGH_QUALITY_CAPTION);

                Assert.That(qualityCheckbox.Current.Value, Is.False);

                // Bound to the setting the importer reads, not to a copy: ticking it reaches config.
                qualityCheckbox.Current.Value = true;
                Assert.That(config.Get<bool>(TypeBeatRulesetSetting.LocalAlignerHighQuality), Is.True);

                // The high-accuracy checkbox is meaningless without the installer, so they sit together.
                var buttons = controls.OfType<Container>().Select(c => c.Child).OfType<FormButton>().ToArray();
                var installButton = buttons.First();

                Assert.That(installButton.Caption.ToString(), Is.EqualTo(TypeBeatExperimentalSettingsSubsection.InstallButtonText(null)));

                // Demucs (aligner version 12) right under it, installed on its own.
                Assert.That(buttons.Select(b => b.Caption.ToString()), Is.EqualTo(new[]
                {
                    TypeBeatExperimentalSettingsSubsection.InstallButtonText(null),
                    TypeBeatExperimentalSettingsSubsection.DemucsButtonText(null),
                }));

                // ILocalAlignerManager is resolved CanBeNull and is absent here, exactly as it is in a
                // headless scene: the buttons must go dead rather than throw on a click nothing services.
                Assert.That(buttons.All(b => !b.Enabled.Value), Is.True);
            }
        }

        /// <summary>
        /// The path every aligner sentence names ("Update it in Settings &gt; Experimental &gt; Lyric
        /// timing") is the section's title and the heading the install button sits under, read off the
        /// drawables themselves, so renaming either moves the sentences with it.
        /// </summary>
        [Test]
        public void TheSettingsPathIsTheHeadersOnScreen()
        {
            var ruleset = new TypeBeatRuleset();
            var subsection = (TypeBeatExperimentalSettingsSubsection)ruleset.CreateExperimentalSettings()!;

            using (var config = new TypeBeatRulesetConfigManager(null, ruleset.RulesetInfo))
            {
                var controls = subsection.BuildControls(config);
                int button = Array.FindIndex(controls, c => c is Container { Child: FormButton });
                string heading = controls.Take(button).OfType<OsuSpriteText>().Last().Text.ToString();

                Assert.That(heading, Is.EqualTo(LocalAlignerVersion.SETTINGS_HEADING));
                Assert.That(LocalAlignerVersion.SETTINGS_PATH, Is.EqualTo($"Settings > {new ExperimentalSection().Header} > {heading}"));
            }
        }

        /// <summary>
        /// Backlog 410: a mismatched install keeps automatic alignment off, so the button names both
        /// versions with the verb that fixes it (update an older one, reinstall a newer one) and its
        /// hint says alignment is unavailable until then. A matching one is a plain reinstall.
        /// </summary>
        [Test]
        public void TheButtonSaysAMismatchedAlignerBlocksAlignmentUntilFixed()
        {
            var older = new FakeAlignerManager { IsInstalled = true, InstalledVersion = "8", ShippedVersion = "9" };
            var unversioned = new FakeAlignerManager { IsInstalled = true, InstalledVersion = null, ShippedVersion = "9" };
            var newer = new FakeAlignerManager { IsInstalled = true, InstalledVersion = "10", ShippedVersion = "9" };
            var matching = new FakeAlignerManager { IsInstalled = true, InstalledVersion = "9", ShippedVersion = "9" };

            string update = LocalAlignerVersion.ActionVerb(AlignerVersionStatus.Older);
            string reinstall = LocalAlignerVersion.ActionVerb(AlignerVersionStatus.Newer);

            Assert.That(TypeBeatExperimentalSettingsSubsection.InstallButtonText(older), Does.StartWith(update).And.Contain("v8").And.Contain("v9"));
            Assert.That(TypeBeatExperimentalSettingsSubsection.InstallButtonText(unversioned),
                Does.StartWith(update).And.Contain($"v{LocalAlignerVersion.Display(null)}").And.Contain("v9"));
            Assert.That(TypeBeatExperimentalSettingsSubsection.InstallButtonText(newer), Does.StartWith(reinstall).And.Contain("v10").And.Contain("v9"));
            Assert.That(TypeBeatExperimentalSettingsSubsection.InstallButtonText(matching), Does.StartWith(reinstall).And.Not.Contain("v9"));
        }

        private class FakeAlignerManager : ILocalAlignerManager
        {
            public bool IsInstalled { get; init; }
            public bool NeedsRepair { get; init; }
            public bool DemucsInstalled { get; init; }
            public bool DemucsNeedsRepair { get; init; }
            public string? InstalledDevice => null;
            public bool GpuDetected => false;
            public string? InstalledVersion { get; init; }
            public string? ShippedVersion { get; init; }

            public Task<LyricImportResult> InstallAsync(Action<string> progress, CancellationToken token) => throw new NotSupportedException();
        }
    }
}

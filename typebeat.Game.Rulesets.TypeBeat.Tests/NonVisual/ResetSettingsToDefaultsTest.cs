// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using osu.Framework.Bindables;
using osu.Framework.Development;
using osu.Framework.Platform;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Rulesets.TypeBeat.Configuration;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Maintenance, "Reset settings to defaults": game settings and ruleset settings go back to their
    /// defaults and stay there after a restart, while login and bookkeeping survive.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class ResetSettingsToDefaultsTest
    {
        [Test]
        public void GameSettingsResetButLoginAndBookkeepingAreKept()
        {
            string directory = Path.Combine(Path.GetTempPath(), "typebeat-reset-settings-" + Guid.NewGuid().ToString("N"));

            try
            {
                var storage = new NativeStorage(directory);

                using (var config = new OsuConfigManager(storage))
                {
                    config.SetValue(OsuSetting.UIScale, 1.3f);
                    config.SetValue(OsuSetting.ShowFpsDisplay, true);
                    config.SetValue(OsuSetting.MenuMusic, false);
                    config.SetValue(OsuSetting.Token, "token-value");
                    config.SetValue(OsuSetting.ClientInstance, "0123456789abcdef0123456789abcdef");
                    config.SetValue(OsuSetting.Username, "someone");
                    config.SetValue(OsuSetting.Version, "2026.1025.0");
                    config.SetValue(OsuSetting.ShowFirstRunSetup, false);

                    Assert.That(config.ResetToDefaults(), Is.GreaterThan(0));

                    Assert.Multiple(() =>
                    {
                        Assert.That(config.GetBindable<float>(OsuSetting.UIScale).IsDefault, Is.True);
                        Assert.That(config.GetBindable<bool>(OsuSetting.ShowFpsDisplay).IsDefault, Is.True);
                        Assert.That(config.GetBindable<bool>(OsuSetting.MenuMusic).IsDefault, Is.True);
                        Assert.That(config.Get<string>(OsuSetting.Token), Is.EqualTo("token-value"));
                        Assert.That(config.Get<string>(OsuSetting.ClientInstance), Is.EqualTo("0123456789abcdef0123456789abcdef"));
                        Assert.That(config.Get<string>(OsuSetting.Username), Is.EqualTo("someone"));
                        Assert.That(config.Get<string>(OsuSetting.Version), Is.EqualTo("2026.1025.0"));
                        Assert.That(config.Get<bool>(OsuSetting.ShowFirstRunSetup), Is.False);
                    });

                    // The reset was saved, not only applied in memory.
                    using var reloaded = new OsuConfigManager(storage);
                    Assert.Multiple(() =>
                    {
                        Assert.That(reloaded.GetBindable<float>(OsuSetting.UIScale).IsDefault, Is.True);
                        Assert.That(reloaded.GetBindable<bool>(OsuSetting.ShowFpsDisplay).IsDefault, Is.True);
                        Assert.That(reloaded.Get<string>(OsuSetting.Username), Is.EqualTo("someone"));
                    });
                }
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        /// <summary>
        /// The one-time copy of the effect volume into the hitsound volume is not made again after a reset, over what the player set since.
        /// </summary>
        [Test]
        public void AHitsoundVolumeSetAfterAResetIsKept()
        {
            string directory = Path.Combine(Path.GetTempPath(), "typebeat-reset-settings-" + Guid.NewGuid().ToString("N"));

            try
            {
                using (var config = new OsuConfigManager(new NativeStorage(directory)))
                {
                    config.SeedHitsoundVolume(1);
                    config.ResetToDefaults();
                    config.SetValue(OsuSetting.HitsoundVolume, 0.2);
                    config.Save();
                }

                using var next = new OsuConfigManager(new NativeStorage(directory));
                next.SeedHitsoundVolume(1);
                Assert.That(next.Get<double>(OsuSetting.HitsoundVolume), Is.EqualTo(0.2));
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [Test]
        public void RulesetSettingsReset()
        {
            withStore((settings, ruleset) =>
            {
                using var defaults = new TypeBeatRulesetConfigManager(null, ruleset.RulesetInfo);

                using (var config = new TypeBeatRulesetConfigManager(settings, ruleset.RulesetInfo))
                {
                    config.SetValue(TypeBeatRulesetSetting.SyllableBrightness, 23f);
                    config.SetValue(TypeBeatRulesetSetting.ShowPaceColours, true);
                    config.SetValue(TypeBeatRulesetSetting.JudgementIndicator, JudgementIndicatorMode.FadeIn);
                    config.Save();

                    Assert.That(config.ResetToDefaults(), Is.GreaterThan(0));

                    assertDefaults(config, defaults);

                    using var reloaded = new TypeBeatRulesetConfigManager(settings, ruleset.RulesetInfo);
                    assertDefaults(reloaded, defaults);
                }
            });
        }

        private enum TwoSettings
        {
            Dependent,
            Gate,
        }

        /// <summary>
        /// A setting disabled by another one refuses a new value, so the reset makes a second pass once
        /// the disabling setting is back on its default. Listed dependent-first, so a single pass would
        /// leave it on its stale value.
        /// </summary>
        [Test]
        public void ASettingDisabledByAnotherIsResetOnTheSecondPass()
        {
            var gate = new Bindable<bool>(false) { Value = true };
            var dependent = new BindableFloat(0) { Value = 42 };
            gate.BindValueChanged(e => dependent.Disabled = e.NewValue, true);
            Assert.That(dependent.Disabled, Is.True);

            var store = new[]
            {
                new KeyValuePair<TwoSettings, IBindable>(TwoSettings.Dependent, dependent),
                new KeyValuePair<TwoSettings, IBindable>(TwoSettings.Gate, gate),
            };

            Assert.That(ConfigDefaults.Reset(store, _ => false), Is.EqualTo(2));
            Assert.Multiple(() =>
            {
                Assert.That(gate.Value, Is.False);
                Assert.That(dependent.Disabled, Is.False);
                Assert.That(dependent.Value, Is.Zero);
            });
        }

        /// <summary>
        /// A setting greyed out BY its gate's default (Approach Bar Alignment while Approach bars ship
        /// off, backlog 475) is still put back on its default, and stays greyed out; otherwise the stale
        /// value would return the moment the gate opened.
        /// </summary>
        [Test]
        public void ASettingGreyedOutByADefaultIsStillReset()
        {
            var gate = new Bindable<bool>(false);
            var dependent = new BindableFloat(100) { Value = 25 };
            gate.BindValueChanged(e => dependent.Disabled = !e.NewValue, true);
            Assert.That(dependent.Disabled, Is.True);

            var store = new[]
            {
                new KeyValuePair<TwoSettings, IBindable>(TwoSettings.Dependent, dependent),
                new KeyValuePair<TwoSettings, IBindable>(TwoSettings.Gate, gate),
            };

            Assert.That(ConfigDefaults.Reset(store, _ => false), Is.EqualTo(2));
            Assert.Multiple(() =>
            {
                Assert.That(gate.Value, Is.False);
                Assert.That(dependent.Value, Is.EqualTo(100f));
                Assert.That(dependent.Disabled, Is.True, "still greyed out by the gate's default");
            });
        }

        private static void assertDefaults(TypeBeatRulesetConfigManager config, TypeBeatRulesetConfigManager defaults) => Assert.Multiple(() =>
        {
            Assert.That(config.Get<float>(TypeBeatRulesetSetting.SyllableBrightness), Is.EqualTo(defaults.Get<float>(TypeBeatRulesetSetting.SyllableBrightness)));
            Assert.That(config.Get<bool>(TypeBeatRulesetSetting.ShowPaceColours), Is.EqualTo(defaults.Get<bool>(TypeBeatRulesetSetting.ShowPaceColours)));
            Assert.That(config.Get<JudgementIndicatorMode>(TypeBeatRulesetSetting.JudgementIndicator), Is.EqualTo(defaults.Get<JudgementIndicatorMode>(TypeBeatRulesetSetting.JudgementIndicator)));
        });

        private static void withStore(Action<SettingsStore, TypeBeatRuleset> action)
        {
            using var context = new SynchronousRealmTestContext();
            bool wasUpdateThread = ThreadSafety.IsUpdateThread;
            var updateThreadProperty = typeof(ThreadSafety).GetProperty(nameof(ThreadSafety.IsUpdateThread))!;
            updateThreadProperty.SetValue(null, true);
            string directory = Path.Combine(Path.GetTempPath(), "typebeat-reset-ruleset-" + Guid.NewGuid().ToString("N"));

            try
            {
                using var access = new RealmAccess(new NativeStorage(directory), "client.realm");
                action(new SettingsStore(access), new TypeBeatRuleset());
            }
            finally
            {
                updateThreadProperty.SetValue(null, wasUpdateThread);
                Directory.Delete(directory, true);
            }
        }
    }
}

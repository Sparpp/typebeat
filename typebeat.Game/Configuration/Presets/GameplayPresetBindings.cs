// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Logging;

namespace typebeat.Game.Configuration.Presets
{
    /// <summary>Attaches a schema's keys to the live configs that store them, and writes preset values to them.</summary>
    public static class GameplayPresetBindings
    {
        /// <summary>
        /// The digit <paramref name="setting"/> takes from <paramref name="values"/> (domain values by key, from any
        /// schema): the value snapped into the setting's live domain, or its default where the value is missing or
        /// cannot be read.
        /// </summary>
        public static int DigitFor(LiveGameplaySetting setting, IReadOnlyDictionary<string, object> values) =>
            values.TryGetValue(setting.Key, out object? value) && setting.Domain.DigitOf(value) is int digit ? digit : setting.DefaultDigit;

        /// <summary>
        /// Writes <paramref name="values"/> (domain values by key, from any schema) to <paramref name="settings"/>: each
        /// snapped into its live domain, the default where a value is missing or cannot be read (see
        /// <see cref="DigitFor"/>). Two passes and then a lifted gate for whatever is still greyed out, exactly like
        /// "Reset all settings" (see <see cref="ConfigDefaults.Reset{TLookup}"/>): one covered setting can grey out
        /// another, and a greyed-out setting refuses a value. A gate that PINS a value holds its pin against such a
        /// write itself (the pace colour gradient puts itself back to 0 while approach bars are on), so this never
        /// leaves a combination the config does not allow.
        ///
        /// <para>A setting a lease holds is never lifted (that would fight the lease, and the framework refuses it):
        /// it is returned instead, with the value it was not given, so this never throws and never leaves the
        /// settings half applied. What to do with it is the caller's.</para>
        /// </summary>
        /// <returns>Every setting a lease holds whose own value differs from what it was not given, with that value.</returns>
        public static IReadOnlyList<(LiveGameplaySetting Setting, object Target)> Apply(IReadOnlyList<LiveGameplaySetting> settings, IReadOnlyDictionary<string, object> values)
        {
            var leased = new List<(LiveGameplaySetting Setting, object Target)>();
            var pending = settings.Select(s => (setting: s, target: s.Domain.ValueOf(DigitFor(s, values)))).ToList();

            for (int pass = 0; pass < 2 && pending.Count > 0; pass++)
            {
                var deferred = new List<(LiveGameplaySetting setting, object target)>();

                foreach (var (setting, target) in pending)
                {
                    if (setting.Disabled)
                        deferred.Add((setting, target));
                    else if (!setting.Holds(target))
                        setting.SetValue(target);
                }

                pending = deferred;
            }

            foreach (var (setting, target) in pending)
            {
                if (setting.IsLeased)
                {
                    if (setting.Domain.DigitOf(target) != setting.OwnDigit)
                        leased.Add((setting, target));

                    continue;
                }

                if (setting.Holds(target))
                    continue;

                setting.Disabled = false;
                setting.SetValue(target);
                setting.Disabled = true;
            }

            return leased;
        }

        /// <summary>
        /// Every entry of <paramref name="schema"/> that resolves to a live setting: <c>game:</c> keys in
        /// <paramref name="game"/>, the rest in <paramref name="sources"/> by their prefix (a ruleset's short
        /// name). An entry that does not resolve is left out, and logged: presets then neither encode it
        /// from nor write it to anything, which the coverage test makes sure never ships.
        /// </summary>
        public static IReadOnlyList<LiveGameplaySetting> Resolve(PresetSchema schema, INamedSettingSource game, IReadOnlyDictionary<string, INamedSettingSource?> sources)
        {
            var settings = new List<LiveGameplaySetting>();

            foreach (var entry in schema.Entries)
            {
                int colon = entry.Key.IndexOf(':');
                string source = entry.Key[..colon];
                string name = entry.Key[(colon + 1)..];

                INamedSettingSource? config = source == GameplayPresetSchemas.GAME_SOURCE ? game : sources.GetValueOrDefault(source);
                var bindable = config?.FindSetting(name);
                var setting = bindable == null ? null : LiveGameplaySetting.Create(entry.Key, bindable, entry.Domain);

                if (setting == null)
                {
                    Logger.Log($"Gameplay presets: {entry.Key} ({entry.Domain.Spec}) has no live setting to attach to, so presets leave it alone.", level: LogLevel.Important);
                    continue;
                }

                settings.Add(setting);
            }

            return settings;
        }

        /// <summary>Resolves the ruleset configs by short name, skipping any that cannot be created.</summary>
        public static IReadOnlyDictionary<string, INamedSettingSource?> RulesetSources(IEnumerable<(string ShortName, Func<INamedSettingSource?> Config)> rulesets)
        {
            var sources = new Dictionary<string, INamedSettingSource?>();

            foreach (var (shortName, config) in rulesets)
            {
                try
                {
                    sources[shortName] = config();
                }
                catch (Exception e)
                {
                    Logger.Error(e, $"Gameplay presets could not read the {shortName} ruleset's settings.");
                }
            }

            return sources;
        }
    }
}

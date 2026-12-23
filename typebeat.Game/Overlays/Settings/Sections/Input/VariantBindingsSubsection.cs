// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Input.Bindings;
using osu.Framework.Localisation;
using typebeat.Game.Database;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Rulesets;
using Realms;

namespace typebeat.Game.Overlays.Settings.Sections.Input
{
    public partial class VariantBindingsSubsection : KeyBindingsSubsection
    {
        protected override bool AutoAdvanceTarget => true;

        protected override LocalisableString Header { get; }

        public RulesetInfo Ruleset { get; }
        private readonly int variant;

        public VariantBindingsSubsection(RulesetInfo ruleset, int variant)
        {
            Ruleset = ruleset;
            this.variant = variant;

            var rulesetInstance = ruleset.CreateInstance();

            Header = ruleset.Name;
            Defaults = rulesetInstance.GetDefaultKeyBindings(variant);
        }

        protected override IEnumerable<RealmKeyBinding> GetKeyBindings(Realm realm)
        {
            string rulesetName = Ruleset.ShortName;

            // Only actions that still have a row here. An existing install keeps its saved bindings for actions
            // a ruleset no longer offers, and a rebind would otherwise be reported as conflicting with one of those.
            var shownActions = Defaults.Select(d => (int)d.Action).ToHashSet();

            return realm.All<RealmKeyBinding>()
                        .Where(b => b.RulesetName == rulesetName && b.Variant == variant)
                        .AsEnumerable().Detach()
                        .Where(b => shownActions.Contains(b.ActionInt));
        }

        protected override KeyBindingRow CreateKeyBindingRow(object action, IEnumerable<KeyBinding> defaults)
            => new KeyBindingRow(action)
            {
                AllowMainMouseButtons = true,
                Defaults = defaults.Select(d => d.KeyCombination),
            };
    }
}

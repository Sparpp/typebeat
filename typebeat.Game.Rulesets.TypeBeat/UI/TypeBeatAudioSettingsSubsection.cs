// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Overlays.Settings;
using typebeat.Game.Rulesets.TypeBeat.Configuration;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    /// <summary>
    /// The ruleset's half of Settings > Audio (<see cref="Ruleset.CreateAudioSettings"/>), under the volumes:
    /// the keyboard hitsounds switch (<see cref="KeyboardHitsounds"/>), which settled out of Settings > Experimental.
    /// Only the control moved; the setting behind it is unchanged.
    /// </summary>
    public partial class TypeBeatAudioSettingsSubsection : RulesetSettingsSubsection
    {
        /// <summary>The keyboard hitsounds switch: off, per syllable or per character.</summary>
        public const string KEYBOARD_HITSOUNDS_CAPTION = "Keyboard hitsounds";

        public TypeBeatAudioSettingsSubsection(Ruleset ruleset)
            : base(ruleset)
        {
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            Children = BuildControls((TypeBeatRulesetConfigManager)Config);
        }

        /// <summary>The subsection's controls, against a supplied config so a headless test can read them.</summary>
        internal Drawable[] BuildControls(TypeBeatRulesetConfigManager config) => new Drawable[]
        {
            new SettingsItemV2(new FormTriStateSwitch<KeyboardHitsoundMode>
            {
                Caption = KEYBOARD_HITSOUNDS_CAPTION,
                Current = config.GetBindable<KeyboardHitsoundMode>(TypeBeatRulesetSetting.KeyboardHitsoundMode),
            }),
        };
    }
}

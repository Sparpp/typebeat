// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Localisation;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterfaceV2;

namespace typebeat.Game.Overlays.Settings.Sections
{
    public partial class SecretSettings : SettingsSubsection
    {
        protected override LocalisableString Header => "Secret Settings";

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            Add(new SettingsItemV2(new FormCheckBox
            {
                Caption = "Complete Takeover",
                HintText = "Let SSS replace SS on the results wheel instead of taking 2% from D. Perfect Judgements uses its own wheel.",
                Current = config.GetBindable<bool>(OsuSetting.CompleteTakeover),
            })
            {
                Keywords = new[] { "SSS", "SS", "rank", "results", "wheel", "precision" }
            });

            Add(new SettingsItemV2(new FormSliderBar<double>
            {
                Caption = "X reveal delay",
                HintText = "Wait after the rainbow wheel finishes before X appears and its sound plays.",
                Current = config.GetBindable<double>(OsuSetting.XRevealDelay),
                KeyboardStep = 1,
                LabelFormat = value => value == 0 ? "Instant" : $"{value:0} ms",
            }));

            Add(new SettingsItemV2(new FormSliderBar<double>
            {
                Caption = "Takeover duration",
                HintText = "How long the wheel and badges take to change for SSS and X.",
                Current = config.GetBindable<double>(OsuSetting.RankTakeoverDuration),
                KeyboardStep = 1,
                LabelFormat = value => value == 0 ? "Instant" : $"{value:0} ms",
            }));

            Add(new SettingsItemV2(new FormSliderBar<double>
            {
                Caption = "Badge dropout delay",
                HintText = "Wait before the SS badge falls away during Complete Takeover or the SSS badge falls away when X appears.",
                Current = config.GetBindable<double>(OsuSetting.BadgeDropoutDelay),
                KeyboardStep = 1,
                LabelFormat = value => value == 0 ? "Instant" : $"{value:0} ms",
            }));
        }
    }
}

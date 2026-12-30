// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Localisation;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterfaceV2;

namespace typebeat.Game.Overlays.Settings.Sections
{
    public partial class ResultsExperimentalSettings : SettingsSubsection
    {
        protected override LocalisableString Header => "Results";

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            Add(new SettingsItemV2(new FormCheckBox
            {
                Caption = "SSS takeover",
                HintText = "On a 100% play without Perfect Judgements, let SSS replace the SS badge and its entire wheel segment.",
                Current = config.GetBindable<bool>(OsuSetting.SSSTakeover),
            })
            {
                Keywords = new[] { "rank", "badge", "wheel", "SSS", "takeover" }
            });
        }
    }
}

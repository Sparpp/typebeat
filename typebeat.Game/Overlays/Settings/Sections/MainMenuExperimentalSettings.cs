// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Localisation;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;

namespace typebeat.Game.Overlays.Settings.Sections
{
    /// <summary>
    /// The experimental main menu setting: the classic main menu, with its backgrounds, in place of the current one
    /// (<see cref="Screens.Menu.Legacy.ButtonSystem"/>). Swapped in at once.
    /// </summary>
    public partial class MainMenuExperimentalSettings : SettingsSubsection
    {
        public const string CLASSIC_CAPTION = @"Classic main menu";

        protected override LocalisableString Header => UserInterfaceStrings.MainMenuHeader;

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            Child = new SettingsItemV2(new FormCheckBox
            {
                Caption = CLASSIC_CAPTION,
                Current = config.GetBindable<bool>(OsuSetting.ClassicMainMenu),
            })
            {
                Keywords = new[] { "main menu", "classic", "old", "legacy", "background" }
            };
        }
    }
}

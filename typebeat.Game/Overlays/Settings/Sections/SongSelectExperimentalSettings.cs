// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Localisation;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;

namespace typebeat.Game.Overlays.Settings.Sections
{
    /// <summary>
    /// The experimental song select setting: the classic song select, as it was before the song select rework, in place of the
    /// current one (<see cref="Screens.Select.SongSelectChoice"/>). Taken up the next time song select opens.
    /// </summary>
    public partial class SongSelectExperimentalSettings : SettingsSubsection
    {
        protected override LocalisableString Header => UserInterfaceStrings.SongSelectHeader;

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            Children = new Drawable[]
            {
                new SettingsItemV2(new FormCheckBox
                {
                    Caption = @"Classic song select",
                    Current = config.GetBindable<bool>(OsuSetting.ClassicSongSelect),
                })
                {
                    Keywords = new[] { "song select", "classic", "old", "legacy" }
                },
            };
        }
    }
}

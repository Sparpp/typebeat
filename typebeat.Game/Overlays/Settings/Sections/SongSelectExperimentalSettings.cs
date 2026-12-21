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
    /// The experimental song select settings: the classic song select, as it was before the song select rework, in place of the
    /// current one (<see cref="Screens.Select.SongSelectChoice"/>), swapped in at once; and, in the current one, the difficulties in a
    /// second carousel behind the selected mapset.
    /// </summary>
    public partial class SongSelectExperimentalSettings : SettingsSubsection
    {
        public const string CLASSIC_CAPTION = @"Classic song select";

        public const string DIFFICULTIES_BEHIND_CAPTION = @"Difficulties in a second carousel behind the mapset";

        protected override LocalisableString Header => UserInterfaceStrings.SongSelectHeader;

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            Children = new Drawable[]
            {
                new SettingsItemV2(new FormCheckBox
                {
                    Caption = CLASSIC_CAPTION,
                    Current = config.GetBindable<bool>(OsuSetting.ClassicSongSelect),
                })
                {
                    Keywords = new[] { "song select", "classic", "old", "legacy" }
                },
                new SettingsItemV2(new FormCheckBox
                {
                    Caption = DIFFICULTIES_BEHIND_CAPTION,
                    HintText = @"The selected mapset stays one card in the middle, and its difficulties (even just one) stand in a second "
                               + @"carousel behind it with only their tops showing. Up and down, or a click on a top, pick one. Not in the classic "
                               + @"song select.",
                    Current = config.GetBindable<bool>(OsuSetting.SongSelectRingDifficultiesBehind),
                })
                {
                    Keywords = new[] { "ring", "carousel", "difficulties", "behind", "second" }
                },
            };
        }
    }
}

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
    /// current one (<see cref="Screens.Select.SongSelectChoice"/>); and, in the current one, the cards in a ring. Swapped in at once.
    /// </summary>
    public partial class SongSelectExperimentalSettings : SettingsSubsection
    {
        public const string CLASSIC_CAPTION = @"Classic song select";

        public const string RING_CAPTION = @"3D carousel of cards in song select";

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
                    Caption = RING_CAPTION,
                    Current = config.GetBindable<bool>(OsuSetting.SongSelectRing),
                })
                {
                    Keywords = new[] { "ring", "carousel", "3d", "cards", "hand", "wedges" }
                },
            };
        }
    }
}

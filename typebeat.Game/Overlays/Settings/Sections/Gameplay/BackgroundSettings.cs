// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Localisation;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;

namespace typebeat.Game.Overlays.Settings.Sections.Gameplay
{
    public partial class BackgroundSettings : SettingsSubsection
    {
        protected override LocalisableString Header => GameplaySettingsStrings.BackgroundHeader;

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            Children = new Drawable[]
            {
                new SettingsItemV2(new FormSliderBar<double>
                {
                    Caption = GameplaySettingsStrings.BackgroundDim,
                    Current = config.GetBindable<double>(OsuSetting.DimLevel),
                    KeyboardStep = 0.01f,
                    DisplayAsPercentage = true
                }),
                new SettingsItemV2(new FormSliderBar<double>
                {
                    Caption = GameplaySettingsStrings.BackgroundBlur,
                    Current = config.GetBindable<double>(OsuSetting.BlurLevel),
                    KeyboardStep = 0.01f,
                    DisplayAsPercentage = true
                }),
                new SettingsItemV2(new FormCheckBox
                {
                    Caption = GameplaySettingsStrings.LightenDuringBreaks,
                    Current = config.GetBindable<bool>(OsuSetting.LightenDuringBreaks),
                })
                {
                    Keywords = new[] { "dim", "level" }
                },
                // Moved here from the "Beatmap" group when that group was removed (backlog 483): a
                // beatmap's storyboard and video are part of the gameplay background.
                new SettingsItemV2(new FormCheckBox
                {
                    Caption = GraphicsSettingsStrings.StoryboardVideo,
                    Current = config.GetBindable<bool>(OsuSetting.ShowStoryboard)
                }),
                backgroundFillColourRow(config),
            };
        }

        /// <summary>
        /// The colour gameplay fills the screen with when there is no image or video to show, next to the
        /// switch that turns the video off. The setting is a <c>#rrggbb</c> string (see
        /// <see cref="OsuConfigManager.FormatBackgroundFillColour"/>) and <see cref="FormColourSwatch"/> edits a
        /// <see cref="Colour4"/>, so the row keeps the two in step both ways. Gameplay presets leave it alone
        /// (see <c>GameplayPresetSchemas.EXCLUDED</c>).
        /// </summary>
        private static SettingsItemV2 backgroundFillColourRow(OsuConfigManager config)
        {
            var stored = config.GetBindable<string>(OsuSetting.BackgroundFillColour);
            var colour = new Bindable<Colour4>(OsuConfigManager.ParseBackgroundFillColour(stored.Default))
            {
                Value = OsuConfigManager.ParseBackgroundFillColour(stored.Value),
            };

            bool syncing = false;

            colour.BindValueChanged(e =>
            {
                if (syncing) return;

                syncing = true;
                stored.Value = OsuConfigManager.FormatBackgroundFillColour(e.NewValue);
                syncing = false;
            });

            stored.BindValueChanged(e =>
            {
                if (syncing) return;

                syncing = true;
                colour.Value = OsuConfigManager.ParseBackgroundFillColour(e.NewValue);
                syncing = false;
            });

            return new SettingsItemV2(new FormColourSwatch
            {
                Caption = GameplaySettingsStrings.BackgroundFillColour,
                HintText = GameplaySettingsStrings.BackgroundFillColourHint,
                Current = colour,
            })
            {
                Keywords = new[] { "colour", "color", "solid", "fill", "grey", "gray" }
            };
        }
    }
}

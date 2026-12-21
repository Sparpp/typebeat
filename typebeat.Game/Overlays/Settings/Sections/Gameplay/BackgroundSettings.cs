// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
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
                colourRow(config, OsuSetting.BackgroundFillColour, GameplaySettingsStrings.BackgroundFillColour, OsuConfigManager.ParseBackgroundFillColour,
                    new[] { "colour", "color", "solid", "fill", "grey", "gray" }),
                colourRow(config, OsuSetting.GameplayTextColour, GameplaySettingsStrings.GameplayTextColour, OsuConfigManager.ParseGameplayTextColour,
                    new[] { "colour", "color", "text", "lyrics", "font", "letters" }),
            };
        }

        /// <summary>
        /// A colour setting row: the solid fill gameplay shows when there is no image or video, and the lyric text
        /// colour. Each setting is a <c>#rrggbb</c> string (see <see cref="OsuConfigManager.FormatOpaqueColour"/>)
        /// and <see cref="FormColourSwatch"/> edits a <see cref="Colour4"/>, so the row keeps the two in step both
        /// ways. Gameplay presets leave both alone (see <c>GameplayPresetSchemas.EXCLUDED</c>).
        /// </summary>
        private static SettingsItemV2 colourRow(OsuConfigManager config, OsuSetting setting, LocalisableString caption, Func<string?, Colour4> parse, string[] keywords)
        {
            var stored = config.GetBindable<string>(setting);
            var colour = new Bindable<Colour4>(parse(stored.Default))
            {
                Value = parse(stored.Value),
            };

            bool syncing = false;

            colour.BindValueChanged(e =>
            {
                if (syncing) return;

                syncing = true;
                stored.Value = OsuConfigManager.FormatOpaqueColour(e.NewValue);
                syncing = false;
            });

            stored.BindValueChanged(e =>
            {
                if (syncing) return;

                syncing = true;
                colour.Value = parse(e.NewValue);
                syncing = false;
            });

            return new SettingsItemV2(new FormColourSwatch
            {
                Caption = caption,
                Current = colour,
            })
            {
                Keywords = keywords
            };
        }
    }
}

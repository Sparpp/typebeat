// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class PlayerSettingsOverlayStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.PlaybackSettings";

        /// <summary>
        /// "Step backward one frame"
        /// </summary>
        public static LocalisableString StepBackward => new TranslatableString(getKey(@"step_backward_frame"), @"Step backward one frame");

        /// <summary>
        /// "Step forward one frame"
        /// </summary>
        public static LocalisableString StepForward => new TranslatableString(getKey(@"step_forward_frame"), @"Step forward one frame");

        /// <summary>
        /// "Seek backward {0} seconds"
        /// </summary>
        public static LocalisableString SeekBackwardSeconds(double arg0) => new TranslatableString(getKey(@"seek_backward_seconds"), @"Seek backward {0} seconds", arg0);

        /// <summary>
        /// "Seek forward {0} seconds"
        /// </summary>
        public static LocalisableString SeekForwardSeconds(double arg0) => new TranslatableString(getKey(@"seek_forward_seconds"), @"Seek forward {0} seconds", arg0);

        /// <summary>
        /// "Playback speed"
        /// </summary>
        public static LocalisableString PlaybackSpeed => new TranslatableString(getKey(@"playback_speed"), @"Playback speed");

        /// <summary>
        /// "Playback"
        /// </summary>
        public static LocalisableString PlaybackTitle => new TranslatableString(getKey(@"playback_title"), @"Playback");

        /// <summary>
        /// "Visual Settings"
        /// </summary>
        public static LocalisableString VisualSettingsTitle => new TranslatableString(getKey(@"visual_settings_title"), @"Visual Settings");

        /// <summary>
        /// "Audio Settings"
        /// </summary>
        public static LocalisableString AudioSettingsTitle => new TranslatableString(getKey(@"audio_settings_title"), @"Audio Settings");

        /// <summary>
        /// "Input Settings"
        /// </summary>
        public static LocalisableString InputSettingsTitle => new TranslatableString(getKey(@"input_settings_title"), @"Input Settings");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}

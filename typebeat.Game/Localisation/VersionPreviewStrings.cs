// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;

namespace typebeat.Game.Localisation
{
    public static class VersionPreviewStrings
    {
        private const string prefix = @"typebeat.Game.Resources.Localisation.VersionPreview";

        /// <summary>
        /// "Before (v{0})"
        /// </summary>
        public static LocalisableString Before(int version) => new TranslatableString(getKey(@"before"), @"Before (v{0})", version);

        /// <summary>
        /// "After (v{0})"
        /// </summary>
        public static LocalisableString After(int version) => new TranslatableString(getKey(@"after"), @"After (v{0})", version);

        /// <summary>
        /// "Before"
        /// </summary>
        public static LocalisableString BeforeSuggestion => new TranslatableString(getKey(@"before_suggestion"), @"Before");

        /// <summary>
        /// "After"
        /// </summary>
        public static LocalisableString AfterSuggestion => new TranslatableString(getKey(@"after_suggestion"), @"After");

        /// <summary>
        /// "Play"
        /// </summary>
        public static LocalisableString Play => new TranslatableString(getKey(@"play"), @"Play");

        /// <summary>
        /// "Pause"
        /// </summary>
        public static LocalisableString Pause => new TranslatableString(getKey(@"pause"), @"Pause");

        /// <summary>
        /// "Previous change"
        /// </summary>
        public static LocalisableString PreviousChange => new TranslatableString(getKey(@"previous_change"), @"Previous change");

        /// <summary>
        /// "Next change"
        /// </summary>
        public static LocalisableString NextChange => new TranslatableString(getKey(@"next_change"), @"Next change");

        /// <summary>
        /// "{0:+0;-0} ms"
        /// </summary>
        public static LocalisableString MovedBy(double ms) => new TranslatableString(getKey(@"moved_by"), @"{0:+0;-0} ms", ms);

        /// <summary>
        /// "The song file changed too, so this plays the one you have now."
        /// </summary>
        public static LocalisableString OtherAudio => new TranslatableString(getKey(@"other_audio"), @"The song file changed too, so this plays the one you have now.");

        /// <summary>
        /// "The words and their times are the same in both."
        /// </summary>
        public static LocalisableString SameWords => new TranslatableString(getKey(@"same_words"), @"The words and their times are the same in both.");

        private static string getKey(string key) => $@"{prefix}:{key}";
    }
}

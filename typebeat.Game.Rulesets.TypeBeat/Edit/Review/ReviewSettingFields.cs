// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Reflection;
using osu.Framework.Graphics;
using osu.Framework.Localisation;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Setup;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// The fields of the setup and timing screens a review can flag, and the key and label a flag names a field by.
    /// </summary>
    /// <remarks>
    /// <para>A field is a form control (a text box, checkbox, dropdown, slider, file or colour picker, or a captioned
    /// button), or a plain button that is not part of one. The parts of a compound control (a colour swatch's hex box, a
    /// captioned button's own button, a file picker's preview) count as the control.</para>
    /// <para>A field is known by its caption as the screen shows it in English, and on the setup screen by its section's
    /// title as well: <c>setup/Resources/Background</c>, labelled <c>Resources: Background</c>, or <c>timing/BPM</c>,
    /// labelled <c>BPM</c>. A field whose caption changes no longer matches the flags placed on it.</para>
    /// </remarks>
    public static class ReviewSettingFields
    {
        private static readonly Dictionary<Type, PropertyInfo?> caption_properties = new Dictionary<Type, PropertyInfo?>();

        /// <summary>
        /// The name a setting flag gives <paramref name="mode"/>'s screen (see <see cref="APIMapReviewFlag.SettingScreen"/>),
        /// or null for a screen whose fields can't be flagged.
        /// </summary>
        public static string? ScreenOf(EditorScreenMode mode)
        {
            switch (mode)
            {
                case EditorScreenMode.SongSetup:
                    return MapReviewWire.SCREEN_SETUP;

                case EditorScreenMode.Timing:
                    return MapReviewWire.SCREEN_TIMING;

                default:
                    return null;
            }
        }

        /// <summary>
        /// Whether <paramref name="drawable"/> may be a field on its own, before asking whether it is part of a bigger one.
        /// </summary>
        public static bool IsCandidate(Drawable drawable) => isForm(drawable) || drawable is OsuButton;

        /// <summary>
        /// The field on <paramref name="screen"/> that <paramref name="drawable"/> is, or is part of: the outermost form
        /// control holding it, or else the nearest button. Null for anything else on the screen (empty space, a heading,
        /// a graph) and for anything not on <paramref name="screen"/>.
        /// </summary>
        public static Drawable? FieldOf(Drawable drawable, Drawable screen)
        {
            Drawable? form = null;
            Drawable? button = null;

            for (Drawable? d = drawable; d != null; d = d.Parent)
            {
                if (d == screen)
                    return form ?? button;

                if (isForm(d))
                {
                    if (LabelOf(d).Length > 0)
                        form = d;
                }
                else if (button == null && d is OsuButton && LabelOf(d).Length > 0)
                    button = d;
            }

            return null;
        }

        /// <summary>
        /// The key and label a flag on <paramref name="field"/> carries, for <paramref name="screen"/> (see
        /// <see cref="ScreenOf"/>), each cut to <see cref="ReviewFlagDetail.MAX_SETTING_LENGTH"/>. False when the field has no
        /// caption to name it by.
        /// </summary>
        public static bool TryDescribe(Drawable field, string screen, out string key, out string label)
        {
            string caption = clean(LabelOf(field));

            key = label = string.Empty;

            if (caption.Length == 0)
                return false;

            string section = screen == MapReviewWire.SCREEN_SETUP ? clean(field.FindClosestParent<SetupSection>()?.Title.ToString() ?? string.Empty) : string.Empty;

            (key, label) = Name(screen, section, caption);
            return true;
        }

        /// <summary>
        /// The key and label of the field captioned <paramref name="caption"/> on <paramref name="screen"/>, in the section
        /// titled <paramref name="section"/> (none on the timing screen).
        /// </summary>
        public static (string Key, string Label) Name(string screen, string section, string caption) => section.Length > 0
            ? (fit($"{screen}/{section}/{caption}"), fit($"{section}: {caption}"))
            : (fit($"{screen}/{caption}"), fit(caption));

        /// <summary>
        /// What <paramref name="field"/> is called on screen: a button's text, or a form control's caption. Empty when it
        /// has neither.
        /// </summary>
        public static string LabelOf(Drawable field)
        {
            if (field is OsuButton button)
                return button.Text.ToString();

            return captionProperty(field.GetType())?.GetValue(field) is LocalisableString caption ? caption.ToString() : string.Empty;
        }

        private static bool isForm(Drawable drawable) => drawable is IFormControl or FormButton or FormFileSelector or FormColourPalette;

        /// <summary>
        /// The <c>Caption</c> every form control has, though not through any shared type.
        /// </summary>
        private static PropertyInfo? captionProperty(Type type)
        {
            if (caption_properties.TryGetValue(type, out var found))
                return found;

            PropertyInfo? property = null;

            // Declared-only, walking up, so a caption redeclared on a subclass is not an ambiguous match.
            for (var t = type; t != null && property == null; t = t.BaseType)
            {
                var p = t.GetProperty(nameof(FormTextBox.Caption), BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

                if (p != null && p.PropertyType == typeof(LocalisableString) && p.GetIndexParameters().Length == 0)
                    property = p;
            }

            caption_properties[type] = property;
            return property;
        }

        private static string clean(string text) => text.Replace("\0", string.Empty).Replace('\n', ' ').Replace('\r', ' ').Trim();

        private static string fit(string text)
        {
            if (text.Length <= ReviewFlagDetail.MAX_SETTING_LENGTH)
                return text;

            int length = ReviewFlagDetail.MAX_SETTING_LENGTH;

            // Never half a surrogate pair.
            if (char.IsHighSurrogate(text[length - 1]))
                length--;

            return text.Substring(0, length);
        }
    }
}

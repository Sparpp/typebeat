// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using typebeat.Game.Beatmaps.Formats;
using osuTK.Graphics;

namespace typebeat.Game.Skinning
{
    public class LegacySkinEncoder
    {
        private readonly Skin skin;

        public LegacySkinEncoder(Skin skin)
        {
            this.skin = skin;
        }

        public void Encode(TextWriter textWriter)
        {
            // https://github.com/peppy/osu-stable-reference/blob/0b8b19af621dbb282773c22b36cc0453942b98d8/type!beat/Graphics/Skinning/SkinOsu.cs#L147-L192

            writeSectionHeader(textWriter, LegacyDecoder<SkinConfiguration>.Section.General);
            writeValue(textWriter, @"Name", skin.Configuration.SkinInfo.Name);
            writeValue(textWriter, @"Author", skin.Configuration.SkinInfo.Creator);

            // the reason why the keys are manually enumerated here rather than just iterating over `skin.Configuration.ConfigDictionary`
            // is that the skin decoder generally just dumps anything and everything that looks like a variable, from *any* section, into `ConfigDictionary`.
            // therefore, there is no way to tell what data came from which section, unless:
            // (a) the keys are manually enumerated, or
            // (b) the information about the originating section is somehow added to `ConfigDictionary`.
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"SliderBallFlip");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"CursorRotate");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"CursorExpand");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"CursorCentre");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"SliderBallFrames");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"HitCircleOverlayAboveNumber");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"HitCircleOverlayAboveNumer");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"SpinnerFrequencyModulate");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"LayeredHitSounds");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"SpinnerFadePlayfield");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"SpinnerNoBlink");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"AllowSliderBallTint");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"AnimationFramerate");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"CursorTrailRotate");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"CustomComboBurstSounds");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"ComboBurstRandom");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"SliderStyle");
            writeValue(textWriter, @"Version", skin.Configuration.IsLatestVersion ? @"latest" : skin.Configuration.LegacyVersion?.ToString(CultureInfo.InvariantCulture));

            textWriter.WriteLine();
            writeSectionHeader(textWriter, LegacyDecoder<SkinConfiguration>.Section.Colours);

            for (int i = 0; i < LegacyDecoder<SkinConfiguration>.MAX_COMBO_COLOUR_COUNT; ++i)
            {
                Color4? customColour = i < skin.Configuration.CustomComboColours.Count ? skin.Configuration.CustomComboColours[i] : null;
                writeColour(textWriter, FormattableString.Invariant($@"Combo{i + 1}"), customColour, allowTransparency: false);
            }

            foreach (string key in skin.Configuration.CustomColours.Keys)
            {
                Color4? customColour = skin.Configuration.CustomColours.GetValueOrDefault(key);
                writeColour(textWriter, key, customColour, allowTransparency: false);
            }

            textWriter.WriteLine();
            writeSectionHeader(textWriter, LegacyDecoder<SkinConfiguration>.Section.Fonts);
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"HitCirclePrefix");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"HitCircleOverlap");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"ScorePrefix");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"ComboPrefix");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"ScoreOverlap");
            writeGenericValue(textWriter, skin.Configuration.ConfigDictionary, @"ComboOverlap");

            // https://github.com/peppy/osu-stable-reference/blob/0b8b19af621dbb282773c22b36cc0453942b98d8/type!beat/Graphics/Skinning/SkinFruits.cs#L41-L44
            textWriter.WriteLine();
            writeSectionHeader(textWriter, LegacyDecoder<SkinConfiguration>.Section.CatchTheBeat);
            writeGenericColour(textWriter, skin.Configuration.CustomColours, @"HyperDash");
            writeGenericColour(textWriter, skin.Configuration.CustomColours, @"HyperDashAfterImage");
            writeGenericColour(textWriter, skin.Configuration.CustomColours, @"HyperDashFruit");
        }

        private void writeSectionHeader(TextWriter textWriter, LegacyDecoder<SkinConfiguration>.Section section)
            => textWriter.WriteLine(FormattableString.Invariant($"[{section}]"));

        private void writeValue(TextWriter textWriter, string key, string? value, string? defaultValue = null)
        {
            if (value != null && (defaultValue == null || value != defaultValue))
                textWriter.WriteLine(FormattableString.Invariant($"{key}: {value}"));
        }

        private void writeGenericValue(TextWriter textWriter, Dictionary<string, string> dictionary, string key, string? defaultValue = null)
        {
            string? value = dictionary.GetValueOrDefault(key);
            writeValue(textWriter, key, value, defaultValue);
        }

        private void writeGenericValue(TextWriter textWriter, Dictionary<string, string> dictionary, string[] keys, string? defaultValue = null)
        {
            string? value = null;
            foreach (string key in keys)
                value ??= dictionary.GetValueOrDefault(key);
            writeValue(textWriter, keys.First(), value, defaultValue);
        }

        private void writeColour(TextWriter textWriter, string key, Color4? colour, Color4? defaultColour = null, bool allowTransparency = true)
            => writeValue(textWriter, key, colourToString(colour, allowTransparency), colourToString(defaultColour, allowTransparency));

        private void writeGenericColour(TextWriter textWriter, Dictionary<string, Color4> dictionary, string key, Color4? defaultColour = null)
        {
            Color4? colour = dictionary.TryGetValue(key, out var col) ? col : null;
            writeColour(textWriter, key, colour, defaultColour);
        }

        private string? colourToString(Color4? colour, bool allowTransparency)
        {
            if (colour == null)
                return null;

            return allowTransparency
                ? FormattableString.Invariant($"{(int)(colour.Value.R * 255)},{(int)(colour.Value.G * 255)},{(int)(colour.Value.B * 255)},{(int)(colour.Value.A * 255)}")
                : FormattableString.Invariant($"{(int)(colour.Value.R * 255)},{(int)(colour.Value.G * 255)},{(int)(colour.Value.B * 255)}");
        }

        private float undoPositionScaleFactor(float f) => f / LegacySkin.STABLE_MAGIC_SCALE_FACTOR;

        private string enumerableToString<T>(IEnumerable<T?> ts)
            where T : IFormattable
            => string.Join(',', ts.Select(t => t?.ToString(null, CultureInfo.InvariantCulture)));
    }
}

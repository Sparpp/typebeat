// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;
using osu.Framework.Utils;
using typebeat.Game.Resources.Localisation.Web;

namespace typebeat.Game.Overlays.BeatmapListing
{
    [HasOrderedElements]
    public enum SearchLanguage
    {
        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguageAny))]
        [Order(0)]
        Any,

        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguageUnspecified))]
        [Order(38)]
        Unspecified,

        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguageEnglish))]
        [Order(1)]
        English,

        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguageJapanese))]
        [Order(18)]
        Japanese,

        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguageChinese))]
        [Order(8)]
        Chinese,

        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguageInstrumental))]
        [Order(36)]
        Instrumental,

        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguageKorean))]
        [Order(19)]
        Korean,

        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguageFrench))]
        [Order(14)]
        French,

        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguageGerman))]
        [Order(15)]
        German,

        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguageSwedish))]
        [Order(31)]
        Swedish,

        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguageSpanish))]
        [Order(30)]
        Spanish,

        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguageItalian))]
        [Order(17)]
        Italian,

        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguageRussian))]
        [Order(27)]
        Russian,

        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguagePolish))]
        [Order(24)]
        Polish,

        [LocalisableDescription(typeof(BeatmapsStrings), nameof(BeatmapsStrings.LanguageOther))]
        [Order(37)]
        Other,

        // The rest of BeatmapLanguage, by the same names, in its order. osu! has no IDs for these (see SearchBeatmapSetsRequest).
        [Order(2)]
        Afrikaans,

        [Order(4)]
        Bavarian,

        [Order(11)]
        Danish,

        [Order(12)]
        Dutch,

        [System.ComponentModel.Description("Low German")]
        [Order(21)]
        LowGerman,

        [Order(23)]
        Norwegian,

        [System.ComponentModel.Description("Swiss German")]
        [Order(32)]
        SwissGerman,

        [Order(5)]
        Belarusian,

        [Order(6)]
        Bulgarian,

        [Order(9)]
        Croatian,

        [Order(10)]
        Czech,

        [Order(28)]
        Serbian,

        [Order(29)]
        Slovak,

        [Order(34)]
        Ukrainian,

        [Order(13)]
        Finnish,

        [Order(16)]
        Hungarian,

        [Order(7)]
        Catalan,

        [Order(22)]
        Neapolitan,

        [Order(25)]
        Portuguese,

        [Order(26)]
        Romanian,

        [Order(20)]
        Latin,

        [Order(3)]
        Arabic,

        [Order(33)]
        Taiwanese,

        [Order(35)]
        Vietnamese,
    }
}

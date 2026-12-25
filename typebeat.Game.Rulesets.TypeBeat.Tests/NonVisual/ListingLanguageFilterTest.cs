// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Extensions.EnumExtensions;
using osu.Framework.Extensions;
using typebeat.Game.Beatmaps;
using typebeat.Game.Extensions;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Overlays.BeatmapListing;
using typebeat.Game.Rulesets;
using typebeat.Game.Utils;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>The beatmap listing can be filtered by every language a map can have.</summary>
    [TestFixture]
    public class ListingLanguageFilterTest
    {
        [Test]
        public void EveryLanguageOfAMapIsOffered([Values] BeatmapLanguage language)
        {
            Assert.That(Enum.TryParse(language.ToString(), out SearchLanguage offered), Is.True);
            Assert.That(offered.GetDescription(), Is.EqualTo(language.GetDescription()));
        }

        [Test]
        public void TheyAreInAlphabeticalOrderBehindEnglish()
        {
            var order = EnumExtensions.GetValuesInOrder<SearchLanguage>().ToList();

            Assert.Multiple(() =>
            {
                Assert.That(order.Take(2), Is.EqualTo(new[] { SearchLanguage.Any, SearchLanguage.English }));
                Assert.That(order.Skip(2).SkipLast(3).Select(l => l.GetDescription()), Is.Ordered.Using((System.Collections.IComparer)StringComparer.Ordinal));
                Assert.That(order.TakeLast(3), Is.EqualTo(new[] { SearchLanguage.Instrumental, SearchLanguage.Other, SearchLanguage.Unspecified }));
            });
        }

        [TestCase(SearchLanguage.Any, "love", "love")]
        [TestCase(SearchLanguage.Japanese, "love", "love")]
        [TestCase(SearchLanguage.Unspecified, "love", "love")]
        [TestCase(SearchLanguage.Dutch, "love", "language:dutch love")]
        [TestCase(SearchLanguage.LowGerman, "", "language:lowgerman")]
        public void OneOsuHasNoNumberForIsSearchedByName(SearchLanguage language, string query, string expected)
            => Assert.That(new SearchBeatmapSetsRequest(query, new RulesetInfo(), language: language).QueryText, Is.EqualTo(expected));
    }
}

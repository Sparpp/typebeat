// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Screens.Select;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Song select's search filters, over a library of five maps. They read what the website's search box reads, so a search
    /// copied from its guide works here too. WireCompat's <c>SearchOperatorParityTest</c> holds the two parsers against each other.
    /// </summary>
    [TestFixture]
    public class SongSelectSearchFilterTest
    {
        /// <summary>"plain" is a local map whose pace is not measured yet; the others are online.</summary>
        private static readonly BeatmapInfo[] library =
        {
            map("rapper", id: 100, tags: "rap hip hop", stars: 3.5, target: 119.6, average: 80, freestyle: 0, bpm: 90, seconds: 60, submitted: 2025, BeatmapLanguage.English),
            map("trapper", id: 200, tags: "trap edm", stars: 4, target: 120.4, average: 100.2, freestyle: 0.4, bpm: 120, seconds: 90, submitted: 2026, BeatmapLanguage.Japanese),
            map("popper", id: 300, tags: "pop", stars: 5, target: 150, average: 120, freestyle: 50.4, bpm: 140, seconds: 120, submitted: 2026, BeatmapLanguage.English, BeatmapLanguage.Japanese),
            map("rocker", id: 400, tags: "", stars: 6.25, target: 200, average: 160, freestyle: 100, bpm: 180, seconds: 240, submitted: 2027),
            map("plain", id: -1, tags: "rap", stars: 1, target: -1, average: -1, freestyle: -1, bpm: 100, seconds: 30, submitted: null),
        };

        // The mapper's tags, whole words in quotes.
        [TestCase("tag:rap", "rapper trapper plain")]
        [TestCase("tags:\"rap\"", "rapper plain")]
        [TestCase("tag!=rap", "popper rocker")]
        [TestCase("tag!=\"rap\"", "trapper popper rocker")]
        [TestCase("tag:\"hip hop\"", "rapper")]
        // Paces: = is the whole number shown, the rest the stored figure, and an unmeasured map matches none.
        [TestCase("target=120", "rapper trapper")]
        [TestCase("target!=120", "popper rocker")]
        [TestCase("target>120", "trapper popper rocker")]
        [TestCase("target:>=150", "popper rocker")]
        [TestCase("target<1000", "rapper trapper popper rocker")]
        [TestCase("wpm=100", "trapper")]
        [TestCase("wpm:<=100", "rapper")]
        [TestCase("wpm:80-120", "rapper trapper popper")]
        [TestCase("cpm=501", "trapper")]
        [TestCase("cpm>600", "rocker")]
        [TestCase("target=120.4", "")]
        // Freestyle: = is the whole number too, but none and all of the map are exact.
        [TestCase("fs=0", "rapper")]
        [TestCase("fs!=0", "trapper popper rocker")]
        [TestCase("fs>0", "trapper popper rocker")]
        [TestCase("freestyle:<1", "rapper trapper")]
        [TestCase("freestyle=50", "popper")]
        [TestCase("freestyle:>=50", "popper rocker")]
        [TestCase("fs:0-50", "rapper trapper")]
        [TestCase("fs=100", "rocker")]
        [TestCase("fs!=100", "rapper trapper popper")]
        // The other numbers, in every form.
        [TestCase("star:4-6", "trapper popper")]
        [TestCase("star:4..6", "trapper popper")]
        [TestCase("stars=4-6", "trapper popper")]
        [TestCase("star:>4", "popper rocker")]
        [TestCase("star:<=4", "rapper trapper plain")]
        [TestCase("star:=4", "trapper")]
        [TestCase("bpm:120-140", "trapper popper")]
        [TestCase("bpm=90", "rapper")]
        [TestCase("length:1:30-2:00", "trapper popper")]
        [TestCase("length:>1:30", "popper rocker")]
        [TestCase("len<=1m", "rapper plain")]
        // A value after a space, unless what follows is a filter itself.
        [TestCase("tag: rap", "rapper trapper plain")]
        [TestCase("tags: \"rap\"", "rapper plain")]
        [TestCase("star: >4", "popper rocker")]
        [TestCase("bpm: 120", "trapper")]
        [TestCase("star:  4-6 trapper", "trapper")]
        [TestCase("title: star:>4", "popper rocker")]
        // Any kind of space is one between two words: a Japanese keyboard types the wide one.
        [TestCase("band\u3000trapper", "trapper")]
        [TestCase("popper\u3000", "popper")]
        [TestCase("tag:rap\u3000trapper", "trapper")]
        // The set's ID, which a local map has none of.
        [TestCase("id:200", "trapper")]
        [TestCase("id:200-300", "trapper popper")]
        [TestCase("id<250", "rapper trapper")]
        [TestCase("id!=200", "rapper popper rocker plain")]
        // The date it was uploaded.
        [TestCase("date:2026", "trapper popper")]
        [TestCase("date:>2026-01-01", "trapper popper rocker")]
        [TestCase("date:2025..2026", "rapper trapper popper")]
        [TestCase("date<2026", "rapper")]
        // Languages. A map without one is not in any, so excluding one keeps it.
        [TestCase("lang!=jp", "rapper rocker plain")]
        [TestCase("lang!=jp lang!=en", "rocker plain")]
        [TestCase("lang:en lang!=jp", "rapper")]
        public void Finds(string query, string expected) => Assert.That(find(query), Is.EqualTo(expected));

        // Each was the last one's alone, or one range that the exclusion turned inside out.
        [TestCase("title!=rapper title!=popper", "rocker plain")]
        [TestCase("artist:band artist!=\"band one\"", "trapper popper rocker plain")]
        [TestCase("tag!=trap tag!=pop", "rapper rocker plain")]
        [TestCase("tag!=\"rap\" tag!=\"trap\"", "popper rocker")]
        [TestCase("stars>3 stars<6 stars!=4", "rapper popper")]
        [TestCase("stars!=4 stars!=5", "rapper rocker plain")]
        [TestCase("status!=ranked stars>3 rocker", "rocker")]
        public void EveryFilterOnAFieldApplies(string query, string expected) => Assert.That(find(query), Is.EqualTo(expected));

        /// <summary>The loved status is shown as "Respected", so a search may call it that.</summary>
        [TestCase("status=respected", BeatmapOnlineStatus.Loved)]
        [TestCase("status:Respected", BeatmapOnlineStatus.Loved)]
        [TestCase("status=resp", BeatmapOnlineStatus.Loved)]
        [TestCase("status=loved", BeatmapOnlineStatus.Loved)]
        [TestCase("status=respected,pending", BeatmapOnlineStatus.Loved, BeatmapOnlineStatus.Pending)]
        [TestCase("status!=respected,pending", BeatmapOnlineStatus.Ranked)]
        [TestCase("status=r", BeatmapOnlineStatus.Ranked)]
        public void AStatusIsFoundByTheNameItIsShownWith(string query, params BeatmapOnlineStatus[] expected)
        {
            var criteria = parse(query);
            var statuses = new[] { BeatmapOnlineStatus.Loved, BeatmapOnlineStatus.Pending, BeatmapOnlineStatus.Ranked };

            Assert.That(statuses.Where(s => BeatmapCarouselFilterMatching.CheckCriteriaMatch(new BeatmapInfo { Status = s }, criteria)), Is.EqualTo(expected));
        }

        /// <summary>With or without its accents, with a straight or a curly apostrophe, a name is the same to the search.</summary>
        [TestCase("beyonce", "Beyonc\u00e9", true)]
        [TestCase("Beyonc\u00c9", "beyonce", true)]
        [TestCase("beyonce", "Beyonce\u0301", true)] // the accent as a character of its own
        [TestCase("\"beyonce\"", "Beyonc\u00e9 feat. someone", true)]
        [TestCase("\"beyonce\"!", "Beyonc\u00e9", true)]
        [TestCase("artist:beyonce", "Beyonc\u00e9", true)]
        [TestCase("artist!=beyonce", "Beyonc\u00e9", false)]
        [TestCase("don't", "Don\u2019t", true)]
        [TestCase("don\u2019t", "Don't", true)]
        [TestCase("\u2018cause", "'Cause", true)]
        [TestCase("viet", "Vi\u1ec7t", true)]
        [TestCase("dont", "Don\u2019t", false)]
        [TestCase("beyonce", "Beyon", false)]
        // Marks that make another letter in their script are no accents.
        [TestCase("\u304b", "\u304c", false)]
        [TestCase("\u0438", "\u0439", false)]
        [TestCase("\u304c", "\u304c", true)]
        public void AccentsAndApostrophesMakeNoDifference(string query, string artist, bool found)
        {
            var beatmap = new BeatmapInfo { Metadata = new BeatmapMetadata { Artist = artist, ArtistUnicode = artist } };

            Assert.That(BeatmapCarouselFilterMatching.CheckCriteriaMatch(beatmap, parse(query)), Is.EqualTo(found));
        }

        /// <summary>One filter's text inside another's used to be cut out of both, and what was left searched for.</summary>
        [Test]
        public void AFilterThatStartsAnotherLeavesNothingBehind()
        {
            var criteria = parse("title!=r title!=rap star:4 star:4-6 free");

            Assert.That(criteria.SearchText.Trim(), Is.EqualTo("free"));
            Assert.That(criteria.Terms, Has.Count.EqualTo(4));
        }

        /// <summary>Square brackets in the search box name a difficulty, so a title or an artist with some is searched for as such.</summary>
        [TestCase("Idol [TV Size]")]
        [TestCase("[Alexandros]")]
        [TestCase("Say \"yes\"")]
        [TestCase("plain")]
        public void ALinkedTitleFindsItsMap(string title)
        {
            var linked = map(title, id: 1, tags: "", stars: 1, target: 1, average: 1, freestyle: 0, bpm: 1, seconds: 1, submitted: null);

            Assert.That(BeatmapCarouselFilterMatching.CheckCriteriaMatch(linked, parse(FilterQueryParser.SearchFor("title", title))), Is.True);
        }

        [TestCase("star:4-")]
        [TestCase("star:-4")]
        [TestCase("star:4-x")]
        [TestCase("stars!=4-6")]
        [TestCase("stars=>4")]
        [TestCase("wpm:fast")]
        [TestCase("fs:most")]
        [TestCase("wpm:>")]
        [TestCase("id:x")]
        [TestCase("wpm: fast")]
        [TestCase("Re: zero")]
        [TestCase("ratio:4-6")]
        public void WhatIsNoFilterStaysSearchText(string query)
        {
            var criteria = parse(query);

            Assert.That(criteria.SearchText.Trim(), Is.EqualTo(query));
            Assert.That(criteria.Terms, Is.Empty);
        }

        [Test]
        public void OneWordIsTheSameLengthEverywhere() => Assert.That(TypingPaceProfile.CHARS_PER_WORD, Is.EqualTo(LyricPaceStatistics.CHARS_PER_WORD));

        private static string find(string query)
        {
            var criteria = parse(query);
            return string.Join(' ', library.Where(b => BeatmapCarouselFilterMatching.CheckCriteriaMatch(b, criteria)).Select(b => b.Metadata.Title));
        }

        private static FilterCriteria parse(string query)
        {
            var criteria = new FilterCriteria();
            FilterQueryParser.ApplyQueries(criteria, query);
            return criteria;
        }

        private static BeatmapInfo map(string title, int id, string tags, double stars, double target, double average, double freestyle, double bpm, double seconds, int? submitted, params BeatmapLanguage[] languages)
        {
            IReadOnlyList<BeatmapLanguage> declared = languages;

            return new BeatmapInfo(new TypeBeatRuleset().RulesetInfo, new BeatmapDifficulty(), new BeatmapMetadata { Title = title, Artist = title == "rapper" ? "band one" : "band", Tags = tags, Languages = declared })
            {
                StarRating = stars,
                TargetWpm = target,
                AverageWpm = average,
                FreestylePercentage = freestyle,
                BPM = bpm,
                Length = seconds * 1000,
                BeatmapSet = new BeatmapSetInfo
                {
                    OnlineID = id,
                    DateSubmitted = submitted is int year ? new DateTimeOffset(year, 6, 1, 0, 0, 0, TimeSpan.Zero) : null,
                },
            };
        }
    }
}

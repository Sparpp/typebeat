// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Extensions;
using typebeat.Game.Beatmaps;
using typebeat.Game.Collections;
using typebeat.Game.Graphics.Carousel;
using typebeat.Game.Models;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Screens.Select;
using typebeat.Game.Screens.Select.Filter;
using Classic = typebeat.Game.Screens.Select.Legacy;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Which maps song select's "My maps" holds: those with the player's name or id, and those imported while nobody was signed in,
    /// which carry a placeholder until the first upload fills their creator in.
    /// </summary>
    [TestFixture]
    public class OwnMapsGroupTest
    {
        [TestCase("player", 5, 700, true, true)]
        [TestCase("player", -1, -1, true, true)]
        [TestCase("someone", 6, 700, true, false)]
        [TestCase("someone", -1, -1, true, false)]
        [TestCase(LyricImportExtensions.PLACEHOLDER_CREATOR, -1, -1, true, true)]
        [TestCase(LyricImportExtensions.PLACEHOLDER_CREATOR, -1, -1, false, true)]
        [TestCase(LyricImportExtensions.PLACEHOLDER_CREATOR, -1, 700, true, false)]
        [TestCase("player", -1, -1, false, false)]
        public void HoldsThePlayersMaps(string creator, int creatorId, int setId, bool signedIn, bool expected)
        {
            var set = new BeatmapSetInfo { OnlineID = setId };
            var beatmap = new BeatmapInfo(new TypeBeatRuleset().RulesetInfo, new BeatmapDifficulty(),
                new BeatmapMetadata { Author = new RealmUser { Username = creator, OnlineID = creatorId } }) { BeatmapSet = set };
            set.Beatmaps.Add(beatmap);

            var criteria = new FilterCriteria { Group = GroupMode.MyMaps, LocalUserId = signedIn ? 5 : null, LocalUserUsername = signedIn ? "player" : null };
            var items = new List<CarouselItem> { new CarouselItem(beatmap) };

            var filters = new ICarouselFilter[]
            {
                new BeatmapCarouselFilterGrouping
                {
                    GetCriteria = () => criteria,
                    GetCollections = () => new List<BeatmapCollection>(),
                    GetLocalUserTopRanks = _ => new Dictionary<Guid, ScoreRank>(),
                    GetFavouriteBeatmapSets = () => new HashSet<int>(),
                },
                new Classic.BeatmapCarouselFilterGrouping
                {
                    GetCriteria = () => criteria,
                    GetCollections = () => new List<BeatmapCollection>(),
                    GetLocalUserTopRanks = _ => new Dictionary<Guid, ScoreRank>(),
                    GetFavouriteBeatmapSets = () => new HashSet<int>(),
                },
            };

            Assert.That(filters.Select(f => f.Run(items, CancellationToken.None).GetResultSafely().Any()), Is.All.EqualTo(expected));
        }
    }
}

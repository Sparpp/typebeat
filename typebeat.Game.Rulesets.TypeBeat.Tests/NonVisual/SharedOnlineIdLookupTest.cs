// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// A difficulty renamed since the upload is found online by its ID, and a new one that took its old name by that name, so
    /// both are answered with one online difficulty. A set with one ID twice cannot be submitted.
    /// </summary>
    [TestFixture]
    public class SharedOnlineIdLookupTest
    {
        [Test]
        public void TheDifficultyThatHeldTheIdKeepsIt([Values] bool newOneFirst)
        {
            var difficulties = new[] { difficulty("Insane", 5), difficulty("Hard", -1) };
            var set = lookUp(newOneFirst ? difficulties.Reverse() : difficulties, new Dictionary<string, OnlineBeatmapMetadata?> { ["Insane"] = answer(5), ["Hard"] = answer(5) });

            Assert.That(ids(set)["Insane"], Is.EqualTo(5));
            Assert.That(ids(set)["Hard"], Is.LessThanOrEqualTo(0));
            Assert.That(set.Beatmaps.Single(b => b.DifficultyName == "Hard").OnlineMD5Hash, Is.Empty);
            Assert.That(set.OnlineID, Is.EqualTo(1));
        }

        [Test]
        public void AnIdOfItsOwnIsNotLost([Values] bool otherOneFirst)
        {
            var difficulties = new[] { difficulty("Insane", 5), difficulty("Hard", 6) };
            var set = lookUp(otherOneFirst ? difficulties.Reverse() : difficulties, new Dictionary<string, OnlineBeatmapMetadata?> { ["Insane"] = answer(5), ["Hard"] = answer(5) });

            Assert.That(ids(set), Is.EqualTo(new Dictionary<string, int> { ["Insane"] = 5, ["Hard"] = 6 }));
        }

        [Test]
        public void ADifficultyWithoutAnAnswerKeepsItsId()
        {
            var set = lookUp(new[] { difficulty("Hard", -1), difficulty("Insane", 5) }, new Dictionary<string, OnlineBeatmapMetadata?> { ["Hard"] = answer(5) });

            Assert.That(ids(set)["Insane"], Is.EqualTo(5));
            Assert.That(ids(set)["Hard"], Is.LessThanOrEqualTo(0));
        }

        [Test]
        public void WithoutAHolderTheOnlineVersionItselfGetsTheId()
        {
            var set = lookUp(new[] { difficulty("Hard", -1), difficulty("Insane", -1) },
                new Dictionary<string, OnlineBeatmapMetadata?> { ["Hard"] = answer(5, "Insane"), ["Insane"] = answer(5, "Insane") });

            Assert.That(ids(set)["Insane"], Is.EqualTo(5));
            Assert.That(ids(set)["Hard"], Is.LessThanOrEqualTo(0));
        }

        [Test]
        public void AnswersOfTheirOwnAreAllTaken()
        {
            var set = lookUp(new[] { difficulty("Hard", -1), difficulty("Insane", 5), difficulty("Gone", 8) },
                new Dictionary<string, OnlineBeatmapMetadata?> { ["Hard"] = answer(6), ["Insane"] = answer(7), ["Gone"] = null });

            Assert.That(ids(set), Is.EqualTo(new Dictionary<string, int> { ["Hard"] = 6, ["Insane"] = 7, ["Gone"] = -1 }));
        }

        private static BeatmapInfo difficulty(string name, int onlineId) => new BeatmapInfo { DifficultyName = name, OnlineID = onlineId, MD5Hash = name };

        private static OnlineBeatmapMetadata answer(int id, string checksum = "online") => new OnlineBeatmapMetadata { BeatmapID = id, BeatmapSetID = 1, MD5Hash = checksum };

        private static Dictionary<string, int> ids(BeatmapSetInfo set) => set.Beatmaps.ToDictionary(b => b.DifficultyName, b => b.OnlineID);

        private static BeatmapSetInfo lookUp(IEnumerable<BeatmapInfo> difficulties, Dictionary<string, OnlineBeatmapMetadata?> answers)
        {
            var set = new BeatmapSetInfo(difficulties) { OnlineID = 1 };

            foreach (var beatmap in set.Beatmaps)
                beatmap.BeatmapSet = set;

            using var lookup = new BeatmapUpdaterMetadataLookup(new Source(answers), new Source(new Dictionary<string, OnlineBeatmapMetadata?>()));
            lookup.Update(set, preferOnlineFetch: true);
            return set;
        }

        /// <summary>Answers by difficulty name: null for one the site does not know, nothing for one it was not asked about in time.</summary>
        private class Source : IOnlineBeatmapMetadataSource
        {
            private readonly Dictionary<string, OnlineBeatmapMetadata?> answers;

            public Source(Dictionary<string, OnlineBeatmapMetadata?> answers)
            {
                this.answers = answers;
            }

            public bool Available => true;

            public bool TryLookup(BeatmapInfo beatmapInfo, out OnlineBeatmapMetadata? onlineMetadata) => answers.TryGetValue(beatmapInfo.DifficultyName, out onlineMetadata);

            public void Dispose()
            {
            }
        }
    }
}

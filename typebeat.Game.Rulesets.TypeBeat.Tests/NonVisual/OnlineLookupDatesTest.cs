// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Screens.Select;
using Realms;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// What song select's online lookup of a mapset stores of its dates, which it is grouped, sorted and searched by.
    /// </summary>
    [TestFixture]
    public class OnlineLookupDatesTest
    {
        private static readonly DateTimeOffset submitted = new DateTimeOffset(2026, 3, 1, 10, 20, 30, 456, TimeSpan.Zero).AddMicroseconds(789);
        private static readonly DateTimeOffset ranked = submitted.AddDays(20);

        private string directory = null!;

        [SetUp]
        public void SetUp() => directory = Directory.CreateTempSubdirectory("typebeat-lookup-dates-").FullName;

        [TearDown]
        public void TearDown()
        {
            try
            {
                Directory.Delete(directory, true);
            }
            catch
            {
                // a leftover temp directory is not worth failing a test over.
            }
        }

        [Test]
        public void AMapRankedAfterItsDownloadGetsItsDates()
        {
            run(BeatmapOnlineStatus.Pending, (realm, lookUp) =>
            {
                lookUp(BeatmapOnlineStatus.Ranked, ranked);
                check(realm, BeatmapOnlineStatus.Ranked, ranked, submitted);

                Assert.That(changesFrom(realm, BeatmapOnlineStatus.Ranked, ranked), Is.Zero, "the same answer again writes nothing");
                Assert.That(changesFrom(realm, BeatmapOnlineStatus.Ranked, ranked.AddDays(1)), Is.EqualTo(1), "another date does");

                lookUp(BeatmapOnlineStatus.Pending, null);
                check(realm, BeatmapOnlineStatus.Pending, null, submitted);
            });
        }

        [Test]
        public void AMapWithLocalChangesKeepsWhatItHas()
        {
            run(BeatmapOnlineStatus.LocallyModified, (realm, lookUp) =>
            {
                lookUp(BeatmapOnlineStatus.Ranked, ranked);
                check(realm, BeatmapOnlineStatus.LocallyModified, null, null);
            });
        }

        /// <summary>
        /// How many times the list of maps is told of a change by an answer.
        /// </summary>
        private static int changesFrom(RealmAccess realm, BeatmapOnlineStatus status, DateTimeOffset? date) => realm.Run(r =>
        {
            int changes = 0;

            using (r.All<BeatmapSetInfo>().SubscribeForNotifications((_, c) => changes += c == null ? 0 : 1))
            {
                r.Refresh();
                r.Write(() => apply(r, status, date));
                r.Refresh();
                return changes;
            }
        });

        private static void apply(Realm r, BeatmapOnlineStatus status, DateTimeOffset? date)
            => typeof(RealmPopulatingOnlineLookupSource).GetMethod("updateRealmBeatmapSet", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[]
            {
                r, new APIBeatmapSet { OnlineID = 7, Status = status, Submitted = submitted, Ranked = date, Beatmaps = Array.Empty<APIBeatmap>() }
            });

        private static void check(RealmAccess realm, BeatmapOnlineStatus status, DateTimeOffset? dateRanked, DateTimeOffset? dateSubmitted)
        {
            var (s, r, d) = realm.Run(access =>
            {
                var set = access.All<BeatmapSetInfo>().Single();
                return (set.Status, set.DateRanked, set.DateSubmitted);
            });

            Assert.Multiple(() =>
            {
                Assert.That(s, Is.EqualTo(status));
                Assert.That(r, Is.EqualTo(dateRanked));
                Assert.That(d, Is.EqualTo(dateSubmitted));
            });
        }

        private void run(BeatmapOnlineStatus installedAs, Action<RealmAccess, Action<BeatmapOnlineStatus, DateTimeOffset?>> test)
        {
            using var context = new SynchronousRealmTestContext();
            using var realm = new RealmAccess(new NativeStorage(directory), "client.realm");

            realm.Write(r => r.Add(new BeatmapSetInfo { OnlineID = 7, Status = installedAs }));

            test(realm, (status, date) => realm.Write(r => apply(r, status, date)));
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Bindables;
using osu.Framework.Platform;
using typebeat.Game.Configuration;
using typebeat.Game.Online.Metadata;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The game's half of the beatmap change feed (backlog 560): the queue position it keeps across launches
    /// (<see cref="OsuSetting.BeatmapUpdateQueuePosition"/>) and the catch-up it runs on every connect
    /// (<see cref="OnlineMetadataClient.CatchUpAsync"/>), against a server answering as typebeat-web's
    /// metadata hub does. What the sets it is told about lead to is pinned end to end in
    /// <see cref="CrossDeviceResubmitUpdateTest"/>.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class BeatmapChangeFeedClientTest
    {
        [Test]
        public async Task AGameWithNoPosition_AsksForTheHeadOnce_AndKeepsIt()
        {
            var position = new Bindable<int>(-1);
            var server = new Pages(head: 42);
            var processed = new List<int[]>();

            await OnlineMetadataClient.CatchUpAsync(position, server.ChangesSince, ids => record(processed, ids)).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(server.Asked, Is.EqualTo(new[] { -1 }), "one request");
                Assert.That(position.Value, Is.EqualTo(42), "the head is kept, so the next connect catches up from it");
                Assert.That(processed, Is.Empty, "nothing before the head is anyone's news");
            });
        }

        [Test]
        public async Task AKeptPosition_CatchesUpPageByPage()
        {
            var position = new Bindable<int>(10);
            var server = new Pages(head: 25, (10, new[] { 7, 8 }, 20), (20, new[] { 9 }, 25));
            var processed = new List<int[]>();

            await OnlineMetadataClient.CatchUpAsync(position, server.ChangesSince, ids => record(processed, ids)).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(server.Asked, Is.EqualTo(new[] { 10, 20, 25 }));
                Assert.That(processed, Is.EqualTo(new[] { new[] { 7, 8 }, new[] { 9 } }));
                Assert.That(position.Value, Is.EqualTo(25));
            });
        }

        [Test]
        public async Task AServerWithoutTheFeed_ChangesNothing()
        {
            // Every server before backlog 560 answered GetChangesSince with the position asked and no sets.
            var position = new Bindable<int>(-1);
            var asked = new List<int>();

            await OnlineMetadataClient.CatchUpAsync(position, queueId =>
            {
                asked.Add(queueId);
                return Task.FromResult(new BeatmapUpdates(Array.Empty<int>(), queueId));
            }, _ => throw new InvalidOperationException("nothing to process")).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(asked, Is.EqualTo(new[] { -1 }));
                Assert.That(position.Value, Is.EqualTo(-1));
            });
        }

        [Test]
        public void ThePosition_SurvivesARestart_AndASettingsReset()
        {
            string directory = Path.Combine(Path.GetTempPath(), "typebeat-change-feed-position-" + Guid.NewGuid().ToString("N"));

            try
            {
                var storage = new NativeStorage(directory);

                using (var config = new OsuConfigManager(storage))
                {
                    Assert.That(config.Get<int>(OsuSetting.BeatmapUpdateQueuePosition), Is.EqualTo(-1), "a fresh install has none");
                    config.SetValue(OsuSetting.BeatmapUpdateQueuePosition, 42);
                }

                using (var relaunched = new OsuConfigManager(storage))
                {
                    Assert.That(relaunched.Get<int>(OsuSetting.BeatmapUpdateQueuePosition), Is.EqualTo(42), "kept across a restart");

                    relaunched.ResetToDefaults();
                    Assert.That(relaunched.Get<int>(OsuSetting.BeatmapUpdateQueuePosition), Is.EqualTo(42), "bookkeeping, which a reset keeps");
                }
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        private static Task record(List<int[]> processed, int[] ids)
        {
            processed.Add(ids);
            return Task.CompletedTask;
        }

        /// <summary>The hub's GetChangesSince over fixed pages, each served for the position it follows; anything else is the head and no sets.</summary>
        private class Pages
        {
            public readonly List<int> Asked = new List<int>();

            private readonly int head;
            private readonly Dictionary<int, BeatmapUpdates> pagesAfter = new Dictionary<int, BeatmapUpdates>();

            public Pages(int head, params (int After, int[] Sets, int Last)[] pages)
            {
                this.head = head;

                foreach (var page in pages)
                    pagesAfter[page.After] = new BeatmapUpdates(page.Sets, page.Last);
            }

            public Task<BeatmapUpdates> ChangesSince(int queueId)
            {
                Asked.Add(queueId);
                return Task.FromResult(pagesAfter.TryGetValue(queueId, out var page) ? page : new BeatmapUpdates(Array.Empty<int>(), head));
            }
        }
    }
}

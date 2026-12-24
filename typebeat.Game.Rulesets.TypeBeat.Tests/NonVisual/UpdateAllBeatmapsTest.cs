// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Overlays.Settings.Sections.Maintenance;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Which local sets Settings, Maintenance, "Update all beatmaps with updates available" picks: the ones the
    /// song select would show an update button for, minus deleted, protected, never-online and locally edited sets.
    /// </summary>
    [TestFixture]
    public class UpdateAllBeatmapsTest
    {
        [Test]
        public void TestPicksOnlySetsWithAnUpdateTheBulkButtonMayApply()
        {
            var outdated = set(1, outdatedDifficulty: true);
            var current = set(2, outdatedDifficulty: false);
            var deleted = set(3, outdatedDifficulty: true, s => s.DeletePending = true);
            var isProtected = set(4, outdatedDifficulty: true, s => s.Protected = true);
            var neverOnline = set(-1, outdatedDifficulty: true);
            var edited = set(5, outdatedDifficulty: true, s => s.Status = BeatmapOnlineStatus.LocallyModified);
            var secondOutdated = set(6, outdatedDifficulty: true);

            var (toUpdate, locallyModified) = BeatmapSettings.FindUpdatable(new[]
            {
                outdated, current, deleted, isProtected, neverOnline, edited, secondOutdated,
            });

            Assert.That(toUpdate.Select(s => s.OnlineID), Is.EqualTo(new[] { 1, 6 }));
            Assert.That(locallyModified, Is.EqualTo(1), "a locally edited set is counted, not updated");
        }

        /// <summary>
        /// Moving the beatdrop keeps the map's rank, so the set's status does not say it was edited. It is still an edit, however
        /// much later the other version was uploaded.
        /// </summary>
        [Test]
        public void TestAnEditThatKeptTheRankIsLeftAlone()
        {
            var edited = set(1, outdatedDifficulty: true, s =>
            {
                s.Status = BeatmapOnlineStatus.Ranked;
                s.Beatmaps.Single().LastLocalUpdate = DateTimeOffset.UtcNow.AddDays(-1);
            });

            var (toUpdate, locallyModified) = BeatmapSettings.FindUpdatable(new[] { edited });

            Assert.That(toUpdate, Is.Empty);
            Assert.That(locallyModified, Is.EqualTo(1));
        }

        [Test]
        public void TestNothingToDoWhenEverythingIsCurrent()
        {
            var (toUpdate, locallyModified) = BeatmapSettings.FindUpdatable(new[] { set(1, false), set(2, false) });

            Assert.That(toUpdate, Is.Empty);
            Assert.That(locallyModified, Is.Zero);
        }

        /// <summary>
        /// A set with one difficulty. Outdated means the server has recorded a different file than the local one,
        /// which is what makes <see cref="BeatmapSetInfo.AllBeatmapsUpToDate"/> false.
        /// </summary>
        private static BeatmapSetInfo set(int onlineId, bool outdatedDifficulty, Action<BeatmapSetInfo>? configure = null)
        {
            var difficulty = new BeatmapInfo
            {
                MD5Hash = "local",
                OnlineMD5Hash = outdatedDifficulty ? "newer-online" : "local",
                LastOnlineUpdate = DateTimeOffset.UtcNow,
            };

            var beatmapSet = new BeatmapSetInfo(new[] { difficulty }) { OnlineID = onlineId };
            configure?.Invoke(beatmapSet);
            return beatmapSet;
        }
    }
}

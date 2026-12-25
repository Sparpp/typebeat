// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using typebeat.Game.Updater;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Covers the movement check that gives the update download a way to end. Before it the
    /// download had no limit at all, and a throttled connection left the client reading
    /// "Downloading update..." indefinitely (observed: over 35 minutes).
    /// The watchdog holds no clock, so every case here drives time explicitly.
    /// </summary>
    [TestFixture]
    public class DownloadStallWatchdogTest
    {
        private const double timeout = DownloadStallWatchdog.STALL_TIMEOUT_MS;

        /// <summary>
        /// A download that never receives a single byte is measured from construction, so it
        /// stalls out rather than waiting for a first one that is never coming.
        /// </summary>
        [Test]
        public void NoMovementAtAllStallsAfterTheTimeout()
        {
            var watchdog = new DownloadStallWatchdog(1000);

            Assert.That(watchdog.IsStalled(1000 + timeout + 1), Is.True);
        }

        [Test]
        public void MovementResetsTheClock()
        {
            var watchdog = new DownloadStallWatchdog(0);
            watchdog.TransferStarted(0);

            // 50 seconds in, still fine; enough bytes at 50s then buy a fresh minute from there.
            Assert.That(watchdog.IsStalled(50000), Is.False);
            watchdog.ReportReceived(DownloadStallWatchdog.MOVEMENT_BYTES, 50000);

            Assert.Multiple(() =>
            {
                // the point past which the un-reset watchdog would have been stalled.
                Assert.That(watchdog.IsStalled(timeout + 1), Is.False);
                Assert.That(watchdog.IsStalled(50000 + timeout), Is.False);
                Assert.That(watchdog.IsStalled(50000 + timeout + 1), Is.True);
            });
        }

        /// <summary>
        /// A full package is about 200 MB, so at 50 KB a second velopack's percentage, which moves in steps of three, stands still for
        /// two minutes at a time. The download goes on.
        /// </summary>
        [Test]
        public void ASlowDownloadIsNotStalled()
        {
            var watchdog = new DownloadStallWatchdog(0);
            watchdog.TransferStarted(0);

            for (double now = 1000; now <= 20 * timeout; now += 1000)
            {
                watchdog.ReportReceived(50_000, now);
                Assert.That(watchdog.IsStalled(now + 900), Is.False);
            }
        }

        /// <summary>A few bytes now and then are the throttled connection the watchdog exists for.</summary>
        [Test]
        public void ATrickleIsStalled()
        {
            var watchdog = new DownloadStallWatchdog(0);
            watchdog.TransferStarted(0);

            for (double now = 1000; now <= timeout; now += 1000)
                watchdog.ReportReceived(1000, now);

            Assert.That(watchdog.IsStalled(timeout + 1), Is.True);
        }

        /// <summary>Once every file is there velopack puts the new version together from them, and reports nothing for minutes.</summary>
        [Test]
        public void NothingIsStalledOnceTheFilesAreThere()
        {
            var watchdog = new DownloadStallWatchdog(0);
            watchdog.TransferStarted(0);
            watchdog.TransferStarted(10);
            watchdog.TransferEnded();
            Assert.That(watchdog.IsStalled(timeout + 1), Is.True, "one is still on its way");

            watchdog.TransferEnded();
            Assert.That(watchdog.IsStalled(10 * timeout), Is.False);

            watchdog.TransferStarted(10 * timeout);
            Assert.That(watchdog.IsStalled(11 * timeout), Is.False, "the next file has its own minute");
            Assert.That(watchdog.IsStalled(11 * timeout + 1), Is.True);
        }

        [Test]
        public async Task TheStreamStoresWhatItCounts()
        {
            var stored = new MemoryStream();
            int counted = 0;
            byte[] data = Enumerable.Range(0, 200_000).Select(i => (byte)i).ToArray();

            using (var stream = new WatchedDownloadStream(stored, bytes => counted += bytes))
            {
                await new MemoryStream(data).CopyToAsync(stream).ConfigureAwait(false);
                await stream.WriteAsync(data.AsMemory(10, 20)).ConfigureAwait(false);
                stream.Write(data, 0, 5);
            }

            Assert.That(counted, Is.EqualTo(data.Length + 25));
            Assert.That(stored.ToArray(), Is.EqualTo(data.Concat(data[10..30]).Concat(data[..5])));
        }

        /// <summary>
        /// The boundary belongs to the download: exactly at the timeout is not yet stalled, one
        /// millisecond past it is. Pinned so the comparison cannot silently flip strictness.
        /// </summary>
        [Test]
        public void BoundaryIsExclusive()
        {
            var watchdog = new DownloadStallWatchdog(500);

            Assert.Multiple(() =>
            {
                Assert.That(watchdog.IsStalled(500 + timeout - 1), Is.False);
                Assert.That(watchdog.IsStalled(500 + timeout), Is.False);
                Assert.That(watchdog.IsStalled(500 + timeout + 1), Is.True);
            });
        }
    }
}

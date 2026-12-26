// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Updater
{
    /// <summary>
    /// Decides when an update download has stopped arriving.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This exists because the download had no time limit at all: a throttled connection that
    /// delivers nothing simply leaves the notification reading "Downloading update..." forever
    /// (observed: over 35 minutes). A plain overall timeout is the wrong instrument, since a slow
    /// but honest download of a full package can legitimately take a long time. What is being
    /// watched here is MOVEMENT, not elapsed time.
    /// </para>
    /// <para>
    /// It counts the bytes that arrive. The percentage velopack reports is no use for that: it moves in steps of three, 6 MB
    /// of a full package, so a download under about 100 KB a second read as stalled each time. And a stopped download starts
    /// from zero again, as velopack deletes the partial package.
    /// </para>
    /// <para>
    /// This type holds no clock of its own: every method takes the current time in milliseconds from
    /// its caller, which keeps the decision pure and directly testable. Any monotonic millisecond
    /// source will do as long as the caller uses one consistently.
    /// </para>
    /// </remarks>
    public class DownloadStallWatchdog
    {
        /// <summary>
        /// How long the download may take over <see cref="MOVEMENT_BYTES"/> before it counts as stalled.
        /// </summary>
        public const double STALL_TIMEOUT_MS = 60_000;

        /// <summary>
        /// How much has to arrive to count as movement: about 8 KB a second. Slower than that, another try, which goes to the
        /// other host, is worth more than the hours it would take.
        /// </summary>
        public const int MOVEMENT_BYTES = 500_000;

        private readonly object stateLock = new object();

        private double lastMovementMs;

        /// <summary>What arrived since the last movement.</summary>
        private long received;

        /// <summary>How many files are arriving, or null before the first one was asked for.</summary>
        private int? transfers;

        /// <summary>
        /// Starts the watchdog. A download that never receives anything is measured against
        /// <paramref name="startMs"/>, so it stalls out rather than waiting indefinitely.
        /// </summary>
        public DownloadStallWatchdog(double startMs)
        {
            lastMovementMs = startMs;
        }

        /// <summary>A file was asked for. Several can arrive at once.</summary>
        public void TransferStarted(double nowMs)
        {
            lock (stateLock)
            {
                if (transfers is null or 0)
                {
                    lastMovementMs = nowMs;
                    received = 0;
                }

                transfers = (transfers ?? 0) + 1;
            }
        }

        /// <summary>A file has arrived, or its transfer failed. Once none is left, the package is being put together or checked, which takes its time.</summary>
        public void TransferEnded()
        {
            lock (stateLock)
                transfers--;
        }

        /// <summary>Counts bytes that arrived.</summary>
        /// <remarks>
        /// Reports arrive on velopack's download thread while <see cref="IsStalled"/> is polled from
        /// the update thread, hence the lock.
        /// </remarks>
        public void ReportReceived(int bytes, double nowMs)
        {
            lock (stateLock)
            {
                received += bytes;

                if (received < MOVEMENT_BYTES)
                    return;

                received = 0;
                lastMovementMs = nowMs;
            }
        }

        /// <summary>
        /// Whether a file is arriving and more than <see cref="STALL_TIMEOUT_MS"/> has passed since the last movement
        /// (or since the start, if nothing has moved yet). Exactly at the timeout is not yet
        /// stalled: the boundary belongs to the download.
        /// </summary>
        public bool IsStalled(double nowMs)
        {
            lock (stateLock)
                return transfers != 0 && nowMs - lastMovementMs > STALL_TIMEOUT_MS;
        }
    }
}

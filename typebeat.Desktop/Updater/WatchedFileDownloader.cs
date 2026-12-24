// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using typebeat.Game.Updater;
using Velopack.Sources;

namespace typebeat.Desktop.Updater
{
    /// <summary>
    /// Velopack's own downloader, which tells the <see cref="Watchdog"/> of every piece that arrives.
    /// </summary>
    internal class WatchedFileDownloader : HttpClientFileDownloader
    {
        /// <summary>The watchdog of the update being downloaded, if there is one.</summary>
        public volatile DownloadStallWatchdog? Watchdog;

        protected override async Task DownloadToStreamInternal(HttpClient client, string requestUri, Stream destination, Action<int>? progress = null, CancellationToken cancelToken = default)
        {
            if (Watchdog is not DownloadStallWatchdog watchdog)
            {
                await base.DownloadToStreamInternal(client, requestUri, destination, progress, cancelToken).ConfigureAwait(false);
                return;
            }

            watchdog.TransferStarted(Environment.TickCount64);

            try
            {
                var watched = new WatchedDownloadStream(destination, bytes => watchdog.ReportReceived(bytes, Environment.TickCount64));
                await base.DownloadToStreamInternal(client, requestUri, watched, progress, cancelToken).ConfigureAwait(false);
            }
            finally
            {
                watchdog.TransferEnded();
            }
        }
    }
}

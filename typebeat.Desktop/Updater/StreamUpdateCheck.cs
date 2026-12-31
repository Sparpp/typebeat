// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Threading.Tasks;
using typebeat.Game.Configuration;
using typebeat.Game.Updater;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace typebeat.Desktop.Updater
{
    /// <summary>
    /// Finds the build to update an install to, among the streams its player is offered.
    /// </summary>
    internal class StreamUpdateCheck
    {
        /// <summary>What a check found.</summary>
        /// <param name="Manager">What downloads and installs <paramref name="Update"/>.</param>
        /// <param name="Update">The build to install, or null when there is none.</param>
        /// <param name="WaitingToSwitch">Whether the player is leaving Tactile, and Linear has no build yet that can open their database.</param>
        public readonly record struct Result(Velopack.UpdateManager? Manager, UpdateInfo? Update, bool WaitingToSwitch);

        private readonly IVelopackLocator install;
        private readonly IFileDownloader downloader;
        private readonly ReleaseStream running;
        private readonly ReleaseStream chosen;
        private readonly int databaseVersion;
        private readonly Action<string> log;

        /// <param name="install">The install to update.</param>
        /// <param name="downloader">What fetches the feeds and packages.</param>
        /// <param name="running">The stream the running build is from.</param>
        /// <param name="chosen">The stream the player is on.</param>
        /// <param name="databaseVersion">The database version of the running build.</param>
        /// <param name="log">Where to write what was found.</param>
        public StreamUpdateCheck(IVelopackLocator install, IFileDownloader downloader, ReleaseStream running, ReleaseStream chosen, int databaseVersion, Action<string> log)
        {
            this.install = install;
            this.downloader = downloader;
            this.running = running;
            this.chosen = chosen;
            this.databaseVersion = databaseVersion;
            this.log = log;
        }

        public async Task<Result> FindAsync(string feedUrl)
        {
            var result = new Result();

            foreach (var stream in ReleaseStreams.OfferedOn(chosen))
            {
                var manager = new Velopack.UpdateManager(new SimpleWebSource(feedUrl, downloader), new UpdateOptions
                {
                    ExplicitChannel = ReleaseStreams.Channel(installedChannel, stream),
                    AllowVersionDowngrade = ReleaseStreams.AllowsOlderBuild(running, chosen)
                }, install);

                UpdateInfo? update;

                try
                {
                    update = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
                }
                catch (Exception e) when (stream == ReleaseStream.Tactile)
                {
                    // A platform has no Tactile feed until its first Tactile build, and Linear's builds are offered either way.
                    log($"Could not check for {stream} builds ({e.Message})");
                    continue;
                }

                if (update == null)
                    continue;

                var release = update.TargetFullRelease;

                if (!ReleaseStreams.CanOpenDatabase(ReleaseStreams.DatabaseVersionOf(release.NotesMarkdown), databaseVersion, update.IsDowngrade))
                {
                    log($"{stream} build {release.Version} can't open this build's database ({databaseVersion}), so it is not installed");
                    result = result with { WaitingToSwitch = ReleaseStreams.AllowsOlderBuild(running, chosen) };
                    continue;
                }

                if (result.Update != null && result.Update.TargetFullRelease.Version > release.Version)
                    continue;

                // The small packages of a stream build on that stream's builds.
                result = new Result(manager, stream == running ? update : new UpdateInfo(release, update.IsDowngrade), false);
            }

            return result;
        }

        /// <summary>
        /// Whether Tactile has a build of its own for this install, or null when the website doesn't say.
        /// </summary>
        public async Task<bool?> TactileDiffersAsync(string feedUrl)
        {
            try
            {
                string answer = await downloader.DownloadString(ReleaseStreams.ComparisonUrl(feedUrl)).ConfigureAwait(false);

                return ReleaseStreams.TactileDiffers(answer, installedChannel);
            }
            catch (Exception e)
            {
                log($"Could not tell whether Tactile differs from Linear ({e.Message})");
                return null;
            }
        }

        private string installedChannel => install.Channel ?? VelopackRuntimeInfo.SystemOs.GetOsShortName();

        /// <summary>
        /// Deletes a Tactile build that was downloaded and is not installed yet, once the player has left Tactile. The next start would
        /// install it.
        /// </summary>
        public void DiscardLeftStream()
        {
            if (chosen == ReleaseStream.Tactile || install.PackagesDir == null)
                return;

            foreach (var package in install.GetLocalPackages())
            {
                if (package.Version <= install.CurrentlyInstalledVersion || ReleaseStreams.OfPackage(package.FileName) != ReleaseStream.Tactile)
                    continue;

                log($"Discarding {package.FileName}, which is from a stream the player has left");
                File.Delete(Path.Combine(install.PackagesDir, package.FileName));
            }
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using typebeat.Game.Configuration;

namespace typebeat.Game.Updater
{
    /// <summary>
    /// How the two <see cref="ReleaseStream"/>s are told apart, and which of their builds an install may take.
    /// </summary>
    /// <remarks>
    /// Both are in the same folder on the server (see <see cref="UpdateFeed"/>), each with velopack channels of its own: a Tactile channel is
    /// the Linear one with <see cref="tactile"/> behind it, and so is the version a Tactile build shows. The number itself is used only once,
    /// in either stream, so a higher one is always the later build.
    /// </remarks>
    public static class ReleaseStreams
    {
        private const string tactile = "-tactile";

        private static readonly Regex database_line = new Regex(@"^Database version: (\d{1,9})\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant);

        /// <summary>The stream a build is from, by the version it shows.</summary>
        public static ReleaseStream OfBuild(string version) => version.EndsWith(tactile, StringComparison.Ordinal) ? ReleaseStream.Tactile : ReleaseStream.Linear;

        /// <summary>The stream a downloaded package is from, by its file name (<c>typebeat-2026.1226.0-win-tactile-full.nupkg</c>).</summary>
        public static ReleaseStream OfPackage(string fileName) => fileName.Contains($"{tactile}-", StringComparison.Ordinal) ? ReleaseStream.Tactile : ReleaseStream.Linear;

        /// <summary>The velopack channel of a stream, for an install that came from either stream's channel.</summary>
        public static string Channel(string installedChannel, ReleaseStream stream)
        {
            string linear = installedChannel.EndsWith(tactile, StringComparison.Ordinal) ? installedChannel[..^tactile.Length] : installedChannel;

            return stream == ReleaseStream.Tactile ? linear + tactile : linear;
        }

        /// <summary>The streams whose builds are offered to somebody on a stream. Tactile takes Linear's builds too, whenever they are newer.</summary>
        public static ReleaseStream[] OfferedOn(ReleaseStream chosen)
            => chosen == ReleaseStream.Tactile ? new[] { ReleaseStream.Linear, ReleaseStream.Tactile } : new[] { ReleaseStream.Linear };

        /// <summary>
        /// Where the website says which platforms have a Tactile build that isn't the same as Linear's, beside the feeds in <paramref name="feedUrl"/>.
        /// </summary>
        public static string ComparisonUrl(string feedUrl) => $"{feedUrl.TrimEnd('/')}/streams";

        /// <summary>
        /// Whether Tactile has a build of its own for an install, one that isn't the same as Linear's.
        /// </summary>
        /// <param name="comparison">What the website answered at <see cref="ComparisonUrl"/>: <c>{"tactile":["win"]}</c>, the Linear channels of the
        /// platforms that have one.</param>
        /// <param name="installedChannel">The channel the install came from, of either stream.</param>
        public static bool TactileDiffers(string comparison, string installedChannel)
            => ((JArray)JObject.Parse(comparison)["tactile"]!).Values<string>().Contains(Channel(installedChannel, ReleaseStream.Linear));

        /// <summary>
        /// Whether an older build than the running one may be installed: only to leave Tactile. Anywhere else the feed is trusted for what the
        /// newest build is, not to put players back on an older one with known holes.
        /// </summary>
        public static bool AllowsOlderBuild(ReleaseStream running, ReleaseStream chosen) => running == ReleaseStream.Tactile && chosen == ReleaseStream.Linear;

        /// <summary>
        /// The database version a release was published with, from its release notes. Null for one that doesn't say, as none did before there
        /// were two streams.
        /// </summary>
        public static int? DatabaseVersionOf(string? releaseNotes)
            => releaseNotes != null && database_line.Match(releaseNotes) is { Success: true } match ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : null;

        /// <summary>
        /// Whether a build can open the player's database. One that can't would start with an empty library. A release that doesn't say is
        /// taken as an update, and not as a step back.
        /// </summary>
        /// <param name="offered">The build's <see cref="DatabaseVersionOf"/>.</param>
        /// <param name="current">The database version of the running build.</param>
        /// <param name="isOlderBuild">Whether the build is older than the running one.</param>
        public static bool CanOpenDatabase(int? offered, int current, bool isOlderBuild) => offered is int version ? version >= current : !isOlderBuild;
    }
}

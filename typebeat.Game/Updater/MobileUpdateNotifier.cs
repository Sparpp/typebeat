// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Platform;
using typebeat.Game.Localisation;
using typebeat.Game.Online;
using typebeat.Game.Online.API;

namespace typebeat.Game.Updater
{
    /// <summary>
    /// Says when there is a newer version of the Android app. Players download it from the website and install it over
    /// the one they have.
    /// </summary>
    public partial class MobileUpdateNotifier : UpdateManager
    {
        /// <summary>
        /// The website, and the direct host for networks that can't reach it (see <see cref="UpdateFeed"/>).
        /// </summary>
        private static readonly string[] sites = { TypebeatEndpointConfiguration.PRODUCTION_ROOT, TypebeatEndpointConfiguration.PRODUCTION_BSS_ROOT };

        [Resolved]
        private OsuGameBase game { get; set; } = null!;

        [Resolved]
        private GameHost host { get; set; } = null!;

        private volatile bool updateFound;

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // A phone keeps the app open in the background for days.
            Scheduler.AddDelayed(() =>
            {
                // Another check would take the notification away.
                if (!updateFound)
                    CheckForUpdate();
            }, 60000 * 30, true);
        }

        protected override async Task<bool> PerformUpdateCheck(CancellationToken cancellationToken)
        {
            string site = sites[0];
            Feed feed;

            try
            {
                feed = await fetch(site, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                Logger.Log($"Update check against {site} failed ({e.Message}), trying {sites[1]}");
                feed = await fetch(site = sites[1], cancellationToken).ConfigureAwait(false);
            }

            string version = game.Version.Split('-').First();
            string? newVersion = feed.NewerThan(version);

            if (newVersion == null)
                return false;

            updateFound = true;

            Notifications.Post(new UpdateAvailableNotification(cancellationToken)
            {
                Text = LocalisableString.Interpolate($"{NotificationsStrings.UpdateAvailable(version, newVersion)}\n\n{NotificationsStrings.UpdateAvailableManualInstall}"),
                Icon = FontAwesome.Solid.Download,
                Activated = () =>
                {
                    // The page and not the .apk itself: opened from an app, the download of one can vanish without a word.
                    host.OpenUrlExternally($@"{site}/download");
                    return true;
                }
            });

            return true;
        }

        private static async Task<Feed> fetch(string site, CancellationToken cancellationToken)
        {
            var request = new OsuJsonWebRequest<Feed>($@"{site}/releases/releases.android.json");
            await request.PerformAsync(cancellationToken).ConfigureAwait(false);
            return request.ResponseObject;
        }

        /// <summary>
        /// What the build that puts the app on the website writes next to the desktop updater's own feeds, in their shape.
        /// </summary>
        public class Feed
        {
            [JsonProperty("Assets")]
            public Asset[] Assets { get; set; } = Array.Empty<Asset>();

            public class Asset
            {
                [JsonProperty("Version")]
                public string Version { get; set; } = string.Empty;
            }

            /// <summary>
            /// The newest version in the feed if it is newer than <paramref name="version"/>, else null.
            /// </summary>
            public string? NewerThan(string version)
            {
                if (!Version.TryParse(version, out var current))
                    return null;

                return Assets.Select(a => Version.TryParse(a.Version, out var v) ? v : null)
                             .Where(v => v > current)
                             .Max()?.ToString();
            }
        }
    }
}

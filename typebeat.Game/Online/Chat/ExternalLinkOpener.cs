// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Platform;
using typebeat.Game.Configuration;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Overlays.Notifications;
using WebCommonStrings = typebeat.Game.Resources.Localisation.Web.CommonStrings;

namespace typebeat.Game.Online.Chat
{
    public partial class ExternalLinkOpener : Component
    {
        [Resolved]
        private GameHost host { get; set; } = null!;

        [Resolved]
        private OsuGame? game { get; set; }

        [Resolved]
        private IDialogOverlay? dialogOverlay { get; set; }

        [Resolved]
        private INotificationOverlay? notificationOverlay { get; set; }

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        private Bindable<bool> externalLinkWarning = null!;

        [BackgroundDependencyLoader(true)]
        private void load(OsuConfigManager config)
        {
            externalLinkWarning = config.GetBindable<bool>(OsuSetting.ExternalLinkWarning);
        }

        /// <summary>
        /// What a link the game was asked to open is: the address it resolves to and whether that address is
        /// one of the game's own, or nothing, if it is one the game does not open at all.
        /// </summary>
        /// <remarks>
        /// From upstream's checks (the address is parsed, never compared as text), with the game's own hosts
        /// decided by <see cref="TrustedDomains"/> where upstream compares against the website's host alone.
        /// Refused: any scheme but http, https and mailto, an address carrying a user name or password (what
        /// stands before the @ reads as the host), a port on one of the game's own hosts that is not the port
        /// the game talks to that host on, and any port but the default on another host.
        /// </remarks>
        /// <param name="userInput">The link, absolute or relative to the website.</param>
        /// <param name="endpoints">The endpoints the session is on.</param>
        /// <param name="url">The address to open.</param>
        /// <param name="isTrustedDomain">Whether it is one of the game's own, which is opened without a warning.</param>
        public static bool TryResolve(string userInput, EndpointConfiguration endpoints, [NotNullWhen(true)] out string? url, out bool isTrustedDomain)
        {
            url = null;
            isTrustedDomain = false;

            if (!Uri.TryCreate(endpoints.WebsiteUrl, UriKind.Absolute, out var websiteUri))
                return false;

            Uri.TryCreate(endpoints.APIUrl, UriKind.Absolute, out var apiUri);

            // this intentionally handles BOTH root-relative (`/abc`) and absolute paths
            // using checks such as `userInput.StartsWith('/')` is NOT valid because of protocol-relative URIs (e.g. `//evil.test`)
            Uri.TryCreate(websiteUri, userInput, out var parsedUri);

            switch (parsedUri?.Scheme)
            {
                case @"http":
                case @"https":
                    if (!string.IsNullOrEmpty(parsedUri.UserInfo))
                        return false;

                    if (TrustedDomains.IsTrustedUrl(parsedUri.AbsoluteUri, apiUri, websiteUri))
                    {
                        if (!hasExpectedPort(parsedUri, websiteUri, apiUri))
                            return false;

                        isTrustedDomain = true;
                    }
                    else if (!parsedUri.IsDefaultPort)
                        return false;

                    break;

                case @"mailto":
                    // allowed but not trusted
                    break;

                default:
                    return false;
            }

            url = parsedUri.ToString();
            return true;
        }

        /// <summary>
        /// Whether an address on one of the game's own hosts is on a port the game itself uses there: the
        /// port of an endpoint on that host, or the default where no endpoint is on it (a subdomain).
        /// </summary>
        private static bool hasExpectedPort(Uri uri, params Uri?[] ownEndpoints)
        {
            var onSameHost = ownEndpoints.Where(o => o != null && string.Equals(o.Host, uri.Host, StringComparison.OrdinalIgnoreCase)).ToArray();

            return onSameHost.Length > 0 ? onSameHost.Any(o => o!.Port == uri.Port) : uri.IsDefaultPort;
        }

        public void OpenUrlExternally(string userInput, LinkWarnMode warnMode = LinkWarnMode.Default)
        {
            if (!TryResolve(userInput, api.Endpoints, out string? url, out bool isTrustedDomain))
            {
                notificationOverlay?.Post(new SimpleErrorNotification
                {
                    Text = NotificationsStrings.UnsupportedOrDangerousUrlProtocol(userInput),
                });

                return;
            }

            bool shouldWarn;

            switch (warnMode)
            {
                case LinkWarnMode.Default:
                    shouldWarn = externalLinkWarning.Value && !isTrustedDomain;
                    break;

                case LinkWarnMode.AlwaysWarn:
                    shouldWarn = true;
                    break;

                case LinkWarnMode.NeverWarn:
                    shouldWarn = false;
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(warnMode), warnMode, null);
            }

            if (dialogOverlay != null && shouldWarn)
                dialogOverlay.Push(new ExternalLinkDialog(url, () => host.OpenUrlExternally(url), () => game?.CopyToClipboard(url)));
            else
                host.OpenUrlExternally(url);
        }

        public partial class ExternalLinkDialog : PopupDialog
        {
            public ExternalLinkDialog(string url, Action openExternalLinkAction, Action copyExternalLinkAction)
            {
                HeaderText = DialogStrings.CautionHeaderText;
                BodyText = DialogStrings.ExternalLinkBodyText(url);

                Icon = FontAwesome.Solid.ExclamationTriangle;

                Buttons = new PopupDialogButton[]
                {
                    new PopupDialogOkButton
                    {
                        Text = DialogStrings.ExternalLinkOkButton,
                        Action = openExternalLinkAction
                    },
                    new PopupDialogCancelButton
                    {
                        Text = CommonStrings.CopyLink,
                        Action = copyExternalLinkAction
                    },
                    new PopupDialogCancelButton
                    {
                        Text = WebCommonStrings.ButtonsCancel,
                    },
                };
            }
        }
    }
}

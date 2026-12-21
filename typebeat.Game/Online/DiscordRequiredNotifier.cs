// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;

namespace typebeat.Game.Online
{
    /// <summary>
    /// Tells a player who signs in to an account that has to link a Discord account (<see cref="APIMe.DiscordRequired"/>),
    /// once per account while the game runs.
    /// </summary>
    public partial class DiscordRequiredNotifier : Component
    {
        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private INotificationOverlay? notifications { get; set; }

        private IBindable<APIState> state = null!;
        private int toldUserId;

        protected override void LoadComplete()
        {
            base.LoadComplete();

            state = api.State.GetBoundCopy();
            state.BindValueChanged(s =>
            {
                if (s.NewValue != APIState.Online || api.LocalUser.Value is not APIMe { DiscordRequired: true } me || me.Id == toldUserId)
                    return;

                toldUserId = me.Id;
                notifications?.Post(new DiscordRequiredNotification());
            }, true);
        }
    }

    /// <summary>
    /// Says a Discord account has to be linked, at sign-in and after a play that would have ranked. Clicking it opens the
    /// website's account settings, where one is linked.
    /// </summary>
    public partial class DiscordRequiredNotification : SimpleNotification
    {
        public DiscordRequiredNotification()
        {
            Text = NotificationsStrings.DiscordRequired;
            Icon = FontAwesome.Brands.Discord;
        }

        [BackgroundDependencyLoader]
        private void load(OsuGame? game)
        {
            IconColour = Color4Extensions.FromHex(@"5865f2");

            Activated = () =>
            {
                game?.OpenUrlExternally(@"/settings");
                return true;
            };
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Diagnostics;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Development;
using osu.Framework.Graphics;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Threading;
using typebeat.Game.Configuration;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API
{
    public partial class LocalUserState : Component, ILocalUserState
    {
        public IBindable<APIUser> User => localUser;
        public IBindable<string?> AvatarUrl => avatarUrl;
        public IBindableList<APIRelation> Friends => friends;
        public IBindableList<APIRelation> Blocks => blocks;
        public IBindableList<int> FavouriteBeatmapSets => favouriteBeatmapSets;
        public IBindableDictionary<int, bool> FavouriteChanges => favouriteChanges;

        private readonly IAPIProvider api;

        private readonly Bindable<APIUser> localUser = new Bindable<APIUser>(createGuestUser());
        private readonly Bindable<string?> avatarUrl = new Bindable<string?>();
        private readonly BindableList<APIRelation> friends = new BindableList<APIRelation>();
        private readonly BindableList<APIRelation> blocks = new BindableList<APIRelation>();
        private readonly BindableList<int> favouriteBeatmapSets = new BindableList<int>();
        private readonly BindableDictionary<int, bool> favouriteChanges = new BindableDictionary<int, bool>();

        /// <summary>Whether <see cref="favouriteBeatmapSets"/> has been had since signing in, so that the next answer tells what changed.</summary>
        private bool favouritesKnown;

        /// <summary>
        /// How long after a failed request for one of the lists it is asked for again, in milliseconds. Nothing else would
        /// ask before the next sign-in, and the list would stay empty.
        /// </summary>
        private const double retry_delay = 60000;

        /// <summary>
        /// How long what was asked for stands before coming back to the window asks again, in milliseconds. The website can
        /// have changed any of it in the meantime.
        /// </summary>
        private const double refresh_interval = 3 * 60000;

        private double lastRefresh;
        private IBindable<bool> windowActive = null!;

        private ScheduledDelegate? friendsRetry;
        private ScheduledDelegate? blocksRetry;
        private ScheduledDelegate? favouritesRetry;

        #region Config settings synced from online

        // Upstream also kept the online status and a cached "was a supporter" flag for the placeholder user in sync here.
        // Neither is: the status is always Online, and the server reports every player as a non-supporter.

        private bool populatingSettings;

        private readonly Bindable<bool> configDirectMessagesFromFollowedOnly = new Bindable<bool>();

        #endregion

        /// <param name="api">The API the lists and the settings are asked of.</param>
        /// <param name="config">The settings that are synced with the website. Without it nothing is synced.</param>
        public LocalUserState(IAPIProvider api, OsuConfigManager? config = null)
        {
            this.api = api;

            if (config != null)
            {
                config.BindWith(OsuSetting.DirectMessagesFromFollowedOnly, configDirectMessagesFromFollowedOnly);
                configDirectMessagesFromFollowedOnly.BindValueChanged(_ => scheduleSettingSyncToWeb());
            }
        }

        [BackgroundDependencyLoader]
        private void load(GameHost host)
        {
            windowActive = host.IsActive.GetBoundCopy();
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // Scheduled as the window does not report this on the update thread.
            windowActive.BindValueChanged(active =>
            {
                if (active.NewValue)
                    Schedule(refresh);
            });
        }

        private void refresh()
        {
            if (api.State.Value != APIState.Online || Time.Current - lastRefresh < refresh_interval)
                return;

            lastRefresh = Time.Current;

            int userId = localUser.Value.OnlineID;

            var meReq = new GetMeRequest();
            meReq.Success += me =>
            {
                if (me.OnlineID == userId && localUser.Value.OnlineID == userId)
                    setAvatar(me.AvatarUrl);
            };

            api.Queue(meReq);

            UpdateFriends();
            UpdateFavouriteBeatmapSets();
        }

        private void setAvatar(string? url)
        {
            localUser.Value.AvatarUrl = url;
            avatarUrl.Value = url;
        }

        #region Logging in / out

        private static APIUser createGuestUser() => new GuestUser();

        /// <summary>
        /// Show a placeholder user if saved credentials are available.
        /// This is useful for storing local scores and showing a placeholder username after starting the game,
        /// until a valid connection has been established.
        /// </summary>
        public void SetPlaceholderLocalUser(string username)
        {
            if (!localUser.IsDefault)
                return;

            localUser.Value = new APIUser
            {
                Username = username,
            };
        }

        public void SetLocalUser(APIMe me)
        {
            localUser.Value = me;
            setAvatar(me.AvatarUrl);
            lastRefresh = Time.Current;

            syncSettingsFromWeb(me);
            UpdateFriends();
            UpdateBlocks();
            UpdateFavouriteBeatmapSets();
        }

        public void ClearLocalUser()
        {
            // Scheduled prior to state change such that the state changed event is invoked with the correct user and their friends present
            Schedule(() =>
            {
                localUser.Value = createGuestUser();
                avatarUrl.Value = null;
                friends.Clear();
                blocks.Clear();
                favouriteBeatmapSets.Clear();
                favouriteChanges.Clear();
                favouritesKnown = false;
            });
        }

        #endregion

        #region Setting sync between web and client

        private void syncSettingsFromWeb(APIMe me)
        {
            Debug.Assert(ThreadSafety.IsUpdateThread);

            populatingSettings = true;

            configDirectMessagesFromFollowedOnly.Value = me.PMFriendsOnly;

            populatingSettings = false;
        }

        private void syncSettingsToWeb()
        {
            Debug.Assert(ThreadSafety.IsUpdateThread);

            if (!api.IsLoggedIn || populatingSettings)
                return;

            var request = new UpdateUserOptionsRequest
            {
                UserSettings = new UpdateUserOptionsRequest.UserSettingUpdate
                {
                    PMFriendsOnly = configDirectMessagesFromFollowedOnly.Value
                }
            };
            request.Success += me =>
            {
                if (!api.IsLoggedIn || me.OnlineID != localUser.Value.OnlineID)
                    return;

                // Kept on the local user too, so a later failure goes back to what the server last said.
                localUser.Value.PMFriendsOnly = me.PMFriendsOnly;
                syncSettingsFromWeb(me);
            };
            request.Failure += ex =>
            {
                if (!api.IsLoggedIn)
                    return;

                // Logged without a notification: the switch going back to what the server holds is what the player sees.
                Logger.Log($@"Failed to synchronise setting: {ex.Message}", LoggingTarget.Network);
                if (localUser.Value is APIMe oldMe)
                    syncSettingsFromWeb(oldMe);
            };
            api.Queue(request);
        }

        private ScheduledDelegate? scheduledSync;

        private void scheduleSettingSyncToWeb()
        {
            if (populatingSettings)
                return;

            scheduledSync?.Cancel();
            scheduledSync = Scheduler.AddDelayed(syncSettingsToWeb, 500);
        }

        #endregion

        public void UpdateFriends()
        {
            friendsRetry?.Cancel();

            if (!api.IsLoggedIn)
                return;

            var friendsReq = new GetFriendsRequest();
            friendsReq.Success += res =>
            {
                var existingFriends = friends.Select(f => f.TargetID).ToHashSet();
                var updatedFriends = res.Select(f => f.TargetID).ToHashSet();

                // Add new friends into local list.
                friends.AddRange(res.Where(r => !existingFriends.Contains(r.TargetID)));

                // Remove non-friends from local list.
                friends.RemoveAll(f => !updatedFriends.Contains(f.TargetID));
            };

            friendsReq.Failure += _ => friendsRetry = Scheduler.AddDelayed(UpdateFriends, retry_delay);

            api.Queue(friendsReq);
        }

        public void UpdateBlocks()
        {
            blocksRetry?.Cancel();

            if (!api.IsLoggedIn)
                return;

            var blocksReq = new GetBlocksRequest();
            blocksReq.Success += res =>
            {
                var existingBlocks = blocks.Select(f => f.TargetID).ToHashSet();
                var updatedBlocks = res.Select(f => f.TargetID).ToHashSet();

                // Add new blocked users to local list.
                blocks.AddRange(res.Where(r => !existingBlocks.Contains(r.TargetID)));

                // Remove non-blocked users from local list.
                blocks.RemoveAll(b => !updatedBlocks.Contains(b.TargetID));

                // Remove friends who got blocked since last check.
                friends.RemoveAll(f => updatedBlocks.Contains(f.TargetID));
            };

            blocksReq.Failure += _ => blocksRetry = Scheduler.AddDelayed(UpdateBlocks, retry_delay);

            api.Queue(blocksReq);
        }

        public void UpdateFavouriteBeatmapSets()
        {
            favouritesRetry?.Cancel();

            if (!api.IsLoggedIn)
                return;

            var favouritesReq = new GetMyFavouriteBeatmapSetsRequest();
            favouritesReq.Success += res =>
            {
                var existingBeatmapSets = favouriteBeatmapSets.ToHashSet();
                var updatedBeatmapSets = res.BeatmapSetIds.ToHashSet();

                int[] added = updatedBeatmapSets.Except(existingBeatmapSets).ToArray();
                int[] removed = existingBeatmapSets.Except(updatedBeatmapSets).ToArray();

                favouriteBeatmapSets.AddRange(added);
                favouriteBeatmapSets.RemoveAll(b => !updatedBeatmapSets.Contains(b));

                if (favouritesKnown)
                {
                    foreach (int id in added)
                        favouriteChanges[id] = true;
                    foreach (int id in removed)
                        favouriteChanges[id] = false;
                }

                favouritesKnown = true;
            };

            favouritesReq.Failure += _ => favouritesRetry = Scheduler.AddDelayed(UpdateFavouriteBeatmapSets, retry_delay);

            api.Queue(favouritesReq);
        }

        public void SetFavourite(int beatmapSetId, bool favourited)
        {
            favouriteChanges[beatmapSetId] = favourited;

            UpdateFavouriteBeatmapSets();
        }
    }
}

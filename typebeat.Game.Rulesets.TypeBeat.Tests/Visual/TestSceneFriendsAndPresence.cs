// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Online;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Chat;
using typebeat.Game.Online.Metadata;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Dashboard.CurrentlyOnline;
using typebeat.Game.Overlays.Dashboard.Friends;
using typebeat.Game.Overlays.Dashboard.UserSearch;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Overlays.Profile;
using typebeat.Game.Overlays.Profile.Header.Components;
using typebeat.Game.Resources.Localisation.Web;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Tests.Visual.Metadata;
using typebeat.Game.Users;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The friends list and presence, on the metadata hub's data: the friends list loads the local user's friends and
    /// splits them by who is online, a friend's panel reads what they are doing in type!beat ("Typing lyrics" and the map),
    /// the dashboard's online list follows everyone's presence while it is shown, a friend coming online is announced (a
    /// click on it opens a direct message with them), and a profile's follow button adds and removes the friend.
    /// </summary>
    public partial class TestSceneFriendsAndPresence : OsuTestScene
    {
        private const int friend_a = 57_701;
        private const int friend_b = 57_702;
        private const int stranger = 57_703;

        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Purple);

        private TestMetadataClient metadataClient = null!;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("reset", () =>
            {
                dummyApi.HandleRequest = null;
                dummyApi.LocalUserState.Friends.Clear();
                Clear();
            });
        }

        [Test]
        public void TestFriendsListShowsWhoIsOnlineAndWhatTheyType()
        {
            AddStep("two friends", () => dummyApi.LocalUserState.Friends.AddRange(new[] { friend(friend_a, "Alto"), friend(friend_b, "Bass") }));

            AddStep("show the friends list", () => show(new BasicScrollContainer
            {
                RelativeSizeAxes = Axes.Both,
                Child = new FriendDisplay()
            }));

            assertVisiblePanels(2);

            AddStep("online only", () => this.ChildrenOfType<FriendOnlineStreamControl>().Single().Current.Value = OnlineStatus.Online);
            assertVisiblePanels(0);

            AddStep("a friend starts typing a map", () => metadataClient.FriendPresenceUpdated(friend_a, new UserPresence
            {
                Status = UserStatus.Online,
                Activity = new UserActivity.InSoloGame(typeBeatMap(), new TypeBeatRuleset().RulesetInfo),
            }));
            assertVisiblePanels(1);

            AddUntilStep("the panel reads what they are doing", () => statusText(friend_a), () => Is.EqualTo("Typing lyrics"));

            AddStep("offline only", () => this.ChildrenOfType<FriendOnlineStreamControl>().Single().Current.Value = OnlineStatus.Offline);
            assertVisiblePanels(1);

            AddStep("the friend goes offline", () => metadataClient.FriendPresenceUpdated(friend_a, null));
            assertVisiblePanels(2);

            AddStep("unfriend one", () => dummyApi.LocalUserState.Friends.RemoveAll(f => f.TargetID == friend_b));
            assertVisiblePanels(1);
        }

        [Test]
        public void TestOnlineListFollowsEveryonesPresenceWhileShown()
        {
            CurrentlyOnlineDisplay display = null!;
            int watching = 0;

            AddStep("answer user lookups", () => dummyApi.HandleRequest = req =>
            {
                if (req is not LookupUsersRequest lookup)
                    return false;

                lookup.TriggerSuccess(new GetUsersResponse { Users = lookup.UserIds.Select(id => new APIUser { Id = id, Username = $"Player {id}" }).ToList() });
                return true;
            });

            AddStep("show the online list", () =>
            {
                show(new BasicScrollContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = display = new CurrentlyOnlineDisplay()
                });

                metadataClient.OnBeginWatchingUserPresence += () => watching++;
                metadataClient.OnEndWatchingUserPresence += () => watching--;
            });

            AddUntilStep("watching everyone's presence", () => watching, () => Is.EqualTo(1));

            AddStep("a user comes online in song select", () => metadataClient.UserPresenceUpdated(stranger, new UserPresence
            {
                Status = UserStatus.Online,
                Activity = new UserActivity.ChoosingBeatmap(),
            }));

            AddUntilStep("listed", () => display.ChildrenOfType<OnlineUserPanel>().SingleOrDefault()?.User.Id, () => Is.EqualTo(stranger));
            AddAssert("nothing to spectate yet", () => display.ChildrenOfType<OnlineUserPanel>().Single().CanSpectate.Value, () => Is.False);

            AddStep("they start typing a map", () => metadataClient.UserPresenceUpdated(stranger, new UserPresence
            {
                Status = UserStatus.Online,
                Activity = new UserActivity.InSoloGame(typeBeatMap(), new TypeBeatRuleset().RulesetInfo),
            }));
            AddAssert("can be spectated", () => display.ChildrenOfType<OnlineUserPanel>().Single().CanSpectate.Value);

            AddStep("they go offline", () => metadataClient.UserPresenceUpdated(stranger, null));
            AddUntilStep("no longer listed", () => display.ChildrenOfType<OnlineUserPanel>().Any(), () => Is.False);

            AddStep("hide the list", () => display.OverlayState.Value = Visibility.Hidden);
            AddUntilStep("stopped watching", () => watching, () => Is.EqualTo(0));
        }

        [Test]
        public void TestFriendComingOnlineIsAnnounced()
        {
            NotificationOverlay notifications = null!;
            ChannelManager channelManager = null!;
            ChatOverlay chatOverlay = null!;

            AddStep("a friend", () => dummyApi.LocalUserState.Friends.Add(friend(friend_a, "Alto")));

            AddStep("show the notifier", () =>
            {
                notifications = new NotificationOverlay();
                show(new DependencyProvidingContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    CachedDependencies =
                    [
                        (typeof(INotificationOverlay), notifications),
                        (typeof(ChannelManager), channelManager = new ChannelManager(API)),
                        (typeof(ChatOverlay), chatOverlay = new ChatOverlay()),
                    ],
                    Children = new Drawable[]
                    {
                        channelManager,
                        chatOverlay,
                        notifications,
                        new FriendPresenceNotifier { NotificationDebounceTime = 0, OfflineDebounceTime = 0 },
                    }
                });
            });

            AddStep("the friend comes online", () => metadataClient.FriendPresenceUpdated(friend_a, new UserPresence { Status = UserStatus.Online }));
            AddUntilStep("announced", () => notifications.AllNotifications.Count(), () => Is.EqualTo(1));
            AddUntilStep("by name", () => notifications.AllNotifications.Single().Text.ToString(), () => Does.Contain("Alto"));
            AddStep("activate it", () => notifications.AllNotifications.Single().Activated!.Invoke());
            AddUntilStep("a direct message with the friend is open", () => channelManager.CurrentChannel.Value?.Type == ChannelType.PM
                                                                             && channelManager.CurrentChannel.Value.Users.Single().Id == friend_a);
            AddUntilStep("in the chat", () => chatOverlay.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddStep("close the chat", () => chatOverlay.Hide());

            AddStep("a stranger comes online", () =>
            {
                using (metadataClient.BeginWatchingUserPresence())
                    metadataClient.UserPresenceUpdated(stranger, new UserPresence { Status = UserStatus.Online });
            });
            AddWaitStep("give it time", 5);
            AddAssert("not announced", () => notifications.AllNotifications.Count(), () => Is.EqualTo(1));

            AddStep("the friend goes offline", () => metadataClient.FriendPresenceUpdated(friend_a, null));
            AddUntilStep("announced too", () => notifications.AllNotifications.Count(), () => Is.EqualTo(2));

            AddStep("switch the notices off", () => config.SetValue(OsuSetting.NotifyOnFollowedPresence, false));
            AddStep("the friend is back", () => metadataClient.FriendPresenceUpdated(friend_a, new UserPresence { Status = UserStatus.Online }));
            AddWaitStep("give it time", 5);
            AddStep("switch the notices on", () => config.SetValue(OsuSetting.NotifyOnFollowedPresence, true));
            AddWaitStep("give it time", 5);
            AddAssert("nothing said, then or later", () => notifications.AllNotifications.Count(), () => Is.EqualTo(2));
        }

        [Test]
        public void TestProfileFollowButtonAddsAndRemovesTheFriend()
        {
            FollowersButton button = null!;
            var requests = new List<string>();
            var serverFriends = new List<APIRelation>();
            var profileUser = new APIUser { Id = friend_a, Username = "Alto", FollowerCount = 4 };

            AddStep("serve the friend requests", () =>
            {
                requests.Clear();
                serverFriends.Clear();

                dummyApi.HandleRequest = req =>
                {
                    switch (req)
                    {
                        case AddFriendRequest add:
                            requests.Add($"add {add.TargetId}");
                            var relation = friend(add.TargetId, "Alto");
                            relation.Mutual = true;
                            serverFriends.Add(relation);
                            add.TriggerSuccess(new AddFriendResponse { UserRelation = relation });
                            return true;

                        case DeleteFriendRequest delete:
                            requests.Add($"delete {delete.TargetId}");
                            serverFriends.RemoveAll(f => f.TargetID == delete.TargetId);
                            delete.TriggerSuccess();
                            return true;

                        default:
                            return false;
                    }
                };
            });

            AddStep("show the profile's follow button", () => show(button = new FollowersButton
            {
                User = { Value = new UserProfileData(profileUser, new TypeBeatRuleset().RulesetInfo) }
            }));
            AddUntilStep("loaded", () => button.IsLoaded);

            AddAssert("offers to add", () => button.TooltipText.ToString(), () => Is.EqualTo(FriendsStrings.ButtonsAdd.ToString()));

            AddStep("follow", () => button.TriggerClick());
            AddUntilStep("added on the server", () => requests, () => Is.EqualTo(new[] { $"add {friend_a}" }));
            AddUntilStep("counted", () => followerCount(), () => Is.EqualTo("5"));
            AddAssert("offers to remove", () => button.TooltipText.ToString(), () => Is.EqualTo(FriendsStrings.ButtonsRemove.ToString()));

            // The game's LocalUserState refetches the list (GetFriendsRequest) after each change; the test API's does not.
            AddStep("the refetched list holds the friend", () => dummyApi.LocalUserState.Friends.AddRange(serverFriends));

            AddStep("unfollow", () => button.TriggerClick());
            AddUntilStep("removed on the server", () => requests, () => Is.EqualTo(new[] { $"add {friend_a}", $"delete {friend_a}" }));
            AddUntilStep("uncounted", () => followerCount(), () => Is.EqualTo("4"));
            AddAssert("offers to add again", () => button.TooltipText.ToString(), () => Is.EqualTo(FriendsStrings.ButtonsAdd.ToString()));

            string? followerCount() => button.ChildrenOfType<typebeat.Game.Graphics.Sprites.OsuSpriteText>().FirstOrDefault()?.Text.ToString();
        }

        [Test]
        public void TestUserSearchShowsTheLatestAnswerAndStopsLoadingWhenItFails()
        {
            UserSearchDisplay display = null!;
            var searches = new List<SearchUsersRequest>();

            AddStep("hold searches", () =>
            {
                searches.Clear();
                dummyApi.HandleRequest = req =>
                {
                    if (req is not SearchUsersRequest search)
                        return false;

                    searches.Add(search);
                    return true;
                };
            });

            AddStep("show the user search", () => show(new BasicScrollContainer
            {
                RelativeSizeAxes = Axes.Both,
                Child = display = new UserSearchDisplay()
            }));

            searchFor("al");
            searchFor("alto");
            AddStep("the first search is answered late", () => searches[0].TriggerSuccess(found("Al")));
            AddAssert("still loading, nobody shown", () => display.Loading.Value && !foundNames().Any());

            AddStep("the second is answered", () => searches[1].TriggerSuccess(found("Alto", "Alto too")));
            AddUntilStep("both players shown", foundNames, () => Is.EqualTo(new[] { "Alto", "Alto too" }));
            AddAssert("not loading", () => !display.Loading.Value);

            searchFor("bass");
            AddStep("the search fails", () => searches[2].TriggerFailure(new InvalidOperationException("search failed")));
            AddUntilStep("not loading, nobody shown", () => !display.Loading.Value && !foundNames().Any());

            void searchFor(string text)
            {
                AddStep($"type {text}", () => this.ChildrenOfType<SearchTextBox>().Single().Current.Value = text);
                AddUntilStep("searched", () => searches.LastOrDefault()?.Query, () => Is.EqualTo(text));
                AddAssert("loading", () => display.Loading.Value);
            }

            SearchUsersResponse found(params string[] names) => JsonConvert.DeserializeObject<SearchUsersResponse>(JsonConvert.SerializeObject(new
            {
                user = new { data = names.Select((name, i) => new { id = stranger + i, username = name }) }
            }))!;

            string[] foundNames() => this.ChildrenOfType<UserPanel>().Select(p => p.User.Username).ToArray();
        }

        private void show(Drawable content)
        {
            Child = new DependencyProvidingContainer
            {
                RelativeSizeAxes = Axes.Both,
                CachedDependencies = [(typeof(MetadataClient), metadataClient = new TestMetadataClient())],
                Children = new[] { metadataClient, content }
            };
        }

        private void assertVisiblePanels(int expected)
            => AddUntilStep($"{expected} friends shown", () => this.ChildrenOfType<FriendsList>().LastOrDefault()?.ChildrenOfType<FriendsList.FilterableUserPanel>().Count(p => p.IsPresent),
                () => Is.EqualTo(expected));

        private ExtendedUserPanel? panelOf(int userId) => this.ChildrenOfType<ExtendedUserPanel>().FirstOrDefault(p => p.User.Id == userId);

        private string? statusText(int userId) => statusSprite(userId)?.Text.ToString();

        private typebeat.Game.Graphics.Sprites.OsuSpriteText? statusSprite(int userId)
            => panelOf(userId)?.ChildrenOfType<typebeat.Game.Graphics.Sprites.OsuSpriteText>().FirstOrDefault(t => t is osu.Framework.Graphics.Cursor.IHasTooltip);

        private static APIRelation friend(int id, string username) => new APIRelation
        {
            RelationType = RelationType.Friend,
            TargetID = id,
            TargetUser = new APIUser { Id = id, Username = username, LastVisit = DateTimeOffset.Now.AddDays(-1) },
        };

        private static BeatmapInfo typeBeatMap() => new BeatmapInfo
        {
            OnlineID = 4242,
            DifficultyName = "Verse",
            Metadata = new BeatmapMetadata
            {
                Artist = "Lyric Artist",
                Title = "Lyric Song",
                Author = { Username = "mapper" },
            },
        };
    }
}

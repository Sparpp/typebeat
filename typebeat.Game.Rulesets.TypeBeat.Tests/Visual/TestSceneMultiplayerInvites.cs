// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Metadata;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Tests.Visual.OnlinePlay;
using typebeat.Game.Screens;
using typebeat.Game.Screens.OnlinePlay.Lounge;
using typebeat.Game.Screens.OnlinePlay.Multiplayer;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Tests.Visual.Metadata;
using typebeat.Game.Users;
using MatchType = typebeat.Game.Online.Rooms.MatchType;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Room invites, both ends. The inviter, in a room, is offered "Invite to room" on the panel of a user the metadata hub
    /// reports online and not already in the room, and choosing it asks the multiplayer server to invite that user. The
    /// invited player gets the client's own invitation notification, and activating it joins the room with the password the
    /// invitation carried (the room's listing hides it), entering the room screen. The activity the player publishes along
    /// the way (the lounge, then the room by name) is checked too.
    /// </summary>
    public partial class TestSceneMultiplayerInvites : ScreenTestScene
    {
        private const int host_user_id = 56_601;
        private const int invitee_user_id = 56_602;
        private const int offline_user_id = 56_603;

        private const string timing_json =
            "{\"version\":2,\"song_end_ms\":4000,\"lines\":[" +
            "{\"text\":\"one two\",\"start_ms\":500,\"end_ms\":1500,\"words\":[{\"text\":\"one\",\"start_ms\":500,\"end_ms\":1000},{\"text\":\"two\",\"start_ms\":1000,\"end_ms\":1500}]}]}";

        private static int nextOnlineId = 7_800_000;

        private BeatmapManager beatmaps = null!;

        [Cached(typeof(MetadataClient))]
        private readonly TestMetadataClient metadataClient = new TestMetadataClient();

        private TestMultiplayerComponents components = null!;
        private BeatmapInfo importedBeatmap = null!;

        private TestMultiplayerClient client => components.MultiplayerClient;

        [BackgroundDependencyLoader]
        private void load(GameHost host, AudioManager audio)
        {
            BeatmapStore beatmapStore;

            Dependencies.Cache(new RealmRulesetStore(Realm));
            Dependencies.Cache(beatmaps = new BeatmapManager(LocalStorage, Realm, API, audio, Resources, host, Beatmap.Default));
            Dependencies.CacheAs(beatmapStore = new RealmDetachedBeatmapStore());
            Dependencies.Cache(Realm);

            Add(beatmapStore);
            Add(metadataClient);
        }

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("import a type!beat map", () =>
            {
                LyricBeatmapDecoder.Register();
                importedBeatmap = importMap(Interlocked.Increment(ref nextOnlineId));
            });

            AddStep("load multiplayer", () => LoadScreen(components = new TestMultiplayerComponents()));
            AddUntilStep("wait for lounge to load", () => components.IsLoaded && this.ChildrenOfType<MultiplayerLoungeSubScreen>().FirstOrDefault()?.IsLoaded == true);
        }

        [Test]
        public void TestInvitationJoinsTheRoomWithItsPassword()
        {
            Room serverRoom = null!;
            Notification? posted = null;
            string? presentedPassword = null;

            AddAssert("the lounge reads as looking for a lobby", () => activity() is UserActivity.SearchingForLobby);

            AddStep("a password room on the server", () =>
            {
                components.RequestsHandler.AddServerSideRoom(serverRoom = createRoomModel("Invite room", "secret"), new APIUser { Id = host_user_id, Username = "Room host" });
            });

            AddStep("present invitations as the game does", () =>
            {
                client.PostNotification = n => posted = n;
                // OsuGame.PresentMultiplayerMatch joins through the Multiplayer screen's own Join, as here.
                client.PresentMatch = (room, password) =>
                {
                    presentedPassword = password;
                    components.MultiplayerScreen.Join(room, password);
                };
            });

            // Not waited on: the invitation looks the room up through the API, which answers on this (the update) thread.
            AddStep("the host invites the local user", () => ((IMultiplayerClient)client).Invited(host_user_id, serverRoom.RoomID!.Value, "secret"));

            AddUntilStep("the invitation is posted", () => posted is MultiplayerInvitationNotification);
            AddAssert("naming the inviter and the room", () => posted!.Text.ToString().Contains($"User {host_user_id}") && posted.Text.ToString().Contains("Invite room"));
            AddAssert("not joined yet", () => client.RoomJoined, () => Is.False);

            AddStep("activate the invitation", () => posted!.Activated!.Invoke());

            AddUntilStep("room screen open", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().FirstOrDefault()?.IsLoaded == true);
            AddUntilStep("joined", () => client.RoomJoined);
            AddAssert("with the invitation's password", () => presentedPassword, () => Is.EqualTo("secret"));
            AddAssert("the invited room", () => client.ServerAPIRoom?.Name, () => Is.EqualTo("Invite room"));
            AddUntilStep("the room reads as in a lobby, by name", () => activity() is UserActivity.InLobby lobby && lobby.GetDetails() == "Invite room");
        }

        [Test]
        public void TestInviteOfferedForAnOnlineUserOutsideTheRoom()
        {
            Room serverRoom = null!;
            UserListPanel invitee = null!;
            UserListPanel offline = null!;
            UserListPanel member = null!;

            AddStep("a room on the server", () =>
            {
                components.RequestsHandler.AddServerSideRoom(serverRoom = createRoomModel("Open room"), new APIUser { Id = host_user_id, Username = "Room host" });
            });

            AddStep("the hub reports two users online", () =>
            {
                metadataClient.FriendPresenceUpdated(invitee_user_id, new UserPresence { Status = UserStatus.Online });
                metadataClient.FriendPresenceUpdated(host_user_id, new UserPresence { Status = UserStatus.Online });
            });

            AddStep("show three user panels", () => Add(new DependencyProvidingContainer
            {
                RelativeSizeAxes = Axes.Both,
                CachedDependencies = [(typeof(MultiplayerClient), client)],
                Child = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Direction = FillDirection.Vertical,
                    Children = new Drawable[]
                    {
                        invitee = new UserListPanel(new APIUser { Id = invitee_user_id, Username = "Invitee" }) { RelativeSizeAxes = Axes.X, Height = 40 },
                        offline = new UserListPanel(new APIUser { Id = offline_user_id, Username = "Offline" }) { RelativeSizeAxes = Axes.X, Height = 40 },
                        member = new UserListPanel(new APIUser { Id = host_user_id, Username = "Room host" }) { RelativeSizeAxes = Axes.X, Height = 40 },
                    }
                }
            }));

            AddUntilStep("panels loaded", () => invitee.IsLoaded && offline.IsLoaded && member.IsLoaded);
            AddAssert("outside a room nobody can be invited", () => menuItems(invitee).Contains("Invite to room"), () => Is.False);

            AddStep("join the room", () => components.MultiplayerScreen.Join(serverRoom, null));
            AddUntilStep("joined", () => client.RoomJoined);
            AddStep("the host is in the room too", () => client.AddUser(new APIUser { Id = host_user_id, Username = "Room host" }));

            AddAssert("an online user outside the room can be invited", () => menuItems(invitee).Contains("Invite to room"));
            AddAssert("an offline user cannot", () => menuItems(offline).Contains("Invite to room"), () => Is.False);
            AddAssert("nor a user already in the room", () => menuItems(member).Contains("Invite to room"), () => Is.False);
            AddAssert("no private message item", () => menuItems(invitee).Contains("Send message"), () => Is.False);

            AddStep("invite", () => invitee.ContextMenuItems.OfType<OsuMenuItem>().Single(i => i.Text.Value.ToString() == "Invite to room").Action.Value!.Invoke());
            AddAssert("the server is asked to invite that user", () => client.InvitedUsers, () => Is.EqualTo(new[] { invitee_user_id }));

        }

        private UserActivity? activity() => ((IOsuScreen)components.MultiplayerScreen).Activity.Value;

        private static string[] menuItems(UserPanel panel) => panel.ContextMenuItems.OfType<OsuMenuItem>().Select(i => i.Text.Value.ToString()).ToArray();

        private BeatmapInfo importMap(int beatmapId)
        {
            string osuText = LyricOsuFormat.GenerateOsu("Invite Artist", $"Invite Song {beatmapId}", "audio.mp3", "tester", timing_json,
                beatmapId: beatmapId, beatmapSetId: beatmapId);

            var archive = new MemoryStream();

            using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
            {
                var entry = zip.CreateEntry($"Invite Artist - Invite Song {beatmapId} (tester) [type!beat].osu");
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(osuText);
            }

            archive.Position = 0;

            var imported = beatmaps.Import(new ImportTask(archive, $"invite-{beatmapId}.osz")).GetResultSafely();
            Assert.That(imported, Is.Not.Null, "the map imported");

            Realm.Write(r =>
            {
                var set = r.Find<BeatmapSetInfo>(imported!.ID)!;
                set.OnlineID = beatmapId;
                set.Status = BeatmapOnlineStatus.Ranked;

                foreach (var b in set.Beatmaps)
                {
                    b.OnlineID = beatmapId;
                    b.OnlineMD5Hash = b.MD5Hash;
                    b.Status = BeatmapOnlineStatus.Ranked;
                }
            });

            return beatmaps.QueryBeatmap(b => b.OnlineID == beatmapId)!;
        }

        private Room createRoomModel(string name, string? password = null) => new Room
        {
            Name = name,
            Password = password,
            Type = MatchType.HeadToHead,
            QueueMode = QueueMode.HostOnly,
            Playlist =
            [
                new PlaylistItem(importedBeatmap)
                {
                    RulesetID = importedBeatmap.Ruleset.OnlineID,
                }
            ]
        };
    }
}

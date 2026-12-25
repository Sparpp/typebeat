// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Chat;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Multiplayer.MatchTypes.TeamVersus;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Overlays.Chat;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Overlays.Mods;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Screens.OnlinePlay;
using typebeat.Game.Screens.OnlinePlay.Components;
using typebeat.Game.Screens.OnlinePlay.Match;
using typebeat.Game.Screens.OnlinePlay.Match.Components;
using typebeat.Game.Screens.OnlinePlay.Multiplayer;
using typebeat.Game.Screens.OnlinePlay.Multiplayer.Match;
using typebeat.Game.Screens.OnlinePlay.Multiplayer.Match.Playlist;
using typebeat.Game.Screens.OnlinePlay.Multiplayer.Participants;
using typebeat.Game.Screens.OnlinePlay.Multiplayer.Spectate;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Screens.Select;
using osuTK.Input;
using MatchType = typebeat.Game.Online.Rooms.MatchType;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Everything inside a room beyond the basic flow: team versus with its team results, a queue every player adds to, free mods
    /// with each player's own, freestyle with each player's own difficulty, the start countdown and auto start, the intro skip vote
    /// and auto skip, maximum participants, and room chat in the room and during play.
    /// </summary>
    public partial class TestSceneMultiplayerRooms
    {
        /// <summary>
        /// A map whose lyrics start five minutes in, so the play is still in its intro while the test votes on skipping it.
        /// </summary>
        private const string long_intro_timing_json =
            "{\"version\":2,\"song_end_ms\":600000,\"lines\":[" +
            "{\"text\":\"one two\",\"start_ms\":300000,\"end_ms\":301000,\"words\":[{\"text\":\"one\",\"start_ms\":300000,\"end_ms\":300500},{\"text\":\"two\",\"start_ms\":300500,\"end_ms\":301000}]}," +
            "{\"text\":\"three\",\"start_ms\":598000,\"end_ms\":599000,\"words\":[{\"text\":\"three\",\"start_ms\":598000,\"end_ms\":599000}]}]}";

        [Test]
        public void TestTeamVersusChangesTeamsAndShowsTheTeamResults()
        {
            createRoom(() => createRoomModel("Team room", type: MatchType.TeamVersus));

            AddUntilStep("local user is on a team", () => localTeam() == 0);
            AddStep("another player joins", () => client.AddUser(new APIUser { Id = other_user_id, Username = "Other" }));
            AddUntilStep("they are put on the other team", () => (client.ServerRoom?.Users.Single(u => u.UserID == other_user_id).MatchState as TeamVersusUserState)?.TeamID == 1);
            AddUntilStep("every panel shows its team", () => this.ChildrenOfType<TeamDisplay>().Count(d => d.DisplayedTeam != null) == 2);

            AddStep("press own team button", () =>
            {
                InputManager.MoveMouseTo(teamDisplay(API.LocalUser.Value.OnlineID));
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("local user changed team", () => localTeam() == 1);
            AddStep("press it again", () => InputManager.Click(MouseButton.Left));
            AddUntilStep("local user back on their team", () => localTeam() == 0);

            AddStep("press the other player's team button", () =>
            {
                InputManager.MoveMouseTo(teamDisplay(other_user_id));
                InputManager.Click(MouseButton.Left);
            });
            AddWaitStep("give the request time", 3);
            AddAssert("only the local user's own team changes", () => localTeam() == 0
                                                                    && (client.ServerRoom?.Users.Single(u => u.UserID == other_user_id).MatchState as TeamVersusUserState)?.TeamID == 1);

            AddStep("the other player is ready", () =>
            {
                client.ChangeUserBeatmapAvailability(other_user_id, BeatmapAvailability.LocallyAvailable());
                client.ChangeUserState(other_user_id, MultiplayerUserState.Ready);
            });

            startTheMatchWithTheOtherPlayer();

            AddUntilStep("the play shows the two team scores", () => components.CurrentScreen is MultiplayerPlayer player
                                                                     && player.ChildrenOfType<GameplayMatchScoreDisplay>().SingleOrDefault()?.Alpha == 1);

            AddUntilStep("local play finished", () => client.LocalUser?.State == MultiplayerUserState.FinishedPlay);
            AddStep("other player finishes", () => client.ChangeUserState(other_user_id, MultiplayerUserState.FinishedPlay));

            AddUntilStep("the team results are shown", () => components.CurrentScreen is MultiplayerTeamResultsScreen { IsLoaded: true });
        }

        /// <summary>
        /// A player who quits and changes team for the next round takes nothing with them: what they scored stays with the team
        /// they were on when the match began.
        /// </summary>
        [Test]
        public void TestATeamChangeDuringTheMatchMovesNoScore()
        {
            AddStep("import a long map", () => importedBeatmap = importMap(Interlocked.Increment(ref nextOnlineId), long_timing_json));
            createRoom(() => createRoomModel("Team change room", type: MatchType.TeamVersus));
            addReadyPlayer(other_user_id, team: 1);
            addReadyPlayer(third_user_id, team: 1);

            pressReadyButton();
            pressReadyButton();
            AddUntilStep("local user loaded", () => client.LocalUser?.State == MultiplayerUserState.Loaded);
            AddStep("the others load and start playing", () =>
            {
                foreach (int id in new[] { other_user_id, third_user_id })
                {
                    components.SpectatorClient.SendStartPlay(id, importedBeatmap.OnlineID);
                    client.ChangeUserState(id, MultiplayerUserState.Loaded);
                }
            });
            AddUntilStep("in gameplay", () => components.CurrentScreen is MultiplayerPlayer && leaderboard()?.Scores.Count == 3);

            AddStep("the others score", () =>
            {
                components.SpectatorClient.SendFramesFromUser(other_user_id, 10);
                components.SpectatorClient.SendFramesFromUser(third_user_id, 10);
            });
            AddUntilStep("both scored", () => leaderboard()!.Scores.Count(s => s.TotalScore.Value > 0) == 2);

            AddStep("one quits and changes team", () =>
            {
                client.ChangeUserState(third_user_id, MultiplayerUserState.Idle);
                client.SendUserMatchRequest(third_user_id, new ChangeTeamRequest { TeamID = 0 }).WaitSafely();
            });

            long before = 0;
            AddStep("the other player scores on", () =>
            {
                before = leaderboard()!.TeamScores[1].Value;
                components.SpectatorClient.SendFramesFromUser(other_user_id, 10);
            });
            AddUntilStep("which counts for their team", () => leaderboard()!.TeamScores[1].Value > before);
            AddAssert("the other team, without a point of its own, has none", () => leaderboard()!.TeamScores[0].Value, () => Is.EqualTo(0));
        }

        /// <summary>
        /// With everybody on one team there is nothing to compare, so the play shows no team scores (nor do the results and the
        /// spectator screen).
        /// </summary>
        [Test]
        public void TestEverybodyOnOneTeamShowsNoTeamScores()
        {
            AddStep("import a long map", () => importedBeatmap = importMap(Interlocked.Increment(ref nextOnlineId), long_timing_json));
            createRoom(() => createRoomModel("One team room", type: MatchType.TeamVersus));
            addReadyPlayer(other_user_id, team: 0);
            startTheMatchWithTheOtherPlayer();

            AddUntilStep("leaderboard tracks both players", () => leaderboard()?.Scores.Count == 2);
            AddAssert("one team is in the match", () => leaderboard()!.TeamScores.Count == 1);
            AddAssert("no team scores shown", () => ((Drawable)components.CurrentScreen).ChildrenOfType<GameplayMatchScoreDisplay>().Single().Alpha == 0);
        }

        [Test]
        public void TestAllPlayersQueueLetsEveryPlayerAddAndManageTheirOwnItems()
        {
            createRoom(() => createRoomModel("Queue room", queueMode: QueueMode.AllPlayers));

            AddStep("another player joins and is given host", () =>
            {
                client.AddUser(new APIUser { Id = other_user_id, Username = "Other" });
                client.TransferHost(other_user_id).WaitSafely();
            });
            AddUntilStep("local user is not host", () => client.ServerRoom?.Host?.UserID == other_user_id);

            AddStep("the host adds an item", () => client.AddUserPlaylistItem(other_user_id, new MultiplayerPlaylistItem
            {
                BeatmapID = importedBeatmap.OnlineID,
                BeatmapChecksum = importedBeatmap.MD5Hash,
                RulesetID = importedBeatmap.Ruleset.OnlineID,
            }).WaitSafely());

            AddUntilStep("a player who is not host can still add to the queue", () => this.ChildrenOfType<MultiplayerMatchSubScreen.AddItemButton>().Single().Alpha == 1);
            AddStep("press add", () => this.ChildrenOfType<MultiplayerMatchSubScreen.AddItemButton>().Single().TriggerClick());

            MultiplayerMatchSongSelect? songSelect = null;
            AddUntilStep("song select current", () => (songSelect = this.ChildrenOfType<MultiplayerMatchSongSelect>().FirstOrDefault()) != null
                                                       && songSelect.IsCurrentScreen() && !songSelect.IsFiltering);
            AddStep("pick the map", () => songSelect!.Beatmap.Value = beatmaps.GetWorkingBeatmap(importedBeatmap));
            AddUntilStep("map selected", () => songSelect!.Beatmap.Value.BeatmapInfo.OnlineID == importedBeatmap.OnlineID);
            confirmSongSelectWithEnter();
            AddUntilStep("back at the room", () => this.ChildrenOfType<MultiplayerMatchSongSelect>().FirstOrDefault() == null);

            AddUntilStep("the queue holds three items, one of them the host's", () => client.ServerRoom?.Playlist.Count == 3
                                                                                      && client.ServerRoom.Playlist.Count(i => i.OwnerID == other_user_id) == 1);
            AddUntilStep("the local user manages their own items and not the host's", () =>
            {
                var items = queuedItems();

                return items.Length == 3
                       && items.Where(i => i.Item.OwnerID == API.LocalUser.Value.OnlineID).All(i => i.AllowEditing && i.AllowDeletion)
                       && items.Where(i => i.Item.OwnerID == other_user_id).All(i => !i.AllowEditing && !i.AllowDeletion);
            });
        }

        [Test]
        public void TestFreeModsAndEachPlayersOwnMods()
        {
            createRoom(() => createRoomModel("Free mod room"));

            AddStep("host edits the current item", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().Single()
                                                             .ShowSongSelect(new PlaylistItem(client.ClientRoom!.CurrentPlaylistItem)));

            MultiplayerMatchSongSelect? songSelect = null;
            AddUntilStep("song select current", () => (songSelect = this.ChildrenOfType<MultiplayerMatchSongSelect>().FirstOrDefault()) != null
                                                       && songSelect.IsCurrentScreen() && !songSelect.IsFiltering);
            AddUntilStep("the item's map is selected", () => songSelect!.Beatmap.Value.BeatmapInfo.OnlineID == importedBeatmap.OnlineID);

            AddStep("require no fail", () => songSelect!.Mods.Value = new Mod[] { new TypeBeatModNoFail() });
            AddStep("allow flashlight as a free mod", () => this.ChildrenOfType<FreeModSelectOverlay>().Single().SelectedMods.Value = new Mod[] { new TypeBeatModFlashlight() });
            confirmSongSelectWithEnter();
            AddUntilStep("back at the room", () => this.ChildrenOfType<MultiplayerMatchSongSelect>().FirstOrDefault() == null);

            AddUntilStep("the item requires no fail and allows flashlight", () => client.ServerRoom?.Playlist.Single() is MultiplayerPlaylistItem item
                                                                                   && item.RequiredMods.Select(m => m.Acronym).SequenceEqual(new[] { "NF" })
                                                                                   && item.AllowedMods.Select(m => m.Acronym).SequenceEqual(new[] { "FL" }));

            ClickButtonWhenEnabled<UserModSelectButton>();
            AddUntilStep("the player's own mod select shows", () => this.ChildrenOfType<MultiplayerUserModSelectOverlay>().SingleOrDefault()?.State.Value == Visibility.Visible);
            AddUntilStep("mod select contents loaded", () => this.ChildrenOfType<ModColumn>().Any() && this.ChildrenOfType<ModColumn>().All(col => col.IsLoaded && col.ItemsLoaded));
            AddUntilStep("only the allowed mod is offered", () => this.ChildrenOfType<MultiplayerUserModSelectOverlay>().Single().ChildrenOfType<ModPanel>()
                                                                      .Where(p => p.Visible).Select(p => p.Mod.Acronym).SequenceEqual(new[] { "FL" }));
            AddStep("pick flashlight", () =>
            {
                InputManager.MoveMouseTo(this.ChildrenOfType<MultiplayerUserModSelectOverlay>().Single().ChildrenOfType<ModPanel>().Single(p => p.Mod is TypeBeatModFlashlight));
                InputManager.Click(MouseButton.Left);
            });

            AddUntilStep("the server has the player's own mod", () => client.LocalUser?.Mods.Select(m => m.Acronym).SequenceEqual(new[] { "FL" }) == true);
            AddUntilStep("the player plays the required mod and their own", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().Single().Mods.Value
                                                                                     .Select(m => m.Acronym).OrderBy(a => a).SequenceEqual(new[] { "FL", "NF" }));
            AddUntilStep("their panel shows it", () => participantPanel(API.LocalUser.Value.OnlineID)?.ChildrenOfType<ModDisplay>().Single().Current.Value
                                                                                                   .Select(m => m.Acronym).SequenceEqual(new[] { "FL" }) == true);
        }

        [Test]
        public void TestFreestyleLetsAPlayerPickTheirOwnDifficulty()
        {
            BeatmapInfo[] difficulties = Array.Empty<BeatmapInfo>();

            AddStep("import a set of two difficulties", () => difficulties = importMapSet(Interlocked.Increment(ref nextOnlineId), 2));
            AddStep("play its first", () => importedBeatmap = difficulties[0]);

            createRoom(() =>
            {
                var room = createRoomModel("Freestyle room");
                room.Playlist[0].Freestyle = true;
                return room;
            });

            AddUntilStep("the player may pick a style", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().Single().UserStyleEditingEnabled);
            AddStep("open the style select", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().Single().ShowUserStyleSelect());

            MultiplayerMatchFreestyleSelect? styleSelect = null;
            AddUntilStep("style select current", () => (styleSelect = this.ChildrenOfType<MultiplayerMatchFreestyleSelect>().FirstOrDefault()) != null
                                                       && styleSelect.IsCurrentScreen() && !styleSelect.IsFiltering);
            // The screen selects the item's own difficulty a moment after its list is there, which would replace one picked before that.
            double lastBusy = 0;
            AddStep("expect its first selection", () => lastBusy = Time.Current);
            AddUntilStep("its first selection is over", () =>
            {
                if (styleSelect!.IsFiltering)
                    lastBusy = Time.Current;

                return Time.Current - lastBusy > SongSelect.SELECTION_DEBOUNCE * 2;
            });

            AddStep("pick the other difficulty", () => styleSelect!.Beatmap.Value = beatmaps.GetWorkingBeatmap(difficulties[1]));
            AddUntilStep("difficulty selected", () => styleSelect!.Beatmap.Value.BeatmapInfo.OnlineID == difficulties[1].OnlineID);
            confirmSongSelectWithEnter();
            AddUntilStep("back at the room", () => this.ChildrenOfType<MultiplayerMatchFreestyleSelect>().FirstOrDefault()?.IsCurrentScreen() != true
                                                   && this.ChildrenOfType<MultiplayerMatchSubScreen>().Single().IsCurrentScreen());

            AddUntilStep("the server has the player's style", () => client.LocalUser?.BeatmapId == difficulties[1].OnlineID);
            AddAssert("the item still names the host's difficulty", () => client.ServerRoom?.Playlist.Single().BeatmapID == difficulties[0].OnlineID);
            AddUntilStep("the player's game is on their difficulty", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().Single().Beatmap.Value.BeatmapInfo.OnlineID == difficulties[1].OnlineID);
        }

        /// <summary>
        /// On a phone, or with a large interface, the room's sections are taller than what is left of the screen for them.
        /// </summary>
        [Test]
        public void TestTheOwnDifficultyCanBeReachedOnAShortScreen()
        {
            AddStep("interface scaled up", () => config.SetValue(OsuSetting.UIScale, 1.6f));
            createRoom(() =>
            {
                var room = createRoomModel("Short freestyle room");
                room.Playlist[0].Freestyle = true;
                return room;
            });
            AddUntilStep("the player may pick a style", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().Single().UserStyleEditingEnabled);

            AddUntilStep("the queue has room for an item", () => this.ChildrenOfType<MultiplayerQueueList>().Single().DrawHeight, () => Is.GreaterThanOrEqualTo(DrawableRoomPlaylistItem.HEIGHT));
            AddStep("turn the wheel over the column", () =>
            {
                InputManager.MoveMouseTo(this.ChildrenOfType<MultiplayerMatchSubScreen.AddItemButton>().Single());
                InputManager.ScrollVerticalBy(-20);
            });
            // The list of participants reaches down to where the room ends.
            AddUntilStep("the player's own difficulty is in view", () => ownDifficulty().ScreenSpaceDrawQuad.BottomLeft.Y,
                () => Is.LessThan(this.ChildrenOfType<ParticipantsList>().Single().ScreenSpaceDrawQuad.BottomLeft.Y + 1));
            AddStep("press its edit button", () =>
            {
                InputManager.MoveMouseTo(ownDifficulty().ChildrenOfType<DrawableRoomPlaylistItem.PlaylistEditButton>().Single());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the style select opens", () => this.ChildrenOfType<MultiplayerMatchFreestyleSelect>().Any());

            DrawableRoomPlaylistItem ownDifficulty() => this.ChildrenOfType<MultiplayerMatchSubScreen>().Single().ChildrenOfType<DrawableRoomPlaylistItem>()
                                                            .Single(i => i.FindClosestParent<MultiplayerPlaylist>() == null);
        }

        [Test]
        public void TestCountdownStartsAndStopsAndAutoStartReplacesIt()
        {
            createRoom(() => createRoomModel("Countdown room"));

            AddStep("another player joins ready", () =>
            {
                client.AddUser(new APIUser { Id = other_user_id, Username = "Other" });
                client.ChangeUserBeatmapAvailability(other_user_id, BeatmapAvailability.LocallyAvailable());
                client.ChangeUserState(other_user_id, MultiplayerUserState.Ready);
            });

            pressCountdownButton();
            AddStep("start a countdown", () =>
            {
                InputManager.MoveMouseTo(this.ChildrenOfType<Popover>().Single().ChildrenOfType<RoundedButton>().First());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the match start countdown runs", () => client.ServerRoom?.ActiveCountdowns.OfType<MatchStartCountdown>().Count() == 1);
            AddUntilStep("the room shows it", () => client.ClientRoom?.ActiveCountdowns.OfType<MatchStartCountdown>().Count() == 1);

            pressCountdownButton();
            AddStep("stop the countdown", () =>
            {
                InputManager.MoveMouseTo(this.ChildrenOfType<Popover>().Single().ChildrenOfType<RoundedButton>().Last());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the countdown stopped", () => client.ServerRoom?.ActiveCountdowns.Any() == false);

            AddStep("open the room settings", () => this.ChildrenOfType<MultiplayerMatchSettingsOverlay>().Single().Show());
            AddStep("auto start after 30 seconds", () => setEnumDropdown(this.ChildrenOfType<MultiplayerMatchSettingsOverlay>().Single(), "StartMode", 30));
            ClickButtonWhenEnabled<MultiplayerMatchSettingsOverlay.CreateOrUpdateButton>();

            AddUntilStep("the room auto starts", () => client.ServerRoom?.Settings.AutoStartDuration == TimeSpan.FromSeconds(30));
            AddUntilStep("so the host is offered no countdown", () => !this.ChildrenOfType<MultiplayerCountdownButton>().Single().IsPresent);
        }

        [Test]
        public void TestMaximumParticipantsInTheSettings()
        {
            createRoom(() => createRoomModel("Slots room"));

            AddStep("open the room settings", () => this.ChildrenOfType<MultiplayerMatchSettingsOverlay>().Single().Show());
            AddStep("limit the room to four players", () =>
            {
                var settings = this.ChildrenOfType<MultiplayerMatchSettingsOverlay>().Single();
                settings.ChildrenOfType<FormCheckBox>().Single(c => c.Caption.ToString() == "Player limit").Current.Value = true;
                settings.ChildrenOfType<FormSliderBar<byte>>().Single().Current.Value = 4;
            });
            ClickButtonWhenEnabled<MultiplayerMatchSettingsOverlay.CreateOrUpdateButton>();

            AddUntilStep("the room holds at most four", () => client.ServerRoom?.Settings.MaxParticipants == 4);
            AddUntilStep("the room's model has it", () => client.ClientAPIRoom?.MaxParticipants == 4);

            AddStep("open the room settings again", () => this.ChildrenOfType<MultiplayerMatchSettingsOverlay>().Single().Show());
            AddStep("lift the limit", () => this.ChildrenOfType<MultiplayerMatchSettingsOverlay>().Single()
                                                .ChildrenOfType<FormCheckBox>().Single(c => c.Caption.ToString() == "Player limit").Current.Value = false);
            ClickButtonWhenEnabled<MultiplayerMatchSettingsOverlay.CreateOrUpdateButton>();

            AddUntilStep("the room is unlimited", () => client.ServerRoom?.Settings.MaxParticipants == null);
        }

        [Test]
        public void TestRoomChatJoinsTheRoomChannelAndCarriesMessages()
        {
            createRoom(() => createRoomModel("Chat room"));

            int channelId = 0;
            AddStep("note the room's channel", () => channelId = client.ServerAPIRoom!.ChannelId);
            AddAssert("the room has a channel", () => channelId, () => Is.GreaterThan(0));

            // Joining the room joins its channel on the server, so the client only fetches what was said in it so far.
            AddUntilStep("the room's chat shows its channel", () => matchChat()?.Channel.Value?.Id == channelId
                                                                    && channelManager.JoinedChannels.Any(c => c.Id == channelId));
            AddUntilStep("and fetched its messages", () => components.RequestsHandler.ChatRequests.Contains($"messages {channelId}"));

            AddStep("click into the chat", () =>
            {
                InputManager.MoveMouseTo(matchChat()!.ChildrenOfType<TextBox>().Single());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("the chat has focus", () => matchChat()!.ChildrenOfType<TextBox>().Single().HasFocus);
            AddStep("type a message", () => matchChat()!.ChildrenOfType<TextBox>().Single().Text = "hello room");
            AddStep("send it", () => InputManager.Key(Key.Enter));

            AddUntilStep("the message reached the room's channel", () => components.RequestsHandler.PostedMessages.Any(m => m.ChannelId == channelId && m.Content == "hello room"));
            AddUntilStep("and shows in the chat", () => chatLines().Any(l => l.Message.Content == "hello room"));

            AddStep("another member's message arrives", () => channelManager.JoinedChannels.Single(c => c.Id == channelId).AddNewMessages(new Message(424_242)
            {
                ChannelId = channelId,
                Content = "hello from the other side",
                Sender = new APIUser { Id = other_user_id, Username = "Other" },
                Timestamp = DateTimeOffset.Now,
            }));
            AddUntilStep("it shows in the chat", () => chatLines().Any(l => l.Message.Content == "hello from the other side"));
        }

        [Test]
        public void TestIntroSkipIsAVoteAndTheChatLeavesTheKeyboardToThePlay()
        {
            AddStep("import a map with a long intro", () => importedBeatmap = importMap(Interlocked.Increment(ref nextOnlineId), long_intro_timing_json));
            createRoom(() => createRoomModel("Skip vote room"));

            AddStep("another player joins ready", () =>
            {
                client.AddUser(new APIUser { Id = other_user_id, Username = "Other" });
                client.ChangeUserBeatmapAvailability(other_user_id, BeatmapAvailability.LocallyAvailable());
                client.ChangeUserState(other_user_id, MultiplayerUserState.Ready);
            });

            startTheMatchWithTheOtherPlayer();

            AddUntilStep("the intro skip is the room's vote", () => player()?.ChildrenOfType<MultiplayerSkipOverlay>().SingleOrDefault()?.IsLoaded == true);
            AddAssert("the play is in its intro", () => gameplayTime(), () => Is.LessThan(200_000));

            AddUntilStep("the gameplay chat shows the room's channel", () => player()!.ChildrenOfType<GameplayChatDisplay>().SingleOrDefault()?.Channel.Value?.Id == client.ServerAPIRoom!.ChannelId);
            AddAssert("and leaves the keyboard to the play", () => player()!.ChildrenOfType<GameplayChatDisplay>().Single().GameplayOwnsKeyboard.Value);
            AddStep("press the chat key", () => InputManager.Key(Key.Enter));
            AddAssert("the chat did not take focus", () => !player()!.ChildrenOfType<GameplayChatDisplay>().Single().ChildrenOfType<TextBox>().Single().HasFocus);

            AddStep("vote to skip", () => player()!.ChildrenOfType<MultiplayerSkipOverlay.Button>().Single().TriggerClick());
            AddUntilStep("the local vote reached the room", () => client.ClientRoom?.Users.Single(u => u.UserID == API.LocalUser.Value.OnlineID).VotedToSkipIntro == true);
            AddUntilStep("the overlay counts it", () => player()!.ChildrenOfType<MultiplayerSkipOverlay.Button>().Single().SkippedCount.Value == 1);
            AddAssert("one vote does not skip", () => gameplayTime(), () => Is.LessThan(200_000));

            // The seek is noted, as the headless clock can also run through the intro by itself in time.
            bool sought = false;
            AddStep("watch the play's clock", () => player()!.ChildrenOfType<GameplayClockContainer>().First().OnSeek += () => sought = true);

            AddStep("the other player votes too", () => client.UserVoteToSkipIntro(other_user_id).WaitSafely());
            AddStep("the server says the vote passed", () => ((IMultiplayerClient)client).VoteToSkipIntroPassed().WaitSafely());
            AddUntilStep("the play jumped ahead", () => sought);
            AddUntilStep("the intro was skipped", () => gameplayTime(), () => Is.GreaterThan(250_000));
        }

        [Test]
        public void TestAutoSkipSkipsTheIntroWithoutAVote()
        {
            AddStep("import a map with a long intro", () => importedBeatmap = importMap(Interlocked.Increment(ref nextOnlineId), long_intro_timing_json));
            createRoom(() =>
            {
                var room = createRoomModel("Auto skip room");
                room.AutoSkip = true;
                return room;
            });

            AddStep("another player joins ready", () =>
            {
                client.AddUser(new APIUser { Id = other_user_id, Username = "Other" });
                client.ChangeUserBeatmapAvailability(other_user_id, BeatmapAvailability.LocallyAvailable());
                client.ChangeUserState(other_user_id, MultiplayerUserState.Ready);
            });

            startTheMatchWithTheOtherPlayer();

            // The press is counted, as the headless clock can also run through the intro by itself in time.
            AddUntilStep("the skip was pressed for the player", () => player()?.ChildrenOfType<MultiplayerSkipOverlay>().SingleOrDefault()?.SkipCount, () => Is.EqualTo(1));
            AddUntilStep("the intro was skipped", () => gameplayTime(), () => Is.GreaterThan(250_000));
            AddAssert("with no vote", () => client.ClientRoom?.Users.All(u => !u.VotedToSkipIntro) == true);
        }

        [Test]
        public void TestASpectatorWatchesTheMatch()
        {
            createRoom(() => createRoomModel("Watched room"));

            AddStep("another player joins ready", () =>
            {
                client.AddUser(new APIUser { Id = other_user_id, Username = "Other" });
                client.ChangeUserBeatmapAvailability(other_user_id, BeatmapAvailability.LocallyAvailable());
                client.ChangeUserState(other_user_id, MultiplayerUserState.Ready);
            });

            ClickButtonWhenEnabled<MultiplayerSpectateButton>();
            AddUntilStep("local user is spectating", () => client.LocalUser?.State == MultiplayerUserState.Spectating);

            AddStep("the match starts", () => client.StartMatch().WaitSafely());
            AddUntilStep("the other player is loading", () => client.ServerRoom?.Users.Single(u => u.UserID == other_user_id).State == MultiplayerUserState.WaitingForLoad);

            AddUntilStep("the spectator watches the match", () => components.CurrentScreen is MultiSpectatorScreen { IsLoaded: true });
            AddAssert("the local user is not loading a play of their own", () => client.LocalUser?.State == MultiplayerUserState.Spectating);
        }

        /// <summary>
        /// A room whose map could not be looked up is not stuck without it: the lookup is repeated until it is answered.
        /// </summary>
        [Test]
        public void TestAFailedMapLookupIsRepeated()
        {
            bool answering = false;
            int failed = 0;

            AddStep("map lookups fail", () =>
            {
                var answer = ((DummyAPIAccess)API).HandleRequest!;

                ((DummyAPIAccess)API).HandleRequest = request =>
                {
                    if (answering || request is not GetBeatmapsRequest)
                        return answer(request);

                    failed++;
                    return false;
                };
            });

            createRoomWithoutMap(() => createRoomModel("Lookup room"));
            AddUntilStep("the map was looked up", () => failed > 0);
            AddWaitStep("give the room time to react", 10);
            AddAssert("the map is not available", () => client.LocalUser?.BeatmapAvailability.State, () => Is.Not.EqualTo(Online.DownloadState.LocallyAvailable));

            AddStep("lookups are answered again", () => answering = true);
            AddUntilStep("the map becomes available", () => client.LocalUser?.BeatmapAvailability.State == Online.DownloadState.LocallyAvailable);
            AddUntilStep("the player can be ready", () => readyButton.Enabled.Value);
        }

        /// <summary>
        /// A few failed requests leave the player in the room, whose own connection still stands. Losing that connection too
        /// takes them out of multiplayer.
        /// </summary>
        [Test]
        public void TestFailingRequestsLeaveThePlayerInTheRoom()
        {
            createRoom(() => createRoomModel("Failing room"));

            AddStep("requests fail", () => ((DummyAPIAccess)API).SetState(APIState.Failing));
            AddWaitStep("give the screens time to react", 10);
            AddAssert("still in the room", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().SingleOrDefault()?.IsCurrentScreen() == true && client.ClientRoom != null);

            AddStep("leave", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().Single().Exit());
            AddUntilStep("which has to be confirmed", () => DialogOverlay.CurrentDialog is ConfirmExitMultiplayerMatchDialog);
            AddStep("stay", () => DialogOverlay.CurrentDialog!.PerformAction<PopupDialogCancelButton>());

            AddStep("requests get through", () => ((DummyAPIAccess)API).SetState(APIState.Online));
            AddStep("requests fail again", () => ((DummyAPIAccess)API).SetState(APIState.Failing));
            AddWaitStep("give the screens time to react", 10);
            AddAssert("still in the room", () => client.ClientRoom != null);

            AddStep("the room's connection drops", () => client.Disconnect());
            AddUntilStep("out of multiplayer", () => components.CurrentScreen == null);
        }

        /// <summary>
        /// The same during a match, where the room is still there once the player is back from it.
        /// </summary>
        [Test]
        public void TestFailingRequestsDuringTheMatchLeaveThePlayerInTheRoom()
        {
            AddStep("import a long map", () => importedBeatmap = importMap(Interlocked.Increment(ref nextOnlineId), long_timing_json));
            createRoom(() => createRoomModel("Failing match room"));
            addReadyPlayer(other_user_id);
            startTheMatchWithTheOtherPlayer();

            AddStep("requests fail", () => ((DummyAPIAccess)API).SetState(APIState.Failing));
            AddWaitStep("give the screens time to react", 10);
            AddAssert("still playing", () => components.CurrentScreen is MultiplayerPlayer && client.LocalUser?.State == MultiplayerUserState.Playing);

            AddStep("requests get through", () => ((DummyAPIAccess)API).SetState(APIState.Online));
            AddStep("quit the play", () => components.CurrentScreen.Exit());
            AddUntilStep("out of the play", () => components.CurrentScreen is not MultiplayerPlayer);
            AddWaitStep("give the screens time to react", 10);
            AddAssert("back in the room", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().SingleOrDefault()?.IsCurrentScreen() == true && client.ClientRoom != null);
        }

        /// <summary>
        /// A player kicked during a match is taken out of it to the lounge, wherever in the match they are: still loading, waiting
        /// for the others to load, playing, or waiting for the others to finish.
        /// </summary>
        [TestCase("loading")]
        [TestCase("waiting for the others to load")]
        [TestCase("playing")]
        [TestCase("waiting for the results")]
        public void TestAKickedPlayerIsTakenOutOfTheMatch(string during)
        {
            if (during != "waiting for the results")
                AddStep("import a long map", () => importedBeatmap = importMap(Interlocked.Increment(ref nextOnlineId), long_timing_json));

            createRoom(() => createRoomModel("Kick room"));
            addReadyPlayer(other_user_id);

            switch (during)
            {
                case "loading":
                    pressReadyButton();
                    pressReadyButton();
                    AddUntilStep("player loader up", () => components.CurrentScreen is MultiplayerPlayerLoader);
                    break;

                case "waiting for the others to load":
                    pressReadyButton();
                    pressReadyButton();
                    AddUntilStep("waiting in the player", () => components.CurrentScreen is MultiplayerPlayer && client.LocalUser?.State == MultiplayerUserState.ReadyForGameplay);
                    break;

                case "playing":
                    startTheMatchWithTheOtherPlayer();
                    break;

                case "waiting for the results":
                    startTheMatchWithTheOtherPlayer();
                    AddUntilStep("local play finished", () => client.LocalUser?.State == MultiplayerUserState.FinishedPlay);
                    break;
            }

            AddStep("the host kicks the local user", () => client.KickUser(API.LocalUser.Value.OnlineID).WaitSafely());
            AddUntilStep("out of the match", () => components.CurrentScreen is Screens.OnlinePlay.Multiplayer.Multiplayer);
            AddUntilStep("in the lounge", () => this.ChildrenOfType<MultiplayerLoungeSubScreen>().Single().IsCurrentScreen());
            AddAssert("and in no room", () => client.ClientRoom == null);
        }

        [Test]
        public void TestAKickedSpectatorIsTakenOutOfTheMatch()
        {
            createRoom(() => createRoomModel("Kicked spectator room"));
            addReadyPlayer(other_user_id);

            ClickButtonWhenEnabled<MultiplayerSpectateButton>();
            AddUntilStep("local user is spectating", () => client.LocalUser?.State == MultiplayerUserState.Spectating);
            AddStep("the match starts", () => client.StartMatch().WaitSafely());
            AddUntilStep("the spectator watches the match", () => components.CurrentScreen is MultiSpectatorScreen { IsLoaded: true });

            AddStep("the host kicks the local user", () => client.KickUser(API.LocalUser.Value.OnlineID).WaitSafely());
            AddUntilStep("in the lounge", () => components.CurrentScreen is Screens.OnlinePlay.Multiplayer.Multiplayer
                                                && this.ChildrenOfType<MultiplayerLoungeSubScreen>().Single().IsCurrentScreen());
        }

        /// <summary>
        /// A kick after the round leaves the results up, and leaving them leads to the lounge.
        /// </summary>
        [Test]
        public void TestAKickOnTheResultsScreenLeavesTheResultsUp()
        {
            createRoom(() => createRoomModel("Kicked after room"));
            addReadyPlayer(other_user_id);
            startTheMatchWithTheOtherPlayer();

            AddUntilStep("local play finished", () => client.LocalUser?.State == MultiplayerUserState.FinishedPlay);
            AddStep("other player finishes", () => client.ChangeUserState(other_user_id, MultiplayerUserState.FinishedPlay));
            AddUntilStep("results shown", () => components.CurrentScreen is MultiplayerResultsScreen { IsLoaded: true });

            AddStep("the host kicks the local user", () => client.KickUser(API.LocalUser.Value.OnlineID).WaitSafely());
            AddUntilStep("the local user is in no room", () => client.ClientRoom == null);
            AddWaitStep("give the screens time to react", 10);
            AddAssert("the results stay up", () => components.CurrentScreen is MultiplayerResultsScreen);

            AddStep("leave results", () => components.CurrentScreen.Exit());
            AddUntilStep("in the lounge", () => components.CurrentScreen is Screens.OnlinePlay.Multiplayer.Multiplayer
                                                && this.ChildrenOfType<MultiplayerLoungeSubScreen>().Single().IsCurrentScreen());
        }

        /// <summary>
        /// The local user and the other player (already ready) start the match; the local play loads and the other player loads
        /// and starts playing, so gameplay begins for both.
        /// </summary>
        private void startTheMatchWithTheOtherPlayer()
        {
            pressReadyButton();
            pressReadyButton();

            AddUntilStep("local user ready for gameplay", () => client.LocalUser?.State == MultiplayerUserState.ReadyForGameplay);
            AddStep("other player loads and starts playing", () =>
            {
                components.SpectatorClient.SendStartPlay(other_user_id, importedBeatmap.OnlineID);
                client.ChangeUserState(other_user_id, MultiplayerUserState.Loaded);
            });
            AddUntilStep("in multiplayer gameplay", () => components.CurrentScreen is MultiplayerPlayer
                                                          && client.LocalUser?.State is MultiplayerUserState.Playing or MultiplayerUserState.FinishedPlay);
        }

        private void addReadyPlayer(int userId, int? team = null) => AddStep($"player {userId} joins ready", () =>
        {
            client.AddUser(new APIUser { Id = userId, Username = $"Player {userId}" });
            if (team != null)
                client.SendUserMatchRequest(userId, new ChangeTeamRequest { TeamID = team.Value }).WaitSafely();
            client.ChangeUserBeatmapAvailability(userId, BeatmapAvailability.LocallyAvailable());
            client.ChangeUserState(userId, MultiplayerUserState.Ready);
        });

        private void pressCountdownButton()
        {
            AddUntilStep("countdown button shown", () => this.ChildrenOfType<MultiplayerCountdownButton>().SingleOrDefault()?.IsPresent == true
                                                         && this.ChildrenOfType<MultiplayerCountdownButton>().Single().Enabled.Value);
            AddStep("press the countdown button", () =>
            {
                InputManager.MoveMouseTo(this.ChildrenOfType<MultiplayerCountdownButton>().Single());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("its popover shows", () => this.ChildrenOfType<Popover>().SingleOrDefault()?.ChildrenOfType<RoundedButton>().Any() == true);
        }

        /// <summary>
        /// Sets the settings overlay's dropdown over the private enum named <paramref name="enumName"/> to the member valued <paramref name="value"/>.
        /// </summary>
        private static void setEnumDropdown(Drawable settings, string enumName, int value)
        {
            var dropdown = settings.ChildrenOfType<Drawable>().First(d => d.GetType().IsGenericType
                                                                         && d.GetType().GetGenericTypeDefinition() == typeof(OsuEnumDropdown<>)
                                                                         && d.GetType().GetGenericArguments()[0].Name == enumName);
            Type enumType = dropdown.GetType().GetGenericArguments()[0];

            object current = dropdown.GetType().GetProperty(nameof(Dropdown<int>.Current))!.GetValue(dropdown)!;
            current.GetType().GetProperty(nameof(Bindable<int>.Value))!.SetValue(current, Enum.ToObject(enumType, value));
        }

        private int? localTeam() => (client.ServerRoom?.Users.SingleOrDefault(u => u.UserID == API.LocalUser.Value.OnlineID)?.MatchState as TeamVersusUserState)?.TeamID;

        private TeamDisplay teamDisplay(int userId) => participantPanel(userId)!.ChildrenOfType<TeamDisplay>().Single();

        private MultiplayerPlayer? player() => components.CurrentScreen as MultiplayerPlayer;

        private double gameplayTime() => player()?.ChildrenOfType<GameplayClockContainer>().FirstOrDefault()?.CurrentTime ?? double.NaN;

        private MatchChatDisplay? matchChat() => this.ChildrenOfType<MultiplayerMatchSubScreen>().SingleOrDefault()?.ChildrenOfType<MatchChatDisplay>().SingleOrDefault();

        private ChatLine[] chatLines() => matchChat()?.ChildrenOfType<ChatLine>().ToArray() ?? Array.Empty<ChatLine>();

        /// <summary>
        /// Imports one set holding <paramref name="count"/> difficulties of the same lyrics, each with its own online id
        /// (<paramref name="setId"/> and the ids after it), as the server knows them.
        /// </summary>
        private BeatmapInfo[] importMapSet(int setId, int count)
        {
            int[] beatmapIds = Enumerable.Range(0, count).Select(i => i == 0 ? setId : Interlocked.Increment(ref nextOnlineId)).ToArray();

            var archive = new MemoryStream();

            using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
            {
                for (int i = 0; i < count; i++)
                {
                    string difficulty = $"Difficulty {i + 1}";
                    string osuText = LyricOsuFormat.GenerateOsu("Room Artist", $"Room Set {setId}", "audio.mp3", "tester", timing_json,
                        beatmapId: beatmapIds[i], beatmapSetId: setId, difficultyName: difficulty);

                    var entry = zip.CreateEntry($"Room Artist - Room Set {setId} (tester) [{difficulty}].osu");
                    using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                    writer.Write(osuText);
                }
            }

            archive.Position = 0;

            var imported = beatmaps.Import(new ImportTask(archive, $"room-set-{setId}.osz")).GetResultSafely();
            Assert.That(imported, Is.Not.Null, "the set imported");

            Realm.Write(r =>
            {
                var set = r.Find<BeatmapSetInfo>(imported!.ID)!;
                set.OnlineID = setId;
                set.Status = BeatmapOnlineStatus.Ranked;

                foreach (var b in set.Beatmaps)
                {
                    b.OnlineID = beatmapIds[int.Parse(b.DifficultyName.Split(' ').Last()) - 1];
                    b.OnlineMD5Hash = b.MD5Hash;
                    b.Status = BeatmapOnlineStatus.Ranked;
                }
            });

            return beatmapIds.Select(id => beatmaps.QueryBeatmap(b => b.OnlineID == id)!).ToArray();
        }
    }
}

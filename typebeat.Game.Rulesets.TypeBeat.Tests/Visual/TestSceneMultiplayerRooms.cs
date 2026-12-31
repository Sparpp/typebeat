// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Chat;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Tests.Visual.OnlinePlay;
using typebeat.Game.Screens.Footer;
using typebeat.Game.Screens.OnlinePlay;
using typebeat.Game.Screens.OnlinePlay.Lounge;
using typebeat.Game.Screens.OnlinePlay.Lounge.Components;
using typebeat.Game.Screens.OnlinePlay.Match.Components;
using typebeat.Game.Screens.OnlinePlay.Multiplayer;
using typebeat.Game.Screens.OnlinePlay.Multiplayer.Match;
using typebeat.Game.Screens.OnlinePlay.Multiplayer.Match.Playlist;
using typebeat.Game.Screens.OnlinePlay.Multiplayer.Participants;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Play.Leaderboards;
using typebeat.Game.Screens.Ranking;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Users.Drawables;
using osuTK;
using osuTK.Input;
using MatchType = typebeat.Game.Online.Rooms.MatchType;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The basic realtime multiplayer flow on a real type!beat map: the lounge lists, filters and joins rooms (a password room
    /// through its prompt), the host creates a room and picks the beatmap and required mods through the room song select, the
    /// host hands over or kicks, players ready up and the host starts into <see cref="MultiplayerPlayer"/> (whose gameplay
    /// leaderboard follows the other player's live score through the spectator client), and the results screen shows every
    /// player's score on the item. Everything else inside a room (team versus, the queue modes, free and user mods, freestyle,
    /// countdowns and auto start, the intro skip vote, maximum participants, room chat and watching a match) has scenes of its
    /// own in the other parts of this class.
    /// </summary>
    public partial class TestSceneMultiplayerRooms : ScreenTestScene
    {
        private const int other_user_id = 55_501;
        private const int third_user_id = 55_502;

        private const string timing_json =
            "{\"version\":2,\"song_end_ms\":4000,\"lines\":[" +
            "{\"text\":\"one two\",\"start_ms\":500,\"end_ms\":1500,\"words\":[{\"text\":\"one\",\"start_ms\":500,\"end_ms\":1000},{\"text\":\"two\",\"start_ms\":1000,\"end_ms\":1500}]}," +
            "{\"text\":\"three\",\"start_ms\":1800,\"end_ms\":2600,\"words\":[{\"text\":\"three\",\"start_ms\":1800,\"end_ms\":2600}]}]}";

        /// <summary>
        /// A ten minute map, for a play that has to still be running when the test acts on it: the headless gameplay clock can
        /// run the four second map above to its end within a frame or two of starting it.
        /// </summary>
        private const string long_timing_json =
            "{\"version\":2,\"song_end_ms\":600000,\"lines\":[" +
            "{\"text\":\"one two\",\"start_ms\":500,\"end_ms\":1500,\"words\":[{\"text\":\"one\",\"start_ms\":500,\"end_ms\":1000},{\"text\":\"two\",\"start_ms\":1000,\"end_ms\":1500}]}," +
            "{\"text\":\"three\",\"start_ms\":598000,\"end_ms\":599000,\"words\":[{\"text\":\"three\",\"start_ms\":598000,\"end_ms\":599000}]}]}";

        private static int nextOnlineId = 7_700_000;

        private RulesetStore rulesets = null!;
        private BeatmapManager beatmaps = null!;

        private TestMultiplayerComponents components = null!;
        private ChannelManager channelManager = null!;
        private BeatmapInfo importedBeatmap = null!;

        private TestMultiplayerClient client => components.MultiplayerClient;

        [BackgroundDependencyLoader]
        private void load(GameHost host, AudioManager audio)
        {
            // A manager of the test's own, over the test API, as upstream's multiplayer scenes do: the game's manager would look
            // each import up on the real server.
            BeatmapStore beatmapStore;

            Dependencies.Cache(rulesets = new RealmRulesetStore(Realm));
            Dependencies.Cache(beatmaps = new BeatmapManager(LocalStorage, Realm, API, audio, Resources, host, Beatmap.Default));
            Dependencies.CacheAs(beatmapStore = new RealmDetachedBeatmapStore());
            Dependencies.Cache(Realm);

            // The game's own, which a room's chat joins its channel through.
            Dependencies.Cache(channelManager = new ChannelManager(API));

            Add(beatmapStore);
            Add(channelManager);
        }

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("cards in a row", () => config.SetValue(OsuSetting.SongSelectRing, false));
        }

        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("interface at its usual size", () => config.SetValue(OsuSetting.UIScale, 1f));
            AddStep("import a type!beat map", () =>
            {
                LyricBeatmapDecoder.Register();

                int beatmapId = Interlocked.Increment(ref nextOnlineId);
                importedBeatmap = importMap(beatmapId);
            });

            AddStep("go online", () => ((DummyAPIAccess)API).SetState(APIState.Online));
            AddStep("load multiplayer", () => LoadScreen(components = new TestMultiplayerComponents()));
            AddUntilStep("wait for multiplayer to load", () => components.IsLoaded);
            AddUntilStep("wait for lounge to load", () => this.ChildrenOfType<MultiplayerLoungeSubScreen>().FirstOrDefault()?.IsLoaded == true);
        }

        [Test]
        public void TestLoungeListsFiltersByNameAndJoinsWithPassword()
        {
            AddStep("add two rooms on the server", () =>
            {
                components.RequestsHandler.AddServerSideRoom(createRoomModel("Alpha room", "secret"), new APIUser { Id = other_user_id, Username = "Alpha host" });
                components.RequestsHandler.AddServerSideRoom(createRoomModel("Beta room"), new APIUser { Id = third_user_id, Username = "Beta host" });
            });

            AddStep("refresh rooms", () => this.ChildrenOfType<LoungeSubScreen>().Single().UpdateFilter());
            AddUntilStep("both rooms listed", () => this.ChildrenOfType<LoungeRoomPanel>().Count() == 2);

            AddStep("search by name", () => this.ChildrenOfType<LoungeSubScreen>().Single().ChildrenOfType<SearchTextBox>().Single().Current.Value = "alpha");
            AddUntilStep("only the matching room shows", () => visiblePanels().Select(p => p.Room.Name).SequenceEqual(new[] { "Alpha room" }));

            AddStep("select room", () => InputManager.Key(Key.Down));
            AddStep("join room", () => InputManager.Key(Key.Enter));

            LoungeRoomPanel.PasswordEntryPopover? passwordPrompt = null;
            AddUntilStep("password prompt appeared", () => (passwordPrompt = InputManager.ChildrenOfType<LoungeRoomPanel.PasswordEntryPopover>().FirstOrDefault()) != null);
            AddStep("enter password", () => passwordPrompt!.ChildrenOfType<TextBox>().First().Text = "secret");
            AddStep("press join", () => passwordPrompt!.ChildrenOfType<OsuButton>().First().TriggerClick());

            AddUntilStep("room screen open", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().FirstOrDefault()?.IsLoaded == true);
            AddUntilStep("joined", () => client.RoomJoined);
            AddAssert("joined the alpha room", () => client.ServerAPIRoom?.Name == "Alpha room");
        }

        [Test]
        public void TestHostPicksBeatmapAndRequiredModsWhenCreatingRoom()
        {
            AddStep("open a new room", () => this.ChildrenOfType<LoungeSubScreen>().Single().Open());
            AddUntilStep("settings shown", () => this.ChildrenOfType<MultiplayerMatchSettingsOverlay>().FirstOrDefault()?.State.Value == Visibility.Visible);

            AddAssert("settings offer every room setting", () =>
            {
                var settings = this.ChildrenOfType<MultiplayerMatchSettingsOverlay>().Single();
                string[] texts = settings.ChildrenOfType<SpriteText>().Select(t => t.Text.ToString().ToLowerInvariant()).ToArray();

                return new[] { "room name", "password (optional)", "game type", "queue mode", "auto start", "player count", "other" }.All(texts.Contains)
                       && settings.ChildrenOfType<IHasCurrentValue<QueueMode>>().Any()
                       && settings.ChildrenOfType<IHasCurrentValue<MatchType>>().Any();
            });

            AddStep("name the room", () => this.ChildrenOfType<MultiplayerMatchSettingsOverlay>().Single().ChildrenOfType<OsuTextBox>().First().Text = "Host pick room");
            AddStep("open song select", () => this.ChildrenOfType<MultiplayerMatchSettingsOverlay>().Single().ChildrenOfType<RoundedButton>()
                                                     .Single(b => b.Text.ToString() == "Select beatmap").TriggerClick());

            MultiplayerMatchSongSelect? songSelect = null;
            AddUntilStep("song select current", () => (songSelect = this.ChildrenOfType<MultiplayerMatchSongSelect>().FirstOrDefault()) != null
                                                       && songSelect.IsCurrentScreen() && !songSelect.IsFiltering);

            AddUntilStep("free mods and freestyle buttons offered", () => this.ChildrenOfType<FooterButtonFreeMods>().Any(b => b.IsPresent)
                                                                          && this.ChildrenOfType<FooterButtonFreestyle>().Any(b => b.IsPresent));
            AddAssert("no wedges", () => !this.ChildrenOfType<HandWedge>().Any());

            AddStep("pick the map with a required mod", () =>
            {
                songSelect!.Beatmap.Value = beatmaps.GetWorkingBeatmap(importedBeatmap);
                songSelect.Mods.Value = new Mod[] { new TypeBeatModNoFail() };
            });
            AddUntilStep("map selected", () => songSelect!.Beatmap.Value.BeatmapInfo.OnlineID == importedBeatmap.OnlineID);
            confirmSongSelectWithEnter();
            AddUntilStep("back at the room", () => this.ChildrenOfType<MultiplayerMatchSongSelect>().FirstOrDefault() == null);

            ClickButtonWhenEnabled<MultiplayerMatchSettingsOverlay.CreateOrUpdateButton>();
            AddUntilStep("joined", () => client.RoomJoined);

            AddAssert("room is head-to-head and host-only", () => client.ServerRoom?.Settings.MatchType == MatchType.HeadToHead
                                                               && client.ServerRoom.Settings.QueueMode == QueueMode.HostOnly);
            AddAssert("room plays the picked map", () => client.ServerRoom?.Playlist.Single().BeatmapID == importedBeatmap.OnlineID);
            AddAssert("with the required mod", () => client.ServerRoom?.Playlist.Single().RequiredMods.Select(m => m.Acronym).SequenceEqual(new[] { "NF" }) == true);
            AddAssert("and no allowed mods", () => client.ServerRoom?.Playlist.Single().AllowedMods.Any() == false);
        }

        [Test]
        public void TestHostChangesTheRequiredModsInsideTheRoom()
        {
            createRoom(() => createRoomModel("Edit room"));

            AddStep("host edits the current item", () =>
            {
                var match = this.ChildrenOfType<MultiplayerMatchSubScreen>().Single();
                match.ShowSongSelect(new PlaylistItem(client.ClientRoom!.CurrentPlaylistItem));
            });

            MultiplayerMatchSongSelect? songSelect = null;
            AddUntilStep("song select current", () => (songSelect = this.ChildrenOfType<MultiplayerMatchSongSelect>().FirstOrDefault()) != null
                                                       && songSelect.IsCurrentScreen() && !songSelect.IsFiltering);
            AddUntilStep("the item's map is selected", () => songSelect!.Beatmap.Value.BeatmapInfo.OnlineID == importedBeatmap.OnlineID);

            AddStep("require a mod", () => songSelect!.Mods.Value = new Mod[] { new TypeBeatModNoFail() });
            confirmSongSelectWithEnter();
            AddUntilStep("back at the room", () => this.ChildrenOfType<MultiplayerMatchSongSelect>().FirstOrDefault() == null);

            AddUntilStep("the server's current item requires the mod", () => client.ServerRoom?.Playlist.Single().RequiredMods.Select(m => m.Acronym).SequenceEqual(new[] { "NF" }) == true);
            AddAssert("with no allowed mods or freestyle", () => client.ServerRoom?.Playlist.Single() is { Freestyle: false } item && !item.AllowedMods.Any());
            AddUntilStep("players get the required mod", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().Single().Mods.Value.Select(m => m.Acronym).SequenceEqual(new[] { "NF" }));
        }

        /// <summary>
        /// With its cards in a ring, the room song select has single player's wedges, with free mods in place of back and freestyle in place of options.
        /// </summary>
        [Test]
        public void TestSongSelectWedges()
        {
            AddStep("cards in a ring", () => config.SetValue(OsuSetting.SongSelectRing, true));
            createRoom(() => createRoomModel("Wedge room"));
            AddStep("add a map", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().Single().ShowSongSelect());

            // The carousel is as big as what is seen of the screen, which itself reaches out past the sides.
            Quad visibleScreen() => this.ChildrenOfType<BeatmapCarousel>().Single().ScreenSpaceDrawQuad;
            T wedge<T>() where T : HandWedge => this.ChildrenOfType<T>().Single();
            FreeModSelectOverlay freeModSelect() => this.ChildrenOfType<FreeModSelectOverlay>().Single();
            Container allowedMods() => wedge<HandWedgeFreeMods>().ChildrenOfType<Container>().Single(c => c.Name == "Allowed mods");
            void click<T>() where T : HandWedge => AddStep($"click {typeof(T).Name}", () =>
            {
                InputManager.MoveMouseTo(wedge<T>());
                InputManager.Click(MouseButton.Left);
            });

            AddUntilStep("song select current", () => this.ChildrenOfType<MultiplayerMatchSongSelect>().SingleOrDefault() is { IsLoaded: true } s && s.IsCurrentScreen() && !s.IsFiltering);
            AddUntilStep("every wedge is in", () => this.ChildrenOfType<HandWedge>().Count(w => w.Shown), () => Is.EqualTo(4));

            AddAssert("free mods and mods up the left", () => column(wedge<HandWedgeFreeMods>(), wedge<HandWedgeMods>())
                                                              && atEdge(visibleScreen(), HandWedgeEntry.Left));
            AddAssert("random and freestyle up the right", () => column(wedge<HandWedgeRandom>(), wedge<HandWedgeFreestyle>()) && atEdge(visibleScreen(), HandWedgeEntry.Right));
            AddAssert("no back or options", () => !this.ChildrenOfType<HandWedge>().Any(w => w is HandWedgeBack or HandWedgeOptions));
            AddUntilStep("no footer button is seen", () => this.ChildrenOfType<ScreenFooterButton>().All(b => b.Alpha == 0));

            // A new item starts as the last one in the room, which has freestyle off.
            AddAssert("free mods can be chosen", () => wedge<HandWedgeFreeMods>().Enabled.Value);
            click<HandWedgeFreestyle>();
            AddAssert("freestyle is on", () => wedge<HandWedgeFreestyle>().Freestyle.Value);
            AddAssert("which allows every mod", () => !wedge<HandWedgeFreeMods>().Enabled.Value);
            AddUntilStep("as the label says", () => allowedMods().Alpha == 1 && allowedMods().ChildrenOfType<SpriteText>().Any(t => t.Text.ToString() == "ALL MODS"));
            AddAssert("above mods, within its width", () =>
            {
                var label = allowedMods().ScreenSpaceDrawQuad;
                var mods = wedge<HandWedgeMods>().ScreenSpaceDrawQuad;
                return label.BottomLeft.Y < mods.TopLeft.Y && label.TopRight.X < mods.TopRight.X + 1;
            });
            click<HandWedgeFreeMods>();
            AddAssert("so free mods does nothing", () => freeModSelect().State.Value, () => Is.EqualTo(Visibility.Hidden));
            click<HandWedgeFreestyle>();
            AddAssert("freestyle is off", () => !wedge<HandWedgeFreestyle>().Freestyle.Value);

            Vector2 before = Vector2.Zero;
            AddStep("note where free mods is", () => before = wedge<HandWedgeFreeMods>().ScreenSpaceDrawQuad.TopLeft);
            click<HandWedgeFreeMods>();
            AddUntilStep("its overlay is open", () => freeModSelect().State.Value, () => Is.EqualTo(Visibility.Visible));
            AddUntilStep("only free mods stays", () => this.ChildrenOfType<HandWedge>().Single(w => w.Shown) is HandWedgeFreeMods);
            AddAssert("in the same place", () => Vector2.Distance(before, wedge<HandWedgeFreeMods>().ScreenSpaceDrawQuad.TopLeft), () => Is.LessThan(1));
            click<HandWedgeFreeMods>();
            AddUntilStep("a second click closes it", () => freeModSelect().State.Value, () => Is.EqualTo(Visibility.Hidden));
            AddUntilStep("the others are back", () => this.ChildrenOfType<HandWedge>().All(w => w.Shown));

            click<HandWedgeMods>();
            AddUntilStep("only mods stays with mod select open", () => this.ChildrenOfType<HandWedge>().Single(w => w.Shown) is HandWedgeMods);
            click<HandWedgeMods>();
            AddUntilStep("the others are back", () => this.ChildrenOfType<HandWedge>().All(w => w.Shown));

            AddStep("press the back key", () => InputManager.Key(Key.Escape));
            AddUntilStep("back goes to the room", () => !this.ChildrenOfType<MultiplayerMatchSongSelect>().Any());
            AddAssert("no wedge is left behind", () => !this.ChildrenOfType<HandWedge>().Any());

            // From the bottom up, evenly spaced.
            static bool column(params HandWedge[] wedges) => wedges.Zip(wedges.Skip(1)).All(pair =>
                pair.First.Entry == pair.Second.Entry
                && Precision.AlmostEquals(pair.First.X, pair.Second.X)
                && Precision.AlmostEquals(pair.First.Y - pair.Second.Y, HandWedge.HEIGHT + HandWedge.SPACING));

            bool atEdge(Quad screen, HandWedgeEntry side) => this.ChildrenOfType<HandWedge>().Where(w => w.Entry == side).All(w =>
                side == HandWedgeEntry.Left
                    ? Precision.AlmostEquals(w.ScreenSpaceDrawQuad.TopLeft.X, screen.TopLeft.X, 1)
                    : Precision.AlmostEquals(w.ScreenSpaceDrawQuad.TopRight.X, screen.TopRight.X, 1));
        }

        /// <summary>
        /// A room adds two buttons to song select's three. They stand in two columns, on the screen at any scale and over nothing at the
        /// usual one, whether or not freestyle is on, and the button of an open overlay is at the edge the overlay leaves free.
        /// </summary>
        [TestCase(1)]
        [TestCase(1.4f)]
        [TestCase(1.6f)]
        public void TestSongSelectButtonsAreAllOnTheScreen(float uiScale)
        {
            AddStep($"interface scaled by {uiScale}", () => config.SetValue(OsuSetting.UIScale, uiScale));
            createRoom(() => createRoomModel("Footer room"));
            AddStep("add a map", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().Single().ShowSongSelect());
            AddUntilStep("five buttons", () => ScreenFooter.ChildrenOfType<ScreenFooterButton>().Count(b => b.IsLoaded), () => Is.EqualTo(5));
            AddWaitStep("let them come in", 10);

            AddUntilStep("the last is on the screen", () => bottomOf(ScreenFooter.ChildrenOfType<FooterButtonOptions>().Single()), () => Is.LessThan(ScreenFooter.Parent!.DrawHeight));

            AddUntilStep("the song's details are shown", () => this.ChildrenOfType<BeatmapTitleWedge>().Single().Alpha == 1 && this.ChildrenOfType<BeatmapDetailsArea>().Single().Alpha == 1);
            AddAssert("in two columns", () => ScreenFooter.ChildrenOfType<ScreenFooterButton>().GroupBy(b => MathF.Round(rectOf(b).Left)).Select(c => c.Count()).OrderDescending(),
                () => Is.EqualTo(new[] { 3, 2 }));
            AddAssert("not over each other", () => ScreenFooter.ChildrenOfType<ScreenFooterButton>().Select(rectOf).ToArray() is var all
                                                   && !all.Any(a => all.Any(b => a != b && a.IntersectsWith(b))));

            if (uiScale == 1)
            {
                AddAssert("as large as they can be", () => rectOf(button<FooterButtonOptions>()).Height, () => Is.EqualTo(ScreenFooterButton.BUTTON_WIDTH_IN_TWO_COLUMNS).Within(0.5f));
                AddAssert("under the details", () => rectOf(this.ChildrenOfType<BeatmapDetailsArea>().Single()).Bottom, () => Is.LessThan(rectOf(button<FooterButtonMods>()).Top));
                AddAssert("above the cards", () => bottomOf(button<FooterButtonOptions>()),
                    () => Is.LessThan(ScreenFooter.Parent!.DrawHeight - (HandGeometry.TOP_FROM_BOTTOM + HandGeometry.HEIGHT_VARIATION) * HandGeometry.DEFAULT_SCALE));
            }

            float before = 0;
            AddStep("open the mods", () =>
            {
                before = rectOf(button<FooterButtonMods>()).Left;
                button<FooterButtonMods>().TriggerClick();
            });
            // The right one where the details cover the buttons, as they do at the largest scale.
            AddUntilStep("their button is at an edge", () => rectOf(button<FooterButtonMods>()) is var mods && (mods.Left < 0 || mods.Right > ScreenFooter.Parent!.DrawWidth));
            AddStep("close them", () => button<FooterButtonMods>().TriggerClick());
            AddUntilStep("back where it was", () => rectOf(button<FooterButtonMods>()).Left, () => Is.EqualTo(before).Within(0.5f));

            T button<T>() where T : ScreenFooterButton => ScreenFooter.ChildrenOfType<T>().Single();
            float bottomOf(Drawable button) => rectOf(button).Bottom;
            RectangleF rectOf(Drawable button) => ScreenFooter.Parent!.ToLocalSpace(button.ScreenSpaceDrawQuad).AABBFloat;
        }

        [Test]
        public void TestReadyStartPlayAndResultsShowTheLocalPlay()
        {
            createRoom(() => createRoomModel("Play room"));

            AddStep("another player joins", () => client.AddUser(new APIUser { Id = other_user_id, Username = "Other" }));
            AddStep("they are ready with the map", () =>
            {
                client.ChangeUserBeatmapAvailability(other_user_id, BeatmapAvailability.LocallyAvailable());
                client.ChangeUserState(other_user_id, MultiplayerUserState.Ready);
            });

            pressReadyButton();
            AddAssert("local user ready", () => client.LocalUser?.State == MultiplayerUserState.Ready);
            pressReadyButton();

            AddUntilStep("load requested for both", () => client.ServerRoom?.State == MultiplayerRoomState.WaitingForLoad);
            AddUntilStep("player loading", () => components.CurrentScreen is MultiplayerPlayerLoader or MultiplayerPlayer);
            AddUntilStep("local user loaded", () => client.LocalUser?.State == MultiplayerUserState.Loaded);
            AddAssert("gameplay waits for the other player", () => client.ServerRoom?.State == MultiplayerRoomState.WaitingForLoad);

            AddStep("other player loads and starts playing", () =>
            {
                components.SpectatorClient.SendStartPlay(other_user_id, importedBeatmap.OnlineID);
                client.ChangeUserState(other_user_id, MultiplayerUserState.Loaded);
            });

            // The headless clock can play this short map to its end before the step polls again, so a local user already
            // waiting for results has started too.
            AddUntilStep("gameplay started", () => client.ServerRoom?.State == MultiplayerRoomState.Playing
                                                   && client.LocalUser?.State is MultiplayerUserState.Playing or MultiplayerUserState.FinishedPlay);
            AddUntilStep("in multiplayer gameplay", () => components.CurrentScreen is MultiplayerPlayer);
            AddAssert("type!beat is the ruleset playing", () => ((MultiplayerPlayer)components.CurrentScreen).GameplayState.Ruleset is TypeBeatRuleset);

            AddUntilStep("leaderboard tracks both players", () => leaderboard()?.Scores.Select(s => s.User.OnlineID).OrderBy(id => id)
                                                                             .SequenceEqual(new[] { API.LocalUser.Value.Id, other_user_id }.OrderBy(id => id)) == true);
            AddStep("other player sends frames", () => components.SpectatorClient.SendFramesFromUser(other_user_id, 20));
            AddUntilStep("other player's live score shows", () => leaderboard()?.Scores.Single(s => s.User.OnlineID == other_user_id).TotalScore.Value > 0);

            // The play asked for a ROOM score token (the room submission path), not a solo one. The headless clock never
            // passes the submission's playback rate check, so the player drops the score before building its submission;
            // the steps after this build that submission from the live player and send it to the handler instead.
            AddAssert("room score token requested", () => components.RequestsHandler.RoomScoreTokensIssued == 1);
            checkRoomSubmissionRequests();

            AddUntilStep("local play finished", () => client.LocalUser?.State == MultiplayerUserState.FinishedPlay);

            // Results push themselves a moment after the play finishes, so give that moment the chance to pass.
            var waited = new System.Diagnostics.Stopwatch();
            AddStep("give results the time to show too early", () => waited.Restart());
            AddUntilStep("a few seconds pass", () => waited.ElapsedMilliseconds > 3000);
            AddAssert("results wait for the other player", () => components.CurrentScreen is MultiplayerPlayer);
            AddStep("other player finishes", () => client.ChangeUserState(other_user_id, MultiplayerUserState.FinishedPlay));

            AddUntilStep("results shown", () => components.CurrentScreen is MultiplayerResultsScreen);
            AddUntilStep("results show the local play", () => ((ResultsScreen)components.CurrentScreen).ChildrenOfType<BeatmapLeaderboardScore>()
                                                                                                       .Any(p => p.Score.User.OnlineID == API.LocalUser.Value.Id));

            AddStep("leave results", () => components.CurrentScreen.Exit());
            AddUntilStep("back in the room", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().SingleOrDefault()?.IsCurrentScreen() == true);
            AddUntilStep("local user idle again", () => client.LocalUser?.State == MultiplayerUserState.Idle);
            AddAssert("played item expired and a copy queued", () => client.ServerRoom?.Playlist.Count == 2
                                                                     && client.ServerRoom.Playlist.Count(i => i.Expired) == 1
                                                                     && client.ServerRoom.Playlist.All(i => i.BeatmapID == importedBeatmap.OnlineID));
        }

        /// <summary>
        /// The match starts without a player who is not ready. Only the players it moves into loading are
        /// to load, so a load request reaching anyone else (the server once sent it to the whole room) is
        /// ignored, rather than pushing a loader that waits for gameplay the player was never part of and
        /// cannot be left.
        /// </summary>
        [Test]
        public void TestAPlayerWhoIsNotReadyIsNotPulledIntoTheMatch()
        {
            createRoom(() => createRoomModel("Not ready room"));

            AddStep("another player joins ready", () =>
            {
                client.AddUser(new APIUser { Id = other_user_id, Username = "Other" });
                client.ChangeUserBeatmapAvailability(other_user_id, BeatmapAvailability.LocallyAvailable());
                client.ChangeUserState(other_user_id, MultiplayerUserState.Ready);
            });

            AddUntilStep("their panel, without a country, has no flag", () => participantPanel(other_user_id)?.ChildrenOfType<UpdateableFlag>().Any(f => f.IsPresent), () => Is.False);

            AddAssert("local user is not ready", () => client.LocalUser?.State == MultiplayerUserState.Idle);
            AddStep("the match starts, and every player is told to load", () => client.StartMatch().WaitSafely());
            AddUntilStep("the other player is loading", () => client.ServerRoom?.Users.Single(u => u.UserID == other_user_id).State == MultiplayerUserState.WaitingForLoad);

            AddWaitStep("give the screens time to react", 10);
            AddAssert("no loader was pushed", () => components.CurrentScreen is not MultiplayerPlayerLoader and not MultiplayerPlayer);
            AddAssert("still in the room", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().SingleOrDefault()?.IsCurrentScreen() == true);
            AddAssert("local user still idle", () => client.LocalUser?.State == MultiplayerUserState.Idle);
        }

        [Test]
        public void TestPlayerQuitsTheirPlayAndHostAbortsTheMatch()
        {
            AddStep("import a long map", () => importedBeatmap = importMap(Interlocked.Increment(ref nextOnlineId), long_timing_json));
            createRoom(() => createRoomModel("Abort room"));

            AddStep("another player joins ready", () =>
            {
                client.AddUser(new APIUser { Id = other_user_id, Username = "Other" });
                client.ChangeUserBeatmapAvailability(other_user_id, BeatmapAvailability.LocallyAvailable());
                client.ChangeUserState(other_user_id, MultiplayerUserState.Ready);
            });

            pressReadyButton();
            pressReadyButton();

            AddUntilStep("local user loaded", () => client.LocalUser?.State == MultiplayerUserState.Loaded);
            AddStep("other player loads", () => client.ChangeUserState(other_user_id, MultiplayerUserState.Loaded));
            AddUntilStep("in multiplayer gameplay", () => components.CurrentScreen is MultiplayerPlayer && client.LocalUser?.State == MultiplayerUserState.Playing);

            AddStep("local player quits their play", () => components.CurrentScreen.Exit());
            AddUntilStep("back in the room", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().SingleOrDefault()?.IsCurrentScreen() == true
                                                   && components.CurrentScreen is Screens.OnlinePlay.Multiplayer.Multiplayer);
            AddUntilStep("local user idle while the other plays on", () => client.LocalUser?.State == MultiplayerUserState.Idle
                                                                           && client.ServerRoom?.State == MultiplayerRoomState.Playing);

            GameplayAbortReason? abortReason = null;
            AddStep("listen for the abort", () => client.GameplayAborted += reason => abortReason = reason);

            AddUntilStep("host is offered the abort", () => readyButton.Enabled.Value && readyButton.Text.ToString() == "Abort the match");
            AddStep("press abort", () =>
            {
                InputManager.MoveMouseTo(readyButton);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("confirm the abort", () =>
            {
                if (DialogOverlay.CurrentDialog is not MatchStartControl.ConfirmAbortDialog dialog)
                    return false;

                dialog.PerformAction<PopupDialogDangerousButton>();
                return true;
            });
            AddUntilStep("match aborted by the host", () => abortReason == GameplayAbortReason.HostAbortedTheMatch);
        }

        [Test]
        public void TestResultsShowEveryPlayerOnTheItem()
        {
            createRoom(() => createRoomModel("Results room"));

            MultiplayerScore? localScore = null;

            AddStep("store every player's score on the item", () =>
            {
                components.RequestsHandler.AddItemScore(new APIUser { Id = other_user_id, Username = "Other" }, 900_000);
                localScore = components.RequestsHandler.AddItemScore(API.LocalUser.Value, 700_000, asLocalSubmission: true);
                components.RequestsHandler.AddItemScore(new APIUser { Id = third_user_id, Username = "Third" }, 500_000);
            });

            AddStep("show the local play's results", () =>
            {
                var item = new PlaylistItem(client.ClientRoom!.CurrentPlaylistItem);
                var score = new ScoreInfo
                {
                    OnlineID = localScore!.ID,
                    User = API.LocalUser.Value,
                    BeatmapInfo = importedBeatmap,
                    Ruleset = rulesets.GetRuleset(0)!,
                    TotalScore = localScore.TotalScore,
                    Accuracy = localScore.Accuracy,
                    Rank = localScore.Rank,
                    Passed = true,
                };

                components.MultiplayerScreen.Push(new MultiplayerResultsScreen(score, client.ClientRoom.RoomID, item) { IsLocalPlay = true });
            });

            AddUntilStep("results list all three players", () =>
            {
                var results = this.ChildrenOfType<MultiplayerResultsScreen>().SingleOrDefault();
                return results?.ChildrenOfType<BeatmapLeaderboardScore>().Select(p => p.Score.User.OnlineID).Distinct().OrderBy(id => id)
                              .SequenceEqual(new[] { API.LocalUser.Value.Id, other_user_id, third_user_id }.OrderBy(id => id)) == true;
            });
            AddUntilStep("ranked by score", () => this.ChildrenOfType<MultiplayerResultsScreen>().Single().ChildrenOfType<BeatmapLeaderboardScore>()
                                                      .Single(p => p.Score.User.OnlineID == API.LocalUser.Value.Id).Rank == 2);
        }

        /// <summary>
        /// A play nothing was typed in is never submitted, so it has no online ID.
        /// </summary>
        [Test]
        public void TestResultsShowEveryPlayerToOneWhoTypedNothing()
        {
            createRoom(() => createRoomModel("Results room"));

            AddStep("store the others' scores on the item", () =>
            {
                components.RequestsHandler.AddItemScore(new APIUser { Id = other_user_id, Username = "Other" }, 900_000);
                components.RequestsHandler.AddItemScore(new APIUser { Id = third_user_id, Username = "Third" }, 500_000);
            });

            AddStep("show the local play's results", () => components.MultiplayerScreen.Push(new MultiplayerResultsScreen(new ScoreInfo
            {
                User = API.LocalUser.Value,
                BeatmapInfo = importedBeatmap,
                Ruleset = rulesets.GetRuleset(0)!,
                Passed = true,
            }, client.ClientRoom!.RoomID, new PlaylistItem(client.ClientRoom.CurrentPlaylistItem)) { IsLocalPlay = true }));

            AddUntilStep("results list all three players", () =>
            {
                var results = this.ChildrenOfType<MultiplayerResultsScreen>().SingleOrDefault();
                return results?.ChildrenOfType<BeatmapLeaderboardScore>().Select(p => p.Score.User.OnlineID).OrderBy(id => id)
                              .SequenceEqual(new[] { API.LocalUser.Value.Id, other_user_id, third_user_id }.OrderBy(id => id)) == true;
            });
            AddAssert("the others have their places", () => new[] { other_user_id, third_user_id }.Select(id => this.ChildrenOfType<BeatmapLeaderboardScore>().Single(p => p.Score.User.OnlineID == id).Rank),
                () => Is.EqualTo(new int?[] { 1, 2 }));
        }

        [Test]
        public void TestHostTransferAndKick()
        {
            createRoom(() => createRoomModel("Host room"));

            AddStep("two players join", () =>
            {
                client.AddUser(new APIUser { Id = other_user_id, Username = "Other" });
                client.AddUser(new APIUser { Id = third_user_id, Username = "Third" });
            });
            AddUntilStep("three participant panels", () => participantPanel(other_user_id) != null && participantPanel(third_user_id) != null);

            // A second item queued by the local host, so the current item's delete button is live too (it is hidden while the
            // current item is the only one left).
            AddStep("host queues a second item", () => client.AddPlaylistItem(client.ServerRoom!.Playlist[0].Clone()).WaitSafely());
            AddUntilStep("host can edit and delete every queued item", () => queuedItems().Length == 2
                                                                             && queuedItems().All(i => i.AllowEditing && i.AllowDeletion));

            AddUntilStep("host sees kick buttons on others", () => participantPanel(other_user_id)?.ChildrenOfType<ParticipantPanel.KickButton>().Single().Alpha == 1);
            AddStep("kick the third player", () => participantPanel(third_user_id)!.ChildrenOfType<ParticipantPanel.KickButton>().Single().TriggerClick());
            AddUntilStep("third player gone", () => client.ServerRoom?.Users.All(u => u.UserID != third_user_id) == true && participantPanel(third_user_id) == null);

            AddAssert("context menu offers give host and kick", () => menuItemTexts(other_user_id).SequenceEqual(new[] { "Give host", "Kick" }));
            AddStep("give host", () => participantPanel(other_user_id)!.ContextMenuItems!.First().Action.Value!.Invoke());
            AddUntilStep("other player is host", () => client.ServerRoom?.Host?.UserID == other_user_id);
            AddUntilStep("local user no longer sees kick buttons", () => participantPanel(other_user_id)?.ChildrenOfType<ParticipantPanel.KickButton>().Single().Alpha == 0);
            AddAssert("and no host menu", () => participantPanel(other_user_id)!.ContextMenuItems == null);
            AddUntilStep("and cannot change the map", () => this.ChildrenOfType<MultiplayerMatchSubScreen.AddItemButton>().Single().Alpha == 0);
            AddAssert("the local user still owns both items", () => client.ServerRoom!.Playlist.All(i => i.OwnerID == API.LocalUser.Value.OnlineID));
            AddUntilStep("nor edit or delete the items they added", () => queuedItems().Length == 2
                                                                         && queuedItems().All(i => !i.AllowEditing && !i.AllowDeletion));
        }

        private BeatmapInfo importMap(int beatmapId, string timing = timing_json)
        {
            string osuText = LyricOsuFormat.GenerateOsu("Room Artist", $"Room Song {beatmapId}", "audio.mp3", "tester", timing,
                beatmapId: beatmapId, beatmapSetId: beatmapId);

            var archive = new MemoryStream();

            using (var zip = new ZipArchive(archive, ZipArchiveMode.Create, leaveOpen: true))
            {
                var entry = zip.CreateEntry($"Room Artist - Room Song {beatmapId} (tester) [type!beat].osu");
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(osuText);
            }

            archive.Position = 0;

            var imported = beatmaps.Import(new ImportTask(archive, $"room-{beatmapId}.osz")).GetResultSafely();
            Assert.That(imported, Is.Not.Null, "the map imported");

            // The server knows this exact version: online IDs, its checksum and a ranked status, as a downloaded map has.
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

        private Room createRoomModel(string name, string? password = null, MatchType type = MatchType.HeadToHead, QueueMode queueMode = QueueMode.HostOnly) => new Room
        {
            Name = name,
            Password = password,
            Type = type,
            QueueMode = queueMode,
            Playlist =
            [
                new PlaylistItem(importedBeatmap)
                {
                    RulesetID = importedBeatmap.Ruleset.OnlineID,
                }
            ]
        };

        private void createRoom(Func<Room> room)
        {
            createRoomWithoutMap(room);
            AddUntilStep("map available", () => client.LocalUser?.BeatmapAvailability.State == Online.DownloadState.LocallyAvailable);
        }

        private void createRoomWithoutMap(Func<Room> room)
        {
            AddStep("open room", () => this.ChildrenOfType<LoungeSubScreen>().Single().Open(room()));
            AddUntilStep("wait for room open", () => this.ChildrenOfType<MultiplayerMatchSubScreen>().FirstOrDefault()?.IsLoaded == true);
            AddWaitStep("wait for transition", 2);

            ClickButtonWhenEnabled<MultiplayerMatchSettingsOverlay.CreateOrUpdateButton>();

            AddUntilStep("wait for join", () => client.RoomJoined);
        }

        /// <summary>
        /// Builds the live player's token and submission requests and checks that both name the room and the item being played
        /// (and the submission the token), then sends the submission so the handler stores it as the server would.
        /// </summary>
        private void checkRoomSubmissionRequests()
        {
            const long token = 4242;

            APIRequest? tokenRequest = null;
            APIRequest? submissionRequest = null;
            long roomId = 0;
            long itemId = 0;

            AddStep("build the player's room requests", () =>
            {
                var player = (MultiplayerPlayer)components.CurrentScreen;

                roomId = client.ClientRoom!.RoomID;
                itemId = client.ClientRoom.Settings.PlaylistItemId;

                tokenRequest = (APIRequest?)typeof(SubmittingPlayer).GetMethod("CreateTokenRequest", BindingFlags.Instance | BindingFlags.NonPublic)!
                                                                     .Invoke(player, null);
                submissionRequest = (APIRequest?)typeof(SubmittingPlayer).GetMethod("CreateSubmissionRequest", BindingFlags.Instance | BindingFlags.NonPublic)!
                                                                          .Invoke(player, new object[] { player.GameplayState.Score, token });
            });

            AddAssert("room and item ids differ", () => roomId != itemId);
            AddAssert("the token request is the room's", () => tokenRequest is CreateRoomScoreRequest
                                                              && requestTarget(tokenRequest) == $"rooms/{roomId}/playlist/{itemId}/scores");
            AddAssert("the submission is the room's, for that token", () => submissionRequest is SubmitRoomScoreRequest
                                                                           && requestTarget(submissionRequest) == $"rooms/{roomId}/playlist/{itemId}/scores/{token}");

            int scoresBefore = 0;
            bool stored = false;

            AddStep("send the submission", () =>
            {
                scoresBefore = components.RequestsHandler.ItemScores.Count;

                var request = (SubmitRoomScoreRequest)submissionRequest!;
                request.Success += _ => stored = true;
                API.Queue(request);
            });
            AddUntilStep("the handler stored it for the item", () => stored
                                                                    && components.RequestsHandler.ItemScores.Count == scoresBefore + 1
                                                                    && components.RequestsHandler.ItemScores.Last().User?.OnlineID == API.LocalUser.Value.OnlineID);
        }

        private static string? requestTarget(APIRequest? request)
            => (string?)typeof(APIRequest).GetProperty("Target", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(request);

        private MultiplayerReadyButton readyButton => this.ChildrenOfType<MultiplayerReadyButton>().Single();

        /// <summary>
        /// Confirms song select's selection from the keyboard.
        /// </summary>
        private void confirmSongSelectWithEnter() => AddStep("press enter on the selected difficulty", () => InputManager.Key(Key.Enter));

        private void pressReadyButton()
        {
            AddUntilStep("wait for ready button to be enabled", () => readyButton.Enabled.Value);

            MultiplayerUserState lastState = MultiplayerUserState.Idle;

            AddStep("click ready button", () =>
            {
                lastState = client.LocalUser?.State ?? MultiplayerUserState.Idle;

                InputManager.MoveMouseTo(readyButton);
                InputManager.Click(MouseButton.Left);
            });

            AddUntilStep("wait for state change", () => client.LocalUser?.State != lastState);
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (rulesets.IsNotNull())
                rulesets.Dispose();
        }

        private DrawableRoomPlaylistItem[] queuedItems()
            => this.ChildrenOfType<MultiplayerQueueList>().Single().ChildrenOfType<DrawableRoomPlaylistItem>().ToArray();

        private LoungeRoomPanel[] visiblePanels() => this.ChildrenOfType<LoungeRoomPanel>().Where(p => p.MatchingFilter).ToArray();

        private MultiplayerLeaderboardProvider? leaderboard() => (components.CurrentScreen as MultiplayerPlayer)?.ChildrenOfType<MultiplayerLeaderboardProvider>().SingleOrDefault();

        private ParticipantPanel? participantPanel(int userId)
            => this.ChildrenOfType<ParticipantPanel>().FirstOrDefault(p => p.IsPresent && !p.Current.Value.IsEmpty && p.Current.Value.User!.UserID == userId);

        private string[] menuItemTexts(int userId)
            => participantPanel(userId)?.ContextMenuItems?.Select(i => i.Text.Value.ToString()).ToArray() ?? Array.Empty<string>();
    }
}

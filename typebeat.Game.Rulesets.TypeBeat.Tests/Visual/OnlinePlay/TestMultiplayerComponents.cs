// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Screens;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Screens;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Tests.Visual.Spectator;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual.OnlinePlay
{
    /// <summary>
    /// An <see cref="OsuScreen"/> loadable into <see cref="ScreenTestScene"/>s via <see cref="ScreenTestScene.LoadScreen"/>,
    /// which provides dependencies for and loads an isolated <see cref="Screens.OnlinePlay.Multiplayer.Multiplayer"/> screen.
    /// <p>
    /// This screen:
    /// <list type="bullet">
    /// <item>Provides a <see cref="TestMultiplayerClient"/> and a <see cref="TestSpectatorClient"/> to be resolved as dependencies
    /// in the <see cref="Screens.OnlinePlay.Multiplayer.Multiplayer"/> screen, which are typically a part of <see cref="OsuGameBase"/>.</item>
    /// <item>Rebinds the <see cref="DummyAPIAccess"/> to handle requests via a <see cref="TestRoomRequestsHandler"/>.</item>
    /// </list>
    /// </p>
    /// </summary>
    public partial class TestMultiplayerComponents : OsuScreen, IHasSubScreenStack
    {
        public Screens.OnlinePlay.Multiplayer.Multiplayer MultiplayerScreen { get; }

        public IScreen CurrentScreen => screenStack.CurrentScreen;

        // For the footer to follow multiplayer's screens, as it does in the game.
        ScreenStack IHasSubScreenStack.SubScreenStack => screenStack;

        public new bool IsLoaded => base.IsLoaded && MultiplayerScreen.IsLoaded;

        [Cached(typeof(MultiplayerClient))]
        public readonly TestMultiplayerClient MultiplayerClient;

        /// <summary>
        /// The gameplay leaderboard watches the other players through the spectator client, so the test drives their scores here.
        /// </summary>
        [Cached(typeof(SpectatorClient))]
        public readonly TestSpectatorClient SpectatorClient = new TestSpectatorClient();

        public readonly TestRoomRequestsHandler RequestsHandler = new TestRoomRequestsHandler();

        [Cached(typeof(UserLookupCache))]
        private readonly UserLookupCache userLookupCache = new TestUserLookupCache();

        [Cached]
        private readonly BeatmapLookupCache beatmapLookupCache = new BeatmapLookupCache();

        [Resolved]
        private BeatmapManager beatmapManager { get; set; } = null!;

        private readonly OsuScreenStack screenStack;

        public TestMultiplayerComponents()
        {
            MultiplayerScreen = new Screens.OnlinePlay.Multiplayer.Multiplayer();

            InternalChildren = new Drawable[]
            {
                userLookupCache,
                beatmapLookupCache,
                SpectatorClient,
                MultiplayerClient = new TestMultiplayerClient(RequestsHandler),
                screenStack = new OsuScreenStack
                {
                    Name = nameof(TestMultiplayerComponents),
                    RelativeSizeAxes = Axes.Both
                }
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // Not before this screen is on its stack, as the footer only follows the screens pushed from then on.
            screenStack.Push(MultiplayerScreen);
        }

        [BackgroundDependencyLoader]
        private void load(IAPIProvider api)
        {
            ((DummyAPIAccess)api).HandleRequest = request => RequestsHandler.HandleRequest(request, api.LocalUser.Value, beatmapManager);
        }

        public override bool OnBackButton() => (screenStack.CurrentScreen as OsuScreen)?.OnBackButton() ?? base.OnBackButton();

        public override bool OnExiting(ScreenExitEvent e)
        {
            if (screenStack.CurrentScreen == null)
                return base.OnExiting(e);

            screenStack.Exit();
            return true;
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Diagnostics;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Logging;
using osu.Framework.Screens;
using typebeat.Game.Online.API;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Screens.OnlinePlay.Lounge;
using typebeat.Game.Screens.OnlinePlay.Multiplayer.Spectate;

namespace typebeat.Game.Screens.OnlinePlay.Multiplayer
{
    public partial class Multiplayer : OnlinePlayScreen
    {
        [Resolved]
        private MultiplayerClient client { get; set; } = null!;

        private readonly IBindable<bool> isConnected = new Bindable<bool>();

        protected override void LoadComplete()
        {
            base.LoadComplete();

            isConnected.BindTo(client.IsConnected);
            isConnected.BindValueChanged(_ => ExitUnlessUsable(API.State.Value));

            client.RoomUpdated += onRoomUpdated;
            client.GameplayAborted += onGameplayAborted;
            client.UserKicked += onUserKicked;
            onRoomUpdated();
        }

        /// <summary>
        /// The room is on a connection of its own, which a few failed requests do not touch: the match goes on over it while
        /// the API is being reached again.
        /// </summary>
        protected override bool IsUsableIn(APIState state)
            => base.IsUsableIn(state) || (state is APIState.Failing or APIState.Connecting && client.IsConnected.Value);

        private void onRoomUpdated()
        {
            if (client.Room == null || client.LocalUser == null)
                return;

            // If the user exits gameplay before score submission completes, we'll transition to idle when results has been prepared.
            if (client.LocalUser.State == MultiplayerUserState.Results && this.IsCurrentScreen())
                transitionFromResults();
        }

        private void onGameplayAborted(GameplayAbortReason reason)
        {
            // If the server aborts gameplay for this user (due to loading too slow), exit gameplay screens.
            if (!this.IsCurrentScreen())
            {
                switch (reason)
                {
                    case GameplayAbortReason.LoadTookTooLong:
                        Logger.Log("Gameplay aborted because loading the beatmap took too long.", LoggingTarget.Runtime, LogLevel.Important);
                        break;

                    case GameplayAbortReason.HostAbortedTheMatch:
                        Logger.Log("The host aborted the match.", LoggingTarget.Runtime, LogLevel.Important);
                        break;
                }

                this.MakeCurrent();
            }
        }

        private void onUserKicked(MultiplayerRoomUser user)
        {
            if (user.UserID != API.LocalUser.Value.OnlineID)
                return;

            IScreen current = this;
            while (current.GetChildScreen() is IScreen child)
                current = child;

            // Exit gameplay screens, as the match goes on without this user. The results of a finished match stay up.
            if (current is MultiplayerPlayerLoader or MultiplayerPlayer or MultiSpectatorScreen)
                this.MakeCurrent();
        }

        public override void OnResuming(ScreenTransitionEvent e)
        {
            base.OnResuming(e);

            if (client.Room == null || client.LocalUser == null)
                return;

            if (!(e.Last is MultiplayerPlayerLoader playerLoader))
                return;

            // Nothing needs to be done if already in the idle state (e.g. via load being aborted by the server).
            if (client.LocalUser.State == MultiplayerUserState.Idle)
                return;

            // If gameplay wasn't finished, then we have a simple path back to the idle state by aborting gameplay.
            if (!playerLoader.GameplayPassed)
            {
                client.AbortGameplay().FireAndForget();
                return;
            }

            // If gameplay was completed and the user went all the way to results, we'll transition to idle here.
            // Otherwise, the transition will happen in onRoomUpdated().
            transitionFromResults();
        }

        private void transitionFromResults()
        {
            Debug.Assert(client.LocalUser != null);

            if (client.LocalUser.State == MultiplayerUserState.Results)
                client.ChangeState(MultiplayerUserState.Idle).FireAndForget();
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            if (base.OnExiting(e))
                return true;

            client.LeaveRoom().FireAndForget();
            return false;
        }

        protected override string ScreenTitle => "Multiplayer";

        protected override LoungeSubScreen CreateLounge() => new MultiplayerLoungeSubScreen();

        public void Join(Room room, string? password) => Schedule(() => Lounge.Join(room, password));

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (client.IsNotNull())
            {
                client.RoomUpdated -= onRoomUpdated;
                client.GameplayAborted -= onGameplayAborted;
                client.UserKicked -= onUserKicked;
            }
        }
    }
}

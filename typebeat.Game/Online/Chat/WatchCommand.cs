// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Screens;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Play;

namespace typebeat.Game.Online.Chat
{
    public partial class WatchCommand : Component
    {
        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private IPerformFromScreenRunner performer { get; set; } = null!;

        private readonly Channel? target;
        private readonly string username;

        public WatchCommand(Channel target, string username)
        {
            this.target = target;
            this.username = username;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // Watching yourself does nothing.
            if (username.Equals(api.LocalUser.Value.Username, StringComparison.OrdinalIgnoreCase))
            {
                Expire();
                return;
            }

            var request = new GetUserRequest(username);
            request.Success += user =>
            {
                if (user.Id == api.LocalUser.Value.Id)
                {
                    Expire();
                    return;
                }

                performer.PerformFromScreen(s => s.Push(new SoloSpectatorScreen(user)));
                Expire();
            };
            request.Failure += e =>
            {
                target?.AddNewMessages(new ErrorMessage(
                    e.InnerException?.Message == @"NotFound"
                        ? $"User '{username}' was not found"
                        : $"Could not fetch user '{username}'"));
                Expire();
            };

            api.Queue(request);
        }
    }
}

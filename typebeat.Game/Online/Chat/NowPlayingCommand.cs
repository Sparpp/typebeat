// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using System.Text;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Users;

namespace typebeat.Game.Online.Chat
{
    public partial class NowPlayingCommand : Component
    {
        [Resolved]
        private IChannelPostTarget channelManager { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private Bindable<WorkingBeatmap> currentBeatmap { get; set; } = null!;

        [Resolved]
        private Bindable<IReadOnlyList<Mod>> selectedMods { get; set; } = null!;

        private readonly Channel? target;
        private IBindable<UserActivity?> userActivity = null!;

        /// <summary>
        /// Creates a new <see cref="NowPlayingCommand"/> to post the currently-playing beatmap to a parenting <see cref="IChannelPostTarget"/>.
        /// </summary>
        /// <param name="target">The target channel to post to. If <c>null</c>, the currently-selected channel will be posted to.</param>
        public NowPlayingCommand(Channel target)
        {
            this.target = target;
        }

        [BackgroundDependencyLoader]
        private void load(SessionStatics session)
        {
            userActivity = session.GetBindable<UserActivity?>(Static.UserOnlineActivity);
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            string verb;

            int beatmapOnlineID;
            string beatmapDisplayTitle;

            // The message goes to other players, so it is sent in English whatever language this game is in.
            switch (userActivity.Value)
            {
                case UserActivity.InGame game:
                    verb = ChatStrings.NowPlayingTyping.ToString();
                    beatmapOnlineID = game.BeatmapID;
                    beatmapDisplayTitle = game.BeatmapDisplayTitle;
                    break;

                case UserActivity.EditingBeatmap edit:
                    verb = ChatStrings.NowPlayingMapping.ToString();
                    beatmapOnlineID = edit.BeatmapID;
                    beatmapDisplayTitle = edit.BeatmapDisplayTitle;
                    break;

                default:
                    verb = ChatStrings.NowPlayingListening.ToString();
                    beatmapOnlineID = currentBeatmap.Value.BeatmapInfo.OnlineID;
                    beatmapDisplayTitle = currentBeatmap.Value.BeatmapInfo.GetDisplayTitle();
                    break;
            }

            // No ruleset part: type!beat has one ruleset.
            string[] pieces =
            {
                verb,
                getBeatmapPart(),
                getModPart(),
            };

            channelManager.PostMessage(string.Join(' ', pieces.Where(p => !string.IsNullOrEmpty(p))), true, target);
            Expire();

            string getBeatmapPart()
            {
                return beatmapOnlineID > 0 ? $"[{api.Endpoints.WebsiteUrl}/beatmaps/{beatmapOnlineID} {beatmapDisplayTitle}]" : beatmapDisplayTitle;
            }

            string getModPart()
            {
                if (userActivity.Value is not UserActivity.InGame) return string.Empty;

                if (selectedMods.Value.Count == 0)
                {
                    return string.Empty;
                }

                StringBuilder modsString = new StringBuilder();

                foreach (var mod in selectedMods.Value.Where(mod => mod.Type == ModType.DifficultyIncrease))
                {
                    modsString.Append($"+{mod.Acronym} ");
                }

                foreach (var mod in selectedMods.Value.Where(mod => mod.Type != ModType.DifficultyIncrease))
                {
                    modsString.Append($"-{mod.Acronym} ");
                }

                return modsString.ToString().Trim();
            }
        }
    }
}

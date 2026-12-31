// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using osu.Framework.Screens;
using typebeat.Game.Beatmaps;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Footer;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Components;
using typebeat.Game.Screens.Select;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay
{
    /// <summary>
    /// Picks the next song of a match from the local user's own maps. The match screen closes it once a song is picked or the time is up.
    /// </summary>
    public partial class RankedPlaySongSelect : SongSelect, ISongSelect
    {
        private readonly IReadOnlyCollection<int> playedBeatmaps;
        private readonly RankedPlayStageDisplay time;

        [Resolved]
        private MultiplayerClient client { get; set; } = null!;

        [Resolved]
        private MusicController music { get; set; } = null!;

        [Resolved]
        private INotificationOverlay? notifications { get; set; }

        /// <param name="playedBeatmaps">The online IDs of the beatmaps whose songs can not be picked again.</param>
        /// <param name="time">Shows the time left to pick.</param>
        public RankedPlaySongSelect(IReadOnlyCollection<int> playedBeatmaps, RankedPlayStageDisplay time)
        {
            this.playedBeatmaps = playedBeatmaps;
            this.time = time;
        }

        protected override Drawable CreateBelowDetails() => new RankedPlayStageDisplay(RankedPlayColourScheme.BLUE)
        {
            Margin = new MarginPadding { Top = 10, Left = CORNER_RADIUS_HIDE_OFFSET + OsuGame.SCREEN_EDGE_MARGIN },
            Heading = RankedPlayStrings.PickPhase,
            TimeSource = time,
            State = { Value = Visibility.Visible },
        };

        protected override void LoadComplete()
        {
            // The match screen locks them, which song select's mod overlay fails on.
            Mods.Disabled = false;

            base.LoadComplete();

            Mods.Value = Array.Empty<Mod>();
            Beatmap.BindValueChanged(e =>
            {
                // What plays when the time is up.
                if (CanChoose(e.NewValue.BeatmapInfo))
                    pick(false);
            }, true);
        }

        protected override void OnStart()
        {
            if (reasonNotToChoose(Beatmap.Value.BeatmapInfo) is LocalisableString reason)
                notifications?.Post(new SimpleErrorNotification { Text = reason });
            else
                pick(true);
        }

        private void pick(bool play) => client.PickSong(Beatmap.Value.BeatmapInfo.OnlineID, Beatmap.Value.BeatmapInfo.MD5Hash, play).FireAndForget();

        public bool CanChoose(BeatmapInfo beatmap) => reasonNotToChoose(beatmap) == null;

        private LocalisableString? reasonNotToChoose(BeatmapInfo beatmap)
        {
            // Not MatchesOnlineVersion, which is true for a map without an online hash.
            if (beatmap.OnlineID <= 0 || beatmap.MD5Hash != beatmap.OnlineMD5Hash)
                return RankedPlayStrings.MapNotOnline;

            return beatmap.BeatmapSet?.Beatmaps.Any(b => playedBeatmaps.Contains(b.OnlineID)) == true ? RankedPlayStrings.SongAlreadyPlayed : (LocalisableString?)null;
        }

        // Versus has no mods.
        public override IReadOnlyList<ScreenFooterButton> CreateFooterButtons() => base.CreateFooterButtons().Where(b => b is not FooterButtonMods).ToArray();

        public override bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
            => e.Action is not (GlobalAction.IncreaseModSpeed or GlobalAction.DecreaseModSpeed) && base.OnPressed(e);

        public override bool OnExiting(ScreenExitEvent e)
        {
            if (base.OnExiting(e))
                return true;

            Mods.Disabled = true;
            music.Stop();
            return false;
        }

        bool ISongSelect.CanPresentScore => false;

        void ISongSelect.PresentScore(ScoreInfo score, ScorePresentType presentType) { }
    }
}

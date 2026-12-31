// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Components;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay
{
    public abstract partial class RankedPlaySubScreen : Container
    {
        public const float CENTERED_CARD_SCALE = 1.2f;

        public readonly Bindable<Visibility> CornerPieceVisibility = new Bindable<Visibility>(Visibility.Visible);
        protected readonly Bindable<Visibility> CountdownVisibility = new Bindable<Visibility>(Visibility.Visible);

        public virtual bool ShowBeatmapBackground => false;

        /// <summary>
        /// Whether a fullscreen overlay displaying the current stage (and any additional
        /// information like the currently picking player and/or the damage multiplier)
        /// should be displayed upon entering this screen.
        /// </summary>
        public virtual bool ShowStageOverlay => false;

        /// <summary>
        /// Heading text to be displayed indicating the purpose of the current stage.
        /// </summary>
        public abstract LocalisableString StageHeading { get; }

        /// <summary>
        /// Subtitle text to be displayed indicating the action a user should take in the current stage.
        /// </summary>
        protected LocalisableString StageCaption
        {
            get => StageDisplay.Caption;
            set => StageDisplay.Caption = value;
        }

        /// <summary>
        /// The colour scheme commonly used for components of this screen.
        /// </summary>
        protected virtual RankedPlayColourScheme ColourScheme => RankedPlayColourScheme.BLUE;

        [Resolved]
        private MultiplayerClient client { get; set; } = null!;

        protected MultiplayerClient Client => client;

        [Resolved]
        private BeatmapManager beatmapManager { get; set; } = null!;

        [Resolved]
        private RulesetStore rulesets { get; set; } = null!;

        [Resolved]
        private Bindable<WorkingBeatmap> globalBeatmap { get; set; } = null!;

        [Resolved]
        private Bindable<RulesetInfo> globalRuleset { get; set; } = null!;

        [Resolved]
        private Bindable<IReadOnlyList<Mod>> globalMods { get; set; } = null!;

        protected override Container<Drawable> Content { get; }

        /// <summary>
        /// Column in the centre of the screen whose width is calculated so its content don't overlap with the <see cref="RankedPlayCornerPiece"/>s
        /// </summary>
        protected readonly Container CenterColumn;

        protected readonly RankedPlayStageDisplay StageDisplay;

        protected RankedPlaySubScreen()
        {
            RelativeSizeAxes = Axes.Both;

            InternalChildren =
            [
                CenterColumn = new Container
                {
                    Name = "Center Column",
                    RelativeSizeAxes = Axes.Y,
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                },
                Content = new Container
                {
                    Name = "Content",
                    RelativeSizeAxes = Axes.Both,
                },
                StageDisplay = new RankedPlayStageDisplay(ColourScheme)
                {
                    Heading = StageHeading,
                    Margin = new MarginPadding { Top = 60 },
                    State = { BindTarget = CountdownVisibility }
                },
            ];
        }

        protected override void Update()
        {
            base.Update();

            CenterColumn.Width = DrawWidth - RankedPlayCornerPiece.WidthFor(DrawWidth) * 2;
        }

        /// <summary>
        /// Selects the beatmap of the card which was played.
        /// </summary>
        protected void SelectCurrentBeatmap()
        {
            MultiplayerPlaylistItem item = Client.Room!.CurrentPlaylistItem;
            RulesetInfo ruleset = rulesets.GetRuleset(item.RulesetID)!;
            Ruleset rulesetInstance = ruleset.CreateInstance();

            globalBeatmap.Value = beatmapManager.GetWorkingBeatmap(beatmapManager.QueryOnlineBeatmapId(item.BeatmapID));
            globalRuleset.Value = ruleset;
            globalMods.Value = item.RequiredMods.Select(m => m.ToMod(rulesetInstance)).ToArray();
        }

        public virtual void OnEntering(RankedPlaySubScreen? previous)
        {
        }

        public virtual void OnExiting(RankedPlaySubScreen? next)
        {
            Hide();
        }
    }
}

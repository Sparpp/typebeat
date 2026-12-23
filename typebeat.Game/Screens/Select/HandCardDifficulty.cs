// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Localisation;
using osu.Framework.Threading;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Overlays;
using typebeat.Game.Resources.Localisation.Web;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Mods;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// A difficulty of the selected mapset, which has its difficulties spread out in the row (see <see cref="BeatmapCarousel.Ring"/>), or any
    /// while mapsets are not kept together (sorted by difficulty, say): star rating, difficulty name, mapper, local rank and the mapset's update
    /// button, with a band in the star colour along the top.
    /// </summary>
    public partial class HandCardDifficulty : HandCard
    {
        private PanelSetBackground background = null!;
        private ScheduledDelegate? scheduledBackgroundRetrieval;

        private Box band = null!;
        private HandCardStarRating starRating = null!;
        private TruncatingSpriteText difficultyText = null!;
        private TruncatingSpriteText authorText = null!;
        private PanelUpdateBeatmapButton updateButton = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private IBindable<RulesetInfo> ruleset { get; set; } = null!;

        [Resolved]
        private IBindable<IReadOnlyList<Mod>> mods { get; set; } = null!;

        [Resolved]
        private ISongSelect? songSelect { get; set; }

        private BeatmapInfo beatmap => ((GroupedBeatmap)Item!.Model).Beatmap;

        public override PanelSetBackground Picture => background;

        [BackgroundDependencyLoader]
        private void load(OverlayColourProvider colourProvider)
        {
            Content.Children = new Drawable[]
            {
                background = new PanelSetBackground(),
                CreateScrim(),
                band = new Box
                {
                    RelativeSizeAxes = Axes.X,
                    Height = STAR_BAND_HEIGHT,
                },
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Padding = new MarginPadding { Top = STAR_RATING_TOP, Horizontal = 14 },
                    Children = new Drawable[]
                    {
                        starRating = new HandCardStarRating(),
                        difficultyText = new TruncatingSpriteText
                        {
                            RelativeSizeAxes = Axes.X,
                            Font = OsuFont.Style.Heading1,
                            Margin = new MarginPadding { Top = STAR_RATING_SPACING },
                        },
                        authorText = new TruncatingSpriteText
                        {
                            RelativeSizeAxes = Axes.X,
                            Colour = colourProvider.Content2,
                            Font = OsuFont.Style.Caption1.With(weight: FontWeight.SemiBold),
                            Margin = new MarginPadding { Top = 3 },
                        },
                        updateButton = new PanelUpdateBeatmapButton
                        {
                            Margin = new MarginPadding { Top = 6 },
                        },
                    }
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            ruleset.BindValueChanged(_ => updateKeyCount());
            mods.BindValueChanged(_ => updateKeyCount(), true);
        }

        protected override void PrepareForUse()
        {
            base.PrepareForUse();

            scheduledBackgroundRetrieval?.Cancel();
            scheduledBackgroundRetrieval = Scheduler.AddDelayed(b => background.Beatmap = beatmaps.GetWorkingBeatmap(b), beatmap, 50);

            authorText.Text = BeatmapsetsStrings.ShowDetailsMappedBy(beatmap.Metadata.Author.Username);
            updateButton.BeatmapSet = beatmap.BeatmapSet;

            starRating.ShowRatingOf(beatmap);
            updateKeyCount();
        }

        protected override void FreeAfterUse()
        {
            base.FreeAfterUse();

            scheduledBackgroundRetrieval?.Cancel();
            scheduledBackgroundRetrieval = null;
            background.Beatmap = null;
            updateButton.BeatmapSet = null;
            starRating.ShowRatingOf(null);
        }

        protected override void Update()
        {
            base.Update();

            if (Item?.IsVisible != true)
                starRating.StopCalculating();

            band.Colour = starRating.DifficultyColour;
        }

        /// <summary>
        /// Shows the difficulty name, after the gameplay variant (in brackets) when the ruleset has more than one.
        /// </summary>
        private void updateKeyCount()
        {
            if (Item == null)
                return;

            var rulesetInstance = ruleset.Value.CreateInstance();

            if (rulesetInstance.GameplayVariants.Count() > 1)
            {
                int variant = rulesetInstance.GetVariantForBeatmap(beatmap, mods.Value);
                var variantName = rulesetInstance.GetVariantName(variant);

                difficultyText.Text = LocalisableString.Interpolate($"[{variantName}] {beatmap.DifficultyName}");
            }
            else
                difficultyText.Text = beatmap.DifficultyName;
        }

        // The stack its mapset has in the hand otherwise is gone while this card is there.
        public override MenuItem[] ContextMenuItems => Item == null ? Array.Empty<MenuItem>() : CreateDifficultyMenu(beatmap, songSelect, beatmaps);
    }
}

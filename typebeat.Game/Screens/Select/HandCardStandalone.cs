// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Localisation;
using osu.Framework.Threading;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Drawables;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Overlays;
using typebeat.Game.Resources.Localisation.Web;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Screens.Menu;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// A difficulty standing on its own in the hand, when difficulties are not grouped into their mapsets: the
    /// mapset's picture, title, artist, status and update button with the difficulty's name, mapper, star rating and local rank.
    /// </summary>
    public partial class HandCardStandalone : HandCard
    {
        [Resolved]
        private IBindable<RulesetInfo> ruleset { get; set; } = null!;

        [Resolved]
        private IBindable<IReadOnlyList<Mod>> mods { get; set; } = null!;

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        [Resolved]
        private ISongSelect? songSelect { get; set; }

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private BeatmapDifficultyCache difficultyCache { get; set; } = null!;

        private IBindable<StarDifficulty>? starDifficultyBindable;
        private CancellationTokenSource? starDifficultyCancellationSource;

        private PanelSetBackground beatmapBackground = null!;

        // The picture on its face, which it does not offer as its Picture.
        public override IEnumerable<PanelSetBackground> Pictures => new[] { beatmapBackground };

        private ScheduledDelegate? scheduledBackgroundRetrieval;

        private HandCardTitle titleText = null!;
        private TruncatingSpriteText artistText = null!;
        private PanelUpdateBeatmapButton updateButton = null!;
        private BeatmapSetOnlineStatusPill statusPill = null!;

        private StarRatingDisplay starRatingDisplay = null!;
        private PanelLocalRankDisplay localRank = null!;
        private TruncatingSpriteText difficultyText = null!;
        private TruncatingSpriteText authorText = null!;

        private BeatmapInfo beatmap => ((GroupedBeatmap)Item!.Model).Beatmap;

        [BackgroundDependencyLoader]
        private void load()
        {
            Content.Children = new Drawable[]
            {
                beatmapBackground = new PanelSetBackground(),
                CreateScrim(),
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Padding = new MarginPadding { Top = 11, Horizontal = 14 },
                    Children = new Drawable[]
                    {
                        titleText = new HandCardTitle(OsuFont.Style.Heading1.With(typeface: Typeface.TorusAlternate)),
                        artistText = new TruncatingSpriteText
                        {
                            RelativeSizeAxes = Axes.X,
                            Font = OsuFont.Style.Body.With(weight: FontWeight.SemiBold),
                            Margin = new MarginPadding { Top = 2 },
                        },
                        new FillFlowContainer
                        {
                            Direction = FillDirection.Horizontal,
                            AutoSizeAxes = Axes.Both,
                            Margin = new MarginPadding { Top = 8 },
                            Children = new Drawable[]
                            {
                                statusPill = new BeatmapSetOnlineStatusPill
                                {
                                    Animated = false,
                                    Origin = Anchor.CentreLeft,
                                    Anchor = Anchor.CentreLeft,
                                    TextSize = OsuFont.Style.Caption2.Size,
                                    Margin = new MarginPadding { Right = 5f },
                                },
                                updateButton = new PanelUpdateBeatmapButton
                                {
                                    Scale = new Vector2(0.8f),
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    Margin = new MarginPadding { Right = 5f },
                                },
                            }
                        },
                        difficultyText = new TruncatingSpriteText
                        {
                            RelativeSizeAxes = Axes.X,
                            Font = OsuFont.Style.Body.With(weight: FontWeight.SemiBold),
                            Margin = new MarginPadding { Top = 6 },
                        },
                        authorText = new TruncatingSpriteText
                        {
                            RelativeSizeAxes = Axes.X,
                            Colour = colourProvider.Content2,
                            Font = OsuFont.Style.Caption1.With(weight: FontWeight.SemiBold),
                        },
                        new FillFlowContainer
                        {
                            Direction = FillDirection.Horizontal,
                            Spacing = new Vector2(4),
                            AutoSizeAxes = Axes.Both,
                            Margin = new MarginPadding { Top = 4 },
                            Children = new Drawable[]
                            {
                                localRank = new PanelLocalRankDisplay
                                {
                                    Scale = new Vector2(0.8f),
                                    Origin = Anchor.CentreLeft,
                                    Anchor = Anchor.CentreLeft,
                                },
                                starRatingDisplay = new StarRatingDisplay(default, StarRatingDisplaySize.Small, animated: true)
                                {
                                    Origin = Anchor.CentreLeft,
                                    Anchor = Anchor.CentreLeft,
                                },
                            },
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

            var beatmapSet = beatmap.BeatmapSet!;

            scheduledBackgroundRetrieval?.Cancel();
            scheduledBackgroundRetrieval = Scheduler.AddDelayed(b => beatmapBackground.Beatmap = beatmaps.GetWorkingBeatmap(b), beatmap, 50);

            titleText.Text = new RomanisableString(beatmapSet.Metadata.TitleUnicode, beatmapSet.Metadata.Title);
            artistText.Text = new RomanisableString(beatmapSet.Metadata.ArtistUnicode, beatmapSet.Metadata.Artist);
            updateButton.BeatmapSet = beatmapSet;
            statusPill.Status = beatmap.Status;

            localRank.Beatmap = beatmap;
            authorText.Text = BeatmapsetsStrings.ShowDetailsMappedBy(beatmap.Metadata.Author.Username);

            computeStarRating();
            updateKeyCount();
        }

        protected override void FreeAfterUse()
        {
            base.FreeAfterUse();

            scheduledBackgroundRetrieval?.Cancel();
            scheduledBackgroundRetrieval = null;
            beatmapBackground.Beatmap = null;
            updateButton.BeatmapSet = null;
            localRank.Beatmap = null;
            starDifficultyBindable = null;

            starDifficultyCancellationSource?.Cancel();
        }

        private void computeStarRating()
        {
            starDifficultyCancellationSource?.Cancel();
            starDifficultyCancellationSource = new CancellationTokenSource();

            if (Item == null)
                return;

            starDifficultyBindable = difficultyCache.GetBindableDifficulty(beatmap, starDifficultyCancellationSource.Token, SongSelect.DIFFICULTY_CALCULATION_DEBOUNCE);
            starDifficultyBindable.BindValueChanged(starDifficulty => starRatingDisplay.Current.Value = starDifficulty.NewValue, true);
        }

        protected override void Update()
        {
            base.Update();

            if (Item?.IsVisible != true)
            {
                starDifficultyCancellationSource?.Cancel();
                starDifficultyCancellationSource = null;
            }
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

        public override MenuItem[] ContextMenuItems
        {
            get
            {
                if (Item == null)
                    return Array.Empty<MenuItem>();

                List<MenuItem> items = new List<MenuItem>();

                if (songSelect != null)
                {
                    items.AddRange(songSelect.GetForwardActions(beatmap));

                    // Standalone cards are the only representation of a difficulty when difficulties are not grouped, so
                    // set-level management lives here too (deleting the map deletes its whole set, and "Use on
                    // game intro" is a per-set toggle, see IntroBeatdropPool).
                    if (beatmap.BeatmapSet != null)
                    {
                        items.Add(new OsuMenuItemSpacer());
                        items.Add(IntroBeatdropPool.CreateSetMenuItem(beatmaps, beatmap.BeatmapSet));
                        items.Add(new OsuMenuItemSpacer());
                        items.Add(new OsuMenuItem(Localisation.CommonStrings.DeleteWithConfirmation, MenuItemType.Destructive, () => songSelect.Delete(beatmap.BeatmapSet)));
                    }
                }

                return items.ToArray();
            }
        }
    }
}

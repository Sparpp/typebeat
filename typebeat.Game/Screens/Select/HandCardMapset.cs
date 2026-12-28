// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Localisation;
using osu.Framework.Threading;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Drawables;
using typebeat.Game.Collections;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets;
using typebeat.Game.Screens.Menu;
using osuTK;
using osuTK.Graphics;
using WebCommonStrings = typebeat.Game.Resources.Localisation.Web.CommonStrings;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// A mapset in the hand: its picture, title, artist, status, update button and difficulty spread, on a stack of as many cards as it
    /// has difficulties. When the mapset is selected they are spread out in its place (see <see cref="HandCardDifficulty"/>), unless there
    /// is only one: then this card shows the star rating as the card of a difficulty does. In the ring it stays this one card, showing the
    /// selected difficulty's star rating, with its difficulties in a second ring behind it (see <see cref="HandDifficultyTab"/>).
    /// </summary>
    public partial class HandCardMapset : HandCard
    {
        /// <summary>
        /// The set's difficulties that pass the carousel's current filter, fed by <see cref="BeatmapCarousel"/> so the
        /// <see cref="SpreadDisplay"/> can draw filtered out difficulties smaller and faded.
        /// </summary>
        public Bindable<HashSet<BeatmapInfo>?> VisibleBeatmaps { get; } = new Bindable<HashSet<BeatmapInfo>?>();

        /// <summary>
        /// How many cards the mapset's stack has: one for each of its difficulties in the hand, this card being the front one.
        /// </summary>
        public int StackSize { get; private set; } = 1;

        private PanelSetBackground setBackground = null!;
        private ScheduledDelegate? scheduledBackgroundRetrieval;

        private Box starBand = null!;
        private Container starRatingContainer = null!;
        private HandCardStarRating starRating = null!;

        private HandCardTitle titleText = null!;
        private TruncatingSpriteText artistText = null!;
        private PanelUpdateBeatmapButton updateButton = null!;
        private BeatmapSetOnlineStatusPill statusPill = null!;
        private SpreadDisplay spreadDisplay = null!;

        [Resolved]
        private BeatmapSetOverlay? beatmapOverlay { get; set; }

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private ISongSelect? songSelect { get; set; }

        [Resolved]
        private OsuGame? game { get; set; }

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private IBindable<RulesetInfo> ruleset { get; set; } = null!;

        private GroupedBeatmapSet groupedBeatmapSet
        {
            get
            {
                Debug.Assert(Item != null);
                return (GroupedBeatmapSet)Item!.Model;
            }
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            Content.Children = new Drawable[]
            {
                setBackground = new PanelSetBackground(),
                CreateScrim(),
                starBand = new Box
                {
                    RelativeSizeAxes = Axes.X,
                    Height = STAR_BAND_HEIGHT,
                    Alpha = 0,
                },
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Padding = new MarginPadding { Top = text_top, Horizontal = 14 },
                    Children = new Drawable[]
                    {
                        starRatingContainer = new Container
                        {
                            RelativeSizeAxes = Axes.X,
                            Alpha = 0,
                            Child = starRating = new HandCardStarRating { Y = STAR_RATING_TOP - text_top },
                        },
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
                                    Origin = Anchor.CentreLeft,
                                    Anchor = Anchor.CentreLeft,
                                    TextSize = OsuFont.Style.Caption2.Size,
                                    Margin = new MarginPadding { Right = 5f },
                                    Animated = false,
                                },
                                updateButton = new PanelUpdateBeatmapButton
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    Margin = new MarginPadding { Right = 5f, Top = -2f },
                                },
                                spreadDisplay = new SpreadDisplay
                                {
                                    Origin = Anchor.CentreLeft,
                                    Anchor = Anchor.CentreLeft,
                                    VisibleBeatmaps = { BindTarget = VisibleBeatmaps },
                                },
                            },
                        }
                    }
                }
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            VisibleBeatmaps.BindValueChanged(beatmaps =>
            {
                updateStack(beatmaps.NewValue?.Count ?? 1);
                updateStarRating();
            }, true);
            Selected.BindValueChanged(_ => updateStarRating(), true);
        }

        protected override void Update()
        {
            base.Update();

            if (Item?.IsVisible != true)
                starRating.StopCalculating();

            // The text below moves down to make room.
            starRatingContainer.Height = starRatingShare * (starRating.Y + starRating.DrawHeight + STAR_RATING_SPACING);
            starRatingContainer.Alpha = starBand.Alpha = starRatingShare;
            starBand.Colour = starRating.DifficultyColour;
        }

        #region Star rating

        /// <summary>
        /// Where the text starts while there is no star rating above it.
        /// </summary>
        private const float text_top = 11;

        private const double star_rating_transition_duration = 200;

        /// <summary>
        /// How far the star rating has come in, from 0 to 1.
        /// </summary>
        private float starRatingShare { get; set; }

        /// <summary>
        /// The map whose star rating the card shows: the only one of the mapset, or the selected difficulty of it in the ring (see
        /// <see cref="ShownDifficulty"/>), while that is selected.
        /// </summary>
        private BeatmapInfo? ratedBeatmap;

        private BeatmapInfo? shownDifficulty;

        /// <summary>
        /// In the ring, the selected difficulty of this mapset of several, which stays this one card while its difficulties stand behind it.
        /// Its star rating shows on the card, as the only map's does on the card of a mapset of one.
        /// </summary>
        public BeatmapInfo? ShownDifficulty
        {
            get => shownDifficulty;
            set
            {
                if (EqualityComparer<BeatmapInfo?>.Default.Equals(shownDifficulty, value))
                    return;

                shownDifficulty = value;
                updateStarRating();
            }
        }

        private void updateStarRating()
        {
            // On its way out the card keeps what it shows.
            if (Item == null)
                return;

            var beatmap = !Selected.Value ? null
                : VisibleBeatmaps.Value is { Count: 1 } single ? single.Single()
                : shownDifficulty;

            if (beatmap != null && !beatmap.Equals(ratedBeatmap))
                starRating.ShowRatingOf(beatmap);

            if ((beatmap == null) != (ratedBeatmap == null))
                this.TransformTo(nameof(starRatingShare), beatmap == null ? 0f : 1f, star_rating_transition_duration, Easing.OutQuint);

            ratedBeatmap = beatmap;
        }

        #endregion

        #region Stack

        private void updateStack(int cards)
        {
            if (cards == StackSize)
                return;

            StackSize = cards;
            Underlay.Clear();

            // The card at the back is the furthest to the right.
            for (int i = cards - 1; i > 0; i--)
                Underlay.Add(new StackedCard(i));

            placeStack();

            updateStackPictures();
            updateStackEdges();
        }

        private float stackSpread = 1;

        /// <summary>
        /// How far the cards behind the front one show past it, from 0 (not at all) to 1. In the sleeve of its group there is no room for them.
        /// </summary>
        public float StackSpread
        {
            get => stackSpread;
            set
            {
                if (stackSpread == value)
                    return;

                stackSpread = value;
                placeStack();
            }
        }

        private void placeStack()
        {
            foreach (var card in Underlay.OfType<StackedCard>())
                card.X = HandGeometry.StackOffset(card.Index, StackSize) * stackSpread;
        }

        public override PanelSetBackground Picture => setBackground;

        public override IEnumerable<PanelSetBackground> Pictures => Underlay.OfType<StackedCard>().Select(c => c.Background).Prepend(setBackground);

        public override void TakePlaceOf(HandCard other, bool atOnce)
        {
            base.TakePlaceOf(other, atOnce);
            updateStackPictures();
        }

        /// <summary>
        /// The cards behind show the same picture as the front one.
        /// </summary>
        private void updateStackPictures()
        {
            foreach (var card in Underlay.OfType<StackedCard>())
                card.Background.ShowSameAs(setBackground);
        }

        private Color4 stackEdgeColour = Color4.White;

        protected override void UpdateUnderlay(Color4 edgeColour)
        {
            // The edges are all there is to tell these cards apart, so they stay clear where the front card's own edge is faint.
            stackEdgeColour = edgeColour.A < 0.45f ? Color4.White.Opacity(0.45f) : edgeColour;
            updateStackEdges();
        }

        private void updateStackEdges()
        {
            foreach (var card in Underlay.OfType<StackedCard>())
                card.Edge.BorderColour = stackEdgeColour;
        }

        /// <summary>
        /// A card behind the front one, of which only the right edge is seen.
        /// </summary>
        private partial class StackedCard : CompositeDrawable
        {
            public readonly PanelSetBackground Background;
            public readonly Container Edge;

            /// <summary>
            /// Its place in the stack, the front card being the first.
            /// </summary>
            public readonly int Index;

            public StackedCard(int index)
            {
                Index = index;
                RelativeSizeAxes = Axes.Both;

                InternalChildren = new Drawable[]
                {
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = HandGeometry.CORNER_RADIUS,
                        EdgeEffect = new EdgeEffectParameters
                        {
                            Type = EdgeEffectType.Shadow,
                            Colour = Color4.Black.Opacity(0.4f),
                            Radius = 5,
                        },
                        Children = new[]
                        {
                            Background = new PanelSetBackground(),
                            CreateScrim(),
                        },
                    },
                    // Apart from the picture, which has a mask of its own that a border around it would not show through.
                    Edge = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = HandGeometry.CORNER_RADIUS,
                        BorderThickness = 2,
                        Child = new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Alpha = 0,
                            AlwaysPresent = true,
                        },
                    },
                };
            }
        }

        // The edges are a part of the card.
        public override bool ReceivePositionalInputAt(Vector2 screenSpacePos)
        {
            var position = ToLocalSpace(screenSpacePos);

            // In the ring the stack is not shown.
            float stackWidth = RingBlend < 0.5f ? HandGeometry.StackWidth(StackSize) : 0;

            return position.X >= 0 && position.X <= DrawWidth + stackWidth
                                   && position.Y >= 0 && position.Y <= DrawHeight;
        }

        #endregion

        protected override void PrepareForUse()
        {
            base.PrepareForUse();

            var beatmapSet = groupedBeatmapSet.BeatmapSet;

            // Choice of background image matches BSS implementation (always uses the lowest `beatmap_id` from the set).
            scheduledBackgroundRetrieval?.Cancel();
            scheduledBackgroundRetrieval = Scheduler.AddDelayed(s =>
            {
                setBackground.Beatmap = beatmaps.GetWorkingBeatmap(s.Beatmaps.MinBy(b => b.OnlineID));
                updateStackPictures();
            }, beatmapSet, 50);

            titleText.Text = new RomanisableString(beatmapSet.Metadata.TitleUnicode, beatmapSet.Metadata.Title);
            artistText.Text = new RomanisableString(beatmapSet.Metadata.ArtistUnicode, beatmapSet.Metadata.Artist);
            updateButton.BeatmapSet = beatmapSet;
            statusPill.Status = beatmapSet.Status;

            // The same mapset with changes is equal to the one before them, and would be ignored.
            if (!ReferenceEquals(spreadDisplay.BeatmapSet.Value, beatmapSet))
                spreadDisplay.BeatmapSet.Value = null;

            spreadDisplay.BeatmapSet.Value = beatmapSet;

            // The map may be another one, or the same with changes.
            if (ratedBeatmap != null)
            {
                ratedBeatmap = VisibleBeatmaps.Value?.FirstOrDefault(b => b.Equals(ratedBeatmap)) ?? ratedBeatmap;
                starRating.ShowRatingOf(ratedBeatmap);
            }

            updateStarRating();
        }

        protected override void FreeAfterUse()
        {
            base.FreeAfterUse();

            scheduledBackgroundRetrieval?.Cancel();
            scheduledBackgroundRetrieval = null;
            setBackground.Beatmap = null;
            updateStackPictures();
            updateButton.BeatmapSet = null;

            ratedBeatmap = null;
            starRating.ShowRatingOf(null);
            ClearTransforms(false, nameof(starRatingShare));
            starRatingShare = 0;
            shownDifficulty = null;
            StackSpread = 1;

            spreadDisplay.BeatmapSet.Value = null;
        }

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private ManageCollectionsDialog? manageCollectionsDialog { get; set; }

        public override MenuItem[] ContextMenuItems
        {
            get
            {
                if (Item == null)
                    return Array.Empty<MenuItem>();

                var beatmapSet = groupedBeatmapSet.BeatmapSet;

                // A mapset of a single map does not spread out when selected, so this card is the only one there is for that map.
                if (VisibleBeatmaps.Value is { Count: 1 } single)
                    return CreateDifficultyMenu(single.Single(), songSelect, beatmaps);

                List<MenuItem> items = new List<MenuItem>();

                if (!Expanded.Value)
                {
                    items.Add(new OsuMenuItem(WebCommonStrings.ButtonsExpand.ToSentence(), MenuItemType.Highlighted, () => TriggerClick()));
                    items.Add(new OsuMenuItemSpacer());
                }

                if (beatmapSet.OnlineID > 0)
                {
                    items.Add(new OsuMenuItem(CommonStrings.Details, MenuItemType.Standard, () => beatmapOverlay?.FetchAndShowBeatmapSet(beatmapSet.OnlineID)));

                    if (beatmapSet.GetOnlineURL(api, ruleset.Value) is string url)
                        items.Add(new OsuMenuItem(CommonStrings.CopyLink, MenuItemType.Standard, () => game?.CopyToClipboard(url)));

                    items.Add(new OsuMenuItemSpacer());
                }

                // Sits directly under "Details..." (and outside the online-only block above: locally created
                // maps, which have no online ID, are exactly the ones a user is most likely to want on the intro).
                // A set-level toggle: the intro plays the set's highest star beatdrop, see IntroBeatdropPool.
                items.Add(IntroBeatdropPool.CreateSetMenuItem(beatmaps, beatmapSet));
                items.Add(new OsuMenuItemSpacer());

                var collectionItems = realm.Realm.All<BeatmapCollection>()
                                           .OrderBy(c => c.Name)
                                           .AsEnumerable()
                                           .Select(createCollectionMenuItem)
                                           .ToList();

                if (manageCollectionsDialog != null)
                    collectionItems.Add(new OsuMenuItem(CommonStrings.Manage, MenuItemType.Standard, manageCollectionsDialog.Show));

                items.Add(new OsuMenuItem(CommonStrings.Collections) { Items = collectionItems });

                items.AddRange(CreateMapsetManagementItems(beatmapSet, songSelect));
                return items.ToArray();
            }
        }

        private MenuItem createCollectionMenuItem(BeatmapCollection collection)
        {
            var beatmapSet = groupedBeatmapSet.BeatmapSet;

            TernaryState state;

            int countExisting = beatmapSet.Beatmaps.Count(b => collection.BeatmapMD5Hashes.Contains(b.MD5Hash));

            if (countExisting == beatmapSet.Beatmaps.Count)
                state = TernaryState.True;
            else if (countExisting > 0)
                state = TernaryState.Indeterminate;
            else
                state = TernaryState.False;

            var liveCollection = collection.ToLive(realm);

            return new TernaryStateToggleMenuItem(collection.Name, MenuItemType.Standard, s =>
            {
                Task.Run(() => liveCollection.PerformWrite(c =>
                {
                    foreach (var b in beatmapSet.Beatmaps)
                    {
                        switch (s)
                        {
                            case TernaryState.True:
                                if (c.BeatmapMD5Hashes.Contains(b.MD5Hash))
                                    continue;

                                c.BeatmapMD5Hashes.Add(b.MD5Hash);
                                break;

                            case TernaryState.False:
                                c.BeatmapMD5Hashes.Remove(b.MD5Hash);
                                break;
                        }
                    }
                }));
            })
            {
                State = { Value = state }
            };
        }
    }
}

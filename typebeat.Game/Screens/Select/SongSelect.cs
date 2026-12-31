// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Audio.Track;
using osu.Framework.Bindables;
using osu.Framework.Development;
using osu.Framework.Extensions;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Input.StateChanges;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Screens;
using osu.Framework.Threading;
using typebeat.Game.Beatmaps;
using typebeat.Game.Collections;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Carousel;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Cursor;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Toolbar;
using typebeat.Game.Overlays.Mods;
using typebeat.Game.Overlays.Volume;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Footer;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Ranking;
using typebeat.Game.Skinning;
using typebeat.Game.Utils;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Screens.Select
{
    public abstract partial class SongSelect : ScreenWithBeatmapBackground, IKeyBindingHandler<GlobalAction>, ISongSelect, IHandlePresentBeatmap, IProvideCursor
    {
        /// <summary>
        /// A debounce that governs how long after a panel is selected before the rest of song select (and the game at large)
        /// updates to show that selection.
        ///
        /// This is intentionally slightly higher than key repeat, but low enough to not impede user experience.
        /// </summary>
        public const int SELECTION_DEBOUNCE = 150;

        /// <summary>
        /// A general "global" debounce to be applied to anything aggressive difficulty calculation at song select,
        /// either after selection or after a panel comes on screen. Value should be low enough that users don't complain,
        /// but otherwise as high as possible to reduce overheads.
        /// </summary>
        public const int DIFFICULTY_CALCULATION_DEBOUNCE = 150;

        private const double fade_duration = 300;

        public const float WEDGE_CONTENT_MARGIN = CORNER_RADIUS_HIDE_OFFSET + OsuGame.SCREEN_EDGE_MARGIN;
        public const float CORNER_RADIUS_HIDE_OFFSET = 20f;
        public const float ENTER_DURATION = 600;

        /// <summary>
        /// The space between the top bar and the panels under it, the same for all of them.
        /// </summary>
        public const float PANEL_TOP_GAP = 5;

        /// <summary>
        /// Whether this song select instance should take control of the global track,
        /// applying looping and preview offsets.
        /// </summary>
        protected bool ControlGlobalMusic { get; init; } = true;

        /// <summary>
        /// Additional padding to be added to the title wedge.
        /// Generally set to show external content in this space.
        /// </summary>
        public float TopPadding { get; init; }

        /// <summary>
        /// Whether the ranking panel's heading and controls go on the game's top bar while the bar is shown. Off where this screen is
        /// shown under a header of its own or inside something else.
        /// </summary>
        public bool UsesTopBar { get; init; } = true;

        private Toolbar? toolbar => UsesTopBar ? (game as OsuGame)?.Toolbar : null;

        /// <summary>
        /// The ranking panel's heading and controls on the top bar, there while this is the current screen.
        /// </summary>
        private BeatmapRankingArea.Header? topBarHeader;

        private ModSelectOverlay modSelectOverlay = null!;
        private ModSpeedHotkeyHandler modSpeedHotkeyHandler = null!;

        // Blue is the most neutral choice, so I'm using that for now.
        // Purple makes the most sense to match the "gameplay" flow, but it's a bit too strong for the current design.
        // TODO: Colour scheme choice should probably be customisable by the user.
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Blue);

        private BeatmapCarousel carousel = null!;

        protected FilterControl FilterControl { get; private set; } = null!;

        private BeatmapTitleWedge titleWedge = null!;
        private BeatmapDetailsArea detailsArea = null!;
        private BeatmapRankingArea rankingArea = null!;
        private Container leftWing = null!;
        private OverflowScrollContainer leftWingScroll = null!;
        private Drawable? belowDetails;
        private WingInteractionContainer leftWingInteraction = null!;
        private Container centreColumn = null!;
        private FillFlowContainer rightCluster = null!;
        private Container middleArea = null!;

        // Mods, random and what else the screen has as wedges from the sides of the screen, beside the ring of cards.
        private Container wedgeLayer = null!;

        /// <summary>
        /// The wedges on each side of the screen, from the bottom up.
        /// </summary>
        private HandWedge[] leftWedges = [];

        private HandWedge[] rightWedges = [];

        private FooterButtonMods? modsButton;
        private FooterButtonRandom? randomButton;

        /// <summary>
        /// Whether this screen has wedges from the sides of the screen in place of the footer's buttons while the cards stand in a ring.
        /// </summary>
        protected virtual bool ShowsRingWedges => false;

        /// <summary>
        /// Whether the cards stand in a ring (the experimental <see cref="OsuSetting.SongSelectRing"/>) rather than in a row, as set when this
        /// screen was loaded.
        /// </summary>
        public bool Ring { get; private set; }

        /// <summary>
        /// Whether there are wedges in place of the footer's buttons.
        /// </summary>
        protected bool RingWedges => Ring && ShowsRingWedges;

        /// <summary>
        /// The wedge below mods on the left side of the screen.
        /// </summary>
        protected virtual HandWedge CreateLowerLeftWedge() => new HandWedgeBack
        {
            Action = () => Footer?.TriggerBack(),
        };

        /// <summary>
        /// The wedge above random on the right side of the screen.
        /// </summary>
        protected virtual HandWedge CreateUpperRightWedge() => new HandWedgeOptions();

        /// <summary>
        /// Something to always show right under the song's details, which leave room for it.
        /// </summary>
        protected virtual Drawable? CreateBelowDetails() => null;

        /// <summary>
        /// What the mods button says when hovered, if anything.
        /// </summary>
        protected virtual LocalisableString ModsTooltip => default;

        private Box rightGradientBackground = null!;
        private Container mainContent = null!;
        private SkinnableContainer skinnableContent = null!;

        private NoResultsPlaceholder noResultsPlaceholder = null!;

        public override bool? ApplyModTrackAdjustments => true;

        public override bool ShowFooter => true;

        // The column at the left edge would otherwise cover the details panel's typing pace graph.
        public override Container FooterButtonsBehindContent => footerButtonsBehindPanels;

        // Under the panels at the left. Two columns of them have their place whatever the panels show (see updateLayout).
        public override float? FooterButtonsTop => ToLocalSpace(FooterButtonRowsInTwoColumns > 0
            ? leftWing.ScreenSpaceDrawQuad.BottomLeft
            : (belowDetails ?? leftWingInteraction).ScreenSpaceDrawQuad.BottomLeft).Y;

        // The dropdown with the tags and the typing pace, while it is open, and what is below it.
        public override float? FooterButtonsCoveredTo => belowDetails != null || (detailsArea.DropdownOpen && detailsArea.State.Value == Visibility.Visible)
            ? ToLocalSpace((belowDetails ?? leftWingInteraction).ScreenSpaceDrawQuad.BottomLeft).Y
            : null;

        /// <summary>
        /// How many buttons are below each other where they stand in two columns (<see cref="ScreenFooterButton.Column"/>), 0 where they do not.
        /// </summary>
        protected virtual int FooterButtonRowsInTwoColumns => 0;

        private readonly Container footerButtonsBehindPanels = new Container
        {
            Name = "Footer buttons behind the panels",
            RelativeSizeAxes = Axes.Both,
        };

        private Sample? errorSample;

        [Resolved]
        private OsuGameBase? game { get; set; }

        [Resolved]
        private BeatmapSetOverlay? beatmapOverlay { get; set; }

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private DifficultyRecommender? difficultyRecommender { get; set; }

        [Resolved]
        private IDialogOverlay? dialogOverlay { get; set; }

        [Resolved]
        private IOverlayManager? overlayManager { get; set; }

        private InputManager inputManager = null!;

        private readonly RealmPopulatingOnlineLookupSource onlineLookupSource = new RealmPopulatingOnlineLookupSource();
        private readonly OnlineMapRefreshPolicy onlineRefreshPolicy = new OnlineMapRefreshPolicy();
        private IBindable<APIState> refreshApiState = null!;

        private Bindable<bool> configBackgroundBlur = null!;

        private IDisposable? modSelectOverlayRegistration;

        [BackgroundDependencyLoader]
        private void load(AudioManager audio, OsuConfigManager config)
        {
            errorSample = audio.Samples.Get(@"UI/generic-error");
            Ring = config.Get<bool>(OsuSetting.SongSelectRing);

            carousel = new BeatmapCarousel
            {
                Ring = Ring,
                RelativeSizeAxes = Axes.Both,
                HandScale = HandGeometry.DEFAULT_SCALE,
                RequestPresentBeatmap = b => SelectAndRun(b, OnStart),
                RequestSelection = queueBeatmapSelection,
                RequestRecommendedSelection = requestRecommendedSelection,
                NewItemsPresented = newItemsPresented,
            };

            modSelectOverlay = CreateModSelectOverlay();

            if (RingWedges)
            {
                leftWedges =
                [
                    CreateLowerLeftWedge(),
                    new HandWedgeMods
                    {
                        Mods = Mods,
                        Ruleset = Ruleset,
                        Overlay = modSelectOverlay,
                        RequestDeselectAllMods = deselectAllMods,
                        TooltipText = ModsTooltip,
                    },
                ];

                rightWedges =
                [
                    new HandWedgeRandom
                    {
                        NextRandom = nextRandom,
                        PreviousRandom = previousRandom,
                    },
                    CreateUpperRightWedge(),
                ];
            }

            AddRangeInternal(new Drawable[]
            {
                new ScrollAdjustsVolume(),
                onlineLookupSource,
                // Every sheared control on this screen is drawn with straight edges. The mod select overlay (loaded with the
                // screen's dependencies) straightens its own (see ShearedOverlayContainer.StraightEdges).
                mainContent = new StraightEdgesContainer
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Bottom = ScreenFooter.HEIGHT },
                    Child = new OsuContextMenuContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        ShowWholeMenu = true,
                        Child = new PopoverContainer
                        {
                            RelativeSizeAxes = Axes.Both,
                            Children = new Drawable[]
                            {
                                // The shading over the background. Behind the ring it goes down to the bottom edge of the screen as the
                                // hand does, so the strip behind the footer is no brighter than the rest.
                                new Container
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Padding = new MarginPadding { Bottom = Ring ? -ScreenFooter.HEIGHT : 0 },
                                    Children = new Drawable[]
                                    {
                                        new Box
                                        {
                                            RelativeSizeAxes = Axes.Both,
                                            Width = 0.6f,
                                            Colour = ColourInfo.GradientHorizontal(Color4.Black.Opacity(0.3f), Color4.Black.Opacity(0f)),
                                        },
                                        // Over the right half of the screen, as wide as the column that held the beatmap list.
                                        new Container
                                        {
                                            Anchor = Anchor.TopRight,
                                            Origin = Anchor.TopRight,
                                            RelativeSizeAxes = Axes.Both,
                                            Width = 0.5f,
                                            Child = rightGradientBackground = new Box
                                            {
                                                Anchor = Anchor.TopRight,
                                                Origin = Anchor.TopRight,
                                                Colour = ColourInfo.GradientHorizontal(Color4.Black.Opacity(0.0f), Color4.Black.Opacity(0.5f)),
                                                RelativeSizeAxes = Axes.Both,
                                            },
                                        },
                                    },
                                },
                                // Over the empty space between the panels, the mouse wheel still turns the hand.
                                new WheelForwarder(carousel)
                                {
                                    RelativeSizeAxes = Axes.Both,
                                },
                                middleArea = new Container
                                {
                                    Child = noResultsPlaceholder = new NoResultsPlaceholder
                                    {
                                        RequestClearFilterText = () => FilterControl.Search(string.Empty)
                                    },
                                },
                                // The hand of cards, down to the bottom edge of the screen, under the footer.
                                new Container
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Padding = new MarginPadding { Bottom = -ScreenFooter.HEIGHT },
                                    Child = carousel,
                                },
                                // In front of the darkening gradients and the hand, as the footer's column is when out.
                                footerButtonsBehindPanels,
                                // In front of the hand (see updateRingWedges).
                                wedgeLayer = new Container
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Padding = new MarginPadding { Bottom = -ScreenFooter.HEIGHT },
                                    Children = [..leftWedges, ..rightWedges],
                                },
                                // The panels are in front of the hand. They never reach down to its cards (see Update), but the band
                                // of the screen the hand takes input in reaches up beside them.
                                leftWing = new Container
                                {
                                    Name = "Left wing",
                                    Padding = new MarginPadding
                                    {
                                        // Under a header of another screen, the panel's top stays out of sight behind it.
                                        Top = TopPadding > 0 ? -CORNER_RADIUS_HIDE_OFFSET : PANEL_TOP_GAP,
                                        Left = -CORNER_RADIUS_HIDE_OFFSET,
                                    },
                                    Children = new Drawable[]
                                    {
                                        leftWingInteraction = new WingInteractionContainer(() => carousel.ScrollToSelection())
                                        {
                                            RelativeSizeAxes = Axes.X,
                                        },
                                        leftWingScroll = new OverflowScrollContainer
                                        {
                                            RelativeSizeAxes = Axes.X,
                                            Child = new FillFlowContainer
                                            {
                                                RelativeSizeAxes = Axes.X,
                                                AutoSizeAxes = Axes.Y,
                                                Direction = FillDirection.Vertical,
                                                Children = new Drawable[]
                                                {
                                                    titleWedge = new BeatmapTitleWedge
                                                    {
                                                        // Under a header of another screen this starts above the screen. With no height
                                                        // either while hidden, it would not be updated there, and never come in.
                                                        AlwaysPresent = true,
                                                        TopPadding = TopPadding > 0 ? TopPadding + CORNER_RADIUS_HIDE_OFFSET : 0,
                                                    },
                                                    detailsArea = new BeatmapDetailsArea(),
                                                },
                                            },
                                        },
                                    }
                                },
                                centreColumn = new Container
                                {
                                    Name = "Centre column",
                                    Anchor = Anchor.TopCentre,
                                    Origin = Anchor.TopCentre,
                                    Children = new Drawable[]
                                    {
                                        new WingInteractionContainer(() => carousel.ScrollToSelection())
                                        {
                                            RelativeSizeAxes = Axes.Both,
                                            Area = pos => rankingArea.ShowsSomethingAt(pos),
                                        },
                                        rankingArea = new BeatmapRankingArea
                                        {
                                            RelativeSizeAxes = Axes.Both,
                                        },
                                    }
                                },
                                rightCluster = new FillFlowContainer
                                {
                                    Name = "Right cluster",
                                    Anchor = Anchor.TopRight,
                                    Origin = Anchor.TopRight,
                                    X = -OsuGame.SCREEN_EDGE_MARGIN,
                                    AutoSizeAxes = Axes.Y,
                                    Direction = FillDirection.Vertical,
                                    Children = new Drawable[]
                                    {
                                        FilterControl = new FilterControl(),
                                    },
                                },
                            }
                        },
                    }
                },
                skinnableContent = new SkinnableContainer(new GlobalSkinnableContainerLookup(GlobalSkinnableContainers.SongSelect))
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    RelativeSizeAxes = Axes.Both,
                },
                modSpeedHotkeyHandler = new ModSpeedHotkeyHandler()
            });

            if ((belowDetails = CreateBelowDetails()) != null)
                leftWing.Add(belowDetails);

            skinnableContent.OnComponentsLoaded += _ =>
            {
                if (!skinnableContent.Components.OfType<SongSelectHand>().Any())
                    skinnableContent.Add(new SongSelectHand());
            };

            LoadComponent(modSelectOverlay);

            configBackgroundBlur = config.GetBindable<bool>(OsuSetting.SongSelectBackgroundBlur);
            configBackgroundBlur.BindValueChanged(_ =>
            {
                if (!this.IsCurrentScreen())
                    return;

                updateBackgroundDim();
            });
        }

        // Colour scheme for mod overlay is left as default (green) to match mods button.
        // Not sure about this, but we'll iterate based on feedback.
        protected virtual ModSelectOverlay CreateModSelectOverlay() => new UserModSelectOverlay
        {
            ShowPresets = true,
        };

        private void requestRecommendedSelection(IEnumerable<GroupedBeatmap> groupedBeatmaps)
        {
            var recommendedBeatmap = difficultyRecommender?.GetRecommendedBeatmap(groupedBeatmaps.Select(gb => gb.Beatmap)) ?? groupedBeatmaps.First().Beatmap;
            queueBeatmapSelection(groupedBeatmaps.First(bug => bug.Beatmap.Equals(recommendedBeatmap)));
        }

        /// <summary>
        /// Called when a selection is made to progress away from the song select screen.
        ///
        /// This is the default action which should be provided to <see cref="SelectAndRun"/>.
        /// </summary>
        protected abstract void OnStart();

        public override IReadOnlyList<ScreenFooterButton> CreateFooterButtons()
        {
            var buttons = new List<ScreenFooterButton>
            {
                (modsButton = new FooterButtonMods(modSelectOverlay)
                {
                    StraightEdges = true,
                    Hotkey = GlobalAction.ToggleModSelection,
                    Mods = Mods,
                    Ruleset = Ruleset,
                    RequestDeselectAllMods = deselectAllMods,
                    TooltipText = ModsTooltip,
                }),
                (randomButton = new FooterButtonRandom
                {
                    StraightEdges = true,
                    NextRandom = nextRandom,
                    PreviousRandom = previousRandom,
                }),
            };

            // Beside the ring all of them are wedges, and these two are only there for the footer to follow this screen (see updateRingWedges).
            if (!RingWedges)
            {
                buttons.Add(new FooterButtonOptions
                {
                    StraightEdges = true,
                    Hotkey = GlobalAction.ToggleBeatmapOptions,
                });
            }

            return buttons;
        }

        private void deselectAllMods()
        {
            if (modSelectOverlay.State.Value == Visibility.Visible)
                modSelectOverlay.DeselectAll();
            else
                Mods.Value = Array.Empty<Mod>();
        }

        private void nextRandom()
        {
            if (!carousel.NextRandom())
                errorSample?.Play();
        }

        private void previousRandom()
        {
            if (!carousel.PreviousRandom())
                errorSample?.Play();
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            refreshApiState = api.State.GetBoundCopy();
            refreshApiState.BindValueChanged(e =>
            {
                if (e.NewValue == APIState.Online && e.OldValue != APIState.Online)
                    Schedule(() =>
                    {
                        if (this.IsCurrentScreen() && debounceQueuedSelection == null)
                            fetchOnlineInfo(force: true);
                    });
            });

            modSelectOverlayRegistration = overlayManager?.RegisterBlockingOverlay(modSelectOverlay);

            inputManager = GetContainingInputManager()!;

            FilterControl.CriteriaChanged += criteriaChanged;
        }

        /// <summary>
        /// The share of the screen's width each wing takes, and the most it takes. At 16:9 (1366 wide) a wing is 460 wide,
        /// enough for the row of difficulty statistics in the song info to fit on one line.
        /// </summary>
        private const float wing_width_share = 460f / 1366;

        private const float max_wing_width = 600;

        /// <summary>
        /// The space between a wing and what lies between the wings.
        /// </summary>
        private const float wing_spacing = 10;

        /// <summary>
        /// The least height the details scroll in on their own.
        /// </summary>
        private const float min_details_height = 80;

        /// <summary>
        /// How far below the top of the hand the placeholder shown for a lack of results may reach.
        /// </summary>
        private const float no_results_reach = 100;

        private (Vector2, float) lastLayout;
        private float wingBottom;
        private float centreBottom;

        protected override void Update()
        {
            base.Update();

            updateLayout();

            if (this.IsCurrentScreen())
            {
                updateTopBarHeader();
                updateDebounce();
            }
        }

        private void updateTopBarHeader()
        {
            // The bar loads on its own, so it may not be there yet when this screen is.
            if (toolbar?.IsLoaded != true)
                return;

            if (topBarHeader == null)
            {
                topBarHeader = rankingArea.CreateHeader();
                topBarHeader.Anchor = Anchor.Centre;
                topBarHeader.Origin = Anchor.Centre;
                topBarHeader.RelativeSizeAxes = Axes.Y;
                toolbar.Add(topBarHeader);
            }

            // Right above the leaderboard and as wide. The bar is not drawn to the same scale as this screen.
            topBarHeader.Width = toolbar.ToLocalSpace(ToScreenSpace(new Vector2(centreColumn.DrawWidth, 0))).X - toolbar.ToLocalSpace(ToScreenSpace(Vector2.Zero)).X;

            // The bar's own buttons reach into that where the screen is narrow for its height, as a phone's is.
            topBarHeader.CoveredAtTheRight = Math.Max(0, (topBarHeader.Width - toolbar.DrawWidth) / 2 + toolbar.RightButtonsWidth);
            topBarHeader.CoveredAtTheLeft = (topBarHeader.Width - toolbar.DrawWidth) / 2 + toolbar.LeftButtonsWidth;

            // The bar stays when the leaderboard goes out of sight, but there is nothing for the controls to do then.
            topBarHeader.ControlsShown = rankingArea.State.Value == Visibility.Visible
                                         && modSelectOverlay.State.Value == Visibility.Hidden
                                         && (game as OsuGame)?.IsBlockingOverlayShown != true
                                         && revealBackgroundDelegate?.Completed != true;

            rankingArea.HeadingShown = toolbar.State.Value == Visibility.Hidden;
        }

        private void updateLayout()
        {
            // The hand stays as it is while the skin's components are still loading.
            if (skinnableContent.ComponentsLoaded)
                carousel.HandScale = skinnableContent.Components.OfType<SongSelectHand>().FirstOrDefault()?.HandSize.Value ?? HandGeometry.DEFAULT_SCALE;

            float handScale = carousel.HandScale;

            // The hand fills the space the panels are in (see load) at any scale, so its size places them against it.
            var screenSize = carousel.DrawSize * handScale;
            float wingWidth = Math.Min(screenSize.X * wing_width_share, max_wing_width);

            // Each wing is a plain rectangle, as low as it may reach above the hand at its inner edge.
            if ((screenSize, handScale) != lastLayout)
            {
                wingBottom = HandGeometry.PanelBottomAt(screenSize.X / 2 - wingWidth, screenSize, handScale);

                // Nor over the wedges below it.
                if (RingWedges)
                    wingBottom = Math.Min(wingBottom, screenSize.Y - leftWedges.Select((w, i) => i * wedge_step + w.ReachUp).Max() - HandWedge.SPACING);

                wingBottom = Math.Max(0, wingBottom);
                centreBottom = HandGeometry.PanelBottomAt(0, screenSize, handScale);
                lastLayout = (screenSize, handScale);
            }

            float bottom = wingBottom;

            // Nor over two columns of buttons, which stand between it and the hand. Where that is next to nothing of the details, the
            // buttons are over the hand instead.
            if (FooterButtonRowsInTwoColumns > 0)
            {
                float buttonsTop = HandGeometry.RowTop(screenSize, handScale) - HandGeometry.HEIGHT_VARIATION * handScale
                                   - ScreenFooterButtonRow.SPACING - ScreenFooterButtonRow.LengthOfTwoColumns(FooterButtonRowsInTwoColumns);

                bottom = Math.Min(bottom, Math.Max(buttonsTop - ScreenFooterButtonRow.SPACING, titleWedge.LayoutSize.Y + leftWing.Padding.Top + min_details_height));
            }

            leftWing.Size = new Vector2(wingWidth, bottom);

            float wingRoom = leftWing.ChildSize.Y - (belowDetails?.LayoutSize.Y ?? 0);

            // The details scroll in what the song's info leaves of the wing. Where that is next to nothing, as on a phone, they have
            // their whole height and the wing scrolls as one.
            float roomForDetails = wingRoom - titleWedge.LayoutSize.Y;
            detailsArea.ScrollsWithWing = roomForDetails < Math.Min(min_details_height, detailsArea.ContentHeight);
            detailsArea.Height = detailsArea.ScrollsWithWing ? detailsArea.ContentHeight : Math.Min(roomForDetails, detailsArea.ContentHeight);
            leftWingScroll.Height = Math.Max(wingRoom, titleWedge.LayoutSize.Y);

            // Only as far as the panels are seen, so the mouse does the same in the empty space under them as elsewhere.
            leftWingInteraction.Height = Math.Min(titleWedge.LayoutSize.Y + detailsArea.Height, leftWingScroll.Height);

            if (belowDetails != null)
                belowDetails.Y = leftWingInteraction.Height;

            float gapWidth = Math.Max(0, screenSize.X - wingWidth * 2);

            // The centre column ends above the highest point of the hand (above the group label while that stands on it).
            float columnBottom = carousel.GroupLabelAboveRow ? HandGeometry.PanelBottomAboveGroupLabel(screenSize, handScale) : centreBottom;

            // Over the ring, the leaderboard ends (and fades out) level with the bottom of the song's details beside it.
            if (Ring)
                columnBottom = Math.Min(columnBottom, leftWing.Padding.Top + leftWingInteraction.Height);

            centreColumn.Size = new Vector2(Math.Max(0, gapWidth - wing_spacing * 2), Math.Max(0, columnBottom));

            rightCluster.Width = Math.Max(0, wingWidth - OsuGame.SCREEN_EDGE_MARGIN);

            // A lack of results leaves the hand empty, so the placeholder may reach down into its space under the buttons.
            float placeholderTop = rightCluster.LayoutSize.Y;

            middleArea.X = screenSize.X - wingWidth;
            middleArea.Y = placeholderTop;
            middleArea.Size = new Vector2(rightCluster.Width, Math.Max(0, HandGeometry.RowTop(screenSize, handScale) + no_results_reach - placeholderTop));

            updateRingWedges(screenSize);
        }

        /// <summary>
        /// From one wedge to the one above it.
        /// </summary>
        private const float wedge_step = HandWedge.HEIGHT + HandWedge.SPACING;

        private void updateRingWedges(Vector2 screenSize)
        {
            if (!RingWedges)
                return;

            bool shown = modsButton != null && randomButton != null && this.IsCurrentScreen();

            // While a wedge's overlay is open (mod select), that wedge stays where it is and is what closes it, and the others make way. It
            // is in front of the overlay meanwhile, on the footer, which is: the footer's own button would be at another place, halfway up
            // the side of the screen.
            HandWedge? opened = null;

            foreach (var wedge in leftWedges.Concat(rightWedges))
            {
                if (wedge.Overlay?.State.Value == Visibility.Visible)
                    opened ??= wedge;
            }

            if (modsButton != null)
                modsButton.Alpha = 0;

            if (randomButton != null)
                randomButton.Alpha = 0;

            // At the sides of the screen, with the ring filling the space between them (see HandGeometry.RingShapeFor).
            placeColumn(leftWedges, HandGeometry.RING_WEDGE_MARGIN);
            placeColumn(rightWedges, screenSize.X - HandGeometry.RING_WEDGE_MARGIN - HandWedge.WIDTH);

            void placeColumn(HandWedge[] column, float x)
            {
                for (int i = 0; i < column.Length; i++)
                {
                    var wedge = column[i];

                    wedge.Shown = shown && (opened == null || wedge == opened);
                    moveWedgeTo(shown && wedge == opened ? Footer?.InFront : null, wedge);

                    var position = new Vector2(x, screenSize.Y - HandWedge.HEIGHT - i * wedge_step);

                    // Where it would be here, wherever it is.
                    if (wedge.Parent is Drawable parent && parent != wedgeLayer)
                        position = parent.ToLocalSpace(wedgeLayer.ToScreenSpace(position));

                    wedge.Position = position;
                    wedge.FromEdge = HandGeometry.RING_WEDGE_MARGIN;
                    wedge.OnBottom = i == 0;
                }
            }
        }

        /// <summary>
        /// Puts a wedge in <paramref name="layer"/>, or back with the others if null.
        /// </summary>
        private void moveWedgeTo(Container? layer, HandWedge wedge)
        {
            layer ??= wedgeLayer;

            if (wedge.Parent == layer)
                return;

            (wedge.Parent as Container)?.Remove(wedge, false);
            layer.Add(wedge);
        }

        #region Selection debounce

        private BeatmapInfo? debounceQueuedSelection;
        private double debounceElapsedTime;

        private void debounceQueueSelection(BeatmapInfo beatmap)
        {
            debounceQueuedSelection = beatmap;
            debounceElapsedTime = 0;
        }

        private void updateDebounce()
        {
            if (debounceQueuedSelection == null) return;

            double elapsed = Clock.ElapsedFrameTime;

            // When a key is being held, assume the user is traversing the carousel using key repeat.
            // We want to change panels less often in this state (basically making debounce longer than initial key repeat, at least).
            double debounceInterval = inputManager.CurrentState.Keyboard.Keys.HasAnyButtonPressed ? SELECTION_DEBOUNCE * 2 : SELECTION_DEBOUNCE;

            // avoid debounce running early if there's a single long frame.
            if (!DebugUtils.IsNUnitRunning && Clock.FramesPerSecond > 0)
                elapsed = Math.Min(1000 / Clock.FramesPerSecond, elapsed);

            debounceElapsedTime += elapsed;

            if (debounceElapsedTime >= debounceInterval)
                performDebounceSelection();
        }

        private void performDebounceSelection()
        {
            if (debounceQueuedSelection == null) return;

            try
            {
                if (Beatmap.Value.BeatmapInfo.Equals(debounceQueuedSelection))
                    return;

                var workingBeatmap = beatmaps.GetWorkingBeatmap(debounceQueuedSelection);
                if (!checkBeatmapValidForSelection(workingBeatmap.BeatmapInfo))
                    return;

                Beatmap.Value = workingBeatmap;
            }
            finally
            {
                cancelDebounceSelection();
            }
        }

        private void cancelDebounceSelection()
        {
            debounceQueuedSelection = null;
            debounceElapsedTime = 0;
        }

        #endregion

        #region Audio

        [Resolved]
        private MusicController music { get; set; } = null!;

        private readonly WeakReference<ITrack?> lastTrack = new WeakReference<ITrack?>(null);

        /// <summary>
        /// Ensures some music is playing for the current track.
        /// Will resume playback from a manual user pause if the track has changed.
        /// </summary>
        private void ensurePlayingSelected()
        {
            if (!ControlGlobalMusic)
                return;

            ITrack track = music.CurrentTrack;

            bool isNewTrack = !lastTrack.TryGetTarget(out var last) || last != track;

            if (!track.IsRunning && (music.UserPauseRequested != true || isNewTrack))
            {
                Logger.Log($"Song select decided to {nameof(ensurePlayingSelected)}");

                // Only restart playback if a new track.
                // This is important so that when exiting gameplay, the track is not restarted back to the preview point.
                music.Play(isNewTrack);
            }

            lastTrack.SetTarget(track);
        }

        private bool isHandlingLooping;

        private void beginLooping()
        {
            Debug.Assert(!isHandlingLooping);

            isHandlingLooping = true;

            ensureTrackLooping(Beatmap.Value, TrackChangeDirection.None);

            music.TrackChanged += ensureTrackLooping;
        }

        private void endLooping()
        {
            // may be called multiple times during screen exit process.
            if (!isHandlingLooping)
                return;

            music.CurrentTrack.Looping = isHandlingLooping = false;

            music.TrackChanged -= ensureTrackLooping;
        }

        private void ensureTrackLooping(IWorkingBeatmap beatmap, TrackChangeDirection changeDirection)
            => beatmap.PrepareTrackForPreview(true);

        #endregion

        #region Selection handling

        /// <summary>
        /// Finalises selection on the given <see cref="BeatmapInfo"/> and runs the provided action if possible.
        /// </summary>
        /// <param name="beatmap">The beatmap which should be selected. If not provided, the current globally selected beatmap will be used.</param>
        /// <param name="startAction">The action to perform if conditions are met to be able to proceed. May not be invoked if in an invalid state.</param>
        protected void SelectAndRun(BeatmapInfo beatmap, Action startAction)
        {
            if (!this.IsCurrentScreen())
                return;

            if (!checkBeatmapValidForSelection(beatmap))
                return;

            // To ensure sanity, cancel any pending selection as we are about to force a selection.
            // Carousel selection will update to the forced selection via a call of `ensureGlobalBeatmapValid` below, or when song select becomes current again.
            cancelDebounceSelection();

            // Forced refetch is important here to guarantee correct invalidation across all difficulties (editor specific).
            Beatmap.Value = beatmaps.GetWorkingBeatmap(beatmap, true);

            if (Beatmap.IsDefault)
                return;

            startAction();
        }

        /// <summary>
        /// Prepares the proposed beatmap for global selection based on a carousel user-performed action.
        /// </summary>
        /// <remarks>
        /// Calling this method will:
        /// - Immediately update the selection the carousel.
        /// - After <see cref="SELECTION_DEBOUNCE"/>, update the global beatmap. This in turn causes song select visuals (title, details, leaderboard) to update.
        ///   This debounce is intended to avoid high overheads from churning lookups while a user is changing selection via rapid keyboard operations.
        /// </remarks>
        /// <param name="groupedBeatmap">The beatmap to be selected.</param>
        private void queueBeatmapSelection(GroupedBeatmap groupedBeatmap)
        {
            if (!this.IsCurrentScreen())
                return;

            carousel.CurrentGroupedBeatmap = groupedBeatmap;

            // Debounce consideration is to avoid beatmap churn on key repeat selection.
            debounceQueueSelection(groupedBeatmap.Beatmap);
        }

        private bool ensureGlobalBeatmapValid()
        {
            if (!this.IsCurrentScreen())
                return false;

            performDebounceSelection();

            // While filtering, let's not ever attempt to change selection.
            // This will be resolved after the filter completes, see `newItemsPresented`.
            if (IsFiltering)
            {
                // The carousel still has to follow a song changed meanwhile: the filter opens the group of whichever it has.
                if (checkBeatmapValidForSelection(Beatmap.Value.BeatmapInfo))
                    carousel.CurrentBeatmap = Beatmap.Value.BeatmapInfo;

                return false;
            }

            // Refetch to be confident that the current selection is still valid. It may have been deleted or hidden.
            var currentBeatmap = beatmaps.GetWorkingBeatmap(Beatmap.Value.BeatmapInfo, true);
            bool validSelection = checkBeatmapValidForSelection(currentBeatmap.BeatmapInfo);

            if (validSelection)
            {
                // A cached editor/upload snapshot may still have the same local ID while its
                // metadata or online status is stale. This also covers a renamed sibling
                // difficulty: selecting it must use the current row without another web check.
                if (!OnlineBeatmapDisplayMetadata.HasSameDisplayState(Beatmap.Value.BeatmapInfo, currentBeatmap.BeatmapInfo))
                    Beatmap.Value = currentBeatmap;
                carousel.CurrentBeatmap = currentBeatmap.BeatmapInfo;
                return true;
            }

            // If there was no beatmap selected, pick a random one.
            if (Beatmap.IsDefault)
            {
                validSelection = carousel.NextRandom();
                performDebounceSelection();
                return validSelection;
            }

            // If a previous non-default selection became non-valid, it was likely hidden or deleted.
            if (!validSelection)
            {
                // In the case a difficulty was hidden or removed, prefer selecting another difficulty from the same set.
                var activeSet = currentBeatmap.BeatmapSetInfo;

                var validBeatmaps = activeSet.Beatmaps.Where(checkBeatmapValidForSelection).ToArray();

                if (validBeatmaps.Any())
                {
                    var beatmap = difficultyRecommender?.GetRecommendedBeatmap(validBeatmaps) ?? validBeatmaps.First();
                    carousel.CurrentBeatmap = beatmap;
                    debounceQueueSelection(beatmap);
                    return true;
                }
            }

            // If all else fails, use the default beatmap.
            Beatmap.SetDefault();
            performDebounceSelection();

            return validSelection;
        }

        private bool checkBeatmapValidForSelection(BeatmapInfo beatmap)
        {
            if (!beatmap.AllowGameplayWithRuleset(Ruleset.Value))
                return false;

            if (beatmap.Hidden)
                return false;

            if (beatmap.BeatmapSet == null)
                return false;

            if (beatmap.BeatmapSet.Protected || beatmap.BeatmapSet.DeletePending)
                return false;

            return true;
        }

        #endregion

        #region Transitions

        public override void OnEntering(ScreenTransitionEvent e)
        {
            base.OnEntering(e);

            this.FadeIn();
            onArrivingAtScreen();
        }

        public override void OnResuming(ScreenTransitionEvent e)
        {
            base.OnResuming(e);

            this.FadeIn(fade_duration, Easing.OutQuint);
            onArrivingAtScreen();

            ensureGlobalBeatmapValid();

            rankingArea.Refresh();

            if (ControlGlobalMusic)
            {
                // restart playback on returning to song select, regardless.
                // not sure this should be a permanent thing (we may want to leave a user pause paused even on returning)
                music.ResetTrackAdjustments();
                music.Play(requestedByUser: true);
            }
        }

        public override void OnSuspending(ScreenTransitionEvent e)
        {
            carousel.VisuallyFocusSelected = true;

            this.FadeOut(fade_duration, Easing.OutQuint);
            onLeavingScreen();

            base.OnSuspending(e);
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            // A map selected just before leaving is still switched to.
            performDebounceSelection();

            this.FadeOut(fade_duration, Easing.OutQuint);
            onLeavingScreen();

            return base.OnExiting(e);
        }

        private void onArrivingAtScreen()
        {
            modSelectOverlay.Beatmap.BindTo(Beatmap);
            modSelectOverlay.Ruleset.BindTo(Ruleset);
            // required due to https://github.com/ppy/osu-framework/issues/3218
            modSelectOverlay.SelectedMods.Disabled = false;
            modSelectOverlay.SelectedMods.BindTo(Mods);

            carousel.VisuallyFocusSelected = false;

            if (ControlGlobalMusic)
            {
                // Avoid abruptly starting playback at preview point.
                // Importantly, this should be done before looping is setup to ensure we get the correct imminent `IsPlaying` state.
                if (!music.IsPlaying)
                {
                    music.DuckMomentarily(0, new DuckParameters
                    {
                        DuckDuration = 0,
                        DuckVolumeTo = 0,
                        RestoreDuration = 800,
                        RestoreEasing = Easing.OutQuint
                    });
                }

                beginLooping();
            }

            onlineRefreshPolicy.ResetSelection();
            Beatmap.BindValueChanged(updateVariousState, true);
        }

        private void updateVariousState(ValueChangedEvent<WorkingBeatmap> e)
        {
            if (!this.IsCurrentScreen())
                return;

            ensureGlobalBeatmapValid();

            ensurePlayingSelected();
            updateBackgroundDim();
            updateWedgeVisibility();
            fetchOnlineInfo();
        }

        private void onLeavingScreen()
        {
            topBarHeader?.FadeOut(fade_duration, Easing.OutQuint).Expire();
            topBarHeader = null;

            onlineLookupCancellation?.Cancel();
            onlineLookupSource.InvalidateCache();
            restoreBackground();

            Beatmap.ValueChanged -= updateVariousState;

            modSelectOverlay.SelectedMods.UnbindFrom(Mods);
            modSelectOverlay.Ruleset.UnbindFrom(Ruleset);
            modSelectOverlay.Beatmap.UnbindFrom(Beatmap);
            modSelectOverlay.Hide();

            // Not left on the footer for the screens to come.
            foreach (var wedge in leftWedges.Concat(rightWedges))
                moveWedgeTo(null, wedge);

            updateWedgeVisibility();

            endLooping();
        }

        private void updateWedgeVisibility()
        {
            // Ensure we don't show an invalid selection before the carousel has finished initially filtering.
            // This avoids a flicker of a placeholder or invalid beatmap before a proper selection.
            //
            // After the carousel finishes filtering, it will attempt a selection then call this method again.
            if (!CarouselItemsPresented && !checkBeatmapValidForSelection(Beatmap.Value.BeatmapInfo))
                return;

            if (carousel.VisuallyFocusSelected)
            {
                titleWedge.Hide();
                detailsArea.Hide();
                rankingArea.Hide();
                FilterControl.Hide();
            }
            else
            {
                titleWedge.Show();
                detailsArea.Show();
                rankingArea.Show();
                FilterControl.Show();
            }
        }

        private void updateBackgroundDim() => ApplyToBackground(backgroundModeBeatmap =>
        {
            backgroundModeBeatmap.Beatmap = Beatmap.Value;
            backgroundModeBeatmap.IgnoreUserSettings.Value = true;

            backgroundModeBeatmap.DimWhenUserSettingsIgnored.Value = 0.1f;

            // Required to undo results screen dimming the background.
            // Probably needs more thought because this needs to be in every `ApplyToBackground` currently to restore sane defaults.
            backgroundModeBeatmap.FadeColour(Color4.White, 250);

            bool backgroundRevealActive = revealBackgroundDelegate?.State == ScheduledDelegate.RunState.Running || revealBackgroundDelegate?.State == ScheduledDelegate.RunState.Complete;
            backgroundModeBeatmap.BlurAmount.Value = configBackgroundBlur.Value && !backgroundRevealActive ? 20 : 0f;
        });

        #endregion

        #region Filtering

        /// <summary>
        /// Whether the carousel has finished initial presentation of beatmap panels.
        /// </summary>
        public bool CarouselItemsPresented { get; private set; }

        /// <summary>
        /// Whether the carousel is or will be undergoing a filter operation.
        /// </summary>
        public bool IsFiltering => carousel.IsFiltering || filterDebounce?.State == ScheduledDelegate.RunState.Waiting;

        private const double filter_delay = 250;

        private ScheduledDelegate? filterDebounce;

        private void criteriaChanged(FilterCriteria criteria)
        {
            filterDebounce?.Cancel();

            // The first filter needs to be applied immediately as this triggers the initial carousel load.
            bool isFirstFilter = filterDebounce == null;

            // Criteria change may have included a ruleset change which made the current selection invalid.
            bool isSelectionValid = checkBeatmapValidForSelection(Beatmap.Value.BeatmapInfo);

            filterDebounce = Scheduler.AddDelayed(() => carousel.Filter(criteria, !isSelectionValid), isFirstFilter || !isSelectionValid ? 0 : filter_delay);
        }

        private void newItemsPresented(IEnumerable<CarouselItem> carouselItems)
        {
            if (carousel.Criteria == null)
                return;

            CarouselItemsPresented = true;

            updateNoResultsPlaceholder();

            FilterControl.StatusText = SongSelectStrings.MatchesCount(carousel.MatchedBeatmapsCount);

            // If there's already a selection update in progress, let's not interrupt it.
            // Interrupting could cause the debounce interval to be reduced.
            //
            // `ensureGlobalBeatmapValid` is run post-selection which will resolve any pending incompatibilities (see `Beatmap` bindable callback).
            if (debounceQueuedSelection == null)
                ensureGlobalBeatmapValid();

            updateWedgeVisibility();
        }

        private void updateNoResultsPlaceholder()
        {
            int count = carousel.MatchedBeatmapsCount;

            if (count == 0)
            {
                if (noResultsPlaceholder.State.Value == Visibility.Hidden)
                {
                    // Duck audio temporarily when the no results placeholder becomes visible.
                    //
                    // Temporary ducking makes it easier to avoid scenarios where the ducking interacts badly
                    // with other global UI components (like overlays).
                    music.DuckMomentarily(400, new DuckParameters
                    {
                        DuckVolumeTo = 1,
                        DuckCutoffTo = 500,
                        DuckDuration = 250,
                        RestoreDuration = 2000,
                    });
                }

                noResultsPlaceholder.Show();
                noResultsPlaceholder.Filter = carousel.Criteria!;

                rightGradientBackground.ResizeWidthTo(3, 1000, Easing.OutPow10);
            }
            else
            {
                noResultsPlaceholder.Hide();

                rightGradientBackground.ResizeWidthTo(1, 400, Easing.OutPow10);
            }
        }

        #endregion

        /// <summary>
        /// Turns the hand by mouse wheel events over an area the hand does not cover.
        /// </summary>
        private partial class WheelForwarder : Drawable
        {
            private readonly BeatmapCarousel carousel;

            public WheelForwarder(BeatmapCarousel carousel)
            {
                this.carousel = carousel;
            }

            // Scrolls combined with keyboard modifiers usually mean something else, like adjusting volume.
            protected override bool OnScroll(ScrollEvent e)
                => !e.ControlPressed && !e.AltPressed && !e.ShiftPressed && !e.SuperPressed && carousel.ScrollFromElsewhere(e);
        }

        #region Background reveal

        private ScheduledDelegate? revealBackgroundDelegate;

        public CursorContainer? Cursor => null;
        bool IProvideCursor.ProvidingUserCursor => revealBackgroundDelegate?.Completed == true;

        protected override bool OnHover(HoverEvent e) => true;

        protected override bool OnMouseDown(MouseDownEvent e)
        {
            var containingInputManager = GetContainingInputManager();

            // I don't know why this works, but it does.
            // If the carousel panels are hovered, hovered no longer contains the screen.
            // Maybe there's a better way of doing this, but I couldn't immediately find a good setup.
            bool mouseDownPriority = containingInputManager!.HoveredDrawables.Contains(this);

            // Touch input synthesises right clicks, which allow absolute scroll of the carousel.
            // For simplicity, disable this functionality on mobile.
            bool isTouchInput = e.CurrentState.Mouse.LastSource is ISourcedFromTouch;

            if (!carousel.AbsoluteScrolling && !isTouchInput && mouseDownPriority && revealBackgroundDelegate == null)
            {
                revealBackgroundDelegate = Scheduler.AddDelayed(() =>
                {
                    if (containingInputManager.DraggedDrawable != null)
                    {
                        revealBackgroundDelegate = null;
                        return;
                    }

                    mainContent.ResizeWidthTo(1.2f, 600, Easing.OutQuint);
                    mainContent.ScaleTo(1.2f, 600, Easing.OutQuint);
                    mainContent.FadeOut(200, Easing.OutQuint);

                    skinnableContent.ResizeWidthTo(1.2f, 600, Easing.OutQuint);
                    skinnableContent.ScaleTo(1.2f, 600, Easing.OutQuint);
                    skinnableContent.FadeOut(200, Easing.OutQuint);

                    updateBackgroundDim();

                    Footer?.Hide();
                }, 200);
            }

            return base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseUpEvent e)
        {
            restoreBackground();
            base.OnMouseUp(e);
        }

        private void restoreBackground()
        {
            if (revealBackgroundDelegate == null)
                return;

            if (revealBackgroundDelegate.State == ScheduledDelegate.RunState.Complete)
            {
                mainContent.ResizeWidthTo(1f, 500, Easing.OutQuint);
                mainContent.ScaleTo(1, 500, Easing.OutQuint);
                mainContent.FadeIn(500, Easing.OutQuint);

                skinnableContent.ResizeWidthTo(1f, 500, Easing.OutQuint);
                skinnableContent.ScaleTo(1, 500, Easing.OutQuint);
                skinnableContent.FadeIn(500, Easing.OutQuint);

                Footer?.Show();
            }

            revealBackgroundDelegate.Cancel();
            revealBackgroundDelegate = null;

            updateBackgroundDim();
        }

        #endregion

        #region Input

        public virtual bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            if (!this.IsCurrentScreen()) return false;

            if (game == null)
                return false;

            var flattenedMods = ModUtils.FlattenMods(game.AvailableMods.Value.SelectMany(kv => kv.Value));

            switch (e.Action)
            {
                case GlobalAction.Select:
                    // in most circumstances this is handled already by the carousel itself, but there are cases where it will not be.
                    // one of which is filtering out all visible beatmaps and attempting to start gameplay.
                    // in that case, users still expect a `Select` press to advance to gameplay anyway, using the ambient selected beatmap if there is one.
                    ensureGlobalBeatmapValid();
                    SelectAndRun(Beatmap.Value.BeatmapInfo, OnStart);
                    return true;

                case GlobalAction.IncreaseModSpeed:
                    return modSpeedHotkeyHandler.ChangeSpeed(0.05, flattenedMods);

                case GlobalAction.DecreaseModSpeed:
                    return modSpeedHotkeyHandler.ChangeSpeed(-0.05, flattenedMods);
            }

            return false;
        }

        public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
        {
        }

        protected override bool OnKeyDown(KeyDownEvent e)
        {
            if (e.Repeat) return false;

            switch (e.Key)
            {
                case Key.Delete:
                    if (e.ShiftPressed)
                    {
                        if (!Beatmap.IsDefault)
                            Delete(Beatmap.Value.BeatmapSetInfo);
                        return true;
                    }

                    break;
            }

            return base.OnKeyDown(e);
        }

        #endregion

        #region Online lookups

        public enum BeatmapSetLookupStatus
        {
            InProgress,
            Completed,
        }

        public class BeatmapSetLookupResult
        {
            public BeatmapSetLookupStatus Status { get; }
            public APIBeatmapSet? Result { get; }

            private BeatmapSetLookupResult(BeatmapSetLookupStatus status, APIBeatmapSet? result)
            {
                Status = status;
                Result = result;
            }

            public static BeatmapSetLookupResult InProgress() => new BeatmapSetLookupResult(BeatmapSetLookupStatus.InProgress, null);
            public static BeatmapSetLookupResult Completed(APIBeatmapSet? beatmapSet) => new BeatmapSetLookupResult(BeatmapSetLookupStatus.Completed, beatmapSet);
        }

        /// <summary>
        /// Result of the latest online beatmap set lookup.
        /// Note that this being <see langword="null"/> or <see cref="BeatmapSetLookupResult.InProgress"/> is different from
        /// being a <see cref="BeatmapSetLookupResult.Completed"/> with a <see cref="BeatmapSetLookupResult.Result"/> of null.
        /// The former indicates a lookup never occurring or being in progress, while the latter indicates a completed lookup with no result.
        /// </summary>
        [Cached(typeof(IBindable<BeatmapSetLookupResult?>))]
        private readonly Bindable<BeatmapSetLookupResult?> lastLookupResult = new Bindable<BeatmapSetLookupResult?>();

        private CancellationTokenSource? onlineLookupCancellation;
        private Task<APIBeatmapSet?>? currentOnlineLookup;
        private int requestedOnlineSet = -1;

        private void fetchOnlineInfo(bool force = false)
        {
            var beatmapSetInfo = Beatmap.Value.BeatmapSetInfo;

            int setId = beatmapSetInfo.OnlineID;
            if (requestedOnlineSet != setId || setId <= 0)
            {
                onlineLookupCancellation?.Cancel();
                lastLookupResult.Value = BeatmapSetLookupResult.Completed(null);
            }

            if (setId <= 0)
            {
                onlineRefreshPolicy.ResetSelection();
                return;
            }

            if (api.State.Value is APIState.Connecting or APIState.Failing)
                return;

            // A return/reconnect during an outstanding check shares that check.
            if (requestedOnlineSet == setId && currentOnlineLookup?.IsCompleted == false && onlineLookupCancellation?.IsCancellationRequested == false)
                return;

            if (!onlineRefreshPolicy.ShouldRefresh(setId, force, Time.Current / 1000))
                return;

            onlineLookupCancellation?.Cancel();
            onlineLookupCancellation?.Dispose();
            onlineLookupCancellation = null;

            lastLookupResult.Value = BeatmapSetLookupResult.InProgress();
            onlineLookupCancellation = new CancellationTokenSource();
            var cancellation = onlineLookupCancellation;
            requestedOnlineSet = setId;
            currentOnlineLookup = onlineLookupSource.GetBeatmapSetAsync(setId, cancellation.Token);
            currentOnlineLookup.ContinueWith(t =>
            {
                // Observe even obsolete failures, but never let an old selection replace current UI.
                var exception = t.Exception;
                Schedule(() =>
                {
                    if (cancellation.IsCancellationRequested || onlineLookupCancellation != cancellation)
                        return;
                    if (t.IsCompletedSuccessfully)
                    {
                        onlineRefreshPolicy.RecordSuccess(setId);
                        var result = t.GetResultSafely();
                        // The editor/submission flow may leave a stale detached snapshot here.
                        // Rebuild from the persisted row, whose local-edit status and hashes were
                        // checked by the lookup source. Reapplying the API to the old snapshot can
                        // reject a valid correction, or overwrite a real local edit's display.
                        if (result != null)
                        {
                            var current = Beatmap.Value;
                            var persisted = beatmaps.QueryBeatmap(b => b.ID == current.BeatmapInfo.ID);
                            if (persisted?.BeatmapSet?.OnlineID == result.OnlineID
                                && !OnlineBeatmapDisplayMetadata.HasSameDisplayState(current.BeatmapInfo, persisted))
                                Beatmap.Value = beatmaps.GetWorkingBeatmap(persisted, true);
                        }
                        lastLookupResult.Value = BeatmapSetLookupResult.Completed(result);
                    }
                    else if (exception != null)
                    {
                        onlineRefreshPolicy.RecordFailure(setId, Time.Current / 1000);
                        Logger.Log($"Error when fetching online beatmap set: {exception}", LoggingTarget.Network);
                        lastLookupResult.Value = BeatmapSetLookupResult.Completed(null);
                    }
                    else if (t.IsCanceled && this.IsCurrentScreen() && api.State.Value == APIState.Online)
                    {
                        // The lookup source discards a response belonging to a previous login.
                        fetchOnlineInfo(force: true);
                    }
                });
            });
        }

        #endregion

        #region Implementation of ISongSelect

        void ISongSelect.AddToSearch(string query) => FilterControl.AddToSearch(query);

        bool ISongSelect.CanPresentScore => true;

        void ISongSelect.PresentScore(ScoreInfo score, ScorePresentType presentType)
        {
            switch (presentType)
            {
                case ScorePresentType.Results:
                    Debug.Assert(Beatmap.Value.BeatmapInfo.Equals(score.BeatmapInfo));
                    Debug.Assert(Ruleset.Value.Equals(score.Ruleset));

                    this.Push(new SoloResultsScreen(score));
                    break;

                case ScorePresentType.Gameplay:
                    (game as OsuGame)?.PresentScore(score, presentType);
                    break;
            }
        }

        #endregion

        #region IHandlePresentBeatmap

        void IHandlePresentBeatmap.PresentBeatmap(WorkingBeatmap workingBeatmap, RulesetInfo ruleset)
        {
            cancelDebounceSelection();

            var beatmapInfo = workingBeatmap.BeatmapInfo;

            // A beatmap only plays in its own ruleset (no conversion, see AllowGameplayWithRuleset).
            bool requiresRulesetSwitch = !beatmapInfo.Ruleset.Equals(Ruleset.Value);

            if (requiresRulesetSwitch)
            {
                Ruleset.Value = beatmapInfo.Ruleset;
                Beatmap.Value = workingBeatmap;

                Logger.Log($"Completing {nameof(IHandlePresentBeatmap.PresentBeatmap)} with beatmap {workingBeatmap} ruleset {beatmapInfo.Ruleset}");
            }
            else
            {
                Beatmap.Value = workingBeatmap;

                Logger.Log($"Completing {nameof(IHandlePresentBeatmap.PresentBeatmap)} with beatmap {workingBeatmap} (maintaining ruleset)");
            }
        }

        #endregion

        #region Beatmap management

        [Resolved]
        private ManageCollectionsDialog? manageCollectionsDialog { get; set; }

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        public virtual IEnumerable<OsuMenuItem> GetForwardActions(BeatmapInfo beatmap)
        {
            yield return new OsuMenuItem(GlobalActionKeyBindingStrings.Select, MenuItemType.Highlighted, () => SelectAndRun(beatmap, OnStart))
            {
                Icon = FontAwesome.Solid.Check
            };

            yield return new OsuMenuItemSpacer();

            if (beatmap.OnlineID > 0)
            {
                yield return new OsuMenuItem(CommonStrings.Details, MenuItemType.Standard, () => beatmapOverlay?.FetchAndShowBeatmap(beatmap.OnlineID));

                if (beatmap.GetOnlineURL(api, Ruleset.Value) is string url)
                    yield return new OsuMenuItem(CommonStrings.CopyLink, MenuItemType.Standard, () => (game as OsuGame)?.CopyToClipboard(url));
            }

            yield return new OsuMenuItemSpacer();

            foreach (var i in CreateCollectionMenuActions(beatmap))
                yield return i;
        }

        protected IEnumerable<OsuMenuItem> CreateCollectionMenuActions(BeatmapInfo beatmap)
        {
            var collectionItems = realm.Realm.All<BeatmapCollection>()
                                       .OrderBy(c => c.Name)
                                       .AsEnumerable()
                                       .Select(c => new CollectionToggleMenuItem(c.ToLive(realm), beatmap)).Cast<OsuMenuItem>().ToList();

            collectionItems.Add(new OsuMenuItem(CommonStrings.Manage, MenuItemType.Standard, () => manageCollectionsDialog?.Show()));

            yield return new OsuMenuItem(CommonStrings.Collections) { Items = collectionItems };
        }

        public void ManageCollections() => manageCollectionsDialog?.Show();

        public void Delete(BeatmapSetInfo beatmapSet) => dialogOverlay?.Push(new BeatmapDeleteDialog(beatmapSet));

        public void RestoreAllHidden(BeatmapSetInfo beatmapSet) => beatmaps.Restore(beatmapSet);

        #endregion

        protected override void Dispose(bool isDisposing)
        {
            // Runs twice when the whole game closes with this screen still open: once from the screen stack, once as its child.
            onlineLookupCancellation?.Cancel();
            onlineLookupCancellation?.Dispose();
            onlineLookupCancellation = null;

            base.Dispose(isDisposing);
            modSelectOverlayRegistration?.Dispose();
        }
    }
}

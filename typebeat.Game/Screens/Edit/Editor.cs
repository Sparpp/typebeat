// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JetBrains.Annotations;
using osu.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osu.Framework.Threading;
using osu.Framework.Timing;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Graphics.Cursor;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Overlays.OSD;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Edit;
using typebeat.Game.Rulesets.Objects;
using typebeat.Game.Rulesets.Objects.Types;
using typebeat.Game.Screens.Backgrounds;
using typebeat.Game.Screens.Edit.Components.Menus;
using typebeat.Game.Screens.Edit.Compose.Components.Timeline;
using typebeat.Game.Screens.Edit.GameplayTest;
using typebeat.Game.Screens.Edit.History;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Screens.Edit.Submission;
using typebeat.Game.Screens.Edit.Timing;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Users;
using osuTK;
using osuTK.Input;
using WebCommonStrings = typebeat.Game.Resources.Localisation.Web.CommonStrings;

namespace typebeat.Game.Screens.Edit
{
    [Cached(typeof(IBeatSnapProvider))]
    [Cached]
    public partial class Editor : OsuScreen, IKeyBindingHandler<GlobalAction>, IKeyBindingHandler<PlatformAction>, IBeatSnapProvider, ISamplePlaybackDisabler, IBeatSyncProvider,
                                  IEditorReviewHost, IEditorReviewSurface
    {
        /// <summary>
        /// An offset applied to waveform visuals to align them with expectations.
        /// </summary>
        /// <remarks>
        /// Historically, type!beat beatmaps have an assumption of full system latency baked in.
        /// This comes from a culmination of stable's platform offset, average hardware playback
        /// latency, and users having their universal offsets tweaked to previous beatmaps.
        ///
        /// Coming to this value involved running various tests with existing users / beatmaps.
        /// This included both visual and audible comparisons. Ballpark confidence is ≈2 ms.
        /// </remarks>
        public const float WAVEFORM_VISUAL_OFFSET = 20;

        public override float BackgroundParallaxAmount => 0.1f;

        public override bool HideOverlaysOnEnter => true;

        public override bool DisallowExternalBeatmapRulesetChanges => true;

        public override bool? ApplyModTrackAdjustments => false;

        protected override bool PlayExitSound => !ExitConfirmed && !switchingDifficulty;

        /// <summary>
        /// Whether the map differs from what was last saved (or loaded).
        /// </summary>
        public bool HasUnsavedChanges
        {
            get
            {
                if (!canSave)
                    return false;

                return lastSavedHash != changeHandler?.CurrentStateHash;
            }
        }

        [Resolved]
        private BeatmapManager beatmapManager { get; set; }

        [Resolved]
        private RulesetStore rulesets { get; set; }

        [Resolved(canBeNull: true)]
        private IDialogOverlay dialogOverlay { get; set; }

        [Resolved(canBeNull: true)]
        private INotificationOverlay notifications { get; set; }

        [Resolved(canBeNull: true)]
        [CanBeNull]
        private LoginOverlay loginOverlay { get; set; }

        [Resolved]
        private RealmAccess realm { get; set; }

        [Resolved]
        private Storage storage { get; set; }

        [Resolved(canBeNull: true)]
        [CanBeNull]
        private BeatmapModelDownloader beatmapDownloader { get; set; }

        [Resolved(canBeNull: true)]
        [CanBeNull]
        private IPerformFromScreenRunner performer { get; set; }

        /// <summary>
        /// Map reviews for the set, normally the loader's so it outlives this editor; see <see cref="EditorReviewSession"/>.
        /// </summary>
        private EditorReviewSession reviewSession;

        /// <summary>
        /// Whether <see cref="reviewSession"/> was made for this editor alone (there was no loader), and so ends with it.
        /// </summary>
        private bool ownsReviewSession;

        /// <summary>
        /// The session's lock, held while the player places flags on someone else's map: every change to the map is refused.
        /// </summary>
        private IBindable<bool> reviewLocked = new Bindable<bool>();

        /// <summary>
        /// The session's mode, followed by the player's activity: reviewing while placing flags.
        /// </summary>
        private IBindable<ReviewSessionMode> reviewMode = new Bindable<ReviewSessionMode>();

        /// <summary>
        /// Whether the session has a change to the unsent flags to undo, and one to redo: what Undo and Redo act on while locked.
        /// </summary>
        private IBindable<bool> reviewCanUndo = new Bindable<bool>();

        private IBindable<bool> reviewCanRedo = new Bindable<bool>();

        private bool isReviewLocked => reviewLocked.Value;

        /// <summary>
        /// Whether the open copy is of an uploaded map by somebody else, going by the copy alone.
        /// </summary>
        private bool isOthersMap;

        /// <summary>
        /// Whether the map's owner gave the open difficulty to the player, who then can't add or delete difficulties.
        /// </summary>
        private bool isGivenDifficulty;

        /// <summary>
        /// The ruleset's layer for reviews over the setup and timing screens, or null when it has none.
        /// </summary>
        [CanBeNull]
        private EditorReviewLayer reviewLayer;

        /// <summary>
        /// Whether the screen tabs work. While a review is being placed they work only with a <see cref="reviewLayer"/>,
        /// which is what keeps the setup and timing screens read-only; without one the editor stays on compose.
        /// </summary>
        private bool canSwitchScreens => !isReviewLocked || reviewLayer != null;

        /// <summary>
        /// Whether the compose screen shows two difficulties compared, which edits neither.
        /// </summary>
        private bool isComparing => Comparison.Active && Mode.Value == EditorScreenMode.Compose;

        public readonly Bindable<EditorScreenMode> Mode = new Bindable<EditorScreenMode>();

        public IBindable<bool> SamplePlaybackDisabled => samplePlaybackDisabled;

        /// <summary>
        /// Ensure all asynchronously loading pieces of the editor are in a good state.
        /// This exists here for convenience for tests, not for actual use.
        /// Eventually we'd probably want a better way to signal this.
        /// </summary>
        public bool ReadyForUse
        {
            get
            {
                if (!workingBeatmapUpdated)
                    return false;

                if (currentScreen?.IsLoaded != true)
                    return false;

                if (currentScreen is EditorScreenWithTimeline)
                    return currentScreen.ChildrenOfType<TimelineArea>().FirstOrDefault()?.IsLoaded == true;

                return true;
            }
        }

        private bool workingBeatmapUpdated;

        private readonly Bindable<bool> samplePlaybackDisabled = new Bindable<bool>();

        private bool canSave;
        private readonly List<MenuItem> saveRelatedMenuItems = new List<MenuItem>();

        /// <summary>
        /// Tracks ongoing mutually-exclusive operations related to changing the beatmap
        /// (e.g. save, export).
        /// </summary>
        public Screens.OnlinePlay.OngoingOperationTracker MutationTracker { get; } = new Screens.OnlinePlay.OngoingOperationTracker();

        protected bool ExitConfirmed { get; private set; }

        private bool switchingDifficulty;

        private string lastSavedHash;
        private EditorMenuItem discardChangesMenuItem;
        private EditorMenuItem versionHistoryMenuItem;
        private EditorMenuItem getLatestMenuItem;
        private VersionHistoryPanel versionHistory;

        private ScreenContainer screenContainer;

        [CanBeNull]
        private readonly EditorLoader loader;

        private EditorScreen currentScreen;

        private readonly EditorTimingSettings timingSettings = new EditorTimingSettings();

        private readonly BindableBeatDivisor beatDivisor = new BindableBeatDivisor();

        private TimingMenuItems timingMenuItems;

        /// <summary>The Timing menu's grid controls (test support).</summary>
        internal TimingMenuItems TimingMenu => timingMenuItems;
        private EditorClock clock;

        private IBeatmap playableBeatmap;
        private EditorBeatmap editorBeatmap;

        private BottomBar bottomBar;

        [CanBeNull] // Should be non-null once it can support custom rulesets.
        private EditorChangeHandler changeHandler;

        /// <summary>
        /// The ruleset the map is edited in, which encodes it for the review session's held edits.
        /// </summary>
        private Ruleset editorRuleset;

        /// <summary>
        /// Whether there were unsaved changes when the review session was last told, so it hears of each change once.
        /// </summary>
        private bool unsavedChangesReported;

        private DependencyContainer dependencies;

        private bool isNewBeatmap;

        protected override UserActivity InitialActivity => getCurrentUserActivity();

        private UserActivity getCurrentUserActivity()
        {
            if (reviewSession?.Mode.Value == ReviewSessionMode.Placing)
                return new UserActivity.ReviewingBeatmap(Beatmap.Value.BeatmapInfo);

            if (isOwnBeatmap() || reviewSession?.IsOwnDifficulty(Beatmap.Value.BeatmapInfo.OnlineID) == true)
                return new UserActivity.EditingBeatmap(Beatmap.Value.BeatmapInfo);

            return new UserActivity.ModdingBeatmap(Beatmap.Value.BeatmapInfo);
        }

        /// <summary>
        /// Whether the map is the local user's. One the site does not know yet names its creator without a user id (as "My maps" in song
        /// select allows for), or carries the placeholder when nobody was signed in at its import.
        /// </summary>
        private bool isOwnBeatmap()
        {
            var author = Beatmap.Value.Metadata.Author;
            var localUser = api.LocalUser.Value;

            if (author.OnlineID == localUser.OnlineID)
                return true;

            if (author.OnlineID > 1)
                return false;

            return author.Username == localUser.Username
                   || (author.Username == LyricImportExtensions.PLACEHOLDER_CREATOR && !(Beatmap.Value.BeatmapSetInfo?.OnlineID > 0));
        }

        protected override bool InitialBackButtonVisibility => false;

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
            => dependencies = new DependencyContainer(base.CreateChildDependencies(parent));

        [Resolved]
        private IAPIProvider api { get; set; }

        [Cached]
        public readonly EditorClipboard Clipboard = new EditorClipboard();

        /// <summary>
        /// The bottom bar's one ruleset-owned action slot (left of the Test button). Empty unless
        /// the active ruleset's compose screen publishes into it; see <see cref="EditorRulesetAction"/>.
        /// </summary>
        [Cached]
        public readonly EditorRulesetAction RulesetAction = new EditorRulesetAction();

        /// <summary>
        /// The comparison of the open difficulty with another one of its set (the View menu's Compare).
        /// </summary>
        [Cached]
        public readonly EditorComparison Comparison = new EditorComparison();

        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Aquamarine);

        [Resolved(canBeNull: true)]
        private OnScreenDisplay onScreenDisplay { get; set; }

        private Bindable<float> editorBackgroundDim;
        private Bindable<bool> editorShowStoryboard;
        private Bindable<bool> editorTimelineShowTimingChanges;

        /// <summary>
        /// This controls the opacity of components like the timelines, sidebars, etc.
        /// In "composer focus" mode the opacity of the aforementioned components is reduced so that the user can focus on the composer better.
        /// </summary>
        /// <remarks>
        /// The state of this bindable is controlled by the compose screen when in <see cref="EditorScreenMode.Compose"/> mode.
        /// </remarks>
        public Bindable<bool> ComposerFocusMode { get; } = new Bindable<bool>();

        [CanBeNull]
        public event Action<double> ShowSampleEditPopoverRequested;

        public Editor(EditorLoader loader = null)
        {
            this.loader = loader;
        }

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            var loadableBeatmap = Beatmap.Value;

            if (loadableBeatmap is DummyWorkingBeatmap)
            {
                Logger.Log("Editor was loaded without a valid beatmap; creating a new beatmap.");

                isNewBeatmap = true;

                loadableBeatmap = beatmapManager.CreateNew(Ruleset.Value, api.LocalUser.Value);

                // required so we can get the track length in EditorClock.
                // this is ONLY safe because the track being provided is a `TrackVirtual` which we don't really care about disposing.
                loadableBeatmap.LoadTrack();

                // this is a bit haphazard, but guards against setting the lease Beatmap bindable if
                // the editor has already been exited.
                if (!ValidForPush)
                {
                    beatmapManager.Delete(loadableBeatmap.BeatmapSetInfo);
                    return;
                }
            }

            try
            {
                playableBeatmap = loadableBeatmap.GetPlayableBeatmap(loadableBeatmap.BeatmapInfo.Ruleset);

                // clone these locally for now to avoid incurring overhead on GetPlayableBeatmap usages.
                // eventually we will want to improve how/where this is done as there are issues with *not* cloning it in all cases.
                playableBeatmap.ControlPointInfo = playableBeatmap.ControlPointInfo.DeepClone();
            }
            catch (Exception e)
            {
                Logger.Error(e, "Could not load beatmap successfully!");
                // couldn't load, hard abort!
                this.Exit();
                return;
            }

            // Todo: should probably be done at a DrawableRuleset level to share logic with Player.
            clock = new EditorClock(playableBeatmap, beatDivisor);
            clock.ChangeSource(loadableBeatmap.Track);

            dependencies.CacheAs(clock);
            AddInternal(clock);

            clock.SeekingOrStopped.BindValueChanged(_ => updateSampleDisabledState());

            // todo: remove caching of this and consume via editorBeatmap?
            dependencies.Cache(beatDivisor);
            dependencies.CacheAs(timingSettings);

            AddInternal(editorBeatmap = new EditorBeatmap(playableBeatmap, loadableBeatmap.GetSkin(), loadableBeatmap.Storyboard, loadableBeatmap.BeatmapInfo));
            editorBeatmap.KeepsReviewEdits = isOthersMap = loadableBeatmap.BeatmapSetInfo.OnlineID > 0 && loadableBeatmap.Metadata.Author.OnlineID != api.LocalUser.Value.OnlineID;
            dependencies.CacheAs(editorBeatmap);
            AddInternal(new EditorMetronome());

            // Screens implement Copy/Paste against this shared clipboard (as upstream cached it
            // for its compose screen; the lyric compose screen carries timing payloads through it).
            dependencies.CacheAs(Clipboard);

            // Passed through the loader rather than left to screen dependency inheritance, so every editor of
            // the visit shares the one session.
            reviewSession = loader?.ReviewSession;

            if (reviewSession == null)
            {
                reviewSession = new EditorReviewSession(api, storage, notifications, beatmapDownloader, performer, realm: realm);
                ownsReviewSession = true;
            }

            dependencies.CacheAs(reviewSession);
            dependencies.CacheAs<IEditorReviewSurface>(this);

            editorBeatmap.UpdateInProgress.BindValueChanged(_ => updateSampleDisabledState());

            var rulesetInstance = editorRuleset = editorBeatmap.BeatmapInfo.Ruleset.CreateInstance();
            canSave = rulesetInstance is ILegacyRuleset || rulesetInstance.CanEncodeToNativeFormat;
            reviewLayer = rulesetInstance.CreateEditorReviewLayer();

            if (canSave)
            {
                // Rulesets with their own native format (e.g. type!beat's [Lyrics] section)
                // snapshot and restore the whole beatmap; legacy rulesets use the text-diff
                // patcher. Native format takes precedence: type!beat is also an ILegacyRuleset
                // (purely to claim online ruleset ID 0), but the legacy encoder cannot
                // represent its [Lyrics] section.
                changeHandler = rulesetInstance.CanEncodeToNativeFormat
                    ? new RulesetBeatmapChangeHandler(editorBeatmap, rulesetInstance)
                    : new BeatmapEditorChangeHandler(editorBeatmap);
                dependencies.CacheAs<IEditorChangeHandler>(changeHandler);
            }

            beatDivisor.SetArbitraryDivisor(editorBeatmap.BeatmapInfo.BeatDivisor);
            beatDivisor.BindValueChanged(divisor => editorBeatmap.BeatmapInfo.BeatDivisor = divisor.NewValue);

            // The Timing menu's toggles are the mapper's habits rather than the map's, so they are
            // remembered for every map (backlog 507). The subdivision is the map's, see OnExiting.
            config.BindWith(OsuSetting.EditorShowGrid, timingSettings.ShowGrid);
            config.BindWith(OsuSetting.EditorSnapToGrid, timingSettings.SnapToGrid);
            config.BindWith(OsuSetting.EditorSnapToCaret, timingSettings.SnapToCaret);
            config.BindWith(OsuSetting.EditorMetronome, timingSettings.Metronome);

            updateLastSavedHash();

            Schedule(() =>
            {
                // we need to avoid changing the beatmap from an asynchronous load thread. it can potentially cause weirdness including crashes.
                // this assumes that nothing during the rest of this load() method is accessing Beatmap.Value (loadableBeatmap should be preferred).
                // generally this is quite safe, as the actual load of editor content comes after menuBar.Mode.ValueChanged is fired in its own LoadComplete.
                Beatmap.Value = loadableBeatmap;
                workingBeatmapUpdated = true;
            });

            var bookmarkController = new BookmarkController();
            AddInternal(bookmarkController);

            // The timing grid controls (BPM / Offset, grid subdivision, overlay and snap toggles,
            // metronome) live in the Timing menu rather than a toolbar row above the timeline, so the
            // timeline screens get that row's height back. The vocals waveform toggle is built with
            // them but shown under View.
            timingMenuItems = new TimingMenuItems(timingSettings, beatDivisor, () =>
            {
                if (canSwitchScreens)
                    Mode.Value = EditorScreenMode.Timing;
            });

            editorBackgroundDim = config.GetBindable<float>(OsuSetting.EditorDim);
            editorShowStoryboard = config.GetBindable<bool>(OsuSetting.EditorShowStoryboard);
            editorTimelineShowTimingChanges = config.GetBindable<bool>(OsuSetting.EditorTimelineShowTimingChanges);
            editorAutosave = config.GetBindable<bool>(OsuSetting.EditorAutosave);

            // Turning autosave on saves what is already unsaved, then every change after it.
            editorAutosave.BindValueChanged(_ => scheduleAutosave());

            if (changeHandler != null)
                changeHandler.OnStateChange += scheduleAutosave;

            var versionPreview = new VersionPreviewPlayer
            {
                Anchor = Anchor.BottomLeft,
                Origin = Anchor.BottomLeft,
                RelativeSizeAxes = Axes.X,
                Height = VersionPreviewPlayer.HEIGHT,
            };
            dependencies.Cache(versionPreview);

            AddInternal(new OsuContextMenuContainer
            {
                RelativeSizeAxes = Axes.Both,
                // The top bar sits outside every screen, so popovers raised from it (the review tray) need a container
                // of their own here; those raised inside a screen keep using that screen's nearer one.
                Child = new PopoverContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Children = new Drawable[]
                    {
                        // Everything the editor shows, in one place so it can give way to a preview (see ShowPreview).
                        editorContent = new Container
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            RelativeSizeAxes = Axes.Both,
                            Children = new Drawable[]
                            {
                                screenArea = new ScreenArea
                                {
                                    Name = "Screen container",
                                    RelativeSizeAxes = Axes.Both,
                                    Padding = new MarginPadding { Top = 40, Bottom = 50 },
                                    Child = screenContainer = new ScreenContainer
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                    }
                                },
                                // Over the screens but under the top bar, whose menus drop down over them; the marks it draws on
                                // the screen tabs go over the top bar through the proxy below.
                                reviewLayer ?? Empty(),
                                new Container
                                {
                                    Name = "Side panel",
                                    RelativeSizeAxes = Axes.Both,
                                    Padding = new MarginPadding { Top = 40, Bottom = 50 },
                                    Child = versionHistory = new VersionHistoryPanel
                                    {
                                        Anchor = Anchor.TopRight,
                                        Origin = Anchor.TopRight,
                                        SeekTo = time => ((IEditorReviewHost)this).ShowFlags(time),
                                    },
                                },
                                new Container
                                {
                                    Name = "Version preview",
                                    RelativeSizeAxes = Axes.Both,
                                    Padding = new MarginPadding { Top = 40, Bottom = 50, Right = VersionHistoryPanel.WIDTH },
                                    Child = versionPreview,
                                },
                                new Container
                                {
                                    Name = "Top bar",
                                    RelativeSizeAxes = Axes.X,
                                    Height = 40,
                                    Children = new Drawable[]
                                    {
                                        new EditorMenuBar
                                        {
                                            Anchor = Anchor.CentreLeft,
                                            Origin = Anchor.CentreLeft,
                                            RelativeSizeAxes = Axes.Both,
                                            MaxHeight = 600,
                                            Items = new[]
                                            {
                                                new MenuItem(CommonStrings.MenuBarFile)
                                                {
                                                    Items = createFileMenuItems().ToList()
                                                },
                                                new MenuItem(CommonStrings.MenuBarEdit)
                                                {
                                                    Items = new[]
                                                    {
                                                        undoMenuItem = new EditorMenuItem(CommonStrings.Undo, MenuItemType.Standard, Undo) { Hotkey = new Hotkey(PlatformAction.Undo) },
                                                        redoMenuItem = new EditorMenuItem(CommonStrings.Redo, MenuItemType.Standard, Redo) { Hotkey = new Hotkey(PlatformAction.Redo) },
                                                        new OsuMenuItemSpacer(),
                                                        copyMenuItem = new EditorMenuItem(CommonStrings.Copy, MenuItemType.Standard, Copy) { Hotkey = new Hotkey(PlatformAction.Copy) },
                                                        pasteMenuItem = new EditorMenuItem(CommonStrings.Paste, MenuItemType.Standard, Paste) { Hotkey = new Hotkey(GlobalAction.EditorPaste) },
                                                        pasteTimingsMenuItem = new EditorMenuItem("Paste timings", MenuItemType.Standard, PasteTimings) { Hotkey = new Hotkey(GlobalAction.EditorPasteTimings) },
                                                        cloneMenuItem = new EditorMenuItem(CommonStrings.Clone, MenuItemType.Standard, Clone) { Hotkey = new Hotkey(GlobalAction.EditorCloneSelection) },
                                                    }
                                                },
                                                new MenuItem(CommonStrings.MenuBarView)
                                                {
                                                    Items = new[]
                                                    {
                                                        new MenuItem(EditorStrings.Timeline)
                                                        {
                                                            Items =
                                                            [
                                                                new WaveformOpacityMenuItem(config.GetBindable<float>(OsuSetting.EditorWaveformOpacity)),
                                                                new ToggleMenuItem(EditorStrings.TimelineShowTimingChanges)
                                                                {
                                                                    State = { BindTarget = editorTimelineShowTimingChanges }
                                                                },
                                                            ]
                                                        },
                                                        // The timeline's waveform as the vocals stem alone (backlog 392): a view,
                                                        // not a timing control, so it lives here rather than under Timing.
                                                        timingMenuItems.VocalsWaveform,
                                                        new OsuMenuItemSpacer(),
                                                        new BackgroundDimMenuItem(editorBackgroundDim),
                                                        new ToggleMenuItem(EditorStrings.ShowStoryboard)
                                                        {
                                                            State = { BindTarget = editorShowStoryboard },
                                                        },
                                                        new OsuMenuItemSpacer(),
                                                        createCompareMenu(),
                                                    }
                                                },
                                                new MenuItem(EditorStrings.Timing)
                                                {
                                                    Items = timingMenuItems.Items.Concat(new MenuItem[]
                                                    {
                                                        new OsuMenuItemSpacer(),
                                                        setPreviewPointMenuItem = new EditorMenuItem(EditorStrings.SetPreviewPointToCurrent, MenuItemType.Standard, SetPreviewPointToCurrentTime),
                                                        bookmarkController.Menu,
                                                    }).ToArray()
                                                }
                                            }
                                        },
                                        new FillFlowContainer
                                        {
                                            Anchor = Anchor.BottomRight,
                                            Origin = Anchor.BottomRight,
                                            X = -10,
                                            AutoSizeAxes = Axes.X,
                                            RelativeSizeAxes = Axes.Y,
                                            Direction = FillDirection.Horizontal,
                                            Children = new Drawable[]
                                            {
                                                new EditorReviewButton(),
                                                screenSwitcher = new EditorScreenSwitcherControl
                                                {
                                                    Current = Mode,
                                                },
                                            }
                                        },
                                    },
                                },
                                reviewLayer?.CreateTabProxy() ?? Empty(),
                                bottomBar = new BottomBar(),
                                MutationTracker,
                            }
                        },
                        previewLayer = new PreviewLayer(),
                    }
                }
            });

            changeHandler?.CanUndo.BindValueChanged(_ => updateUndoRedoAvailability(), true);
            changeHandler?.CanRedo.BindValueChanged(_ => updateUndoRedoAvailability(), true);
        }

        private OsuMenuItem undoMenuItem;
        private OsuMenuItem redoMenuItem;
        private EditorMenuItem setPreviewPointMenuItem;
        private EditorMenuItem newDifficultyMenuItem;
        private EditorMenuItem deleteDifficultyMenuItem;

        private void updateUndoRedoAvailability()
        {
            // Locked, the map can't change, so Undo and Redo step through the changes to the unsent review flags instead.
            if (isReviewLocked)
            {
                undoMenuItem.Action.Disabled = !reviewCanUndo.Value;
                redoMenuItem.Action.Disabled = !reviewCanRedo.Value;
                return;
            }

            undoMenuItem.Action.Disabled = isComparing || (changeHandler != null && !changeHandler.CanUndo.Value);
            redoMenuItem.Action.Disabled = isComparing || (changeHandler != null && !changeHandler.CanRedo.Value);
        }

        private void updateSaveRelatedAvailability()
        {
            foreach (var item in saveRelatedMenuItems)
                item.Action.Disabled = MutationTracker.InProgress.Value || isReviewLocked || (isGivenDifficulty && newDifficultyMenuItem.Items.Contains(item));
        }

        [Resolved]
        private MusicController musicController { get; set; }

        protected override BackgroundScreen CreateBackground() => new EditorBackgroundScreen(editorBeatmap);

        protected override void LoadComplete()
        {
            base.LoadComplete();
            setUpClipboardActionAvailability();

            Mode.Value = isNewBeatmap ? EditorScreenMode.SongSetup : EditorScreenMode.Compose;

            // Before the mode is bound, so an editor reloaded to place review flags comes up locked on Compose
            // and never builds the screen it would otherwise have restored.
            reviewSession.Attach(this);
            reviewCanUndo = reviewSession.CanUndoDrafts.GetBoundCopy();
            reviewCanUndo.BindValueChanged(_ => updateUndoRedoAvailability());
            reviewCanRedo = reviewSession.CanRedoDrafts.GetBoundCopy();
            reviewCanRedo.BindValueChanged(_ => updateUndoRedoAvailability());
            reviewLocked = reviewSession.Locked.GetBoundCopy();
            reviewLocked.BindValueChanged(_ => applyReviewLock(), true);

            // After attaching, which may have started or stopped placing since the initial activity was taken.
            reviewMode = reviewSession.Mode.GetBoundCopy();
            reviewMode.BindValueChanged(_ => updateReviewActivity(), true);

            Mode.BindValueChanged(onModeChanged, true);

            Comparison.Other.BindValueChanged(_ => updateLyricsLock());
            Mode.BindValueChanged(_ => updateLyricsLock());

            // Vocals Waveform shows the map's vocals stem (backlog 392), and separates one with local
            // Demucs for a map that has none (aligner version 12); it also decides when the toggle is
            // available and what its tooltip says.
            AddInternal(new VocalsWaveformSeparation(timingMenuItems, timingSettings, Beatmap, reviewSession.Locked));

            MutationTracker.InProgress.BindValueChanged(_ => updateSaveRelatedAvailability(), true);

            versionHistory.State.BindValueChanged(state => screenArea.Padding = screenArea.Padding with { Right = state.NewValue == Visibility.Visible ? VersionHistoryPanel.WIDTH : 0 });
            versionHistoryMenuItem.Visible.BindValueChanged(visible =>
            {
                if (!visible.NewValue)
                    versionHistory.Hide();
            });
        }

        /// <summary>
        /// Locks or unlocks the editor for placing review flags. Locked, the map cannot change: every mutating menu item
        /// is off and its hotkey refused, the ruleset's bottom-bar action is hidden, and the setup and timing screens take
        /// no keys (see <see cref="ScreenArea"/>; their presses are the review layer's). Without a review layer those two
        /// screens can't be kept read-only, so the mode stays on Compose with the tabs hidden. Test play stays available, and
        /// Undo and Redo act on the unsent flags instead of the map.
        /// </summary>
        private void applyReviewLock()
        {
            bool locked = isReviewLocked;

            if (!canSwitchScreens && Mode.Value != EditorScreenMode.Compose)
                Mode.Value = EditorScreenMode.Compose;

            screenSwitcher.Alpha = canSwitchScreens ? 1 : 0;
            updateScreenArea();

            updateLyricsLock();
            updateSaveRelatedAvailability();

            deleteDifficultyMenuItem.Action.Disabled = Beatmap.Value.BeatmapSetInfo.Beatmaps.Count < 2 || locked || isGivenDifficulty;
            timingMenuItems.BpmOffset.Action.Disabled = !canSwitchScreens;
            discardChangesMenuItem.Action.Disabled = !HasUnsavedChanges || locked;
        }

        /// <summary>
        /// What is off while the lyrics can't be edited: locked for a review, or compared with another difficulty's.
        /// </summary>
        private void updateLyricsLock()
        {
            RulesetAction.Suppressed.Value = isReviewLocked || Comparison.Active;
            setPreviewPointMenuItem.Action.Disabled = isReviewLocked || isComparing;

            updateUndoRedoAvailability();
            updateClipboardAvailability();
        }

        /// <summary>
        /// Shows the player as reviewing while they place flags, and as editing or modding otherwise. Only a change of
        /// kind is published: viewing a review, or closing it, leaves the activity as it was.
        /// </summary>
        private void updateReviewActivity()
        {
            var activity = getCurrentUserActivity();

            if (Activity.Value?.GetType() != activity.GetType())
                Activity.Value = activity;
        }

        /// <summary>
        /// Known only once the reviews are read. The player's own difficulty is not reviewed, so its review notes go, also after an undo.
        /// </summary>
        private void updateOwnership()
        {
            bool given = reviewSession.IsGivenDifficulty(editorBeatmap.BeatmapInfo.OnlineID);

            if (isOthersMap)
            {
                bool own = reviewSession.IsOwnDifficulty(editorBeatmap.BeatmapInfo.OnlineID);

                if (editorBeatmap.KeepsReviewEdits == own)
                {
                    editorBeatmap.KeepsReviewEdits = !own;
                    updateReviewActivity();
                }

                if (own)
                    editorBeatmap.ReviewEdits = null;
            }

            if (given == isGivenDifficulty)
                return;

            isGivenDifficulty = given;
            applyReviewLock();
        }

        /// <summary>
        /// Lets go of the review session: this editor is leaving, and a later one (or none) takes over.
        /// </summary>
        private void detachReviewSession()
        {
            if (reviewSession == null)
                return;

            reviewLocked.UnbindAll();
            reviewMode.UnbindAll();
            reviewSession.Detach(this);
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            detachReviewSession();

            if (ownsReviewSession)
                reviewSession?.Dispose();

            // redundant (should have happened via a `resetTrack()` call in `OnExiting()`), but done for safety
            if (musicController.IsNotNull())
                musicController.TrackChanged -= onTrackChanged;
        }

        private void onTrackChanged(WorkingBeatmap working, TrackChangeDirection direction) => clock.ChangeSource(working.Track);

        /// <summary>
        /// Creates an <see cref="EditorState"/> instance representing the current state of the editor.
        /// </summary>
        /// <param name="nextRuleset">
        /// The ruleset of the next beatmap to be shown, in the case of difficulty switch.
        /// <see langword="null"/> indicates that the beatmap will not be changing.
        /// </param>
        public EditorState GetState([CanBeNull] RulesetInfo nextRuleset = null) => new EditorState
        {
            // Locked without a review layer, the mode is held on Compose anyway; recording it keeps a reload from asking for another.
            Mode = canSwitchScreens ? Mode.Value : EditorScreenMode.Compose,
            Time = clock.CurrentTimeAccurate,
            PlaybackRate = clock.PlaybackRate.Value,
            ClipboardContent = nextRuleset == null || editorBeatmap.BeatmapInfo.Ruleset.ShortName == nextRuleset.ShortName ? Clipboard.Content.Value : string.Empty,
            Comparison = Comparison.Capture(editorBeatmap.BeatmapInfo),
        };

        /// <summary>
        /// Restore the editor to a provided state.
        /// </summary>
        /// <param name="state">The state to restore.</param>
        public void RestoreState([NotNull] EditorState state) => Schedule(() =>
        {
            Mode.Value = state.Mode;
            clock.Seek(state.Time);
            clock.PlaybackRate.Value = state.PlaybackRate;
            Clipboard.Content.Value = state.ClipboardContent;
            Comparison.Restore(state.Comparison, editorBeatmap.BeatmapInfo, Beatmap.Value.BeatmapSetInfo.Beatmaps);
        });

        public Rulesets.Mods.Mod[] TestGameplayMods => currentScreen?.TestGameplayMods ?? System.Array.Empty<Rulesets.Mods.Mod>();

        public void TestGameplay()
        {
            clock.EndHeld();
            clock.Stop();

            commitPendingText();

            // Nothing authored yet (a blank map straight out of an audio-only import): the same
            // refusal the submit path already gives an empty beatmap. Testing it would push a
            // Player with zero hit objects, which loads nothing and shows an empty screen.
            if (BlankBeatmap.IsBlank(editorBeatmap))
            {
                notifications?.Post(new SimpleNotification
                {
                    Text = EditorStrings.BlankBeatmapCannotBeTested,
                });
                return;
            }

            if (HasUnsavedChanges)
            {
                dialogOverlay.Push(new SaveRequiredPopupDialog(() => attemptMutationOperation(() =>
                {
                    if (!Save()) return false;

                    pushEditorPlayer();
                    return true;
                })));
            }
            else
            {
                pushEditorPlayer();
            }

            void pushEditorPlayer() => this.Push(new EditorPlayerLoader(this));
        }

        private bool attemptMutationOperation(Func<bool> mutationOperation)
        {
            if (MutationTracker.InProgress.Value)
                return false;

            using (MutationTracker.BeginOperation())
                return mutationOperation.Invoke();
        }

        private bool attemptAsyncMutationOperation(Func<Task> mutationTask)
        {
            if (MutationTracker.InProgress.Value)
                return false;

            var operation = MutationTracker.BeginOperation();
            var task = mutationTask.Invoke();
            task.FireAndForget(operation.Dispose, _ => operation.Dispose());
            return true;
        }

        [CanBeNull]
        internal event Action Saved;

        /// <summary>
        /// Whether the cursor is in a text box that belongs to a part of the map, which must not be replaced under it.
        /// </summary>
        public bool IsTyping => currentScreen?.IsTyping == true;

        /// <summary>
        /// Saves the currently edited beatmap.
        /// </summary>
        /// <returns>Whether the save was successful.</returns>
        internal bool Save()
        {
            // An autosave leaves it alone, as it may be half a word.
            commitPendingText();

            return save(announce: true);
        }

        /// <summary>
        /// Text typed but not confirmed yet is part of what the mapper means to save, play or upload. A shortcut leaves the box focused, and
        /// a click is handled before it takes the focus, so the box has not committed it by then.
        /// </summary>
        private void commitPendingText()
        {
            if (!isReviewLocked)
                currentScreen?.CommitPendingText();
        }

        private bool save(bool announce)
        {
            // Nothing a reviewer does while placing flags may reach the map file.
            if (isReviewLocked)
                return false;

            if (!canSave)
            {
                notifications?.Post(new SimpleErrorNotification { Text = EditorStrings.RulesetNotSupportSaving });
                return false;
            }

            try
            {
                // save the loaded beatmap's data stream.
                beatmapManager.Save(editorBeatmap.BeatmapInfo, editorBeatmap.PlayableBeatmap, editorBeatmap.BeatmapSkin, editorBeatmap.Storyboard);
            }
            catch (Exception ex)
            {
                // can fail e.g. due to duplicated difficulty names.
                Logger.Error(ex, ex.Message);
                return false;
            }

            // no longer new after first user-triggered save.
            isNewBeatmap = false;
            updateLastSavedHash();
            if (announce)
                onScreenDisplay?.Display(new BeatmapEditorToast(ToastStrings.BeatmapSaved, editorBeatmap.BeatmapInfo.GetDisplayTitle()));
            Saved?.Invoke();

            // A save is what turns unsaved edits into a copy that differs from the upload.
            reviewSession?.HostChanged();

            // This triggers an update to the window title post-save (ie if the difficulty name changed).
            Activity.Value = getCurrentUserActivity();
            return true;
        }

        protected override void Update()
        {
            base.Update();
            clock.ProcessFrame();

            bool unsaved = HasUnsavedChanges;

            discardChangesMenuItem.Action.Disabled = !unsaved || isReviewLocked;
            versionHistoryMenuItem.Visible.Value = reviewSession.WorksOnMap || reviewSession.CanModerate;
            getLatestMenuItem.Visible.Value = reviewSession.WorksOnMap;
            versionHistory.GoBack.Value = canGoBack ? goBack : null;
            updateOwnership();

            // Whether there are unsaved edits decides where a review happens; the session is told only when it changes.
            if (unsaved != unsavedChangesReported)
            {
                unsavedChangesReported = unsaved;
                reviewSession?.HostChanged();
            }
        }

        public bool OnPressed(KeyBindingPressEvent<PlatformAction> e)
        {
            switch (e.Action)
            {
                case PlatformAction.Copy:
                    Copy();
                    return true;

                // While locked these step the unsent review flags, which a press meant for a focused text box (the flag
                // popover's detail box, the timestamp) must not do: the framework's text box does not take the keys itself.
                case PlatformAction.Undo:
                    if (isReviewLocked && GetContainingInputManager()?.FocusedDrawable is TextBox)
                        return false;

                    Undo();
                    return true;

                case PlatformAction.Redo:
                    if (isReviewLocked && GetContainingInputManager()?.FocusedDrawable is TextBox)
                        return false;

                    Redo();
                    return true;

                case PlatformAction.Save:
                    if (e.Repeat)
                        return false;

                    // Swallowed while locked, so nothing else acts on the key either.
                    if (isReviewLocked)
                        return true;

                    return attemptMutationOperation(Save);
            }

            return false;
        }

        public void OnReleased(KeyBindingReleaseEvent<PlatformAction> e)
        {
        }

        private double scrollAccumulation;

        protected override bool OnScroll(ScrollEvent e)
        {
            if (e.ControlPressed || e.AltPressed || e.SuperPressed)
                return false;

            const double precision = 1;

            double scrollComponent = e.ScrollDelta.X + e.ScrollDelta.Y;

            double scrollDirection = Math.Sign(scrollComponent);

            // this is a special case to handle the "pivot" scenario.
            // if we are precise scrolling in one direction then change our mind and scroll backwards,
            // the existing accumulation should be applied in the inverse direction to maintain responsiveness.
            if (scrollAccumulation != 0 && Math.Sign(scrollAccumulation) != scrollDirection)
                scrollAccumulation = scrollDirection * (precision - Math.Abs(scrollAccumulation));

            scrollAccumulation += scrollComponent;

            // because we are doing snapped seeking, we need to add up precise scrolls until they accumulate to an arbitrary cut-off.
            while (Math.Abs(scrollAccumulation) >= precision)
            {
                if (scrollAccumulation > 0)
                    seek(e, -1);
                else
                    seek(e, 1);

                scrollAccumulation = scrollAccumulation < 0 ? Math.Min(0, scrollAccumulation + precision) : Math.Max(0, scrollAccumulation - precision);
            }

            return true;
        }

        protected override bool OnKeyDown(KeyDownEvent e)
        {
            if (e.ControlPressed || e.AltPressed || e.SuperPressed) return false;

            switch (e.Key)
            {
                case Key.Left:
                    seek(e, -1);
                    return true;

                case Key.Right:
                    seek(e, 1);
                    return true;
            }

            return false;
        }

        public bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            // Repeatable actions
            switch (e.Action)
            {
                case GlobalAction.EditorSeekBackwards:
                    // See implementation in OnKeyDown()
                    // This is required to handle shift-modifier high speed seeking (see https://github.com/ppy/osu/issues/38697).
                    if (e.CurrentState.Keyboard.Keys.SequenceEqual(new[] { Key.Left }))
                        return false;

                    seek(e, -1);
                    return true;

                case GlobalAction.EditorSeekForwards:
                    // See implementation in OnKeyDown()
                    // This is required to handle shift-modifier high speed seeking (see https://github.com/ppy/osu/issues/38697).
                    if (e.CurrentState.Keyboard.Keys.SequenceEqual(new[] { Key.Right }))
                        return false;

                    seek(e, 1);
                    return true;

                case GlobalAction.EditorSeekToPreviousTimingPoint:
                    seekControlPoint(-1);
                    return true;

                case GlobalAction.EditorSeekToNextTimingPoint:
                    seekControlPoint(1);
                    return true;

                case GlobalAction.EditorSeekToPreviousHitObject:
                    if (editorBeatmap.SelectedHitObjects.Any())
                        return false;

                    seekHitObject(-1);
                    return true;

                case GlobalAction.EditorSeekToNextHitObject:
                    if (editorBeatmap.SelectedHitObjects.Any())
                        return false;

                    seekHitObject(1);
                    return true;

                case GlobalAction.EditorSeekToPreviousSamplePoint:
                    seekSamplePoint(-1);
                    return true;

                case GlobalAction.EditorSeekToNextSamplePoint:
                    seekSamplePoint(1);
                    return true;
            }

            if (e.Repeat)
                return false;

            switch (e.Action)
            {
                // The version history is a panel beside the screen rather than over it, but it closes before the editor does, as any other.
                case GlobalAction.Back:
                    if (versionHistory.State.Value != Visibility.Visible)
                        return false;

                    versionHistory.Hide();
                    return true;

                case GlobalAction.EditorCloneSelection:
                    if (GetContainingInputManager()?.FocusedDrawable is TextBox)
                        return false;

                    Clone();
                    return true;

                // Rebindable (Ctrl+V and Ctrl+Shift+V by default, with Command on macOS). A focused text box keeps the
                // keystroke: it pastes text through its own platform action.
                case GlobalAction.EditorPaste:
                    if (GetContainingInputManager()?.FocusedDrawable is TextBox)
                        return false;

                    Paste();
                    return true;

                case GlobalAction.EditorPasteTimings:
                    if (GetContainingInputManager()?.FocusedDrawable is TextBox)
                        return false;

                    PasteTimings();
                    return true;

                case GlobalAction.EditorToggleSnapToGrid:
                    if (GetContainingInputManager()?.FocusedDrawable is TextBox)
                        return false;

                    timingSettings.SnapToGrid.Toggle();
                    return true;

                case GlobalAction.EditorComposeMode:
                    if (canSwitchScreens)
                        screenSwitcher.SelectItem(EditorScreenMode.Compose);
                    return true;

                case GlobalAction.EditorSetupMode:
                    if (canSwitchScreens)
                        screenSwitcher.SelectItem(EditorScreenMode.SongSetup);
                    return true;

                case GlobalAction.EditorTestGameplay:
                    bottomBar.TestGameplayButton.TriggerClick();
                    return true;

                case GlobalAction.EditorDiscardUnsavedChanges:
                    DiscardUnsavedChanges();
                    return true;

                case GlobalAction.EditorEditExternally:
                    if (!RuntimeInfo.IsDesktop)
                        return false;

                    editExternally();
                    return true;

                case GlobalAction.EditorSubmitBeatmap:
                    if (api.Endpoints.BeatmapSubmissionServiceUrl == null)
                        return false;

                    // A reviewer's upload of someone else's set reaches a 403, and the game signs the player out on those.
                    if (isReviewLocked)
                        return true;

                    submitBeatmap();
                    return true;

                // Track traversal keys.
                // Matching osu-stable implementations.
                case GlobalAction.EditorSeekToStart:
                    if (e.Repeat)
                        return false;

                    // Seek to first object time, or track start if already there.
                    double? firstObjectTime = editorBeatmap.HitObjects.FirstOrDefault()?.StartTime;

                    if (firstObjectTime == null || clock.CurrentTime == firstObjectTime)
                        clock.Seek(0);
                    else
                        clock.Seek(firstObjectTime.Value);
                    return true;

                case GlobalAction.EditorPlayFromStart:
                    if (e.Repeat)
                        return false;

                    // Restart playback from beginning of track.
                    clock.Seek(0);
                    clock.Start();
                    return true;

                case GlobalAction.EditorTogglePause:
                    if (e.Repeat)
                        return false;

                    // Pause or resume.
                    if (clock.IsRunning)
                        clock.Stop();
                    else
                        clock.StartHeld();
                    return true;

                case GlobalAction.EditorSeekToEnd:
                    if (e.Repeat)
                        return false;

                    // Seek to last object time, or track end if already there.
                    // Note that in osu-stable subsequent presses when at track end won't return to last object.
                    // This has intentionally been changed to make it more useful.
                    if (!editorBeatmap.HitObjects.Any())
                    {
                        clock.Seek(clock.TrackLength);
                        return true;
                    }

                    double lastObjectTime = editorBeatmap.GetLastObjectTime();
                    clock.Seek(clock.CurrentTime == lastObjectTime ? clock.TrackLength : lastObjectTime);
                    return true;
            }

            return false;
        }

        public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
        {
            if (e.Action == GlobalAction.EditorTogglePause)
                clock.EndHeld();
        }

        public override void OnEntering(ScreenTransitionEvent e)
        {
            base.OnEntering(e);
            setUpTrack(seekToStart: true);
        }

        /// <summary>The working beatmap this editor works on, put aside while another screen is open on top of it.</summary>
        private WorkingBeatmap suspendedBeatmap;

        public override void OnResuming(ScreenTransitionEvent e)
        {
            base.OnResuming(e);

            // Before `setUpTrack()`, for the same reason `resetTrack()` comes before `refetchBeatmap()` when suspending.
            restoreSuspendedBeatmap();
            setUpTrack();
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            clock.EndHeld();

            currentScreen?.OnExiting(e);

            if (!ExitConfirmed)
            {
                // dialog overlay may not be available in visual tests.
                if (dialogOverlay == null)
                {
                    confirmExit();
                    return true;
                }

                // if the dialog is already displayed, block exiting until the user explicitly makes a decision.
                if (dialogOverlay.CurrentDialog is PromptForSaveDialog saveDialog)
                {
                    saveDialog.Flash();
                    return true;
                }

                if (isNewBeatmap || HasUnsavedChanges)
                {
                    updateSampleDisabledState();
                    dialogOverlay?.Push(new PromptForSaveDialog(confirmExit, confirmExitWithSave, cancelExit));
                    return true;
                }
            }

            realm.Write(r =>
            {
                var beatmap = r.Find<BeatmapInfo>(editorBeatmap.BeatmapInfo.ID);
                beatmap?.EditorTimestamp = clock.CurrentTime;

                // The grid subdivision is remembered for this map even when nothing was saved
                // (backlog 507): changing it alone is not an unsaved change, so leaving would
                // otherwise drop it. Only the local database row changes; the map file keeps the
                // value it was last saved with until the next save writes this one.
                beatmap?.BeatDivisor = beatDivisor.Value;
            });

            // `resetTrack()` MUST happen before `refetchBeatmap()`, because along other things, `refetchBeatmap()` causes a global working beatmap change,
            // which would cause `EditorClock` to reload the track and automatically reapply adjustments to it if not preceded by `resetTrack()`.
            resetTrack();

            // Leaving the editor from the review copy (which is never imported) leaves the reviewer's own copy current instead,
            // so song select never sees the copy.
            if (!switchingDifficulty && reviewSession?.LeavingEditor(editorBeatmap.BeatmapInfo) is BeatmapInfo ownBeatmap)
                Beatmap.Value = beatmapManager.GetWorkingBeatmap(ownBeatmap, true);
            else
                refetchBeatmap();

            // Every exit that goes ahead passes through here; a later editor of the visit takes the session over.
            detachReviewSession();

            if (dialogOverlay?.CurrentDialog is GoBackDialog or AudioChangedDialog or GoBackSetDialog)
                dialogOverlay.CurrentDialog.Hide();

            return base.OnExiting(e);
        }

        public override void OnSuspending(ScreenTransitionEvent e)
        {
            base.OnSuspending(e);

            clock.EndHeld();

            // `resetTrack()` MUST happen before `refetchBeatmap()`, because along other things, `refetchBeatmap()` causes a global working beatmap change,
            // which would cause `EditorClock` to reload the track and automatically reapply adjustments to it if not preceded by `resetTrack()`.
            resetTrack();
            suspendedBeatmap = Beatmap.Value;
            refetchBeatmap();
        }

        /// <summary>
        /// Goes back to the working beatmap this editor was on before another screen opened on top of it.
        /// </summary>
        /// <remarks>
        /// <see cref="refetchBeatmap"/> gives that other screen a fresh copy of the set. This editor still saves from its
        /// own copy, so a change made to the fresh one (the setup screen writes the other difficulties through the working
        /// beatmap) would be lost, and the next save would write the other difficulties' old file hashes back, which leaves
        /// them unable to find their files.
        /// </remarks>
        private void restoreSuspendedBeatmap()
        {
            var own = suspendedBeatmap;
            suspendedBeatmap = null;

            if (own == null || !own.BeatmapInfo.Equals(Beatmap.Value.BeatmapInfo))
                return;

            // A first submission stores the set's new online ID before the upload, and keeps it when the upload is refused.
            // Without it here the next save would write the missing ID back, and the next submission would make a second set.
            int onlineId = realm.Run(r => r.Find<BeatmapSetInfo>(own.BeatmapSetInfo.ID)?.OnlineID ?? -1);

            if (onlineId > 0)
                own.BeatmapSetInfo.OnlineID = onlineId;

            // The same for each difficulty: a lookup may have found them online since, although the submission looked failed. The next
            // submission would replace the online ones otherwise.
            realm.Run(r =>
            {
                foreach (var difficulty in own.BeatmapSetInfo.Beatmaps.Append(own.BeatmapInfo))
                {
                    var stored = r.Find<BeatmapInfo>(difficulty.ID);

                    if (stored == null || stored.OnlineID <= 0)
                        continue;

                    difficulty.OnlineID = stored.OnlineID;
                    difficulty.OnlineMD5Hash = stored.OnlineMD5Hash;
                    difficulty.LastOnlineUpdate = stored.LastOnlineUpdate;
                }
            });

            Beatmap.Value = own;
        }

        private void refetchBeatmap()
        {
            // To update the game-wide beatmap with any changes, perform a re-fetch on exit/suspend.
            // This is required as the editor makes its local changes via EditorBeatmap
            // (which are not propagated outwards to a potentially cached WorkingBeatmap).
            var refetchedBeatmap = beatmapManager.GetWorkingBeatmap(Beatmap.Value.BeatmapInfo, true);

            if (!(refetchedBeatmap is DummyWorkingBeatmap))
            {
                Logger.Log(@"Editor providing re-fetched beatmap post edit session");
                Beatmap.Value = refetchedBeatmap;
            }
        }

        private void confirmExitWithSave()
        {
            if (!attemptMutationOperation(Save))
            {
                cancelExit();
                return;
            }

            ExitConfirmed = true;
            this.Exit();
        }

        private void confirmExit()
        {
            // stop the track if playing to allow the parent screen to choose a suitable playback mode.
            Beatmap.Value.Track.Stop();

            if (isNewBeatmap)
            {
                // confirming exit without save means we should delete the new beatmap completely.
                if (playableBeatmap.BeatmapInfo.BeatmapSet != null)
                    beatmapManager.Delete(playableBeatmap.BeatmapInfo.BeatmapSet);

                // eagerly clear contents before restoring default beatmap to prevent value change callbacks from firing.
                ClearInternal();

                // in theory this shouldn't be required but due to EF core not sharing instance states 100%
                // MusicController is unaware of the changed DeletePending state.
                Beatmap.SetDefault();
            }

            ExitConfirmed = true;
            this.Exit();
        }

        /// <summary>
        /// Leaves the editor and then runs <paramref name="onExited"/>, going through the same
        /// "did you want to save your changes?" prompt (<see cref="PromptForSaveDialog"/>) that exiting the
        /// editor normally raises. For actions which take the user out of the editor without being an exit in
        /// their own right; currently the setup screen's beatdrop demo, which restarts the whole game so the
        /// startup intro can be heard on the map being edited.
        /// </summary>
        /// <remarks>
        /// The prompt comes first and nothing moves until the user has committed to leaving: cancelling it, or
        /// a save that fails, leaves the editor exactly as it was and never runs <paramref name="onExited"/>.
        /// That gate matters more for a restart than for an ordinary exit, since a restart discards the
        /// editor session for real.
        /// </remarks>
        public void PromptToSaveThenExit([NotNull] Action onExited)
        {
            if (ExitConfirmed)
                return;

            // As in OnExiting: an already-open prompt owns the decision.
            if (dialogOverlay?.CurrentDialog is PromptForSaveDialog saveDialog)
            {
                saveDialog.Flash();
                return;
            }

            // ...and there is nothing to ask about when there is nothing unsaved.
            if (dialogOverlay == null || !(isNewBeatmap || HasUnsavedChanges))
            {
                exitThen(confirmExit, onExited);
                return;
            }

            updateSampleDisabledState();
            dialogOverlay.Push(new PromptForSaveDialog(
                () => exitThen(confirmExit, onExited),
                () => exitThen(confirmExitWithSave, onExited),
                cancelExit));
        }

        private void exitThen(Action exit, Action onExited)
        {
            exit();

            // confirmExitWithSave bails out without exiting when the save fails.
            if (ExitConfirmed)
                onExited();
        }

        #region Clipboard support

        private EditorMenuItem copyMenuItem;
        private EditorMenuItem cloneMenuItem;
        private EditorMenuItem pasteMenuItem;
        private EditorMenuItem pasteTimingsMenuItem;

        private readonly BindableWithCurrent<bool> canCopy = new BindableWithCurrent<bool>();
        private readonly BindableWithCurrent<bool> canPaste = new BindableWithCurrent<bool>();
        private readonly BindableWithCurrent<bool> canPasteTimings = new BindableWithCurrent<bool>();
        private readonly BindableWithCurrent<bool> canReviewCopy = new BindableWithCurrent<bool>();
        private readonly BindableWithCurrent<bool> canReviewPaste = new BindableWithCurrent<bool>();
        private readonly BindableWithCurrent<LocalisableString> pasteLabel = new BindableWithCurrent<LocalisableString>(CommonStrings.Paste);

        /// <summary>
        /// Whether Copy and Paste act on the review being placed rather than the map (see <see cref="EditorScreen.HasReviewClipboard"/>).
        /// </summary>
        private bool usesReviewClipboard => isReviewLocked && currentScreen?.HasReviewClipboard == true;

        private void setUpClipboardActionAvailability()
        {
            canCopy.Current.BindValueChanged(_ => updateClipboardAvailability());
            canPaste.Current.BindValueChanged(_ => updateClipboardAvailability());
            canPasteTimings.Current.BindValueChanged(_ => updateClipboardAvailability());
            canReviewCopy.Current.BindValueChanged(_ => updateClipboardAvailability());
            canReviewPaste.Current.BindValueChanged(_ => updateClipboardAvailability());
            pasteLabel.Current.BindValueChanged(_ => updateClipboardAvailability());
            updateClipboardAvailability();
        }

        /// <summary>
        /// The Edit menu's clipboard items follow the current screen's availability; every one but Copy (which
        /// changes nothing) is also off while the editor is locked for a review, unless the screen copies and pastes
        /// what is placed then, which Copy and Paste do instead. They are off while two difficulties are compared too.
        /// </summary>
        private void updateClipboardAvailability()
        {
            bool review = usesReviewClipboard;

            copyMenuItem.Action.Disabled = review ? !canReviewCopy.Value : !canCopy.Value;
            cloneMenuItem.Action.Disabled = !canCopy.Value || isReviewLocked || isComparing;
            pasteMenuItem.Action.Disabled = review ? !canReviewPaste.Value : !canPaste.Value || isReviewLocked || isComparing;
            pasteTimingsMenuItem.Action.Disabled = !canPasteTimings.Value || isReviewLocked || isComparing;

            copyMenuItem.Text.Value = review ? currentScreen.ReviewCopyLabel : CommonStrings.Copy;
            pasteMenuItem.Text.Value = review ? currentScreen.ReviewPasteLabel : pasteLabel.Value;
        }

        private void rebindClipboardBindables()
        {
            canCopy.Current = currentScreen.CanCopy;
            canPaste.Current = currentScreen.CanPaste;
            canPasteTimings.Current = currentScreen.CanPasteTimings;
            canReviewCopy.Current = currentScreen.CanReviewCopy;
            canReviewPaste.Current = currentScreen.CanReviewPaste;
            pasteLabel.Current = currentScreen.PasteLabel;
            updateClipboardAvailability();
        }

        protected void Copy()
        {
            if (usesReviewClipboard)
                currentScreen.ReviewCopy();
            else
                currentScreen?.Copy();
        }

        protected void Clone()
        {
            // Avoid attempting to clone if copying is not available (as it may result in pasting something unexpected).
            if (!canCopy.Value || isReviewLocked || isComparing)
                return;

            // This is an initial implementation just to get an idea of how people used this function.
            // There are a couple of differences from type!beatstable's implementation which will require more work to match:
            // - The "clipboard" is not populated during the duplication process.
            // - The duplicated hitobjects are inserted after the original pattern (add one beat_length and then quantize using beat snap).
            // - The duplicated hitobjects are selected (but this is also applied for all paste operations so should be changed there).
            currentScreen?.Clone();
        }

        protected void Paste()
        {
            if (usesReviewClipboard)
                currentScreen.ReviewPaste();
            else if (!isReviewLocked && !isComparing)
                currentScreen?.Paste();
        }

        protected void PasteTimings()
        {
            if (!isReviewLocked && !isComparing)
                currentScreen?.PasteTimings();
        }

        #endregion

        /// <summary>
        /// Takes back the latest change to the map, or while locked for a review the latest change to the unsent flags.
        /// </summary>
        protected void Undo()
        {
            if (isReviewLocked)
                reviewSession?.UndoDraftChange();
            else if (!isComparing)
                changeHandler?.RestoreState(-1);
        }

        /// <summary>
        /// Makes the latest undone change to the map again, or while locked for a review the latest undone change to the unsent flags.
        /// </summary>
        protected void Redo()
        {
            if (isReviewLocked)
                reviewSession?.RedoDraftChange();
            else if (!isComparing)
                changeHandler?.RestoreState(1);
        }

        protected void DiscardUnsavedChanges()
        {
            if (!HasUnsavedChanges || isReviewLocked)
                return;

            // we're not doing this via `changeHandler` because `changeHandler` has limited number of undo actions
            // and therefore there's no guarantee that it even *has* the beatmap's last saved state in its history still.
            dialogOverlay.Push(new DiscardUnsavedChangesDialog(() =>
            {
                updateLastSavedHash(); // without this a second dialog will show (the standard "save unsaved changes" one that shows on exit).
                SwitchToDifficulty(editorBeatmap.BeatmapInfo);
            }));
        }

        /// <summary>
        /// Drops any unsaved changes and reloads the difficulty: through the usual confirmation when there are
        /// changes, at once when there are none. <paramref name="onConfirmed"/> runs only when the reload goes
        /// ahead, just before it starts, so it can prepare the editor that comes up next.
        /// </summary>
        public void DiscardAndReload([NotNull] Action onConfirmed)
        {
            if (!HasUnsavedChanges || dialogOverlay == null)
            {
                reload();
                return;
            }

            dialogOverlay.Push(new DiscardUnsavedChangesDialog(reload));

            void reload()
            {
                updateLastSavedHash(); // without this the exit would ask whether to save the changes being dropped.
                onConfirmed();

                // The reload comes back on Compose, where placing shows its banner, as starting a review from the tray
                // does, rather than on the screen it was asked from.
                var state = GetState();
                state.Mode = EditorScreenMode.Compose;

                switchingDifficulty = true;
                loader?.ScheduleSwitchToExistingDifficulty(editorBeatmap.BeatmapInfo, state);
            }
        }

        // not during a tap-timing pass, which writes back the lines it began with.
        private bool canGoBack => this.IsCurrentScreen() && reviewSession.IsOwner && !isReviewLocked && !RulesetAction.Armed.Value;

        private void goBack(APIBeatmapSetVersion version)
        {
            if (!canGoBack || dialogOverlay == null)
                return;

            var files = versionHistory.Files!;
            int onlineId = editorBeatmap.BeatmapInfo.OnlineID;
            string difficultyName = editorBeatmap.BeatmapInfo.DifficultyName;

            var newest = versionHistory.Rows.FirstOrDefault()?.Version;

            var dialog = new GoBackDialog(version.VersionNo, askForWholeSet);
            var cancellation = new CancellationTokenSource();

            dialog.State.BindValueChanged(state =>
            {
                if (state.NewValue == Visibility.Hidden)
                    cancellation.Cancel();
            });
            dialogOverlay.Push(dialog);

            Task.Run(async () =>
            {
                byte[] chart = await files.FindChartAsync(version, onlineId, difficultyName, cancellation.Token).ConfigureAwait(false);
                return (chart, audio: chart == null ? null : VersionFiles.AudioOf(version, chart));
            }, cancellation.Token).ContinueWith(task =>
            {
                // reading Exception marks it as observed.
                bool failed = task.Exception != null || task.IsCanceled;

                Schedule(() =>
                {
                    if (dialog.State.Value == Visibility.Hidden)
                        return;

                    if (failed)
                    {
                        dialog.Hide();
                        Logger.Log($@"Version {version.VersionNo} could not be read: {task.Exception}");
                        notifications?.Post(new SimpleErrorNotification { Text = VersionHistoryStrings.GoBackFailed(version.VersionNo) });
                        return;
                    }

                    var (chart, audio) = task.GetResultSafely();
                    dialog.Offer(chart == null ? null : () => ifStillAllowed(() => goBackThisDifficulty(version.VersionNo, chart, audio, askForWholeSet)));
                });
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);

            void askForWholeSet() => ifStillAllowed(() => dialogOverlay.Push(new GoBackSetDialog(version.VersionNo, () => ifStillAllowed(() => goBackWholeSet(files, version, newest)))));
        }

        // the map can be locked, or its owner signed out, while a dialog is open.
        private void ifStillAllowed(Action action)
        {
            if (canGoBack)
                action();
            else
                notifications?.Post(new SimpleNotification { Text = VersionHistoryStrings.GoBackRefused });
        }

        private void goBackWholeSet(VersionFiles files, APIBeatmapSetVersion version, [CanBeNull] APIBeatmapSetVersion newest)
        {
            var set = editorBeatmap.BeatmapInfo.BeatmapSet!;
            int onlineId = editorBeatmap.BeatmapInfo.OnlineID;
            string creator = api.LocalUser.Value.Username;

            this.Push(new GoBackScreen(version.VersionNo, restore, dropChangesAndSwitch));

            async Task<BeatmapInfo> restore(Action<float> progress, CancellationToken cancellationToken)
            {
                var restored = await new VersionRestore(files, beatmapManager, notifications).RunAsync(set, version, version == newest, creator, progress, cancellationToken, newest?.VersionNo)
                                                                                              .ConfigureAwait(false);

                // not on the update thread, whose realm can still be from before the IDs were given back.
                return restored.PerformRead(s => (s.Beatmaps.FirstOrDefault(b => b.OnlineID == onlineId) ?? s.Beatmaps.First()).Detach());
            }
        }

        // not during a tap-timing pass, as with going back.
        private bool canGetLatest => this.IsCurrentScreen() && reviewSession.WorksOnMap && !isReviewLocked && !RulesetAction.Armed.Value;

        /// <summary>
        /// Brings the local copy up to the latest version online (<see cref="GetLatestScreen"/>). Saves first when there is anything to save.
        /// </summary>
        internal void GetLatest()
        {
            if (!canGetLatest)
            {
                refuse();
                return;
            }

            commitPendingText();

            if (HasUnsavedChanges)
            {
                dialogOverlay.Push(new SaveRequiredPopupDialog(() => attemptMutationOperation(() =>
                {
                    // the map can be locked, or the player signed out, while the dialog is open.
                    if (!canGetLatest)
                    {
                        refuse();
                        return false;
                    }

                    if (!Save())
                        return false;

                    start();
                    return true;
                })));
            }
            else
                start();

            void start() => this.Push(new GetLatestScreen(editorBeatmap.BeatmapInfo, reviewSession.Given, reviewSession.IsOwner ? api.LocalUser.Value.Username : null, dropChangesAndSwitch));

            void refuse() => notifications?.Post(new SimpleNotification { Text = VersionHistoryStrings.GetLatestRefused });
        }

        private void goBackThisDifficulty(int version, byte[] chart, [CanBeNull] string audio, Action askForWholeSet)
        {
            if (RulesetBeatmapChangeHandler.HasChart(editorRuleset, editorBeatmap, chart))
            {
                notifications?.Post(new SimpleNotification { Text = VersionHistoryStrings.AlreadyTheSame(version) });
                return;
            }

            string currentAudio = Beatmap.Value.BeatmapSetInfo.GetFile(editorBeatmap.Metadata.AudioFile)?.File.Hash;

            // Unknown on either side is asked about too.
            if (audio != null && string.Equals(audio, currentAudio, StringComparison.OrdinalIgnoreCase))
                apply();
            else
                dialogOverlay.Push(new AudioChangedDialog(version, () => ifStillAllowed(apply), askForWholeSet));

            void apply() => RulesetBeatmapChangeHandler.ApplyState(editorBeatmap, chart, chartOnly: true);
        }

        protected void SetPreviewPointToCurrentTime()
        {
            if (isReviewLocked)
                return;

            editorBeatmap.PreviewTime.Value = (int)clock.CurrentTime;
        }

        private void setUpTrack(bool seekToStart = false)
        {
            clock.Stop();

            if (seekToStart)
            {
                double targetTime = 0;

                if (editorBeatmap.BeatmapInfo.EditorTimestamp != null)
                {
                    targetTime = editorBeatmap.BeatmapInfo.EditorTimestamp.Value;
                }
                else if (Beatmap.Value.Beatmap.HitObjects.Count > 0)
                {
                    // seek to one beat length before the first hitobject
                    targetTime = Beatmap.Value.Beatmap.HitObjects[0].StartTime;
                    targetTime -= Beatmap.Value.Beatmap.ControlPointInfo.TimingPointAt(targetTime).BeatLength;
                }

                clock.Seek(Math.Max(0, targetTime));
            }

            clock.BindAdjustments();
            musicController.TrackChanged += onTrackChanged;
        }

        private void resetTrack()
        {
            clock.Stop();
            clock.UnbindAdjustments();
            musicController.TrackChanged -= onTrackChanged;
        }

        private void onModeChanged(ValueChangedEvent<EditorScreenMode> e)
        {
            // Held on Compose while locked for a review with no review layer. Reverted here rather than by disabling the
            // bindable, which would throw for every writer (tabs, hotkeys, a restored state, the Timing menu).
            if (!canSwitchScreens && e.NewValue != EditorScreenMode.Compose)
            {
                Mode.Value = EditorScreenMode.Compose;
                return;
            }

            var lastScreen = currentScreen;

            lastScreen?.Hide();

            try
            {
                if ((currentScreen = screenContainer.SingleOrDefault(s => s.Type == e.NewValue)) != null)
                {
                    screenContainer.ChangeChildDepth(currentScreen, lastScreen?.Depth + 1 ?? 0);

                    currentScreen.Show();
                    return;
                }

                switch (e.NewValue)
                {
                    case EditorScreenMode.SongSetup:
                        currentScreen = new SetupScreen();
                        break;

                    case EditorScreenMode.Timing:
                        currentScreen = new Timing.TimingScreen();
                        break;

                    case EditorScreenMode.Compose:
                        // Rulesets with their own editing surface (e.g. type!beat's lyric timeline)
                        // supply a whole compose screen.
                        var composeRuleset = editorBeatmap.BeatmapInfo.Ruleset;
                        currentScreen = composeRuleset.CreateInstance().CreateEditorComposeScreen()
                                        ?? throw new InvalidOperationException($"{composeRuleset} does not provide an editor compose screen.");
                        break;

                    default:
                        throw new InvalidOperationException("Editor menu bar switched to an unsupported mode");
                }

                screenContainer.LoadComponentAsync(currentScreen, newScreen =>
                {
                    if (newScreen == currentScreen)
                    {
                        screenContainer.Add(newScreen);
                        newScreen.Show();
                    }
                });
            }
            finally
            {
                if (Mode.Value != EditorScreenMode.Compose)
                    ComposerFocusMode.Value = false;

                updateScreenArea();
                updateSampleDisabledState();
                rebindClipboardBindables();
            }
        }

        /// <summary>
        /// Forces a reload of the compose screen after significant configuration changes.
        /// </summary>
        public void ReloadComposeScreen()
        {
            screenContainer.SingleOrDefault(s => s.Type == EditorScreenMode.Compose)?.RemoveAndDisposeImmediately();

            // If not currently on compose screen, the reload will happen on next mode change.
            // That said, control points *can* change on compose screen (e.g. via undo), so we have to handle that case too.
            if (Mode.Value == EditorScreenMode.Compose)
                Mode.TriggerChange();
        }

        [CanBeNull]
        private ScheduledDelegate playbackDisabledDebounce;

        /// <summary>
        /// How long autosave waits after a change for the next one, so a burst of edits is saved once.
        /// </summary>
        public const double AUTOSAVE_DELAY = 1000;

        private Bindable<bool> editorAutosave;

        private ScheduledDelegate pendingAutosave;

        /// <summary>
        /// With autosave on (File menu, off by default), a change is saved once the map has been still for
        /// <see cref="AUTOSAVE_DELAY"/>, quietly: no toast, which would otherwise follow every edit.
        /// </summary>
        private void scheduleAutosave()
        {
            pendingAutosave?.Cancel();

            if (editorAutosave?.Value != true)
                return;

            pendingAutosave = Scheduler.AddDelayed(autosave, AUTOSAVE_DELAY);
        }

        private void autosave()
        {
            if (editorAutosave?.Value != true || !canSave || isReviewLocked || !HasUnsavedChanges)
                return;

            // Another save, export or submission is under way, or an edit is still open (a drag being held, whose
            // half-moved state is not a change yet): try again once it has had a moment.
            if (MutationTracker.InProgress.Value || changeHandler?.TransactionActive == true)
            {
                scheduleAutosave();
                return;
            }

            attemptMutationOperation(() => save(announce: false));
        }

        private EditorScreenSwitcherControl screenSwitcher;

        private ScreenArea screenArea;

        /// <summary>
        /// While a review is being placed, the setup and timing screens take no keys. Compose has its own read-only state,
        /// which keeps its keyboard working for selecting, seeking and playback.
        /// </summary>
        private void updateScreenArea() => screenArea.KeyboardBlocked = isReviewLocked && Mode.Value != EditorScreenMode.Compose;

        private void updateSampleDisabledState()
        {
            bool shouldDisableSamples = clock.SeekingOrStopped.Value
                                        || Mode.Value != EditorScreenMode.Compose
                                        || editorBeatmap.UpdateInProgress.Value
                                        || dialogOverlay?.CurrentDialog != null;

            playbackDisabledDebounce?.Cancel();

            if (shouldDisableSamples)
            {
                samplePlaybackDisabled.Value = true;
            }
            else
            {
                // Debounce re-enabling arbitrarily high enough to avoid flip-flopping during beatmap updates
                // or rapid user seeks.
                playbackDisabledDebounce = Scheduler.AddDelayed(() => samplePlaybackDisabled.Value = false, 50);
            }
        }

        private void seekControlPoint(int direction)
        {
            // In the case of a backwards seek while playing, it can be hard to jump before a timing point.
            // Adding some lenience here makes it more user-friendly.
            double seekLenience = clock.IsRunning ? 1000 * ((IAdjustableClock)clock).Rate : 0;

            ControlPoint found = direction < 1
                ? editorBeatmap.ControlPointInfo.AllControlPoints.LastOrDefault(p => p.Time < clock.CurrentTime - seekLenience)
                : editorBeatmap.ControlPointInfo.AllControlPoints.FirstOrDefault(p => p.Time > clock.CurrentTime);

            if (found != null)
                clock.Seek(found.Time);
        }

        private void seekHitObject(int direction)
        {
            var found = direction < 1
                ? editorBeatmap.HitObjects.LastOrDefault(p => p.StartTime < clock.CurrentTimeAccurate)
                : editorBeatmap.HitObjects.FirstOrDefault(p => p.StartTime > clock.CurrentTimeAccurate);

            if (found != null)
                clock.SeekSmoothlyTo(found.StartTime);
        }

        private void seekSamplePoint(int direction)
        {
            double currentTime = clock.CurrentTimeAccurate;

            // Check if we are currently inside a hit object with node samples, if so seek to the next node sample point
            var current = direction < 1
                ? editorBeatmap.HitObjects.LastOrDefault(p => p is IHasRepeats r && p.StartTime < currentTime && r.EndTime >= currentTime)
                : editorBeatmap.HitObjects.LastOrDefault(p => p is IHasRepeats r && p.StartTime <= currentTime && r.EndTime > currentTime);

            if (current != null)
            {
                // Find the next node sample point
                var r = (IHasRepeats)current;
                double[] nodeSamplePointTimes = new double[r.RepeatCount + 3];

                nodeSamplePointTimes[0] = current.StartTime;
                // The sample point for the main samples is sandwiched between the head and the first repeat
                nodeSamplePointTimes[1] = current.StartTime + r.Duration / r.SpanCount() / 2;

                for (int i = 0; i < r.SpanCount(); i++)
                {
                    nodeSamplePointTimes[i + 2] = current.StartTime + r.Duration * (i + 1) / r.SpanCount();
                }

                double found = direction < 1
                    ? nodeSamplePointTimes.Last(p => p < currentTime)
                    : nodeSamplePointTimes.First(p => p > currentTime);

                clock.SeekSmoothlyTo(found);
            }
            else
            {
                if (direction < 1)
                {
                    current = editorBeatmap.HitObjects.LastOrDefault(p => p.StartTime < currentTime);
                    if (current != null)
                        clock.SeekSmoothlyTo(current is IHasRepeats r ? r.EndTime : current.StartTime);
                }
                else
                {
                    current = editorBeatmap.HitObjects.FirstOrDefault(p => p.StartTime > currentTime);
                    if (current != null)
                        clock.SeekSmoothlyTo(current.StartTime);
                }
            }

            // Show the sample edit popover at the current time
            ShowSampleEditPopoverRequested?.Invoke(clock.CurrentTimeAccurate);
        }

        private void seek(UIEvent e, int direction)
        {
            double amount = e.ShiftPressed ? 4 : 1;

            bool trackPlaying = clock.IsRunning;

            if (trackPlaying)
            {
                // generally users are not looking to perform tiny seeks when the track is playing.
                // this multiplication undoes the division that will be applied in the underlying seek operation.
                // scale by BPM to keep the seek amount constant across all BPMs.
                var timingPoint = editorBeatmap.ControlPointInfo.TimingPointAt(clock.CurrentTimeAccurate);
                amount *= beatDivisor.Value * (timingPoint.BPM / 120);
            }

            if (!trackPlaying)
                amount *= timingSettings.BeatMultiplier.Value;

            if (direction < 1)
                clock.SeekBackward(!trackPlaying && timingSettings.SnapToGrid.Value, amount);
            else
                clock.SeekForward(!trackPlaying && timingSettings.SnapToGrid.Value, amount);
        }

        private void updateLastSavedHash()
        {
            lastSavedHash = changeHandler?.CurrentStateHash;
        }

        private IEnumerable<MenuItem> createFileMenuItems()
        {
            yield return newDifficultyMenuItem = createDifficultyCreationMenu();
            yield return createDifficultySwitchMenu();
            yield return new OsuMenuItemSpacer();
            yield return deleteDifficultyMenuItem = new EditorMenuItem(EditorStrings.DeleteDifficulty, MenuItemType.Destructive, deleteDifficulty)
            {
                Action = { Disabled = Beatmap.Value.BeatmapSetInfo.Beatmaps.Count < 2 }
            };
            yield return new OsuMenuItemSpacer();

            var save = new EditorMenuItem(WebCommonStrings.ButtonsSave, MenuItemType.Standard, () => attemptMutationOperation(Save)) { Hotkey = new Hotkey(PlatformAction.Save) };
            saveRelatedMenuItems.Add(save);
            yield return save;

            yield return new ToggleMenuItem(EditorStrings.Autosave)
            {
                State = { BindTarget = editorAutosave },
            };

            yield return discardChangesMenuItem = new EditorMenuItem(GlobalActionKeyBindingStrings.EditorDiscardUnsavedChanges, MenuItemType.Destructive, DiscardUnsavedChanges)
            {
                Hotkey = new Hotkey(GlobalAction.EditorDiscardUnsavedChanges)
            };

            var export = createExportMenu();
            saveRelatedMenuItems.AddRange(export.Items);
            yield return export;

            if (RuntimeInfo.IsDesktop)
            {
                var externalEdit = new EditorMenuItem(EditorStrings.EditExternally, MenuItemType.Standard, editExternally)
                {
                    Hotkey = new Hotkey(GlobalAction.EditorEditExternally)
                };
                saveRelatedMenuItems.Add(externalEdit);
                yield return externalEdit;
            }

            // No legacy-ruleset gate here (unlike lazer): the only ruleset is type!beat and the
            // server accepts exactly its native format.
            if (api.Endpoints.BeatmapSubmissionServiceUrl != null)
            {
                var upload = new EditorMenuItem(EditorStrings.SubmitBeatmap, MenuItemType.Standard, submitBeatmap)
                {
                    Hotkey = new Hotkey(GlobalAction.EditorSubmitBeatmap)
                };
                saveRelatedMenuItems.Add(upload);
                yield return upload;
            }

            yield return versionHistoryMenuItem = new EditorMenuItem(VersionHistoryStrings.MenuItem, MenuItemType.Standard, () => versionHistory.Show());

            saveRelatedMenuItems.Add(getLatestMenuItem = new EditorMenuItem(VersionHistoryStrings.GetLatest, MenuItemType.Standard, GetLatest));
            yield return getLatestMenuItem;

            yield return new OsuMenuItemSpacer();
            yield return new EditorMenuItem(CommonStrings.Exit, MenuItemType.Standard, this.Exit);
        }

        private EditorMenuItem createExportMenu()
        {
            // type!beat maps store as the "type!beat file format" .osu; only the native
            // (.typb) export archives the stored files verbatim. The legacy (.osz) export
            // re-encodes through LegacyBeatmapEncoder, which cannot represent the [Lyrics]
            // section, so it is intentionally omitted here.
            var exportItems = new List<MenuItem>
            {
                new EditorMenuItem(EditorStrings.ExportForEditing, MenuItemType.Standard, () => runExport(manager => manager.Export(Beatmap.Value.BeatmapSetInfo))),
            };

            return new EditorMenuItem(CommonStrings.Export) { Items = exportItems };
        }

        /// <summary>
        /// Exports the set's files to a folder for other programs to change, and imports them back once the mapper is done
        /// (<see cref="ExternalEditScreen"/>). Saves first when there is anything to save.
        /// </summary>
        private void editExternally()
        {
            if (isReviewLocked)
                return;

            commitPendingText();

            if (HasUnsavedChanges)
            {
                dialogOverlay.Push(new SaveRequiredPopupDialog(() => attemptMutationOperation(() =>
                {
                    if (!Save())
                        return false;

                    startEdit();
                    return true;
                })));
            }
            else
                startEdit();

            void startEdit() => this.Push(new ExternalEditScreen());
        }

        private void submitBeatmap()
        {
            if (isReviewLocked)
                return;

            if (api.State.Value != APIState.Online)
            {
                loginOverlay?.Show();
                return;
            }

            commitPendingText();

            // Checked on the LIVE editor state, so a mapper who has just romanised the last word is
            // let through without saving first; the save prompt below still follows. The other
            // difficulties are checked as they were saved.
            // Of somebody else's map only the player's own difficulties go up, and what the set shares is the owner's. Whose each is
            // may not be known (the reviews were not read): then the server decides.
            LocalisableString? check = isOthersMap && (reviewSession.IsCollaborator || reviewSession.List == null)
                ? SubmissionSetCheck.CheckOwn(editorBeatmap, Beatmap.Value.BeatmapSetInfo, b => beatmapManager.GetWorkingBeatmap(b).Beatmap, b => reviewSession.IsOwnDifficulty(b.OnlineID))
                : SubmissionSetCheck.Check(editorBeatmap, Beatmap.Value.BeatmapSetInfo, b => beatmapManager.GetWorkingBeatmap(b).Beatmap, api.LocalUser.Value.Username);

            if (check is LocalisableString refusal)
            {
                notifications?.Post(new SimpleNotification
                {
                    Text = refusal,
                });
                return;
            }

            if (HasUnsavedChanges)
            {
                dialogOverlay.Push(new SaveRequiredPopupDialog(() => attemptMutationOperation(() =>
                {
                    if (!Save())
                        return false;

                    startSubmission();
                    return true;
                })));
            }
            else
            {
                startSubmission();
            }

            void startSubmission()
            {
                // The audio content rule (MP3, Ogg Vorbis or WAV by content), the early copy of the
                // server's upload check. Checked here, after any save and before the submission screen,
                // because that screen's first request creates (or reshapes) the set server-side: a set
                // refused later would already have been given an online ID it can never use.
                if (SubmissionAudioCheck.Check(Beatmap.Value.BeatmapSetInfo, storage.GetStorageForDirectory(@"files")) is string audioRefusal)
                {
                    notifications?.Post(new SimpleNotification
                    {
                        Text = audioRefusal,
                    });
                    return;
                }

                this.Push(new BeatmapSubmissionScreen(reviewSession));
            }
        }

        private void runExport(Func<BeatmapManager, Task> exportAction)
        {
            if (isReviewLocked)
                return;

            if (HasUnsavedChanges)
            {
                dialogOverlay.Push(new SaveRequiredPopupDialog(() => attemptAsyncMutationOperation(() =>
                {
                    if (!Save())
                        return Task.CompletedTask;

                    return exportAction.Invoke(beatmapManager);
                })));
            }
            else
            {
                attemptAsyncMutationOperation(() => exportAction(beatmapManager));
            }
        }

        /// <summary>
        /// Beatmaps of the currently edited set, grouped by ruleset and ordered by difficulty.
        /// </summary>
        private IOrderedEnumerable<IGrouping<RulesetInfo, BeatmapInfo>> groupedOrderedBeatmaps => Beatmap.Value.BeatmapSetInfo.Beatmaps
                                                                                                         .OrderBy(b => b.StarRating)
                                                                                                         .GroupBy(b => b.Ruleset)
                                                                                                         .OrderBy(group => group.Key);

        private void deleteDifficulty()
        {
            if (isReviewLocked || isGivenDifficulty)
                return;

            if (dialogOverlay == null)
                delete();
            else
                dialogOverlay.Push(new DeleteDifficultyConfirmationDialog(playableBeatmap.BeatmapInfo.DifficultyName, editorBeatmap.HitObjects.Count, delete));

            void delete()
            {
                BeatmapInfo difficultyToDelete = playableBeatmap.BeatmapInfo;

                var difficultiesBeforeDeletion = groupedOrderedBeatmaps.SelectMany(g => g).ToList();

                // if the difficulty being currently deleted has unsaved changes,
                // the editor exit flow would prompt for save *after* this method has done its thing.
                // this is generally undesirable and also ends up leaving the user in a broken state.
                // therefore, just update the last saved hash to make the exit flow think the deleted beatmap is not dirty,
                // so that it will not show the save dialog on exit.
                updateLastSavedHash();

                beatmapManager.DeleteDifficultyImmediately(difficultyToDelete);

                int deletedIndex = difficultiesBeforeDeletion.IndexOf(difficultyToDelete);
                // of note, we're still working with the cloned version, so indices are all prior to deletion.
                BeatmapInfo nextToShow = difficultiesBeforeDeletion[deletedIndex == 0 ? 1 : deletedIndex - 1];

                Beatmap.Value = beatmapManager.GetWorkingBeatmap(nextToShow);

                SwitchToDifficulty(nextToShow);
            }
        }

        private EditorMenuItem createDifficultyCreationMenu()
        {
            var rulesetItems = new List<MenuItem>();

            foreach (var ruleset in rulesets.AvailableRulesets)
                rulesetItems.Add(new EditorMenuItem(ruleset.Name, MenuItemType.Standard, () => CreateNewDifficulty(ruleset)));

            saveRelatedMenuItems.AddRange(rulesetItems);

            return new EditorMenuItem(EditorStrings.CreateNewDifficulty) { Items = rulesetItems };
        }

        protected internal void CreateNewDifficulty(RulesetInfo rulesetInfo)
        {
            if (isReviewLocked || isGivenDifficulty)
                return;

            if (isNewBeatmap)
            {
                dialogOverlay.Push(new SaveRequiredPopupDialog(() => attemptMutationOperation(() =>
                {
                    if (!Save())
                        return false;

                    CreateNewDifficulty(rulesetInfo);
                    return true;
                })));

                return;
            }

            if (!rulesetInfo.Equals(editorBeatmap.BeatmapInfo.Ruleset))
            {
                switchToNewDifficulty(rulesetInfo, false);
                return;
            }

            dialogOverlay.Push(new CreateNewDifficultyDialog(createCopy => switchToNewDifficulty(rulesetInfo, createCopy)));
        }

        private void switchToNewDifficulty(RulesetInfo rulesetInfo, bool createCopy)
        {
            switchingDifficulty = true;
            loader?.ScheduleSwitchToNewDifficulty(editorBeatmap.BeatmapInfo, rulesetInfo, createCopy, GetState(rulesetInfo));
        }

        private EditorMenuItem createDifficultySwitchMenu()
        {
            var difficultyItems = new List<MenuItem>();

            foreach (var rulesetBeatmaps in groupedOrderedBeatmaps)
            {
                if (difficultyItems.Count > 0)
                    difficultyItems.Add(new OsuMenuItemSpacer());

                foreach (var beatmap in rulesetBeatmaps)
                {
                    bool isCurrentDifficulty = playableBeatmap.BeatmapInfo.Equals(beatmap);
                    var difficultyMenuItem = new DifficultyMenuItem(beatmap, isCurrentDifficulty, SwitchToDifficulty);
                    difficultyItems.Add(difficultyMenuItem);
                }
            }

            // Ensure difficulty names are updated when modified in the editor.
            // Maybe we could trigger less often but this seems to work well enough.
            editorBeatmap.SaveStateTriggered += () =>
            {
                foreach (var beatmapInfo in Beatmap.Value.BeatmapSetInfo.Beatmaps)
                {
                    var menuItem = difficultyItems.OfType<DifficultyMenuItem>().FirstOrDefault(i => i.BeatmapInfo.Equals(beatmapInfo));
                    menuItem?.Text.Value = string.IsNullOrEmpty(beatmapInfo.DifficultyName) ? "(unnamed)" : beatmapInfo.DifficultyName;
                }
            };

            return new EditorMenuItem(EditorStrings.ChangeDifficulty) { Items = difficultyItems };
        }

        /// <summary>
        /// The other difficulties of the set, to compare the open one with. Greyed out when there are none.
        /// </summary>
        private EditorMenuItem createCompareMenu()
        {
            var items = groupedOrderedBeatmaps.SelectMany(group => group)
                                              .Where(beatmap => !playableBeatmap.BeatmapInfo.Equals(beatmap))
                                              .Select(beatmap => new CompareMenuItem(beatmap, ToggleComparison))
                                              .ToArray();

            Comparison.Other.BindValueChanged(other =>
            {
                foreach (var item in items)
                    item.State.Value = item.BeatmapInfo.Equals(other.NewValue);
            }, true);

            // Not during a tap-timing pass, which writes back the lines it began with.
            RulesetAction.Armed.BindValueChanged(armed =>
            {
                foreach (var item in items)
                    item.Action.Disabled = armed.NewValue;
            }, true);

            return new EditorMenuItem("Compare") { Items = items };
        }

        /// <summary>
        /// Compares the open difficulty with <paramref name="other"/> on the compose screen, or stops when it already is.
        /// </summary>
        internal void ToggleComparison(BeatmapInfo other)
        {
            if (other.Equals(Comparison.Other.Value))
            {
                Comparison.Other.Value = null;
                return;
            }

            commitPendingText();

            Mode.Value = EditorScreenMode.Compose;
            Comparison.Other.Value = other;
        }

        public void SwitchToDifficulty(BeatmapInfo nextBeatmap)
        {
            switchingDifficulty = true;
            loader?.ScheduleSwitchToExistingDifficulty(nextBeatmap, GetState(nextBeatmap.Ruleset));
        }

        private void cancelExit()
        {
            updateSampleDisabledState();

            // The switch (if one was asking) is not happening: this editor stays, and a later exit is a real one again.
            switchingDifficulty = false;
            loader?.CancelPendingDifficultySwitch();
        }

        public Task<bool> SaveAndReload(bool withDialog = true)
        {
            var tcs = new TaskCompletionSource<bool>();

            void performReload()
            {
                bool reloadedSuccessfully = attemptMutationOperation(() =>
                {
                    if (!Save()) return false;

                    SwitchToDifficulty(editorBeatmap.BeatmapInfo);
                    return true;
                });
                tcs.SetResult(reloadedSuccessfully);
            }

            if (withDialog)
            {
                dialogOverlay.Push(new SaveAndReloadEditorDialog(
                    reload: performReload,
                    cancel: () => tcs.SetResult(false)));
            }
            else
            {
                performReload();
            }

            return tcs.Task;
        }

        public bool HandleTimestamp(string timestamp, bool notifyOnError = false)
        {
            if (!EditorTimestampParser.TryParse(timestamp, out var timeSpan, out string selection))
            {
                if (notifyOnError)
                {
                    Schedule(() => notifications?.Post(new SimpleErrorNotification
                    {
                        Icon = FontAwesome.Solid.ExclamationTriangle,
                        Text = EditorStrings.FailedToParseEditorLink
                    }));
                }

                return false;
            }

            editorBeatmap.SelectedHitObjects.Clear();

            if (clock.IsRunning)
                clock.Stop();

            double position = timeSpan.Value.TotalMilliseconds;

            if (string.IsNullOrEmpty(selection))
            {
                clock.SeekSmoothlyTo(position);
                return true;
            }

            // Seek to the next closest HitObject instead
            HitObject nextObject = editorBeatmap.HitObjects.FirstOrDefault(x => x.StartTime >= position);

            if (nextObject != null)
                position = nextObject.StartTime;

            clock.SeekSmoothlyTo(position);

            Mode.Value = EditorScreenMode.Compose;
            return true;
        }

        public double SnapTime(double time, double? referenceTime)
        {
            if (!timingSettings.SnapToGrid.Value || editorBeatmap.ControlPointInfo.TimingPoints.Count == 0)
                return time;

            return timingSettings.BeatMultiplier.Value == 1
                ? editorBeatmap.SnapTime(time, referenceTime)
                : timingSettings.Snap(time, editorBeatmap.ControlPointInfo, beatDivisor.Value);
        }

        public double GetBeatLengthAtTime(double referenceTime) => editorBeatmap.GetBeatLengthAtTime(referenceTime);

        public int BeatDivisor => beatDivisor.Value;

        BeatmapInfo IEditorReviewHost.ReviewBeatmap => editorBeatmap.BeatmapInfo;

        BeatmapSetInfo IEditorReviewHost.ReviewBeatmapSet => Beatmap.Value.BeatmapSetInfo;

        BeatmapInfo IEditorReviewHost.ReviewComparedBeatmap => isComparing ? Comparison.Other.Value : null;

        void IEditorReviewHost.CommitPendingText() => commitPendingText();

        void IEditorReviewHost.ExitWithoutSaving(Action onExited)
        {
            if (ExitConfirmed)
                return;

            updateLastSavedHash(); // without this the exit would ask whether to save the changes being dropped.
            exitThen(confirmExit, onExited);
        }

        string IEditorReviewHost.EncodeCurrentState()
        {
            if (changeHandler is not RulesetBeatmapChangeHandler)
                return null;

            using (var stream = new MemoryStream())
            {
                RulesetBeatmapChangeHandler.WriteState(editorRuleset, editorBeatmap, stream);
                stream.Seek(0, SeekOrigin.Begin);

                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    return reader.ReadToEnd();
            }
        }

        void IEditorReviewHost.ApplyUnsavedState(string encoded)
        {
            if (changeHandler is not RulesetBeatmapChangeHandler)
                return;

            RulesetBeatmapChangeHandler.ApplyState(editorBeatmap, new UTF8Encoding(false).GetBytes(encoded), withEditorSettings: true);
        }

        // Scheduled: the session may ask while this editor is still coming up (attaching), which is too early to leave it.
        void IEditorReviewHost.SwitchWithoutSaving(BeatmapInfo target) => Schedule(() => switchWithoutSaving(target));

        /// <summary>
        /// How often a switch that waits for a dialog to be answered looks again.
        /// </summary>
        private const double switch_wait_interval = 100;

        private void switchWithoutSaving(BeatmapInfo target)
        {
            if (ExitConfirmed)
                return;

            // A dialog is up (the save prompt of an exit, say, when the review copy arrives meanwhile). Its answer could still
            // leave this editor or keep it, and leaving it now would be blocked half way by the prompt, with the unsaved changes
            // already marked saved. So the switch waits for the answer: once it is given, the switch goes ahead, unless the
            // answer was to leave, in which case there is nothing left to switch.
            if (dialogOverlay?.CurrentDialog != null)
            {
                Scheduler.AddDelayed(() => switchWithoutSaving(target), switch_wait_interval);
                return;
            }

            dropChangesAndSwitch(target); // the caller has held the unsaved changes.
        }

        // not scheduled: under another screen, nothing this editor schedules would run.
        private void dropChangesAndSwitch(BeatmapInfo target)
        {
            updateLastSavedHash(); // without this the switch would ask about the unsaved changes.

            // Comes back on Compose, where placing shows its banner.
            var state = GetState(target.Ruleset);
            state.Mode = EditorScreenMode.Compose;

            switchingDifficulty = true;
            loader?.ScheduleSwitchToExistingDifficulty(target, state);
        }

        /// <summary>
        /// Shows a review of the set being edited, its flags and the first of them, where the editor is.
        /// </summary>
        /// <returns>Whether this editor is on that set.</returns>
        public bool ShowReview(int setId, long reviewId, bool withAnswered = false)
        {
            if (Beatmap.Value.BeatmapSetInfo.OnlineID != setId)
                return false;

            reviewSession.ShowReview(reviewId, withAnswered);
            return true;
        }

        /// <summary>
        /// Reads the reviews again, which say whose each difficulty is, if this editor is on that set.
        /// </summary>
        public void RefreshReviews(int setId)
        {
            if (Beatmap.Value.BeatmapSetInfo.OnlineID == setId)
                reviewSession.Refresh();
        }

        // Scheduled for the same reason as a switch: the review may be in hand while this editor is still attaching.
        void IEditorReviewHost.ShowFlags(double? time) => Schedule(() =>
        {
            Mode.Value = EditorScreenMode.Compose;

            if (time is double at)
                clock.Seek(at);
        });

        void IEditorReviewHost.SwitchToFlags(BeatmapInfo target, double? time) => Schedule(() => switchToFlags(target, time));

        private void switchToFlags(BeatmapInfo target, double? time)
        {
            if (ExitConfirmed)
                return;

            // As for a switch without saving: a dialog that is up is answered first.
            if (dialogOverlay?.CurrentDialog != null)
            {
                Scheduler.AddDelayed(() => switchToFlags(target, time), switch_wait_interval);
                return;
            }

            var state = GetState(target.Ruleset);
            state.Mode = EditorScreenMode.Compose;
            state.Time = time ?? state.Time;

            switchingDifficulty = true;
            loader?.ScheduleSwitchToExistingDifficulty(target, state);
        }

        IReviewChangeConverter IEditorReviewHost.CreateReviewChangeConverter() => editorRuleset?.CreateReviewChangeConverter();

        IBindable<EditorScreenMode> IEditorReviewSurface.Mode => Mode;

        EditorScreen IEditorReviewSurface.CurrentScreen => currentScreen;

        Drawable IEditorReviewSurface.ScreenArea => screenContainer;

        Drawable IEditorReviewSurface.TabLabelFor(EditorScreenMode mode) => screenSwitcher.TabLabelFor(mode);

        ControlPointInfo IBeatSyncProvider.ControlPoints => editorBeatmap.ControlPointInfo;
        IClock IBeatSyncProvider.Clock => clock;
        ChannelAmplitudes IHasAmplitudes.CurrentAmplitudes => Beatmap.Value.TrackLoaded ? Beatmap.Value.Track.CurrentAmplitudes : ChannelAmplitudes.Empty;

        private partial class BeatmapEditorToast : Toast
        {
            public BeatmapEditorToast(LocalisableString value, string beatmapDisplayName)
                : base(InputSettingsStrings.EditorSection, value)
            {
                ExtraText = beatmapDisplayName;
            }
        }

        #region Preview

        /// <summary>How much the editor grows as it gives way to a preview, and a preview shrinks from as it comes in: song select's background reveal.</summary>
        private const float preview_reveal_scale = 1.2f;

        private Container editorContent;
        private Container previewLayer;
        private Drawable preview;

        /// <summary>
        /// Puts <paramref name="content"/> in the whole editor's place once it has loaded, until <see cref="HidePreview"/>. The editor
        /// grows and fades away as song select's screen does when a held press reveals its background, and the content comes in as
        /// that screen comes back. It takes no input, so a drag that brought it up keeps going.
        /// </summary>
        public void ShowPreview(Drawable content)
        {
            HidePreview();

            preview = content;

            LoadComponentAsync(content, loaded =>
            {
                // Hidden again before it was ready.
                if (preview != loaded)
                {
                    loaded.Dispose();
                    return;
                }

                loaded.Anchor = Anchor.Centre;
                loaded.Origin = Anchor.Centre;
                loaded.RelativeSizeAxes = Axes.Both;
                loaded.Width = preview_reveal_scale;
                loaded.Scale = new Vector2(preview_reveal_scale);
                loaded.Alpha = 0;
                previewLayer.Add(loaded);

                loaded.ResizeWidthTo(1, 500, Easing.OutQuint);
                loaded.ScaleTo(1, 500, Easing.OutQuint);
                loaded.FadeIn(500, Easing.OutQuint);

                editorContent.ResizeWidthTo(preview_reveal_scale, 600, Easing.OutQuint);
                editorContent.ScaleTo(preview_reveal_scale, 600, Easing.OutQuint);
                editorContent.FadeOut(200, Easing.OutQuint);
            });
        }

        /// <summary>Takes the preview <see cref="ShowPreview"/> put up away again, the same way round, and brings the editor back.</summary>
        public void HidePreview()
        {
            var shown = preview;
            preview = null;

            // Still loading, it is dropped when it is ready.
            if (shown?.Parent == null)
                return;

            shown.ResizeWidthTo(preview_reveal_scale, 600, Easing.OutQuint);
            shown.ScaleTo(preview_reveal_scale, 600, Easing.OutQuint);
            shown.FadeOut(200, Easing.OutQuint).Expire();

            editorContent.ResizeWidthTo(1, 500, Easing.OutQuint);
            editorContent.ScaleTo(1, 500, Easing.OutQuint);
            editorContent.FadeIn(500, Easing.OutQuint);
        }

        /// <summary>Whether a preview is up in the editor's place (test support).</summary>
        internal bool PreviewShown => preview?.Parent != null;

        /// <summary>The editor's content, which gives way to a preview (test support).</summary>
        internal Drawable EditorContent => editorContent;

        /// <summary>Where a preview goes: over the editor, taking no input.</summary>
        private partial class PreviewLayer : Container
        {
            public PreviewLayer()
            {
                RelativeSizeAxes = Axes.Both;
            }

            public override bool PropagatePositionalInputSubTree => false;
            public override bool PropagateNonPositionalInputSubTree => false;
        }

        #endregion

        /// <summary>
        /// Where the screens are drawn. While <see cref="KeyboardBlocked"/>, no key reaches anything on them, and anything on
        /// them that takes focus (a text box focusing itself as its screen opens) loses it before the next key can arrive.
        /// Without both, a hovered slider or dropdown would take the arrow keys, and a focused text box everything typed.
        /// </summary>
        private partial class ScreenArea : Container
        {
            public bool KeyboardBlocked;

            private InputManager inputManager;

            public override bool PropagateNonPositionalInputSubTree => !KeyboardBlocked && base.PropagateNonPositionalInputSubTree;

            protected override void LoadComplete()
            {
                base.LoadComplete();
                inputManager = GetContainingInputManager();
            }

            // After the children, so a focus taken in their update, or scheduled after it, is gone by the next frame's input.
            protected override void UpdateAfterChildren()
            {
                base.UpdateAfterChildren();

                if (!KeyboardBlocked || inputManager?.FocusedDrawable is not Drawable focused)
                    return;

                for (var parent = focused.Parent; parent != null; parent = parent.Parent)
                {
                    if (parent == this)
                    {
                        GetContainingFocusManager()?.ChangeFocus(null);
                        return;
                    }
                }
            }
        }

        private partial class ScreenContainer : Container<EditorScreen>
        {
            public new Task LoadComponentAsync<TLoadable>([NotNull] TLoadable component, Action<TLoadable> onLoaded = null, CancellationToken cancellation = default, Scheduler scheduler = null)
                where TLoadable : Drawable
                => base.LoadComponentAsync(component, onLoaded, cancellation, scheduler);
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Screens;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Overlays;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.ImportLyrics
{
    /// <summary>
    /// The in-app "import a song" flow: drop or choose an audio file and a lyrics file, confirm artist/title,
    /// choose the song's languages (one or more, picked as in the editor's song setup),
    /// and the ruleset's <see cref="ILyricMapImporter"/> aligns + packages an .osz which is then
    /// imported. Files arrive via <see cref="AddFiles"/> (routed by <see cref="LyricImportManager"/>
    /// from global file drops), or from clicking a slot. Esc cancels an in-flight import, killing the aligner process tree.
    ///
    /// <para>The LYRICS slot is optional. With audio alone the import skips the aligner and produces
    /// a BLANK map (audio + metadata, no lyric lines) whose words and timing are then authored in
    /// the editor; the button says so before it is pressed.</para>
    /// </summary>
    public partial class ImportLyricsScreen : OsuScreen
    {
        public override bool HideOverlaysOnEnter => true;

        /// <summary>
        /// The estimated vocals choice's label (backlog 354), shared with the editor's re-align so the two
        /// places say the same thing. Only meaningful with automatic alignment, so it is disabled without it.
        /// </summary>
        public const string ESTIMATED_VOCALS_LABEL = "estimated vocals (when the aligned words come out wrong, e.g. screamed or effect-heavy vocals)";

        /// <summary>
        /// Tooltip on the greyed-out automatic alignment choice when the local auto-aligner is not
        /// installed (backlog 409). The path is the one the settings overlay shows: the "Experimental"
        /// section, its "Lyric timing" heading, where the install button sits.
        /// </summary>
        public const string ALIGNER_NOT_INSTALLED_TOOLTIP = "Install the local auto-aligner in " + LocalAlignerVersion.SETTINGS_PATH + " to use automatic alignment";

        /// <summary>As <see cref="ALIGNER_NOT_INSTALLED_TOOLTIP"/>, for an install that never finished (the button there reads "Repair").</summary>
        public const string ALIGNER_NEEDS_REPAIR_TOOLTIP = "The local auto-aligner's install is incomplete. Repair it in " + LocalAlignerVersion.SETTINGS_PATH + " to use automatic alignment";

        /// <summary>As <see cref="ALIGNER_NOT_INSTALLED_TOOLTIP"/>, for a build with no aligner installer at all (headless, tests).</summary>
        public const string ALIGNER_UNAVAILABLE_TOOLTIP = "The local auto-aligner is not available in this build";

        /// <summary>
        /// The server aligner opt-in's label (backlog 413), worded by the owner: the server is for a
        /// player who cannot run the local aligner, not a faster or better default.
        /// </summary>
        public const string SERVER_ALIGNER_LABEL = "use server aligner (only use if you can't run the local one!)";

        /// <summary>Tooltip on the greyed-out server aligner choice for a guest: every server-align route needs a login.</summary>
        public const string SERVER_ALIGNER_SIGN_IN_TOOLTIP = "Sign in to use the server aligner";

        /// <summary>
        /// Appended to the greyed-out automatic alignment choice's tooltip (backlogs 409/410), so a
        /// player who cannot fix the local aligner learns the server option exists.
        /// </summary>
        public const string SERVER_ALIGNER_ALTERNATIVE = "Or tick \"use server aligner\" below to time the words on the type!beat server instead";

        /// <summary>As <see cref="SERVER_ALIGNER_ALTERNATIVE"/>, for a guest, who has to sign in first.</summary>
        public const string SERVER_ALIGNER_ALTERNATIVE_GUEST = "Or sign in and tick \"use server aligner\" below to time the words on the type!beat server instead";

        /// <summary>
        /// The isolate vocals choice's label (backlog 414): separate the vocals with local Demucs, so the
        /// editor's vocals waveform has a stem. Since aligner version 12 Demucs is an install of its own
        /// and an alignment no longer isolates the vocals, so the choice applies to every import.
        /// </summary>
        public const string ISOLATE_VOCALS_LABEL = "isolate vocals into a separate waveform";

        /// <summary>The greyed-out isolate vocals choice's tooltip when Demucs is not installed.</summary>
        public const string ISOLATE_VOCALS_NEEDS_DEMUCS_TOOLTIP = "Isolating the vocals needs Demucs. Install it in " + LocalAlignerVersion.SETTINGS_PATH;

        /// <summary>The greyed-out isolate vocals choice's tooltip when Demucs's install never finished.</summary>
        public const string ISOLATE_VOCALS_DEMUCS_NEEDS_REPAIR_TOOLTIP = "Demucs's install did not finish. Repair it in " + LocalAlignerVersion.SETTINGS_PATH + " to isolate the vocals";

        /// <summary>The greyed-out isolate vocals choice's tooltip in a build that cannot install Demucs.</summary>
        public const string ISOLATE_VOCALS_UNAVAILABLE_TOOLTIP = "Isolating the vocals is unavailable in this build";

        /// <summary>
        /// Why the isolate vocals choice cannot run, as its tooltip, or null when it can: local Demucs is
        /// installed. Neither the aligner nor a login matters (the separation is Demucs's, and local).
        /// </summary>
        public static string? IsolateVocalsUnavailableReason(ILocalAlignerManager? manager)
        {
            if (manager == null)
                return ISOLATE_VOCALS_UNAVAILABLE_TOOLTIP;

            if (manager.DemucsInstalled)
                return null;

            return manager.DemucsNeedsRepair ? ISOLATE_VOCALS_DEMUCS_NEEDS_REPAIR_TOOLTIP : ISOLATE_VOCALS_NEEDS_DEMUCS_TOOLTIP;
        }

        [Resolved]
        private OsuGameBase game { get; set; } = null!;

        [Resolved]
        private GameHost host { get; set; } = null!;

        [Resolved(CanBeNull = true)]
        private ILyricMapImporter? importer { get; set; }

        [Resolved(CanBeNull = true)]
        private IDialogOverlay? dialogOverlay { get; set; }

        // Cached by typebeat.Desktop beside the importer; absent in headless scenes.
        [Resolved(CanBeNull = true)]
        private ILocalAlignerManager? alignerManager { get; set; }

        [Resolved(CanBeNull = true)]
        private BeatmapManager? beatmaps { get; set; }

        [Resolved(CanBeNull = true)]
        private IAPIProvider? api { get; set; }

        [Cached]
        private OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Purple);

        private readonly string[] initialFiles;

        private string? audioPath;
        private string? lyricsPath;

        private FileSlot audioSlot = null!;
        private FileSlot lyricsSlot = null!;
        private LabelledTextBox artistBox = null!;
        private LabelledTextBox titleBox = null!;
        private FormMultiEnumDropdown<BeatmapLanguage> languageDropdown = null!;
        private TooltipCheckbox automaticAlignmentCheckbox = null!;
        private OsuTextFlowContainer timingWarning = null!;
        private TooltipCheckbox serverAlignerCheckbox = null!;
        private OsuCheckbox estimatedVocalsCheckbox = null!;
        private TooltipCheckbox isolateVocalsCheckbox = null!;
        private RoundedButton importButton = null!;
        private OsuScrollContainer scroll = null!;
        private OsuSpriteText statusText = null!;
        private ImportProgressDisplay progressDisplay = null!;
        private Container contentContainer = null!;

        private CancellationTokenSource? importCancellation;
        private bool importing;
        private bool exitConfirmed;

        /// <summary>Set once an import has succeeded, for the moment until the screen closes.</summary>
        private bool closing;

        /// <summary>Set while a slot's system file dialog is open, so a second click does not open another.</summary>
        private bool choosingFile;

        /// <summary>The stored "use server aligner" choice; null when the build has nowhere to keep it.</summary>
        private Bindable<bool>? serverAlignerPreference;

        private IBindable<APIState>? apiState;

        /// <summary>Whether the last availability pass saw a login, so a fresh login re-reads the stored choice.</summary>
        private bool? lastSignedIn;

        /// <summary>Set while <see cref="refreshAlignerAvailability"/> drives the checkboxes, so its own writes are not taken for the player's choice.</summary>
        private bool refreshingAligners;

        /// <summary>Why the aligner and Demucs cannot run, as the choices show it.</summary>
        private (string? Aligner, string? Demucs) shownReasons;

        private (string? Aligner, string? Demucs) unavailableReasons() => (AlignerUnavailableReason(alignerManager), IsolateVocalsUnavailableReason(alignerManager));

        /// <summary>
        /// The stored "isolate vocals" choice (on by default), or a screen-local stand-in when the
        /// build has nowhere to keep it, so the screen always has the player's choice to come back to.
        /// Null only until LoadComplete.
        /// </summary>
        private Bindable<bool>? isolateVocalsPreference;

        /// <summary>As <see cref="refreshingAligners"/>, for <see cref="refreshIsolateVocals"/>.</summary>
        private bool refreshingIsolateVocals;

        public ImportLyricsScreen(params string[] initialFiles)
        {
            this.initialFiles = initialFiles;
        }

        [BackgroundDependencyLoader]
        private void load(OsuColour osuColour)
        {
            InternalChild = new PopoverContainer
            {
                RelativeSizeAxes = Axes.Both,
                Child = contentContainer = new Container
                {
                    Masking = true,
                    CornerRadius = 10,
                    RelativeSizeAxes = Axes.Both,
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Size = new Vector2(0.7f, 0.85f),
                    Children = new Drawable[]
                    {
                        new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = colourProvider.Background4,
                        },
                        scroll = new OsuScrollContainer
                        {
                            RelativeSizeAxes = Axes.Both,
                            Padding = new MarginPadding { Horizontal = 50, Vertical = 40 },
                            Child = new FillFlowContainer
                            {
                                RelativeSizeAxes = Axes.X,
                                AutoSizeAxes = Axes.Y,
                                Direction = FillDirection.Vertical,
                                Spacing = new Vector2(0, 16),
                                Children = new Drawable[]
                                {
                                    new OsuSpriteText
                                    {
                                        Text = "import a song",
                                        Font = OsuFont.TorusAlternate.With(size: 32, weight: FontWeight.SemiBold),
                                    },
                                    new OsuTextFlowContainer(t => t.Font = OsuFont.Default.With(size: 16))
                                    {
                                        RelativeSizeAxes = Axes.X,
                                        AutoSizeAxes = Axes.Y,
                                        Text = "drop an audio file (.mp3/.ogg/.wav) or video (.mp4, needs ffmpeg) in the game window, "
                                               + "plus a lyrics file (.txt/.lrc/.elrc/.ttml)",
                                        Colour = colourProvider.Content2,
                                    },
                                    audioSlot = new FileSlot("audio", "drop .mp3 / .ogg / .wav / .mp4", LyricImportExtensions.AUDIO.Concat(LyricImportExtensions.VIDEO).ToArray())
                                    {
                                        Action = () => chooseFile(audioSlot, "audio"),
                                    },
                                    lyricsSlot = new FileSlot("lyrics (optional)", "drop .txt / .lrc / .elrc / .ttml", LyricImportExtensions.LYRICS)
                                    {
                                        Action = () => chooseFile(lyricsSlot, "lyrics"),
                                    },
                                    artistBox = new LabelledTextBox { Label = "artist" },
                                    titleBox = new LabelledTextBox { Label = "title" },
                                    // The editor's song setup picker (backlog 472), rules and all (backlog 562): a SET of
                                    // languages, toggled one click at a time with the menu left open, Unspecified as the
                                    // empty selection rather than an item, and Instrumental excluding every language and
                                    // vice versa (BeatmapLanguageExtensions.Toggle). The import needs at least one.
                                    languageDropdown = new FormMultiEnumDropdown<BeatmapLanguage>
                                    {
                                        Caption = "language",
                                        Items = BeatmapLanguageExtensions.DisplayOrder,
                                        EmptyText = BeatmapLanguage.Unspecified.GetLocalisableDescription(),
                                        SelectionText = languages => languages.ToDisplayText(),
                                        ToggleRule = BeatmapLanguageExtensions.Toggle,
                                    },
                                    automaticAlignmentCheckbox = new TooltipCheckbox
                                    {
                                        RelativeSizeAxes = Axes.X,
                                        LabelText = "automatic alignment",
                                        Current = { Value = false },
                                    },
                                    timingWarning = new OsuTextFlowContainer(t => t.Font = OsuFont.Default.With(size: 24, weight: FontWeight.Bold))
                                    {
                                        RelativeSizeAxes = Axes.X,
                                        AutoSizeAxes = Axes.Y,
                                        Text = BeatmapSubmissionStrings.TimingDisclaimer,
                                        Colour = osuColour.Red1,
                                    },
                                    serverAlignerCheckbox = new TooltipCheckbox
                                    {
                                        RelativeSizeAxes = Axes.X,
                                        LabelText = SERVER_ALIGNER_LABEL,
                                        Current = { Value = false },
                                    },
                                    estimatedVocalsCheckbox = new OsuCheckbox
                                    {
                                        RelativeSizeAxes = Axes.X,
                                        LabelText = ESTIMATED_VOCALS_LABEL,
                                        Current = { Value = false },
                                    },
                                    isolateVocalsCheckbox = new TooltipCheckbox
                                    {
                                        RelativeSizeAxes = Axes.X,
                                        LabelText = ISOLATE_VOCALS_LABEL,
                                        Current = { Value = true },
                                    },
                                    importButton = new RoundedButton
                                    {
                                        Text = "import",
                                        RelativeSizeAxes = Axes.X,
                                        Height = 50,
                                        Action = startImport,
                                        Enabled = { Value = false },
                                    },
                                    statusText = new OsuSpriteText
                                    {
                                        Text = importer == null ? "lyric import is unavailable in this build" : string.Empty,
                                        Colour = colourProvider.Content2,
                                        Font = OsuFont.Default.With(size: 15),
                                    },
                                    progressDisplay = new ImportProgressDisplay { Alpha = 0 },
                                }
                            }
                        }
                    }
                }
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            languageDropdown.SelectedValues.BindValueChanged(_ =>
            {
                // A lyrics file in an older encoding is read in the one of its language, and so are the names in it.
                if (lyricsPath != null && (artistBox.Current.Value, titleBox.Current.Value) == guessedMetadata)
                    guessMetadata();

                updateImportButton();
            });

            isolateVocalsPreference = importer?.IsolateVocalsPreference ?? new Bindable<bool>(true);

            // Only the player's own clicks are remembered: greying the choice out, or showing it ticked
            // under local automatic alignment, is the screen's doing and leaves the stored choice alone.
            isolateVocalsCheckbox.Current.BindValueChanged(isolate =>
            {
                if (!refreshingIsolateVocals)
                    isolateVocalsPreference.Value = isolate.NewValue;
            });

            // Estimated vocals only change how the aligner runs, so without automatic alignment there is
            // nothing for them to change: the choice goes dead (and off) rather than being silently ignored.
            automaticAlignmentCheckbox.Current.BindValueChanged(auto =>
            {
                if (!auto.NewValue)
                    estimatedVocalsCheckbox.Current.Value = false;
                estimatedVocalsCheckbox.Current.Disabled = !auto.NewValue;
                timingWarning.Alpha = auto.NewValue ? 1 : 0;

                // The server aligner is a way of doing automatic alignment, so turning automatic
                // alignment off turns it off too (and that is remembered: the player chose it).
                if (!auto.NewValue && serverAlignerCheckbox.Current.Value && !serverAlignerCheckbox.Current.Disabled)
                    serverAlignerCheckbox.Current.Value = false;

                refreshIsolateVocals();
            }, true);

            serverAlignerPreference = importer?.ServerAlignerPreference;

            serverAlignerCheckbox.Current.BindValueChanged(server =>
            {
                if (refreshingAligners)
                    return;

                if (serverAlignerPreference != null)
                    serverAlignerPreference.Value = server.NewValue;

                refreshAlignerAvailability();
            });

            if (api != null)
            {
                apiState = api.State.GetBoundCopy();
                apiState.BindValueChanged(_ => Schedule(refreshAlignerAvailability));
            }

            refreshAlignerAvailability();

            // The settings open over this screen, and what is installed there shows here without leaving it.
            Scheduler.AddDelayed(() =>
            {
                if (!importing && unavailableReasons() != shownReasons)
                    refreshAlignerAvailability();
            }, 1000, true);

            AddFiles(initialFiles);
        }

        /// <summary>The automatic alignment choice, exposed for tests.</summary>
        internal OsuCheckbox AutomaticAlignment => automaticAlignmentCheckbox;

        /// <summary>The estimated vocals choice, exposed for tests.</summary>
        internal OsuCheckbox EstimatedVocals => estimatedVocalsCheckbox;

        /// <summary>The server aligner opt-in, exposed for tests.</summary>
        internal OsuCheckbox ServerAligner => serverAlignerCheckbox;

        /// <summary>The isolate vocals choice, exposed for tests.</summary>
        internal OsuCheckbox IsolateVocals => isolateVocalsCheckbox;

        /// <summary>The picked languages, in pick order, exposed for tests.</summary>
        internal Bindable<IReadOnlyList<BeatmapLanguage>> Languages => languageDropdown.SelectedValues;

        /// <summary>The language picker, exposed for tests (its <c>Toggle</c> applies the same rule a click does).</summary>
        internal FormMultiDropdown<BeatmapLanguage> LanguageDropdown => languageDropdown;

        /// <summary>The import button, exposed for tests.</summary>
        internal RoundedButton ImportButton => importButton;

        /// <summary>
        /// Why automatic alignment cannot run here, as the tooltip that tells the player what to do
        /// about it; null when the local auto-aligner is installed, ready and the version this build
        /// ships. Only an installed aligner can time words, so without one the import would fail
        /// AFTER the player pressed it. An installed one whose version does not match, older or newer,
        /// is refused by the importer too (backlog 410), so it greys the choice out the same way, with
        /// both versions and the place to update it (<see cref="LocalAlignerVersion.Advice(ILocalAlignerManager)"/>).
        /// </summary>
        public static string? AlignerUnavailableReason(ILocalAlignerManager? manager)
        {
            if (manager == null)
                return ALIGNER_UNAVAILABLE_TOOLTIP;

            if (manager.IsInstalled)
                return LocalAlignerVersion.Advice(manager);

            return manager.NeedsRepair ? ALIGNER_NEEDS_REPAIR_TOOLTIP : ALIGNER_NOT_INSTALLED_TOOLTIP;
        }

        /// <summary>
        /// The greyed-out automatic alignment choice's tooltip: why the LOCAL aligner cannot run
        /// (<see cref="AlignerUnavailableReason"/>), then the server option as the alternative.
        /// </summary>
        public static string AutomaticAlignmentTooltip(string localReason, bool signedIn)
            => $"{localReason} {(signedIn ? SERVER_ALIGNER_ALTERNATIVE : SERVER_ALIGNER_ALTERNATIVE_GUEST)}";

        /// <summary>
        /// Sets both alignment choices from what can run. Re-read on entry, on resume, whenever the
        /// login changes and whenever the server choice is ticked, so a player who installs or updates
        /// from settings, or signs in, and comes back finds the choices as they now stand.
        ///
        /// <para>The SERVER choice (backlog 413) needs a login: a guest sees it greyed out and unticked
        /// with a tooltip saying so, and the stored choice is left alone, so it comes back ticked on the
        /// next signed-in visit. Ticked, it ticks and enables automatic alignment however the local
        /// aligner stands (backlogs 409/410 gate only the LOCAL path).</para>
        ///
        /// <para>Otherwise automatic alignment is greyed out (and unticked) while the local auto-aligner
        /// is not installed or does not match this build's version, with a tooltip saying where to fix
        /// it and naming the server option. The checkbox's own value binding then keeps the estimated
        /// vocals choice off and disabled with it.</para>
        /// </summary>
        private void refreshAlignerAvailability()
        {
            if (refreshingAligners)
                return;

            refreshingAligners = true;
            shownReasons = unavailableReasons();

            try
            {
                bool signedIn = api?.IsLoggedIn == true;
                var server = serverAlignerCheckbox.Current;

                server.Disabled = false;

                if (!signedIn)
                {
                    server.Value = false;
                    server.Disabled = true;
                    serverAlignerCheckbox.TooltipText = SERVER_ALIGNER_SIGN_IN_TOOLTIP;
                }
                else
                {
                    if (lastSignedIn != true)
                        server.Value = serverAlignerPreference?.Value ?? false;

                    serverAlignerCheckbox.TooltipText = default;
                }

                lastSignedIn = signedIn;

                string? reason = AlignerUnavailableReason(alignerManager);
                var automatic = automaticAlignmentCheckbox.Current;

                automatic.Disabled = false;

                if (server.Value)
                {
                    automatic.Value = true;
                    automaticAlignmentCheckbox.TooltipText = default;
                }
                else if (reason != null)
                {
                    automatic.Value = false;
                    automatic.Disabled = true;
                    automaticAlignmentCheckbox.TooltipText = AutomaticAlignmentTooltip(reason, signedIn);
                }
                else
                    automaticAlignmentCheckbox.TooltipText = default;
            }
            finally
            {
                refreshingAligners = false;
            }

            refreshIsolateVocals();
        }

        /// <summary>
        /// Sets the isolate vocals choice (backlog 414) from what can run. The separation is local
        /// DEMUCS's (aligner version 12: installed on its own, and an alignment no longer isolates
        /// anything), so it greys out (and shows unticked) while Demucs is not installed
        /// (<see cref="IsolateVocalsUnavailableReason"/>), with that reason as its tooltip and no server
        /// alternative, since the server never sends a stem. Otherwise it is the player's remembered
        /// choice, whatever the alignment choices. None of these writes reaches the stored choice.
        /// </summary>
        private void refreshIsolateVocals()
        {
            // The automatic alignment binding runs once before LoadComplete has the preference.
            if (refreshingIsolateVocals || isolateVocalsPreference == null)
                return;

            refreshingIsolateVocals = true;

            try
            {
                var isolate = isolateVocalsCheckbox.Current;
                string? reason = IsolateVocalsUnavailableReason(alignerManager);

                isolate.Disabled = false;

                if (reason != null)
                {
                    isolate.Value = false;
                    isolate.Disabled = true;
                    isolateVocalsCheckbox.TooltipText = reason;
                }
                else
                {
                    isolate.Value = isolateVocalsPreference.Value;
                    isolateVocalsCheckbox.TooltipText = default;
                }
            }
            finally
            {
                refreshingIsolateVocals = false;
            }
        }

        /// <summary>
        /// Assigns each path to the audio or lyrics slot by extension (update thread). Called on entry
        /// with any files the screen was opened for and again for each subsequent drop while current.
        /// While an import runs the screen takes none: it closes when that is done, and they would go with it.
        /// </summary>
        public void AddFiles(IEnumerable<string> paths)
        {
            if (importing || closing)
                return;

            foreach (string path in paths)
            {
                if (LyricImportExtensions.IsAudio(path))
                    setAudio(path);
                else if (LyricImportExtensions.IsLyrics(path))
                    setLyrics(path);
            }

            updateImportButton();
        }

        /// <summary>
        /// Lets the player pick the file of a clicked slot, in the system's file dialog, or in the game's own file browser
        /// where there is none. What they pick is taken as if they had dropped it.
        /// </summary>
        private void chooseFile(FileSlot slot, string kind)
        {
            if (choosingFile || importing || closing)
                return;

            choosingFile = OpenSystemFileDialog(kind, slot.Extensions, path => Schedule(() =>
            {
                choosingFile = false;

                if (path != null)
                    AddFiles(new[] { path });
            }), () => Schedule(() =>
            {
                choosingFile = false;
                slot.BrowseInGame(path => AddFiles(new[] { path }));
            }));

            if (!choosingFile)
                slot.BrowseInGame(path => AddFiles(new[] { path }));
        }

        /// <summary>As <see cref="IO.SystemFileDialog.Open"/>, replaceable by tests.</summary>
        protected virtual bool OpenSystemFileDialog(string filterName, string[] extensions, Action<string?> closed, Action failed)
            => IO.SystemFileDialog.Open(host, filterName, extensions, closed, failed);

        /// <summary>The artist and title the last guess left in the boxes. While they still hold it, another file is guessed afresh.</summary>
        private (string Artist, string Title) guessedMetadata;

        private void setAudio(string path)
        {
            audioPath = path;
            audioSlot.SetFile(System.IO.Path.GetFileName(path));
            guessMetadata();
        }

        private void setLyrics(string path)
        {
            lyricsPath = path;
            lyricsSlot.SetFile(System.IO.Path.GetFileName(path));
            guessMetadata();
        }

        /// <summary>Fills in the artist and title from the chosen files, unless the player has written their own.</summary>
        private void guessMetadata()
        {
            if (importer == null || string.IsNullOrEmpty(audioPath))
                return;

            (string Artist, string Title) entered = (artistBox.Current.Value, titleBox.Current.Value);

            if (entered != guessedMetadata && (!string.IsNullOrEmpty(entered.Artist) || !string.IsNullOrEmpty(entered.Title)))
                return;

            (string artist, string title) = importer.GuessArtistTitle(audioPath, lyricsPath, BeatmapLanguageExtensions.PrimaryOf(languageDropdown.SelectedValues.Value));
            artistBox.Current.Value = artist;
            titleBox.Current.Value = title;
            guessedMetadata = (artistBox.Current.Value, titleBox.Current.Value);
        }

        /// <summary>
        /// Audio alone is enough to import: without lyrics the result is a blank map. The button
        /// and the status line both say which of the two is about to happen, so "no lyrics" is a
        /// deliberate choice rather than something the user discovers afterwards.
        /// </summary>
        private void updateImportButton()
        {
            bool blank = string.IsNullOrEmpty(lyricsPath);

            importButton.Enabled.Value = !importing
                                         && importer != null
                                         && !string.IsNullOrEmpty(audioPath)
                                         && languageDropdown.SelectedValues.Value.Count > 0;

            importButton.Text = blank ? "import (blank map, no lyrics)" : "import";

            if (importing)
                return;

            if (importer == null)
                statusText.Text = "lyric import is unavailable in this build";
            else if (!string.IsNullOrEmpty(audioPath) && languageDropdown.SelectedValues.Value.Count == 0)
                statusText.Text = "select the song's language to import";
            else
                statusText.Text = string.Empty;
        }

        private float heightBelowButton;

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            // What is still missing, the progress and the error stand below the button, where most screens end. They come into sight as they appear.
            float height = statusText.DrawHeight + (progressDisplay.IsPresent ? progressDisplay.DrawHeight : 0);

            if (height > heightBelowButton)
                scroll.ScrollToEnd();

            heightBelowButton = height;
        }

        private void startImport()
        {
            if (importing || importer == null || string.IsNullOrEmpty(audioPath)
                          || languageDropdown.SelectedValues.Value.Count == 0)
                return;

            // The aligner (or the login) may have gone since the screen last looked. Re-reading it here
            // unticks the choice when it cannot run, so automatic alignment is only asked for when it
            // can and no path reaches the importer's "not installed" error.
            refreshAlignerAvailability();

            importing = true;
            updateImportButton();

            string artist = string.IsNullOrWhiteSpace(artistBox.Current.Value) ? "Unknown" : artistBox.Current.Value;
            string title = string.IsNullOrWhiteSpace(titleBox.Current.Value) ? "Imported Map" : titleBox.Current.Value;
            bool useAutomaticAlignment = automaticAlignmentCheckbox.Current.Value;
            bool useServerAligner = useAutomaticAlignment && serverAlignerCheckbox.Current.Value;
            AlignerVocalMode vocalMode = useAutomaticAlignment && estimatedVocalsCheckbox.Current.Value ? AlignerVocalMode.Estimated : AlignerVocalMode.Aligned;
            // As shown: off while the local aligner cannot run, on under local automatic alignment
            // (whose own stem the importer keeps without separating again), else the player's choice.
            bool isolateVocals = isolateVocalsCheckbox.Current.Value;
            // The whole pick, in pick order: the map's metadata carries all of it, and the importer reads the
            // primary wherever it needs one language. The list is replaced on every toggle, never mutated, so
            // handing it to the background task is safe.
            IReadOnlyList<BeatmapLanguage> languages = languageDropdown.SelectedValues.Value;

            var cancellation = importCancellation = new CancellationTokenSource();

            statusText.Text = string.Empty;
            progressDisplay.Reset();
            progressDisplay.FadeIn(200, Easing.OutQuint);
            report(string.IsNullOrEmpty(lyricsPath) ? "starting import (blank map)" : "starting import");

            // Task.Run, not Task.Factory.StartNew with an async lambda: that returns a Task<Task>
            // whose inner task nothing observes.
            Task.Run(async () =>
            {
                LyricImportResult result;

                try
                {
                    result = await importer.BuildOszAsync(audioPath, lyricsPath, artist, title,
                        line => Schedule(() => report(line)), cancellation.Token, useAutomaticAlignment, languages, vocalMode, useServerAligner,
                        isolateVocals).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    result = LyricImportResult.Fail(e.Message);
                }

                if (!result.Success || result.OszPath == null)
                {
                    Schedule(() => finishFailure(result.Error));
                    return;
                }

                // The import half fails the same way as the build: a throw here must not leave the
                // screen importing, with the button disabled and the exit prompting about it.
                try
                {
                    Schedule(() => report("importing beatmap"));

                    if (beatmaps != null)
                    {
                        // An import that fails does not throw: it posts its notification and returns no set. The
                        // global file route returns nothing either way, so this goes to the beatmap manager directly,
                        // through the same notification path.
                        var sets = (await beatmaps.ImportReturningSets(result.OszPath).ConfigureAwait(false)).ToArray();

                        if (sets.Length == 0)
                        {
                            Schedule(() => finishFailure(null));
                            return;
                        }

                        // The estimated vocals choice is remembered on the imported SET (realm user data,
                        // never in the package), so the editor's re-align runs the same way. Aligned is every
                        // set's default.
                        if (vocalMode != AlignerVocalMode.Aligned)
                        {
                            foreach (var set in sets)
                                beatmaps.SetAlignerVocalMode(set.ID, vocalMode);
                        }
                    }
                    else
                        await game.Import(result.OszPath).ConfigureAwait(false);

                    // The import SUMMARY (backlog 330): words the romaniser could not spell. The
                    // screen slides away on success, so it is raised as a notification that outlives
                    // it rather than as a line on the progress panel alone.
                    if (!string.IsNullOrEmpty(result.Notice))
                        Logger.Log($@"[import] {result.Notice}", LoggingTarget.Runtime, LogLevel.Important);

                    Schedule(finishSuccess);
                }
                catch (Exception e)
                {
                    Schedule(() => finishFailure(e.Message));
                }
                finally
                {
                    deletePackage(result.OszPath);
                }
            });
        }

        /// <summary>
        /// Deletes the package of an import that has ended, and the folder that was made for it. The game's importer has taken
        /// the package away already where it imported it.
        /// </summary>
        private static void deletePackage(string oszPath)
        {
            try
            {
                System.IO.File.Delete(oszPath);
                // Only ever an empty folder.
                System.IO.Directory.Delete(System.IO.Path.GetDirectoryName(oszPath)!);
            }
            catch (Exception e)
            {
                Logger.Log($@"[import] left the package behind: {e.Message}");
            }
        }

        /// <summary>
        /// Routes one raw pipeline line to the progress panel (which summarises it to a stage label
        /// and a bar). The verbatim line still goes to the log: the display deliberately drops
        /// filenames, model names and chunk counters, and those are what a failed import is debugged
        /// with. Lines carrying only a counter are skipped to keep the log readable.
        /// </summary>
        private void report(string? line)
        {
            if (!string.IsNullOrWhiteSpace(line) && ImportProgressParser.ParseProgress(line) == null)
                Logger.Log($@"[import] {line.Trim()}");

            progressDisplay.Report(line);
        }

        private void finishSuccess()
        {
            importing = false;
            closing = true;
            progressDisplay.Complete();

            // Give the final tick and its sample a moment to land before the screen slides away.
            Scheduler.AddDelayed(() =>
            {
                closing = false;

                if (this.IsCurrentScreen())
                    this.Exit();
            }, 700);
        }

        private void finishFailure(string? error)
        {
            importing = false;
            // Deliberately not LogLevel.Important: that would raise a toast on top of the error the
            // failed stage row is already showing.
            Logger.Log($@"[import] failed: {error}");
            progressDisplay.Fail(error);
            scroll.ScrollToEnd();
            updateImportButton();
        }

        public override void OnEntering(ScreenTransitionEvent e)
        {
            base.OnEntering(e);

            contentContainer.ScaleTo(0.95f).ScaleTo(1, 300, Easing.OutQuint);
            this.FadeInFromZero(300);
        }

        public override void OnResuming(ScreenTransitionEvent e)
        {
            base.OnResuming(e);
            refreshAlignerAvailability();
        }

        public override bool OnExiting(ScreenExitEvent e)
        {
            // An import in flight, especially a multi-minute alignment run (local, or a server job that
            // may be queued), shouldn't be torn down by a stray Esc without asking. Nothing running ->
            // leave freely.
            if (importing && !exitConfirmed && dialogOverlay != null)
            {
                if (dialogOverlay.CurrentDialog is not ConfirmCancelImportDialog)
                    dialogOverlay.Push(new ConfirmCancelImportDialog(confirmExit));

                return true; // block the exit until the user decides
            }

            // Leaving for real: cancel the token, which kills any local aligner process tree, or
            // withdraws the server job (a DELETE), so nothing burns minutes on a result nobody will
            // collect and the player's one server job slot frees at once.
            importCancellation?.Cancel();

            contentContainer.ScaleTo(0.95f, 300, Easing.OutQuint);
            this.FadeOut(300, Easing.OutQuint);

            return base.OnExiting(e);
        }

        private void confirmExit()
        {
            exitConfirmed = true;
            this.Exit();
        }

        /// <summary>
        /// An alignment checkbox with a tooltip, which explains why it is greyed out. Hover still
        /// reaches a disabled checkbox (only the click is refused), so the tooltip shows exactly when
        /// it is needed; it is empty, and so hidden, while the choice is available.
        /// </summary>
        private partial class TooltipCheckbox : OsuCheckbox, IHasTooltip
        {
            public LocalisableString TooltipText { get; set; }
        }

        /// <summary>A labelled drop target that shows the currently assigned filename, and is clicked to choose one.</summary>
        private partial class FileSlot : OsuClickableContainer, IHasPopover
        {
            /// <summary>The extensions of the files that go in this slot.</summary>
            public readonly string[] Extensions;

            private readonly string label;
            private readonly string placeholder;

            private Box background = null!;
            private OsuSpriteText fileText = null!;

            private Action<string>? browsed;

            /// <summary>What the open file browser picks into. Held here because the browser's own binding to it is weak.</summary>
            private Bindable<System.IO.FileInfo?>? browsedFile;

            [Resolved]
            private OverlayColourProvider colours { get; set; } = null!;

            public FileSlot(string label, string placeholder, string[] extensions)
            {
                this.label = label;
                this.placeholder = placeholder;
                Extensions = extensions;
            }

            [BackgroundDependencyLoader]
            private void load()
            {
                RelativeSizeAxes = Axes.X;
                Height = 60;
                Masking = true;
                CornerRadius = 8;

                Children = new Drawable[]
                {
                    background = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = colours.Background5,
                    },
                    new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        Direction = FillDirection.Vertical,
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        Padding = new MarginPadding { Horizontal = 16 },
                        Spacing = new Vector2(0, 3),
                        Children = new Drawable[]
                        {
                            new OsuSpriteText
                            {
                                Text = label,
                                Font = OsuFont.Default.With(size: 13, weight: FontWeight.SemiBold),
                                Colour = colours.Content2,
                            },
                            fileText = new OsuSpriteText
                            {
                                Text = placeholder,
                                Font = OsuFont.Default.With(size: 18),
                                Colour = colours.Colour0,
                            },
                        }
                    }
                };
            }

            public void SetFile(string fileName)
            {
                fileText.Text = fileName;
                fileText.Colour = Color4.White;
            }

            protected override bool OnHover(HoverEvent e)
            {
                // The hovered look of the form controls.
                background.FadeColour(ColourInfo.GradientVertical(colours.Background5, colours.Dark4), 250, Easing.OutQuint);
                return base.OnHover(e);
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                background.FadeColour(colours.Background5, 250, Easing.OutQuint);
                base.OnHoverLost(e);
            }

            /// <summary>Opens the game's own file browser on this slot, which calls <paramref name="chosen"/> with the file picked in it.</summary>
            public void BrowseInGame(Action<string> chosen)
            {
                browsed = chosen;
                this.ShowPopover();
            }

            public Popover GetPopover()
            {
                browsedFile = new Bindable<System.IO.FileInfo?>();
                browsedFile.BindValueChanged(f =>
                {
                    if (f.NewValue == null)
                        return;

                    this.HidePopover();
                    browsed?.Invoke(f.NewValue.FullName);
                });

                return new FormFileSelector.FileChooserPopover(Extensions, browsedFile, null, false);
            }
        }
    }
}

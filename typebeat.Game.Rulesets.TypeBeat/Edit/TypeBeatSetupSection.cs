// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Screens;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Fonts;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Import;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Screens.Menu;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// The type!beat-specific editor setup section: a global lyric-vs-song offset (baked into the
    /// map data, unlike the per-player LyricOffsetMs preference) and an in-editor auto-timer that
    /// aligns a lyrics file to the map's audio and replaces the lines.
    ///
    /// <para>The lyrics file chooser takes .txt, .lrc, .elrc and Apple Music .ttml files. Its own registration
    /// as a file-import handler is what makes a drop work: the window hands a dropped file to the
    /// most recently registered handler that claims its extension, so while this screen is up a
    /// lyric file lands here rather than in the global song-import flow. TTML and enhanced LRC
    /// are applied on arrival using their own word timing; plain text and line-stamped LRC use
    /// the Generate timing button.</para>
    /// </summary>
    public partial class TypeBeatSetupSection : SetupSection
    {
        public const string TITLE = "type!beat";

        public override LocalisableString Title => TITLE;

        /// <summary>Caption of the intro beatdrop box.</summary>
        public const string INTRO_BEATDROP_CAPTION = "Intro beatdrop (ms)";

        /// <summary>Caption of the lyric font picker; also how tests find it among the section's controls.</summary>
        public const string LYRIC_FONT_CAPTION = "Lyric font";

        /// <summary>Caption of the bundle toggle; also how tests find it.</summary>
        public const string BUNDLE_FONT_CAPTION = "Bundle font file with the map";

        /// <summary>Caption of the freestyle colour row (backlog 384); also how tests find it.</summary>
        public const string FREESTYLE_COLOUR_CAPTION = "Freestyle character colour";

        /// <summary>Caption of the estimated vocals toggle (backlog 354); also how tests find it.</summary>
        public const string ESTIMATED_VOCALS_CAPTION = "Estimated vocals";

        /// <summary>The picker item meaning "no map font": the game's built-in lyric font.</summary>
        public const string LYRIC_FONT_NONE = "None (built-in font)";

        /// <summary>
        /// The web's per-file cap for a bundled font, mirrored here so a mapper finds out in the
        /// editor rather than at submission (PackageValidator enforces the same figure server-side).
        /// </summary>
        public const long MAX_BUNDLED_FONT_BYTES = 5 * 1024 * 1024;

        /// <summary>
        /// THE BUNDLING RULE (backlog 291): the toggle defaults OFF for a known OS-bundled family,
        /// because the fonts everybody has are exactly the ones whose licences forbid
        /// redistribution, and ON for everything else, which is usually OFL or freeware (with the
        /// licence remaining the mapper's responsibility).
        /// </summary>
        public static bool BundleDefaultFor(string family) => !OsBundledFontFamilies.Contains(family);

        [Resolved]
        private IBindable<WorkingBeatmap> working { get; set; } = null!;

        [Resolved(CanBeNull = true)]
        private ILyricMapImporter? importer { get; set; }

        [Resolved(CanBeNull = true)]
        private INotificationOverlay? notifications { get; set; }

        [Resolved]
        private EditorClock editorClock { get; set; } = null!;

        [Resolved(CanBeNull = true)]
        private Editor? editor { get; set; }

        [Resolved(CanBeNull = true)]
        private OsuGame? game { get; set; }

        [Resolved]
        private Storage storage { get; set; } = null!;

        [Resolved]
        private GameHost host { get; set; } = null!;

        [Resolved(CanBeNull = true)]
        private BeatmapManager? beatmaps { get; set; }

        [Resolved(CanBeNull = true)]
        private LyricFontManager? fontManager { get; set; }

        [Resolved(CanBeNull = true)]
        private EditorReviewSession? reviewSession { get; set; }

        // whose difficulty it is, is known only once the reviews are read.
        private IBindable<ReviewFetchState>? reviewsRead;

        /// <summary>
        /// Whether the map's owner gave the difficulty to the player, who then picks any font but adds and removes no font file.
        /// </summary>
        private bool isGivenDifficulty => reviewSession?.IsGivenDifficulty(Beatmap.BeatmapInfo.OnlineID) == true;

        // Guards putting the lyrics chooser back after a file reached it while a review was being placed.
        private bool rollingBackLyrics;

        private FormNumberBox beatdropBox = null!;
        private FormNumberBox offsetBox = null!;
        private FormButton demoButton = null!;
        private FormFileSelector lyricsSelector = null!;
        private FormCheckBox estimatedVocalsToggle = null!;
        private FormDropdown<string> fontDropdown = null!;
        private OsuSpriteText fontPreview = null!;
        private FormCheckBox bundleToggle = null!;
        private OsuTextFlowContainer bundleNote = null!;
        private FormColourSwatch freestyleColourRow = null!;

        /// <summary>
        /// What the row edits: never null, the default colour standing for "no key". Its DEFAULT is
        /// the ruleset default, so an empty hex commit resets the map to carrying no key at all.
        /// </summary>
        private readonly Bindable<Colour4> freestyleColour = new Bindable<Colour4>(FreestyleColourKey.Default);

        private IBindable<Colour4?> mapFreestyleColour = null!;

        // Guards the programmatic writes fontChanged makes to the bundle toggle (and rollbacks of a
        // refused bundle), so they do not re-enter bundleChanged; same shape as ResourcesSection's
        // rollingBack* flags.
        private bool updatingFontControls;

        [BackgroundDependencyLoader]
        private void load()
        {
            Children = new Drawable[]
            {
                beatdropBox = new FormNumberBox(allowDecimals: true)
                {
                    Caption = INTRO_BEATDROP_CAPTION,
                    HintText = "lets this map play on the game intro",
                    PlaceholderText = "unset",
                },
                new FormButton
                {
                    Caption = "Set beatdrop to current time",
                    ButtonText = "Set @ playhead",
                    Action = () => Beatmap.IntroBeatdrop.Value = Math.Round(editorClock.CurrentTime),
                },
                demoButton = new FormButton
                {
                    Caption = IntroBeatdropDemo.CAPTION,
                    ButtonText = "Restart & demo",
                    Action = requestBeatdropDemo,
                },
                offsetBox = new FormNumberBox(allowDecimals: true)
                {
                    Caption = "Shift all timings (ms)",
                    HintText = "Positive = lyrics later. Bakes a global offset into the map (all lines and words move together)",
                    PlaceholderText = "e.g. -50",
                },
                new FormButton
                {
                    Caption = "Apply offset to the whole map",
                    ButtonText = "Shift timings",
                    Action = applyShift,
                },
                lyricsSelector = new FormFileSelector(LyricImportExtensions.LYRICS)
                {
                    // Clearing the file is how Generate timing goes back to the map's own lyrics.
                    AllowClear = true,
                    Caption = "Lyrics file",
                    PlaceholderText = "Click to select a .txt / .lrc / .elrc / .ttml lyrics file",
                },
                new FormButton
                {
                    Caption = "Run the auto aligner on this map's lyrics+audio",
                    ButtonText = "Generate timing",
                    Action = runImport,
                },
                generateLyricsButton = new FormButton
                {
                    Caption = "Add original script lyrics to this map",
                    ButtonText = "Generate lyrics",
                    Action = generateLyrics,
                },
                estimatedVocalsToggle = new FormCheckBox
                {
                    Caption = ESTIMATED_VOCALS_CAPTION,
                },
                fontDropdown = new FormDropdown<string>
                {
                    Caption = LYRIC_FONT_CAPTION,
                    Items = buildFontItems(),
                },
                fontPreview = new OsuSpriteText
                {
                    Text = "the quick brown fox jumps over the lazy dog",
                    Font = OsuFont.Default.With(size: 24),
                    Margin = new MarginPadding { Left = 9 },
                },
                bundleToggle = new FormCheckBox
                {
                    Caption = BUNDLE_FONT_CAPTION,
                    HintText = "Bundle the font together with the map if players are unlikely to have it on their devices",
                },
                bundleNote = new OsuTextFlowContainer(t => t.Font = OsuFont.Default.With(size: 14))
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Padding = new MarginPadding { Left = 9, Right = 9 },
                },
                // Backlog 384: the map's freestyle colour, straight under the bundle-font row (and its
                // note). A hex field plus the shared 2D picker; the map carries no key until the
                // mapper picks a colour other than the default.
                freestyleColourRow = new FormColourSwatch
                {
                    Caption = FREESTYLE_COLOUR_CAPTION,
                    HintText = "colour of freestyle (&) characters",
                    Current = { BindTarget = freestyleColour },
                },
            };

            // Seed the font controls from what the map already carries; the value-changed wiring in
            // LoadComplete only runs on later, user-made changes.
            showFont();

            // The set's stored aligner vocal mode (realm user data, see BeatmapSetInfo.AlignerVocalMode).
            estimatedVocalsToggle.Current.Value = storedVocalMode() == AlignerVocalMode.Estimated;

            beatdropBox.OnCommit += (_, _) => commitBeatdrop();

            // Files with their own word timing are applied on arrival, whether selected or
            // dropped. Plain lyrics still wait for the Generate timing button.
            lyricsSelector.Current.BindValueChanged(selected =>
            {
                if (rollingBackLyrics)
                    return;

                // A file dropped onto the window reaches the chooser wherever the editor is, also while a review is being
                // placed and the map must not change: it is put back and ignored.
                if (reviewSession?.Locked.Value == true)
                {
                    rollingBackLyrics = true;
                    lyricsSelector.Current.Value = selected.OldValue;
                    rollingBackLyrics = false;
                    return;
                }

                if (selected.NewValue is FileInfo file && tryReadLyrics(file, out string content))
                    {
                    providedLyrics = OriginalLyricGenerator.HasOriginalScript(content, Beatmap.Metadata.Language) ? content : null;
                    if (providedLyrics == null || !TypeBeatEditorOperations.OrderedLines(Beatmap).Any(h => h.Line.RawText.Length > 0))
                        tryImportTimedLyrics(file, content);
                }
                else
                    providedLyrics = null;
            });
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            fontDropdown.Current.BindValueChanged(e => fontChanged(e.NewValue));

            // Stored the moment it is toggled, like song select's intro pool toggle, rather than on an
            // editor save: it is user data about the song's vocals, not map content, so it never
            // dirties the map, and a re-align made before saving already reads it.
            estimatedVocalsToggle.Current.BindValueChanged(e =>
            {
                if (beatmaps != null && working.Value.BeatmapSetInfo is BeatmapSetInfo set)
                    beatmaps.SetAlignerVocalMode(set, e.NewValue ? AlignerVocalMode.Estimated : AlignerVocalMode.Aligned);
            });
            bundleToggle.Current.BindValueChanged(e => bundleChanged(e.NewValue));

            reviewsRead = reviewSession?.FetchState.GetBoundCopy();
            reviewsRead?.BindValueChanged(_ => updateBundleLock(fontDropdown.Current.Value), true);

            // Two-way between the row and the map (backlog 384). Map to row seeds it and follows an
            // undo; row to map stores the NORMALISED pick, so choosing the default removes the key.
            // Neither direction loops: each write lands on a value the other side already holds.
            mapFreestyleColour = Beatmap.FreestyleColour.GetBoundCopy();
            mapFreestyleColour.BindValueChanged(c => freestyleColour.Value = FreestyleColourKey.Resolve(c.NewValue), true);
            freestyleColour.BindValueChanged(_ =>
            {
                // The picker moves with the mouse, and every write to the map is an undo step: a drag is one of them (see Update).
                freestyleColourPending = isMouseHeld;

                if (!freestyleColourPending)
                    storeFreestyleColour();
            });

            Beatmap.IntroBeatdrop.BindValueChanged(drop =>
            {
                beatdropBox.Current.Value = drop.NewValue is double d ? d.ToString("0", CultureInfo.InvariantCulture) : string.Empty;

                // With no beatdrop there is nothing to demo, so the button says so in place of its normal
                // caption and goes dead, rather than playing an intro on some fallback the user would hear
                // as their own map's.
                demoButton.Caption = IntroBeatdropDemo.CaptionFor(drop.NewValue);
                demoButton.Enabled.Value = IntroBeatdropDemo.CanDemo(drop.NewValue);
            }, true);
        }

        /// <summary>
        /// The map set's stored aligner vocal mode; <see cref="AlignerVocalMode.Aligned"/> when there is no
        /// beatmap manager or no stored set (a visual test, a set not yet saved).
        /// </summary>
        private AlignerVocalMode storedVocalMode()
            => beatmaps != null && working.Value.BeatmapSetInfo is BeatmapSetInfo set ? beatmaps.GetAlignerVocalMode(set) : AlignerVocalMode.Aligned;

        /// <summary>
        /// Restarts the game so that its startup intro is soundtracked by this map's beatdrop. A reboot
        /// throws the editor session away for real, so the standard save prompt is raised first and nothing
        /// is armed or torn down until it has been answered.
        /// </summary>
        private void requestBeatdropDemo() => IntroBeatdropDemo.Request(Beatmap.IntroBeatdrop.Value, promptToSave, rebootIntoDemo);

        private void promptToSave(Action confirmed)
        {
            // The editor is only absent in visual tests, where there is nothing to save.
            if (editor == null)
                confirmed();
            else
                editor.PromptToSaveThenExit(confirmed);
        }

        private void rebootIntoDemo(double dropTime)
        {
            if (game == null)
            {
                notify("Restarting isn't reachable from here");
                return;
            }

            // The map is handed over by ID: whatever the reboot costs, it must come back up on THIS map
            // rather than on the pool's pick (see IntroBeatdropDemo).
            IntroBeatdropDemo.Reboot(storage, working.Value.BeatmapInfo.ID, dropTime, game.RestartAppWhenExited, game.AttemptExit, notify);
        }

        private void commitBeatdrop()
        {
            string text = beatdropBox.Current.Value?.Trim() ?? string.Empty;

            if (text.Length == 0)
            {
                Beatmap.IntroBeatdrop.Value = null;
                return;
            }

            if (beatdropBox.Number is double parsed && parsed >= 0)
                Beatmap.IntroBeatdrop.Value = Math.Round(parsed);
            else
            {
                // Invalid input: restore the current value's display.
                var current = Beatmap.IntroBeatdrop.Value;
                beatdropBox.Current.Value = current is double d ? d.ToString("0", CultureInfo.InvariantCulture) : string.Empty;
            }
        }

        private void applyShift()
        {
            if (offsetBox.Number is not double delta)
            {
                notify("Enter a number of milliseconds to shift by");
                return;
            }

            if (delta == 0)
                return;

            // Less than asked when the first line would land before the song.
            double applied = TypeBeatEditorOperations.ShiftAllTimes(Beatmap, delta);

            if (applied != 0)
                offsetBox.Current.Value = string.Empty;

            notify($"Shifted all lyric timings by {applied:0.##} ms");
        }

        private CancellationTokenSource? importCancellation;

        private void runImport()
        {
            var lyricsFile = lyricsSelector.Current.Value;
            string lyricsContent;
            string? language;

            // With no file chosen the aligner runs on the map's own lyrics, and only their times change.
            MapRealignment? realignment = null;

            if (lyricsFile == null)
            {
                var mapLines = TypeBeatEditorOperations.OrderedLines(Beatmap).Select(h => h.Line).ToList();
                language = romanisationLanguage(string.Join('\n', mapLines.Select(l => l.Original ?? l.RawText)));
                realignment = MapRealignment.From(mapLines, language);

                if (realignment == null)
                {
                    notify("Select a lyrics file (.txt, .lrc, .elrc or .ttml) first");
                    return;
                }

                lyricsContent = realignment.Lyrics;
            }
            else
            {
                if (!lyricsFile.Exists)
                {
                    notify("Select a lyrics file (.txt, .lrc, .elrc or .ttml) first");
                    return;
                }

                // TTML and enhanced LRC already contain word timing and need neither audio nor
                // an aligner. Content detection also covers enhanced LRC saved with a .lrc name.
                if (!tryReadLyrics(lyricsFile, out lyricsContent))
                    return;

                if (tryImportTimedLyrics(lyricsFile, lyricsContent))
                    return;

                language = romanisationLanguage(lyricsContent);
            }

            if (importer == null)
            {
                notify("The lyric aligner is not available in this build");
                return;
            }

            string audioFilename = working.Value.Metadata.AudioFile;

            if (string.IsNullOrEmpty(audioFilename))
            {
                notify("Set the song's audio first");
                return;
            }

            string? audioStoragePath = working.Value.BeatmapSetInfo.GetPathForFile(audioFilename);

            if (audioStoragePath == null)
            {
                notify("Couldn't locate the map's audio file in storage");
                return;
            }

            // Copy the stored (hashed) audio out to a real temp path for the aligner subprocess.
            string tempAudio;

            try
            {
                tempAudio = Path.Combine(Path.GetTempPath(), "typebeat_editor_align", Guid.NewGuid().ToString("N") + Path.GetExtension(audioFilename));
                Directory.CreateDirectory(Path.GetDirectoryName(tempAudio)!);

                using (var source = working.Value.GetStream(audioStoragePath))
                using (var dest = File.Create(tempAudio))
                    source.CopyTo(dest);
            }
            catch (Exception e)
            {
                notify($"Couldn't read the map's audio: {e.Message}");
                return;
            }

            string artist = working.Value.Metadata.Artist;
            string title = working.Value.Metadata.Title;

            // The toggle beside the button, which mirrors the set's stored mode.
            AlignerVocalMode vocalMode = estimatedVocalsToggle.Current.Value ? AlignerVocalMode.Estimated : AlignerVocalMode.Aligned;

            var progressNotification = new ProgressNotification
            {
                Text = "Aligning lyrics to audio…",
                State = ProgressNotificationState.Active,
            };
            notifications?.Post(progressNotification);

            importCancellation?.Cancel();
            var cancellation = importCancellation = new CancellationTokenSource();
            var token = cancellation.Token;
            progressNotification.CancelRequested += () =>
            {
                cancellation.Cancel();
                return true;
            };

            // The pipeline streams its own internals (model names, chunk counters, temp paths); the
            // notification shows the same short stage summaries the import screen does, and feeds
            // any fraction it emits to the notification's own bar.
            ImportStage? reportedStage = null;

            void reportProgress(string line)
            {
                var update = ImportProgressParser.Parse(line);
                reportedStage = update.Stage ?? reportedStage;

                string label = ImportProgressParser.LabelFor(reportedStage ?? ImportStage.Preparing);
                progressNotification.Text = char.ToUpperInvariant(label[0]) + label.Substring(1);

                if (update.Progress is float fraction)
                    progressNotification.Progress = fraction;
            }

            Task.Run(async () =>
            {
                try
                {
                    // Local only: the server aligner (backlog 413) is an opt-in of the import screen,
                    // and this re-align does not offer it. A failed aligner run fails here rather than
                    // replacing the map's lines with line timing.
                    var (result, timingJson) = await importer.ProduceTimingJsonAsync(
                        tempAudio, lyricsContent, artist, title,
                        reportProgress,
                        token,
                        language: language,
                        vocalMode: vocalMode,
                        allowLineFallback: false,
                        requireAligner: realignment != null).ConfigureAwait(false);

                    if (!result.Success || timingJson == null)
                    {
                        progressNotification.State = ProgressNotificationState.Cancelled;
                        progressNotification.Text = $"Timing failed: {result.Error}";
                        return;
                    }

                    if (realignment != null)
                    {
                        int aligned = await whenMapIsFree(() =>
                        {
                            var current = TypeBeatEditorOperations.OrderedLines(Beatmap).Select(h => h.Line).ToList();

                            if (realignment.Apply(timingJson, current, language) is not IReadOnlyList<LyricLine> retimed || realignment.TimedLines == 0)
                                return 0;

                            replaceLines(retimed);
                            return realignment.TimedLines;
                        }, token).ConfigureAwait(false);

                        progressNotification.State = aligned > 0 ? ProgressNotificationState.Completed : ProgressNotificationState.Cancelled;
                        progressNotification.Text = aligned > 0 ? $"Aligned {aligned} lyric lines" : "The alignment produced no usable lines";
                        return;
                    }

                    if (!TimingJsonLoader.TryParse(timingJson, out var lines) || lines.Count == 0)
                    {
                        progressNotification.State = ProgressNotificationState.Cancelled;
                        progressNotification.Text = "The alignment produced no usable lines";
                        return;
                    }

                    await whenMapIsFree(() =>
                    {
                        replaceLines(lines);
                        return true;
                    }, token).ConfigureAwait(false);

                    progressNotification.State = ProgressNotificationState.Completed;
                    progressNotification.Text = $"Imported {lines.Count} lyric lines";
                }
                catch (OperationCanceledException)
                {
                    progressNotification.State = ProgressNotificationState.Cancelled;
                    progressNotification.Text = "Timing failed: import cancelled";
                }
                catch (Exception e)
                {
                    progressNotification.State = ProgressNotificationState.Cancelled;
                    progressNotification.Text = $"Timing failed: {e.Message}";
                }
                finally
                {
                    try { File.Delete(tempAudio); }
                    catch { /* best-effort */ }
                }
            });
        }

        /// <summary>
        /// Runs <paramref name="change"/>, the last step of a job that ran in the background, on the update thread as soon as the map can take it,
        /// whichever tab is open. The section's own scheduler would wait for the setup tab: a hidden screen gets no updates.
        /// The task is cancelled when <paramref name="token"/> is, or when the editor closed first.
        /// </summary>
        private Task<T> whenMapIsFree<T>(Func<T> change, CancellationToken token)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

            host.UpdateThread.Scheduler.Add(attempt);
            return done.Task;

            void attempt()
            {
                if (IsDisposed || token.IsCancellationRequested)
                {
                    done.SetCanceled(CancellationToken.None);
                    return;
                }

                if (!mapIsFree)
                {
                    host.UpdateThread.Scheduler.AddDelayed(attempt, 100);
                    return;
                }

                try
                {
                    done.SetResult(change());
                }
                catch (Exception e)
                {
                    done.SetException(e);
                }
            }
        }

        /// <summary>
        /// Whether the lines can be replaced without breaking what the mapper is in the middle of: a drag, the cursor in a lyric box, a tap pass
        /// (its Finish writes back the lines it started from), a review being placed, or another screen on top of the editor.
        /// </summary>
        private bool mapIsFree => !Beatmap.TransactionActive && reviewSession?.Locked.Value != true
                                                             && (editor == null || (editor.IsCurrentScreen() && !editor.IsTyping && !editor.RulesetAction.Armed.Value));

        // ---- the lyric font picker (backlog 291) ----

        /// <summary>
        /// The picker's items: the built-in sentinel, then every installed system family, plus the
        /// map's own current font when it is not installed here (a set made on another machine must
        /// still display, and re-picking anything else clears it).
        /// </summary>
        private List<string> buildFontItems()
        {
            var items = new List<string> { LYRIC_FONT_NONE };

            if (fontManager != null)
                items.AddRange(fontManager.GetSystemFontFamilies());

            string current = Beatmap.Metadata.LyricFont;

            if (!string.IsNullOrEmpty(current) && !items.Contains(current))
                items.Add(current);

            return items;
        }

        /// <summary>
        /// A new font was picked. The old bundled file (if any) belongs to the OLD font, so this difficulty
        /// always lets go of it, and the bundle toggle is reset to the new family's DEFAULT under
        /// the bundling rule (see <see cref="BundleDefaultFor"/>): ON, with the copy made right
        /// here, for a family the mapper installed themselves; OFF with a cannot-bundle note for a
        /// known OS-bundled one. On a difficulty given to the player no file comes or goes: the font has
        /// one only if the set already holds it.
        /// </summary>
        private void fontChanged(string family)
        {
            if (updatingFontControls)
                return;

            bool none = family == LYRIC_FONT_NONE;

            Beatmap.Metadata.LyricFont = none ? string.Empty : family;

            bool given = isGivenDifficulty;
            bool touchedFiles = !given && removeBundledFile();

            if (given)
                Beatmap.Metadata.LyricFontFile = existingFontFile(family);

            bool wantBundle = given ? Beatmap.Metadata.LyricFontFile.Length > 0 : !none && BundleDefaultFor(family);

            updatingFontControls = true;
            bundleToggle.Current.Disabled = false;
            bundleToggle.Current.Value = wantBundle;
            updatingFontControls = false;

            if (wantBundle && !given)
            {
                if (tryBundleFont(family))
                    touchedFiles = true;
                else
                    setToggleSilently(false);
            }

            updateBundleLock(family);
            updateFontPreview(family);

            Beatmap.SaveState();

            // File additions/removals live outside the editor's change tracking, so they are saved
            // through the same immediate-save convention every resource edit here follows.
            if (touchedFiles)
                editor?.SaveAndReload(withDialog: false);
        }

        // The font the controls show: an undo changes the map's without telling them.
        private (string Family, string File) shownFont;

        private void showFont()
        {
            shownFont = (Beatmap.Metadata.LyricFont, Beatmap.Metadata.LyricFontFile);
            string family = string.IsNullOrEmpty(shownFont.Family) ? LYRIC_FONT_NONE : shownFont.Family;

            updatingFontControls = true;
            fontDropdown.Current.Value = family;
            bundleToggle.Current.Disabled = false;
            bundleToggle.Current.Value = !string.IsNullOrEmpty(shownFont.File);
            updatingFontControls = false;

            updateBundleLock(family);
            updateFontPreview(family);
        }

        private void bundleChanged(bool on)
        {
            if (updatingFontControls)
                return;

            string family = fontDropdown.Current.Value;

            if (family == LYRIC_FONT_NONE)
                return;

            if (on)
            {
                if (!tryBundleFont(family))
                {
                    setToggleSilently(false);
                    return;
                }
            }
            else
            {
                if (!removeBundledFile())
                    return;
            }

            Beatmap.SaveState();
            editor?.SaveAndReload(withDialog: false);
        }

        private void setToggleSilently(bool value)
        {
            updatingFontControls = true;
            bundleToggle.Current.Value = value;
            updatingFontControls = false;
        }

        /// <summary>
        /// Copies <paramref name="family"/>'s file out of the system font folder into the beatmap
        /// set (SixLabors exposes the source path) and points <c>LyricFontFile</c> at it. Refused,
        /// with the reason said out loud, for: a known OS-bundled family (licence), a family whose
        /// source SixLabors cannot name, a font collection (.ttc/.otc: one file carries several
        /// families, and extracting a single face means rewriting font tables, so the honest answer
        /// is to refuse rather than bundle every family in the collection), a file over the
        /// submission cap, and one that <see cref="MapFontSafety"/> keeps from players. Returns whether the file is now bundled.
        /// </summary>
        private bool tryBundleFont(string family)
        {
            if (OsBundledFontFamilies.Contains(family))
            {
                notify($"{family} is a system font, can't be bundled");
                return false;
            }

            if (beatmaps == null)
            {
                notify("Bundling isn't available in this context");
                return false;
            }

            string? path = systemFontPath(family);

            if (path == null)
            {
                notify($"Couldn't find {family}'s file");
                return false;
            }

            string extension = Path.GetExtension(path);

            if (string.Equals(extension, ".ttc", StringComparison.OrdinalIgnoreCase) || string.Equals(extension, ".otc", StringComparison.OrdinalIgnoreCase))
            {
                notify($"{family} is part of a collection, can't be bundled");
                return false;
            }

            try
            {
                var source = new FileInfo(path);

                if (source.Length > MAX_BUNDLED_FONT_BYTES)
                {
                    notify($"{family} is too big ({source.Length / (1024.0 * 1024.0):0.#} MiB, max {MAX_BUNDLED_FONT_BYTES / (1024 * 1024)})");
                    return false;
                }

                if (!MapFontSafety.MakeSafe(File.ReadAllBytes(path)))
                {
                    notify($"{family} can't be used in maps, pick a .ttf font");
                    return false;
                }

                string filename = $"lyricfont{extension.ToLowerInvariant()}";

                using (var stream = source.OpenRead())
                    beatmaps.AddFile(working.Value.BeatmapSetInfo, stream, filename);

                Beatmap.Metadata.LyricFontFile = filename;

                return true;
            }
            catch (Exception e)
            {
                Logger.Error(e, $"Failed to bundle the font file for '{family}'.");
                notify($"Couldn't copy the font file for '{family}': {e.Message}");
                return false;
            }
        }

        /// <summary>The set's font file that is <paramref name="family"/>'s, as the file itself says, or empty.</summary>
        private string existingFontFile(string family)
        {
            if (family == LYRIC_FONT_NONE)
                return string.Empty;

            var set = working.Value.BeatmapSetInfo;
            return set.Files.Select(f => f.Filename).FirstOrDefault(f => f.EndsWith(@".ttf", StringComparison.OrdinalIgnoreCase) && isOfFamily(f)) ?? string.Empty;

            bool isOfFamily(string filename)
            {
                try
                {
                    using var stream = working.Value.GetStream(set.GetPathForFile(filename));

                    // too large for gameplay to use.
                    if (stream.Length > LyricFontManager.MAX_BUNDLED_FONT_BYTES)
                        return false;

                    byte[] font = stream.ReadAllBytesToArray();

                    return MapFontSafety.MakeSafe(font) && SixLabors.Fonts.FontDescription.LoadDescription(new MemoryStream(font)).FontFamilyInvariantCulture == family;
                }
                catch (Exception e)
                {
                    Logger.Error(e, $"Failed to read the map's font file '{filename}'.");
                    return false;
                }
            }
        }

        /// <summary>
        /// Removes the currently bundled font file, if any, from this difficulty, and from the set when no other difficulty
        /// names it. Returns whether anything changed.
        /// </summary>
        private bool removeBundledFile()
        {
            string filename = Beatmap.Metadata.LyricFontFile;

            if (string.IsNullOrEmpty(filename))
                return false;

            var file = working.Value.BeatmapSetInfo.GetFile(filename);

            if (file != null && beatmaps != null && !otherDifficultyBundles(filename))
                beatmaps.DeleteFile(working.Value.BeatmapSetInfo, file);

            Beatmap.Metadata.LyricFontFile = string.Empty;
            return true;
        }

        /// <summary>Whether another difficulty of the set, as saved, names <paramref name="filename"/> as its bundled font.</summary>
        private bool otherDifficultyBundles(string filename) => working.Value.BeatmapSetInfo.Beatmaps.Where(b => !b.Equals(Beatmap.BeatmapInfo)).Any(b =>
        {
            var other = beatmaps!.GetWorkingBeatmap(b);
            return string.Equals((other.Beatmap?.Metadata ?? other.Metadata).LyricFontFile, filename, StringComparison.OrdinalIgnoreCase);
        });

        /// <summary>
        /// The regular face's file path for an installed family, via SixLabors (which read that
        /// file to enumerate the family in the first place); null when it cannot be named.
        /// </summary>
        private static string? systemFontPath(string family)
        {
            try
            {
                if (!SixLabors.Fonts.SystemFonts.TryGet(family, out var fontFamily))
                    return null;

                var font = fontFamily.CreateFont(16);

                return font.TryGetPath(out string? path) && !string.IsNullOrEmpty(path) ? path : null;
            }
            catch (Exception e)
            {
                Logger.Error(e, $"Failed to resolve the system font path for '{family}'.");
                return null;
            }
        }

        private void updateBundleLock(string family)
        {
            bundleToggle.Current.Disabled = family == LYRIC_FONT_NONE || isGivenDifficulty;

            if (isGivenDifficulty)
                bundleNote.Text = EditorSetupStrings.FontFileIsTheOwners;
            else if (family == LYRIC_FONT_NONE)
                bundleNote.Text = string.Empty;
            else if (OsBundledFontFamilies.Contains(family))
                bundleNote.Text = $"{family} is a system font, can't be bundled";
            else
                bundleNote.Text = string.Empty;
        }

        /// <summary>
        /// Live preview: the pangram above re-renders in the picked family the moment it is chosen
        /// (registered into the game font store on the spot, exactly as gameplay would). A family
        /// that cannot load previews in the built-in font, which is also what a player would see.
        /// </summary>
        private void updateFontPreview(string family)
        {
            if (family != LYRIC_FONT_NONE && fontManager?.EnsureRegistered(family) == true)
                fontPreview.Font = new FontUsage(family, 24);
            else
                fontPreview.Font = OsuFont.Default.With(size: 24);
        }

        private void notify(string message) => notifications?.Post(new SimpleNotification { Text = message });

        /// <summary>Reads a lyrics file, reporting (rather than throwing) anything that stops it.</summary>
        private bool tryReadLyrics(FileInfo file, out string content)
        {
            try
            {
                string? text = LyricFileText.Decode(File.ReadAllBytes(file.FullName), Beatmap.Metadata.Language);
                content = text ?? string.Empty;

                if (text == null)
                    notify(LyricFileText.UNREADABLE);

                return text != null;
            }
            catch (Exception e)
            {
                content = string.Empty;
                notify($"Couldn't read {file.Name}: {e.Message}");
                return false;
            }
        }

        /// <summary>Puts newly timed <paramref name="lines"/> in place of the map's own, as one undo step.</summary>
        private void replaceLines(IReadOnlyList<LyricLine> lines)
        {
            Beatmap.BeginChange();
            TypeBeatEditorOperations.ReplaceLines(Beatmap, lines, TypeBeatEditorOperations.InferGranularity(lines));
            ReviewEditLog.Retimed(Beatmap);
            Beatmap.EndChange();
        }

        /// <summary>Handles files with authored word timing before the audio/aligner path.</summary>
        private bool tryImportTimedLyrics(FileInfo file, string content)
        {
            if (TtmlParser.IsTtmlFile(file.FullName) || TtmlParser.LooksLikeTtml(content))
            {
                importTtml(file, content);
                return true;
            }

            content = LyricEscapes.Parse(content);

            if (!LrcParser.HasWordStamps(content))
                return false;

            var lines = ImportSyllables.Apply(LrcParser.Parse(content, romanisationLanguage(content), out int clamped), romanisationLanguage(content));

            if (lines.Count == 0)
            {
                notify($"{file.Name} has no timed lyrics in it");
                return true;
            }

            replaceLines(lines);
            string message = $"Imported {lines.Count} lyric lines from {file.Name}";

            if (LyricMapImporter.ClampedWordStampsNotice(clamped) is string notice)
                message += ". " + notice;

            notify(message);
            return true;
        }

        /// <summary>
        /// Replaces the map's lines with a TTML's own word timing, in one transaction so the whole
        /// import is a single undo. The document's timings are taken as written; a mapper whose rip
        /// needs nudging uses the "shift all timings" control above, which is also where the
        /// leading-silence note points.
        /// </summary>
        private void importTtml(FileInfo file, string content)
        {
            if (!TtmlParser.TryParse(content, out IReadOnlyList<LyricLine> lines, out TtmlParser.TtmlMetadata metadata, language: romanisationLanguage(content))
                || lines.Count == 0)
            {
                notify($"{file.Name} has no timed lyrics in it");
                return;
            }

            // Syllabified ONCE, here, like every other import sink (backlog 363): this path parses
            // the TTML itself rather than going through the importer's synthesis.
            lines = ImportSyllables.Apply(lines, romanisationLanguage(content));

            replaceLines(lines);

            string message = $"Imported {lines.Count} lyric lines from {file.Name}";

            // Not applied, only said out loud: an Apple TTML states how much silence precedes the
            // first word, and a rip that needs that shift is common enough to be worth naming.
            if (metadata.LeadingSilenceMs > 0)
                message += $". The file starts with {metadata.LeadingSilenceMs:0.#} ms of silence";

            notify(message);
        }

        /// <summary>
        /// The language non-Latin lyrics are romanised under (backlog 330): the map's own when the
        /// mapper has set one, else the one the lyrics' script says.
        /// </summary>
        private string? romanisationLanguage(string lyrics) => LyricOriginals.RomanisationLanguage(Beatmap.Metadata.Language, new[] { lyrics });

        private bool freestyleColourPending;

        private bool isMouseHeld => GetContainingInputManager()?.CurrentState.Mouse.Buttons.IsPressed(MouseButton.Left) == true;

        private void storeFreestyleColour()
        {
            freestyleColourPending = false;
            Beatmap.FreestyleColour.Value = FreestyleColourKey.Normalise(freestyleColour.Value);
        }

        protected override void Update()
        {
            base.Update();

            if (freestyleColourPending && !isMouseHeld)
                storeFreestyleColour();

            if (shownFont != (Beatmap.Metadata.LyricFont, Beatmap.Metadata.LyricFontFile))
                showFont();
        }

        protected override void Dispose(bool isDisposing)
        {
            importCancellation?.Cancel();
            lyricsCancellation?.Cancel();
            base.Dispose(isDisposing);
        }
    }
}

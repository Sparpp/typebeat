// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using typebeat.Game.Graphics.Fonts;
using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Platform;
using osu.Framework.Screens;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.OSD;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Edit.Compare;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Compose.Components.Timeline;
using typebeat.Game.Screens.Edit.History;
using typebeat.Game.Screens.Edit.Review;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// type!beat's compose mode: the top waveform timeline (solid waveform, half-strength beat
    /// ticks) sits directly above a thin minimal boundaries band (<see cref="LineBoundariesBand"/>:
    /// line boundaries + word-block ticks, window-mirrored from the waveform); the main area
    /// below is a line list (sweeping text edits) beside the active line's detail/action panel,
    /// which hosts the interactive word-block strip (<see cref="LyricTimeline"/>).
    /// The whole screen is organised around the mapper's loop (listen, nudge, listen):
    /// the active line follows the playhead unless a line is explicitly selected, R replays the
    /// active line with pre-roll and auto-pause, T stamps the focused word's start at the
    /// playhead, Enter stamps the active line's start, Delete removes what is selected (words
    /// within the active line, or the selected lines: see <see cref="deleteSelection"/>).
    ///
    /// Clipboard (Ctrl+C/V via the editor's platform-action plumbing): with two or more lines
    /// multi-selected, copy takes those LINES (their words and internal timing); otherwise a
    /// word-unit selection copies its unit-run TIMING pattern; otherwise the active line. A copied
    /// line also puts its plain lyric text on the OS clipboard. Paste dispatches on the payload: a
    /// line payload is put down AS IS over selected destination lines (broadcast/zip, rebased per target),
    /// or from one selected line into consecutive rows; with no line selected, one copied line is
    /// inserted at the playhead (see <see cref="Paste"/>);
    /// Paste timings (<see cref="PasteTimings"/>, Ctrl+Shift+V by default) is the timing-only paste
    /// the clipboard was built for. A copied word run is INSERTED at the playhead by Paste and laid
    /// over the selected word by Paste timings. Both keys are rebindable editor actions.
    /// </summary>
    [Cached]
    public partial class LyricComposeScreen : EditorScreenWithTimeline, IKeyBindingHandler<PlatformAction>
    {
        [Resolved]
        private EditorTimingSettings timingSettings { get; set; } = null!;

        [Resolved]
        private BindableBeatDivisor beatDivisor { get; set; } = null!;

        public override typebeat.Game.Rulesets.Mods.Mod[] TestGameplayMods
            => state.ShowOriginalLyrics.Value && LyricOriginals.HasOriginals(EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Select(h => h.Line))
                ? new typebeat.Game.Rulesets.Mods.Mod[] { new Mods.TypeBeatModPolyglot() }
                : Array.Empty<typebeat.Game.Rulesets.Mods.Mod>();

        private double gridTime => timingSettings.Snap(editorClock.CurrentTime, EditorBeatmap.ControlPointInfo, beatDivisor.Value);

        [Cached]
        private readonly LyricEditState state = new LyricEditState();

        private DependencyContainer dependencies = null!;

        /// <summary>The shared active/selected-line interaction state (exposed for tests).</summary>
        public LyricEditState EditState => state;

        /// <summary>The editor's map review, as this screen's panels draw it.</summary>
        [Cached]
        private readonly LyricReviewState review = new LyricReviewState();

        /// <summary>The comparison with another difficulty, as this screen's panels draw it (exposed for tests).</summary>
        [Cached]
        internal readonly LyricCompareState CompareState = new LyricCompareState();

        /// <summary>The review banner across the top of the lyric area (exposed for tests).</summary>
        public ReviewBanner ReviewBanner { get; private set; } = null!;

        /// <summary>The bar of a comparison, under the review banner (exposed for tests).</summary>
        internal CompareBar CompareBar { get; private set; } = null!;

        /// <summary>The line list (exposed for tests).</summary>
        public LineListPanel LineList => lineList;

        [Resolved(canBeNull: true)]
        private EditorReviewSession? reviewSession { get; set; }

        private IBindable<bool>? reviewLocked;

        /// <summary>Whether the clipboard holds one of this screen's payloads; pasting also needs the map to be editable.</summary>
        private bool clipboardParsed;

        /// <summary>The tap-timing recording surface (exposed for tests).</summary>
        public TapTimingOverlay TapTiming => tapOverlay;

        /// <summary>Starts or finishes a tap-timing pass, as the bottom bar's Time button does (exposed for tests).</summary>
        public void ToggleTapTiming() => toggleTapTiming();

        [Resolved]
        private EditorClock editorClock { get; set; } = null!;

        [Resolved]
        private EditorClipboard clipboard { get; set; } = null!;

        /// <summary>
        /// The OS clipboard, which a copied line also writes its plain lyric text to. Absent in
        /// headless tests. It is a separate slot from <see cref="clipboard"/> (the editor's own, which
        /// holds the JSON payload), so the two never compete.
        /// </summary>
        [Resolved(canBeNull: true)]
        private Clipboard? osClipboard { get; set; }

        [Resolved(canBeNull: true)]
        private VersionPreviewPlayer? versionPreview { get; set; }

        [Resolved(canBeNull: true)]
        private OnScreenDisplay? onScreenDisplay { get; set; }

        private LyricTimingClipboard.LineTimingsPayload? clipboardLines;
        private LyricTimingClipboard.UnitTimingsPayload? clipboardUnits;
        private LyricTimingClipboard.BackingTimingsPayload? clipboardBacking;

        [Resolved]
        private EditorRulesetAction rulesetAction { get; set; } = null!;

        private LineListPanel lineList = null!;
        private LineListSidebar lineListSidebar = null!;

        /// <summary>The collapsible line list sidebar (test support).</summary>
        internal LineListSidebar LineListSidebar => lineListSidebar;
        private ActiveLineDetailPanel detailPanel = null!;
        private TapTimingOverlay tapOverlay = null!;
        private TypeBeatHitObject? lastAutoScrolled;

        /// <summary>
        /// The sample both the word tick and the syllable sub-tick play (exposed for tests). The two
        /// streams used to play different samples (a metronome click for words, a lighter UI notch
        /// for syllables); that timbre split is gone, both streams now share this one sample and are
        /// told apart only by volume.
        /// </summary>
        public const string TickSampleName = @"UI/metronome-tick";

        /// <summary>Volume of the per-word editor tick, audible over the track without masking it.</summary>
        private const double tick_volume = 0.6;

        /// <summary>
        /// Volume of the syllable-boundary sub-tick, clearly subordinate to the word tick, so the
        /// word starts stay the dominant rhythm and the dotted-line subdivisions read as grace notes.
        /// </summary>
        private const double syllable_tick_volume = 0.35;

        /// <summary>Detects which word-unit starts the playhead swept across each running frame.</summary>
        private readonly EditorTickTracker tickTracker = new EditorTickTracker();

        /// <summary>Same crossing detection for syllable-subdivision boundaries (the dotted lines).</summary>
        private readonly EditorTickTracker syllableTickTracker = new EditorTickTracker();

        /// <summary>
        /// The line instances <see cref="wordTickTimes"/> and <see cref="syllableTickTimes"/> were
        /// collected from, in hit object order. A <see cref="LyricLine"/> is immutable (an edit, every
        /// frame of a drag and an undo all replace it), so the tick times can only change when one of
        /// these instances does. They are compared with the live hit objects every running frame.
        /// </summary>
        private readonly List<LyricLine> tickLines = new List<LyricLine>();

        private IReadOnlyList<double> wordTickTimes = Array.Empty<double>();
        private IReadOnlyList<double> syllableTickTimes = Array.Empty<double>();

        private Sample? tickSample;
        private Sample? syllableTickSample;

        public LyricComposeScreen()
            : base(EditorScreenMode.Compose)
        {
        }

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
            => dependencies = new DependencyContainer(base.CreateChildDependencies(parent));

        [BackgroundDependencyLoader]
        private void load(AudioManager audio, IRulesetConfigCache? configCache, LyricFontManager? fontManager)
        {
            if (configCache?.GetConfigFor(new TypeBeatRuleset()) is TypeBeatRulesetConfigManager config)
                dependencies.CacheAs(config);

            fontManager?.EnsureCoverage(EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().SelectMany(h => ScriptCharactersOf(h.Line)));

            state.SnapToCaret.BindTo(timingSettings.SnapToCaret);

            // While someone else's map is reviewed, or two difficulties are compared, nothing here may change the map. Bound
            // before anything loads, so every panel starts out locked.
            state.Comparing.BindValueChanged(_ => updateReadOnly());
            reviewLocked = reviewSession?.Locked.GetBoundCopy();
            reviewLocked?.BindValueChanged(_ => updateReadOnly());
            updateReadOnly();

            // Word starts and syllable boundaries share the same editor metronome click; only the
            // volume tells them apart (see tick_volume / syllable_tick_volume above). Ships in
            // typebeat.Game.Resources under Samples/UI.
            tickSample = audio.Samples.Get(TickSampleName);
            syllableTickSample = audio.Samples.Get(TickSampleName);
        }

        private void updateReadOnly() => state.ReadOnly.Value = reviewLocked?.Value == true || state.Comparing.Value;

        /// <summary>
        /// The characters of <paramref name="line"/> that are shown in its own script, which the game's fonts may lack (as in
        /// LyricStage): its originals and its backing words.
        /// </summary>
        internal static IEnumerable<char> ScriptCharactersOf(LyricLine line)
            => Typeability.ToPlain(line.Original ?? string.Empty).Concat(line.Units.SelectMany(u => Typeability.ToPlain(u.Original ?? string.Empty)))
                          .Concat(line.UnromanisedWords.SelectMany(w => Typeability.ToPlain(w.Original)))
                          .Concat(line.BackingVocals.SelectMany(w => w.Text));

        protected override Drawable CreateTimelineContent() => new Container
        {
            RelativeSizeAxes = Axes.Both,
            Children = new Drawable[]
            {
                // No per-line bars here any more. The word-block strip directly beneath the
                // waveform carries the lines (select, add, drag); the waveform stays clean.
                new BeatdropMarkerPart(),
            },
        };

        protected override void ConfigureTimeline(TimelineArea timelineArea)
        {
            base.ConfigureTimeline(timelineArea);

            // The waveform is the primary reading surface in lyric compose.
            timelineArea.Timeline.WaveformOpacityOverride = 1;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // Normalising rewrites an older map as an undoable change. On a map under review that would be an edit to
            // someone else's map, and one that makes the copy differ from the upload being reviewed. It is not run when
            // placing stops either: the change would leave the map unsaved, which blocks placing again in this session,
            // so a map first opened under review is normalised the next time the editor opens it.
            if (reviewLocked?.Value != true)
                TypeBeatEditorOperations.NormalizeOriginalSubdivisions(EditorBeatmap);

            // The last line has no following line to wall it, so the operations cap it at the song's
            // end instead (backlog 336). Live, because the track can finish loading after this.
            TypeBeatEditorOperations.SetTrackLengthSource(EditorBeatmap, () => editorClock.LoadedTrackLength);

            seekingOrStopped = editorClock.SeekingOrStopped.GetBoundCopy();
            seekingOrStopped.BindValueChanged(e => replaySought |= e.NewValue);

            // CanPaste tracks whether the clipboard currently holds one of our timing payloads
            // (parse once per content change, not per frame). CanCopy is kept fresh in Update.
            clipboard.Content.BindValueChanged(content =>
            {
                (clipboardLines, clipboardUnits) = LyricTimingClipboard.TryParse(content.NewValue);
                clipboardBacking = LyricTimingClipboard.TryParseBacking(content.NewValue);
                clipboardParsed = clipboardLines != null || clipboardUnits != null || clipboardBacking != null;
                clipboardFlags = ReviewFlagClipboard.TryParseFlags(content.NewValue);
                updatePasteAvailability();
            }, true);

            state.ReadOnly.BindValueChanged(e =>
            {
                updatePasteAvailability();

                // A tap pass is never committed onto a map under review.
                if (e.NewValue)
                    tapOverlay.Cancel();
            });

            // The bottom bar's ruleset slot, immediately left of Test: tap timing. The editor owns
            // the button, so this screen only publishes a label + callback and withdraws on dispose.
            rulesetAction.Publish("Time", toggleTapTiming);
            tapOverlay.StateChanged += updateTapButton;

            if (changeHandler != null)
                changeHandler.OnStateChange += onHistoryStateChanged;
        }

        #region Undo view snap

        [Resolved(canBeNull: true)]
        private IEditorChangeHandler? changeHandler { get; set; }

        /// <summary>
        /// The map's shape as it was just before an undo/redo key press, or null when no history
        /// step is in flight. Undo restores a whole-beatmap SNAPSHOT (every hit object instance is
        /// replaced), so there is no per-object event to read the changed location from: the two
        /// shapes are diffed instead.
        /// </summary>
        private List<MapMarker>? historyMarkers;

        public bool OnPressed(KeyBindingPressEvent<PlatformAction> e)
        {
            if (copyFlagsKey(e))
                return true;

            // Nothing is selected while two difficulties are compared, and the editor above undoes nothing then.
            if (state.Comparing.Value)
                return false;

            // Select All applies to word blocks on the active line. Let a focused line textbox
            // keep the platform action so Ctrl/Command+A still selects its lyric text.
            if (e.Action == PlatformAction.SelectAll && !e.Repeat)
            {
                if (tapOverlay.Active || GetContainingInputManager()?.FocusedDrawable is TextBox)
                    return false;

                var active = state.ActiveLine.Value ?? state.SelectedLine.Value;

                if (active == null)
                    return false;

                state.DropSection();

                // On the backing track it selects the line's backing words instead (backlog 446).
                if (state.BackingTrackSelected)
                {
                    state.SelectAllBackingWords(active.Line.BackingVocals.Count);
                    return active.Line.BackingVocals.Count > 0;
                }

                state.SelectAllUnits(active.Line.Units.Count);
                return active.Line.Units.Count > 0;
            }

            // Deliberately never handled here: the editor above performs the undo/redo. This only
            // photographs the map first, so the restore can be diffed against it. A dirty line text
            // box swallows the action before it ever reaches this screen (its own layered undo), so
            // no photograph is taken for those.
            if (e.Action == PlatformAction.Undo || e.Action == PlatformAction.Redo)
            {
                historyMarkers = mapMarkers();

                // Dropped again at the end of the frame: a press that restored nothing (nothing to
                // undo, or a transaction still open) must not pan on some later, unrelated edit.
                Schedule(() => historyMarkers = null);
            }

            // The Delete key. Taken as a PLATFORM ACTION rather than in OnKeyDown (where the other
            // editing hotkeys live) because a focused line-text box must keep its own forward
            // delete: the focused drawable sees the RAW key ahead of the platform-action container,
            // so an OnKeyDown case here would eat the character the box was about to remove. As an
            // action, a focused box's own delete wins and this is never reached.
            if (e.Action == PlatformAction.Delete && !e.Repeat)
                return deleteSelection();

            return false;
        }

        public void OnReleased(KeyBindingReleaseEvent<PlatformAction> e)
        {
        }

        /// <summary>Opens the line list's find and replace, unless a tap pass holds the keyboard or a comparison has the list.</summary>
        private bool openSearch()
        {
            if (!tapOverlay.IsLoaded || tapOverlay.Active || state.Comparing.Value)
                return false;

            lineListSidebar.Expanded.Value = true;
            lineList.OpenSearch();
            return true;
        }

        /// <summary>
        /// Fired once the restored state has been applied. With a photograph in hand this pans the
        /// fine-timing strip to the earliest place the two states disagree, which is the edit being
        /// undone. The CARET is left alone: an undo is not a seek. States that are identical, or a
        /// state change that no undo/redo press armed, do nothing, and nor does a change that is already in view.
        /// </summary>
        private void onHistoryStateChanged()
        {
            if (historyMarkers is not List<MapMarker> before)
                return;

            historyMarkers = null;

            var after = mapMarkers();
            var changed = before.Except(after).Concat(after.Except(before)).ToList();

            if (changed.Count > 0 && !inView(changed))
                state.RequestViewSnap(changed.Min(m => m.Time));
        }

        /// <summary>
        /// Whether the strip shows one of the <paramref name="changed"/> places, clear of the line list. A word counts by the
        /// time it is sung for, a line by its two edges, and only when none of its words changed.
        /// </summary>
        private bool inView(IReadOnlyCollection<MapMarker> changed)
        {
            var (from, to) = detailPanel.TimesInView;
            var words = changed.Where(m => !m.OfLine).ToList();

            return words.Count > 0
                ? words.Any(m => m.Time <= to && m.End >= from)
                : changed.Any(m => (m.Time >= from && m.Time <= to) || (m.End >= from && m.End <= to));
        }

        /// <summary>One line, word or backing word of the sheet, with all there is to change about it in <paramref name="Tag"/>.</summary>
        private readonly record struct MapMarker(double Time, double End, string Tag, bool OfLine = false);

        /// <summary>
        /// The whole sheet as timed, tagged markers: one per line (its text, original and window), one per
        /// word (its text, original, end, subdivisions, letter splits, pauses and holds), one per word still without a romanisation
        /// and one per backing word. Two markers compare equal only when nothing about
        /// that line or word moved or was retyped, so the symmetric difference of two snapshots is
        /// exactly the set of places an edit touched.
        /// </summary>
        private List<MapMarker> mapMarkers()
        {
            var markers = new List<MapMarker>();

            foreach (var hitObject in TypeBeatEditorOperations.OrderedLines(EditorBeatmap))
            {
                var line = hitObject.Line;
                markers.Add(new MapMarker(line.StartTime, line.EndTime, $"L|{line.RawText}|{line.Original}|{line.SingEndTime}", OfLine: true));

                foreach (var unit in line.Units)
                {
                    string holds = string.Join(',', unit.Objects.Holds.Select(h => $"{h.Char} {h.StartTime} {h.EndTime} {h.OriginalChar} {string.Join(' ', h.Ticks)}"));

                    markers.Add(new MapMarker(unit.StartTime, unit.EndTime, $"U|{unit.Text}|{string.Join(',', unit.SyllableBoundaries)}|{string.Join(',', unit.SyllableSplits)}"
                                                 + $"|{string.Join(',', unit.Pauses)}|{holds}|{unit.Original}|{string.Join(',', unit.OriginalSplits)}"));
                }

                foreach (var word in line.UnromanisedWords)
                    markers.Add(new MapMarker(word.StartTime, word.EndTime, $"R|{word}"));

                foreach (var word in line.BackingVocals)
                    markers.Add(new MapMarker(word.StartTime, word.EndTime, $"B|{word}"));
            }

            return markers;
        }

        #endregion

        private void updatePasteAvailability()
        {
            CanPaste.Value = clipboardParsed && !state.ReadOnly.Value;
            CanPasteTimings.Value = CanPaste.Value;
            PasteLabel.Value = clipboardUnits != null || clipboardBacking != null ? "Paste words" : "Paste line";
        }

        private void updateTapButton()
        {
            rulesetAction.Text.Value = tapOverlay.Active ? "Finish" : "Time";
            rulesetAction.Armed.Value = tapOverlay.Active;
        }

        /// <summary>
        /// The "Time" button: starts a tap-timing pass, or finishes (commits) the running one.
        ///
        /// <para>SCOPE. The pass times the mapper's selection: a multi-line section from the line
        /// list, or the single selected line, and within a single selected line a word-block
        /// selection narrows it to that run of words, also when the line was not selected itself but is
        /// the one the playhead is on. A ctrl-picked selection with gaps is filled in
        /// (the pass covers the contiguous span from its first line to its last), because taps are
        /// inherently continuous in time. With NOTHING selected the scope is the WHOLE SHEET, which
        /// is the fresh-paste case: paste lyrics, press Time, tap the song through.</para>
        ///
        /// <para>With the BACKING track selected (backlog 501) the pass times the backing words instead,
        /// over the same line scope: the selected backing words of the active line when there are any,
        /// else every backing word of the scoped lines (<see cref="BackingTapTiming"/>).</para>
        /// </summary>
        private void toggleTapTiming()
        {
            // The main content loads asynchronously while the bottom bar is already up; a click in
            // that window has nothing to record into.
            if (!tapOverlay.IsLoaded)
                return;

            if (state.ReadOnly.Value)
            {
                tapOverlay.Cancel();
                return;
            }

            if (tapOverlay.Active)
            {
                tapOverlay.Commit();
                return;
            }

            // The pass works on a copy of the lines, so text still being typed has to be in the map before it is taken.
            // Leaving the box does that also for a word that was emptied, which CommitPendingText holds back.
            GetContainingFocusManager()?.ChangeFocus(null);

            var ordered = TypeBeatEditorOperations.OrderedLines(EditorBeatmap);

            if (ordered.Count == 0)
                return;

            var lines = ordered.Select(o => o.Line).ToList();
            var section = state.SelectedLinesInOrder(ordered);

            // Picking words of the line the playhead is on does not select that line.
            if (section.Count == 0 && state.ActiveLine.Value is TypeBeatHitObject active && ordered.Contains(active)
                && (state.BackingTrackSelected
                    ? state.SelectedBackingInOrder(active.Line.BackingVocals.Count).Length > 0
                    : state.SelectedUnitsInOrder(active.Line.Units.Count).Length > 0))
                section.Add(active);

            int firstLine = 0;
            int lastLine = ordered.Count - 1;
            int firstUnit = 0;
            int lastUnit = lines[^1].Units.Count - 1;

            if (section.Count > 0)
            {
                firstLine = ordered.IndexOf(section[0]);
                lastLine = ordered.IndexOf(section[^1]);
                lastUnit = lines[lastLine].Units.Count - 1;

                // A word-block selection inside one line narrows the pass to that run of words.
                if (firstLine == lastLine && state.ActiveLine.Value == section[0]
                    && state.SelectedUnitsInOrder(lines[firstLine].Units.Count) is { Length: > 0 } words)
                {
                    firstUnit = words[0];
                    lastUnit = words[^1];
                }
            }

            if (state.BackingTrackSelected)
            {
                beginBackingTapTiming(ordered, lines, section, firstLine, lastLine);
                return;
            }

            var queue = TapTimingBuilder.BuildQueue(lines, firstLine, firstUnit, lastLine, lastUnit);

            if (queue.Count == 0)
                return;

            // Start from the first queued WORD, not the line, so a mid-line word run pre-rolls to
            // the right place on a sheet that already carries timing.
            double startFrom = lines[firstLine].Units.Count > firstUnit
                ? lines[firstLine].Units[firstUnit].StartTime
                : lines[firstLine].StartTime;

            // Before the pass starts, as closing it may stop the song.
            versionPreview?.Hide();

            // The same span the queue was built from, in hit-object terms: while the pass runs every
            // surface hides the lines outside it, so the mapper reads only the section they are
            // timing. A whole-sheet pass (the fresh-paste default) hides nothing.
            tapOverlay.Begin(lines, queue, startFrom, new TapScope(ordered, firstLine, firstUnit, lastLine, lastUnit));
        }

        /// <summary>The BACKING pass of <see cref="toggleTapTiming"/> (backlog 501), over lines <paramref name="firstLine"/> to <paramref name="lastLine"/>.</summary>
        private void beginBackingTapTiming(IReadOnlyList<TypeBeatHitObject> ordered, IReadOnlyList<LyricLine> lines, IReadOnlyList<TypeBeatHitObject> section,
                                           int firstLine, int lastLine)
        {
            int firstIndex = 0;
            int lastIndex = int.MaxValue;

            // Selected backing words narrow the pass to that run of the active line.
            if (firstLine == lastLine && section.Count > 0 && state.ActiveLine.Value == section[0]
                && state.SelectedBackingInOrder(lines[firstLine].BackingVocals.Count) is { Length: > 0 } selected)
            {
                firstIndex = selected[0];
                lastIndex = selected[^1];
            }

            var queue = BackingTapTiming.BuildQueue(lines, firstLine, lastLine, firstIndex, lastIndex);

            if (queue.Count == 0)
            {
                refuse("No backing vocals to time here");
                return;
            }

            double startFrom = lines[queue[0].LineIndex].BackingVocals[queue[0].UnitIndex].StartTime;

            versionPreview?.Hide();

            // The scope hides whole lines only: the typed words of a scoped line stay in view as the reference.
            tapOverlay.Begin(lines, queue, startFrom, new TapScope(ordered, firstLine, 0, lastLine, lines[lastLine].Units.Count - 1));
        }

        public override void OnExiting(ScreenExitEvent e)
        {
            base.OnExiting(e);

            // Text still being typed is a change like any other, so leaving asks whether to save it, as the setup screen's boxes do.
            if (!state.ReadOnly.Value)
                CommitPendingText();
        }

        public override void CommitPendingText()
        {
            // Nothing can be typed before the content is in place.
            if (lineList is not { IsLoaded: true } || detailPanel is not { IsLoaded: true })
                return;

            lineList.CommitPendingText();
            detailPanel.CommitPendingText();
        }

        public override bool IsTyping => lineList is { IsLoaded: true, IsTyping: true } || detailPanel is { IsLoaded: true, IsTyping: true };

        public override void Copy()
        {
            var active = state.ActiveLine.Value;

            // Two or more lines multi-selected: the user is operating on lines. A word-unit
            // selection only wins below that (it exists implicitly whenever a word is focused).
            if (state.MultiSelectedLines.Count >= 2)
            {
                var ordered = TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Where(state.MultiSelectedLines.Contains).ToList();
                copyLines(ordered);
            }
            else if (active != null && state.BackingTrackSelected && state.SelectedBackingInOrder(active.Line.BackingVocals.Count).Length > 0)
            {
                // Selected BACKING words (backlog 446): copied whole, to paste into another line.
                var payload = TypeBeatEditorOperations.CopyBackingVocals(active, state.SelectedBackingInOrder(active.Line.BackingVocals.Count));

                if (payload != null)
                    clipboard.Content.Value = LyricTimingClipboard.Serialize(payload);
            }
            else if (active != null && state.SelectedUnitIndices.Count > 0)
            {
                var payload = TypeBeatEditorOperations.CopyUnitTimings(active, state.SelectedUnitIndices);

                if (payload != null)
                    clipboard.Content.Value = LyricTimingClipboard.Serialize(payload);
            }
            else if (active != null)
                copyLines(new[] { active });
        }

        /// <summary>
        /// Copies whole lines: the JSON payload (words and timing) into the editor's clipboard, and
        /// the plain lyric text, one line per line, onto the OS clipboard so it pastes into a text
        /// editor. The framework's OS clipboard has a single text slot, but it is not the slot the
        /// payload lives in, so neither has to give way.
        /// </summary>
        private void copyLines(IEnumerable<TypeBeatHitObject> lines)
        {
            var payload = TypeBeatEditorOperations.CopyLineTimings(lines);
            clipboard.Content.Value = LyricTimingClipboard.Serialize(payload);

            if (payload.PlainText() is string text)
                osClipboard?.SetText(text);
        }

        /// <summary>
        /// The default paste ("Paste line" or "Paste words", Ctrl+V by default). A LINE payload that carries its text is put down
        /// AS IS (<see cref="TypeBeatEditorOperations.PasteLine"/>): over the multi-selection, or
        /// from one selected line into consecutive rows. With NO line selected, one copied line is
        /// inserted at the playhead (<see cref="TypeBeatEditorOperations.InsertCopiedLine"/>), refused with a
        /// message when a line already starts there. A copied WORD run is inserted at the playhead
        /// (<see cref="insertUnitRun"/>). A line payload with no text (copied by an older build) pastes
        /// exactly as <see cref="PasteTimings"/> does.
        /// </summary>
        public override void Paste()
        {
            if (tapOverlay.Active || state.ReadOnly.Value)
                return;

            if (clipboardUnits is LyricTimingClipboard.UnitTimingsPayload words)
            {
                insertUnitRun(words);
                return;
            }

            if (clipboardBacking != null)
            {
                pasteBackingRun(clipboardBacking);
                return;
            }

            if (clipboardLines is not LyricTimingClipboard.LineTimingsPayload lines || !lines.CarriesText)
            {
                PasteTimings();
                return;
            }

            var ordered = TypeBeatEditorOperations.OrderedLines(EditorBeatmap);
            var targets = new List<TypeBeatHitObject>();

            if (state.MultiSelectedLines.Count > 1 || (state.SelectedLine.Value == null && lines.Lines.Count == 1))
                targets.AddRange(ordered.Where(state.MultiSelectedLines.Contains));
            else if (state.SelectedLine.Value is TypeBeatHitObject single && ordered.Contains(single))
                targets.Add(single);

            if (targets.Count > 0)
            {
                pasteLinesOnto(targets, lines);
                return;
            }

            // Nothing selected: the copied line goes in as a new one at the playhead. Several copied
            // lines carry no spacing between them to lay them out by, so they need targets.
            if (lines.Lines.Count > 1)
            {
                showStatus($"Select {lines.Lines.Count} lines to paste {lines.Lines.Count} copied lines onto");
                return;
            }

            insertAtPlayhead(lines.Lines[0]);
        }

        /// <summary>
        /// Clone (Ctrl+D by default). One line goes in again at the playhead, also with that line still selected, where a
        /// paste would put it over itself. With the playhead at the line's own start, where selecting it puts it, the copy
        /// goes in behind the line and the playhead follows it, so that cloning again carries on from there. Everything
        /// else is copied and pasted.
        /// </summary>
        public override void Clone()
        {
            if (tapOverlay.Active || state.ReadOnly.Value)
                return;

            var line = state.ActiveLine.Value;

            Copy();

            if (clipboardLines is not { CarriesText: true, Lines.Count: 1 } lines)
                Paste();
            else if (line != null && Math.Abs(line.Line.StartTime - editorClock.CurrentTimeAccurate) < TypeBeatEditorOperations.MIN_SPAN_MS
                                  && TypeBeatEditorOperations.TimeForCopyBehind(EditorBeatmap, line) is double behind
                                  && TypeBeatEditorOperations.InsertCopiedLine(EditorBeatmap, behind, lines.Lines[0]) is TypeBeatHitObject added)
            {
                state.SelectLine(added);
                editorClock.SeekSmoothlyTo(added.Line.StartTime);
            }
            else
                insertAtPlayhead(lines.Lines[0]);
        }

        private void insertAtPlayhead(LyricTimingClipboard.LineTimings source)
        {
            // Where the playhead is going, when it is still on its way to a line just picked.
            if (TypeBeatEditorOperations.InsertCopiedLine(EditorBeatmap, editorClock.CurrentTimeAccurate, source) is TypeBeatHitObject added)
                state.SelectLine(added);
            else
                showStatus("A line already starts at the playhead");
        }

        /// <summary>
        /// Puts copied lines down over the <paramref name="selected"/> ones. An explicit section maps against exactly its
        /// selected rows. A single selected row is a starting point for a multi-line payload, so paste the copied run into
        /// consecutive lines rather than silently dropping all but its first line.
        /// </summary>
        private void pasteLinesOnto(IReadOnlyList<TypeBeatHitObject> selected, LyricTimingClipboard.LineTimingsPayload lines)
        {
            if (rowsFor(selected, lines) is { } targets)
                TypeBeatEditorOperations.PasteLine(EditorBeatmap, targets, lines);
        }

        /// <summary>
        /// The rows copied lines go onto: the <paramref name="selected"/> ones, or from a single one on as many as there
        /// are copied lines. Null, with a message, when the map ends before that.
        /// </summary>
        private IReadOnlyList<TypeBeatHitObject>? rowsFor(IReadOnlyList<TypeBeatHitObject> selected, LyricTimingClipboard.LineTimingsPayload lines)
        {
            int count = lines.Lines.Count;

            if (selected.Count != 1 || count <= 1)
                return selected;

            var ordered = TypeBeatEditorOperations.OrderedLines(EditorBeatmap);
            int first = ordered.IndexOf(selected[0]);

            if (first + count <= ordered.Count)
                return ordered.Skip(first).Take(count).ToList();

            showStatus($"Select {count} lines in a row");
            return null;
        }

        /// <summary>
        /// The timing-only paste ("Paste timings", Ctrl+Shift+V by default), which is the paste this clipboard
        /// was built for: a line payload lays its timing over the target lines' OWN words
        /// (<see cref="TypeBeatEditorOperations.PasteLineTimings"/>, the repeated-chorus workflow) and
        /// ignores any text it carries; a unit run re-times from the first selected word (<see cref="retimeUnitRun"/>).
        /// Line targets are the multi-selection, else the active line and, for several copied lines, those after it.
        /// </summary>
        public override void PasteTimings()
        {
            if (tapOverlay.Active || state.ReadOnly.Value || !CanPasteTimings.Value)
                return;

            if (clipboardBacking != null)
                pasteBackingRun(clipboardBacking);
            else if (clipboardUnits is LyricTimingClipboard.UnitTimingsPayload unitRun)
                retimeUnitRun(unitRun);
            else if (clipboardLines is LyricTimingClipboard.LineTimingsPayload lines)
            {
                var targets = state.MultiSelectedLines.Count > 0
                    ? TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Where(state.MultiSelectedLines.Contains).ToList()
                    : state.ActiveLine.Value is TypeBeatHitObject single ? new List<TypeBeatHitObject> { single } : new List<TypeBeatHitObject>();

                pasteLineTimings(targets, lines);
            }
        }

        private void pasteLineTimings(IReadOnlyList<TypeBeatHitObject> targets, LyricTimingClipboard.LineTimingsPayload lines)
        {
            if (lines.Lines.All(line => line.Units.Count == 0))
                state.Refuse();
            else if (rowsFor(targets, lines) is { } rows)
                TypeBeatEditorOperations.PasteLineTimings(EditorBeatmap, rows, lines);
        }

        /// <summary>
        /// The WORD paste (Paste): the copied words are INSERTED into the active line at the playhead
        /// (backlog 344, <see cref="TypeBeatEditorOperations.PasteWordsAtTime"/>), whatever word is
        /// selected, so a word copied and pasted straight back into its own line goes in again. With the
        /// playhead past either end of the map they extend it
        /// (<see cref="TypeBeatEditorOperations.PasteWordsAnywhere"/>).
        /// </summary>
        private void insertUnitRun(LyricTimingClipboard.UnitTimingsPayload run)
        {
            if (state.ActiveLine.Value is TypeBeatHitObject line)
                insertUnitRunAt(run, line, editorClock.CurrentTime);
        }

        private void insertUnitRunAt(LyricTimingClipboard.UnitTimingsPayload run, TypeBeatHitObject line, double time)
        {
            var (result, pastedOnto) = TypeBeatEditorOperations.PasteWordsAnywhere(EditorBeatmap, line, time, run);

            // Another line than the active one took the words: it is the one to show, and only once it is active do its
            // words take the selection.
            if (result.Landed && pastedOnto != state.ActiveLine.Value)
            {
                state.DropSection();
                state.SelectedLine.Value = pastedOnto;
                updateActiveLine();

                if (state.ActiveLine.Value != pastedOnto)
                    return;
            }

            showWordPasteResult(result);
        }

        /// <summary>
        /// The word TIMING paste (Paste timings): the copied run re-times the FIRST selected word of the
        /// active line and those after it (backlog 343, <see cref="TypeBeatEditorOperations.RetimeWords"/>).
        /// With several words selected the run starts at the first of them, not at the primary one: a
        /// select-all makes the LAST word primary, so anchoring there laid only the run's first word
        /// onto the line's last word, and when the two had the same length the paste looked like it did nothing.
        /// </summary>
        private void retimeUnitRun(LyricTimingClipboard.UnitTimingsPayload run)
        {
            if (state.ActiveLine.Value is not TypeBeatHitObject line)
                return;

            int first = state.SelectedUnitIndices.Count > 0 ? state.SelectedUnitIndices.Min() : state.SelectedUnitIndex.Value;
            showWordPasteResult(TypeBeatEditorOperations.RetimeWords(EditorBeatmap, line, first, run));
        }

        /// <summary>
        /// Selects what a word paste inserted, or flashes the panel with a refusal's one-line reason.
        /// Every refusal changes nothing.
        /// </summary>
        private void showWordPasteResult(WordPasteResult result)
        {
            switch (result.Outcome)
            {
                case WordPasteOutcome.Inserted:
                    // The inserted run shows where it went.
                    state.DropSection();
                    state.SelectUnitRange(result.FirstIndex, result.FirstIndex + result.Count - 1);
                    break;

                case WordPasteOutcome.RetimeNoRoom:
                    refuse("No room to paste the copied timing here");
                    break;

                case WordPasteOutcome.InsertNoRoom:
                    refuse("No room at the playhead for the copied word");
                    break;

                case WordPasteOutcome.OutsideLine:
                    refuse("Put the playhead inside this line to paste the copied word into it");
                    break;

                case WordPasteOutcome.NoText:
                    refuse("Nothing copied");
                    break;

                case WordPasteOutcome.LineGranularity:
                    refuse("This map has no word timing");
                    break;

                case WordPasteOutcome.NoWordSelected:
                    refuse("Select a word to paste the copied timing onto");
                    break;
            }
        }

        /// <summary>
        /// The BACKING word paste (backlog 446), which both paste gestures reach with copied backing
        /// words: into the active line beside the backing words it has, at the playhead when that is in
        /// the line, else where they sat in the line they were copied from
        /// (<see cref="TypeBeatEditorOperations.PasteBackingVocals"/>). The pasted words end up selected
        /// on the backing track; a run that does not fit changes nothing and says so.
        /// </summary>
        private void pasteBackingRun(LyricTimingClipboard.BackingTimingsPayload run)
        {
            if (tapOverlay.Active || state.ReadOnly.Value || state.ActiveLine.Value is not TypeBeatHitObject line)
                return;

            pasteBackingRunAt(run, line, editorClock.CurrentTime);
        }

        private void pasteBackingRunAt(LyricTimingClipboard.BackingTimingsPayload run, TypeBeatHitObject line, double time)
        {
            if (TypeBeatEditorOperations.PasteBackingVocals(EditorBeatmap, line, time, run) is not int[] pasted)
            {
                refuseBackingRun();
                return;
            }

            state.DropSection();
            state.SelectBackingTrack();

            foreach (int i in pasted)
                state.ToggleBackingWord(i);
        }

        private void refuseBackingRun() => refuse("No room in this line for the copied backing vocals");

        private void refuse(string message)
        {
            state.Refuse();
            showStatus(message);
        }

        private void showStatus(string message) => onScreenDisplay?.Display(new LyricEditorToast(message));

        /// <summary>A one-line status message from the lyric editor.</summary>
        private partial class LyricEditorToast : Toast
        {
            public LyricEditorToast(string message)
                : base("Lyric editor", message)
            {
            }
        }

        /// <summary>Height of the thin minimal boundaries band under the waveform timeline.</summary>
        private const float boundaries_band_height = 26;

        /// <summary>
        /// Horizontal inset matching the shared timeline's right-hand column (the zoom buttons in
        /// TimelineArea), so the band's extents line up with the waveform above it and both
        /// playheads sit on the same vertical while following playback.
        /// EditorScreenWithTimeline also declares a 90px outer column, but its grid row has no
        /// cell for it (GridContainer sizes columns from Content), so it never applies and must
        /// NOT be counted here.
        /// </summary>
        private const float timeline_right_inset = TimelineArea.CONTROLS_WIDTH;

        protected override Drawable CreateMainContent() => new Container
        {
            RelativeSizeAxes = Axes.Both,
            Children = new Drawable[]
            {
                // First, so the flags are resolved against this frame's lines before any panel draws them.
                review,
                CompareState,
                createComposeGrid(),
                // Recording surface for the "Time" button; hidden (and inert) until a pass starts.
                tapOverlay = new TapTimingOverlay(),
            },
        };

        private Drawable createComposeGrid() => new GridContainer
        {
            RelativeSizeAxes = Axes.Both,
            RowDimensions = new[]
            {
                new Dimension(GridSizeMode.Absolute, boundaries_band_height),
                new Dimension(GridSizeMode.Absolute, 6),
                // The review banner, taking no room unless a review is being placed or viewed.
                new Dimension(GridSizeMode.AutoSize),
                // The bar of a comparison, taking none unless there is one.
                new Dimension(GridSizeMode.AutoSize),
                new Dimension(),
            },
            Content = new[]
            {
                new Drawable[]
                {
                    // The minimal boundaries band sits directly beneath the waveform so line/word
                    // structure reads against the audio; the interactive word strip itself lives
                    // in the detail panel, so the panels keep their height.
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Padding = new MarginPadding { Right = timeline_right_inset },
                        Child = new LineBoundariesBand(),
                    },
                },
                new[] { Empty() },
                new Drawable[]
                {
                    ReviewBanner = new ReviewBanner(),
                },
                new Drawable[]
                {
                    CompareBar = new CompareBar(),
                },
                new Drawable[]
                {
                    // The word block view spans the whole width; the line list is a collapsible sidebar
                    // laid over its left side (open by default).
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Children = new Drawable[]
                        {
                            // Edge to edge, the word view running under the collapsed sidebar's toggle as
                            // far left as it runs right; only the panel's controls step around the toggle.
                            detailPanel = new ActiveLineDetailPanel(),
                            lineListSidebar = new LineListSidebar(lineList = new LineListPanel()),
                        },
                    },
                },
            },
        };

        protected override void Update()
        {
            base.Update();

            // Keep the detail panel's buttons and readouts clear of the line list sidebar and its toggle
            // (the covered width includes the toggle's gutter) while the word blocks span the whole
            // width under them.
            if (lineListSidebar.IsLoaded)
                detailPanel.ControlsInset = Math.Max(0, lineListSidebar.CoveredWidth);

            updateReplay();
            updateNoteTicks();
            updateActiveLine();
        }

        /// <summary>
        /// While the song plays, click as the playhead reaches the start of each note (word unit),
        /// and click the lighter sub-tick at each syllable-subdivision boundary (the dotted lines).
        /// A time that is both plays only the word tick (<see cref="EditorTickTimes.Collect"/>
        /// dedupes). Only crossings inside the current frame's window fire; paused/scrubbing and
        /// seek jumps are suppressed by <see cref="EditorTickTracker"/>. Live hit objects are
        /// polled every frame so concurrent line edits (undo storms rebuild instances) are always
        /// reflected.
        /// </summary>
        private void updateNoteTicks()
        {
            // During a tap-timing pass the map still holds the OLD timing; clicking it over the
            // mapper's taps would fight the ear they are timing by. The overlay clicks each tap instead.
            // A version preview ticks the words of the version it plays.
            if (tapOverlay.Active || versionPreview?.State.Value == Visibility.Visible)
            {
                tickTracker.Reset();
                syllableTickTracker.Reset();
                return;
            }

            if (!editorClock.IsRunning)
            {
                // Paused/stopped: forget the frame time so resuming (or a scrub target) never bursts.
                tickTracker.Reset();
                syllableTickTracker.Reset();
                return;
            }

            refreshTickTimes();

            double now = editorClock.CurrentTime;

            var crossedWords = tickTracker.Advance(now, wordTickTimes);
            var crossedSyllables = syllableTickTracker.Advance(now, syllableTickTimes);

            for (int i = 0; i < crossedWords.Count; i++)
                playTick(tickSample, tick_volume);

            for (int i = 0; i < crossedSyllables.Count; i++)
                playTick(syllableTickSample, syllable_tick_volume);
        }

        /// <summary>
        /// Collects the tick times again only if a line instance changed since the last collection.
        /// Checking every live line's identity is cheap and allocates nothing, where collecting
        /// walks every unit, syllable, pause and hold of the song and builds the lists afresh.
        /// </summary>
        private void refreshTickTimes()
        {
            var hitObjects = EditorBeatmap.HitObjects;
            int seen = 0;
            bool unchanged = true;

            for (int i = 0; i < hitObjects.Count && unchanged; i++)
            {
                if (hitObjects[i] is not TypeBeatHitObject hitObject)
                    continue;

                unchanged = seen < tickLines.Count && ReferenceEquals(tickLines[seen], hitObject.Line);
                seen++;
            }

            if (unchanged && seen == tickLines.Count)
                return;

            tickLines.Clear();

            for (int i = 0; i < hitObjects.Count; i++)
            {
                if (hitObjects[i] is TypeBeatHitObject hitObject)
                    tickLines.Add(hitObject.Line);
            }

            (wordTickTimes, syllableTickTimes) = EditorTickTimes.Collect(tickLines);
        }

        /// <summary>The tick times the next running frame plays against, brought up to date first. Test support.</summary>
        internal (IReadOnlyList<double> WordStarts, IReadOnlyList<double> SyllableBoundaries) NoteTickTimes
        {
            get
            {
                refreshTickTimes();
                return (wordTickTimes, syllableTickTimes);
            }
        }

        private static void playTick(Sample? sample, double volume)
        {
            var channel = sample?.GetChannel();

            if (channel == null)
                return;

            channel.Volume.Value = volume;
            channel.Play();
        }

        private void updateActiveLine()
        {
            // Copy is meaningful whenever any line exists to take timings from, and shown to be what is worked on.
            CanCopy.Value = !state.Comparing.Value && (state.ActiveLine.Value != null || state.MultiSelectedLines.Count > 0);
            updateFlagClipboardAvailability();

            if (state.InteractionPinned)
                return;

            presentRequestedLine();
            presentRepeat();

            var ordered = EditorLineSnapshot.For(EditorBeatmap).Lines;

            // Undo/redo replaces every hit object instance: re-bind a stale selection to the same line.
            if (state.SelectedLine.Value is TypeBeatHitObject selected && !EditorBeatmap.HitObjects.Contains(selected))
            {
                var rebound = state.Rebound(ordered, selected);

                // The second half of a split that was undone: on to the whole line, at the same word.
                if (rebound == null && LyricEditState.HolderOfWords(ordered, selected) is (TypeBeatHitObject whole, int firstWord))
                {
                    if (state.SelectedUnitIndex.Value >= 0)
                        state.SelectLineAtWord(whole, firstWord + state.SelectedUnitIndex.Value);

                    rebound = whole;
                }

                state.SelectedLine.Value = rebound;
            }

            // And the shown line's, whose selected words survive the replacement (below).
            var shown = state.ActiveLine.Value;
            var replacement = shown != null && !EditorBeatmap.HitObjects.Contains(shown) ? state.Rebound(ordered, shown) : null;

            var replayed = lineOfReplay(ordered);

            // The list is not scrolled to a line it was at already, only because an undo replaced it.
            if (lastAutoScrolled != null && !EditorBeatmap.HitObjects.Contains(lastAutoScrolled))
                lastAutoScrolled = state.Rebound(ordered, lastAutoScrolled);

            // Same rebind for the multi-selection and its range anchor, dropping vanished lines.
            state.RebindMultiSelection(ordered, o => EditorBeatmap.HitObjects.Contains(o));

            var active = state.SelectedLine.Value;

            // Playback drives the surface: while the song is running the active line tracks the
            // playhead so the word blocks advance with the music, even if a line was selected.
            // A lingering PRIMARY selection is dropped once the song moves onto a different line,
            // so pausing keeps the line you just heard instead of snapping back. A multi-line
            // SECTION survives playback: the mapper marks a section then listens to it before
            // acting on it, and Escape (or any plain click) is the way to drop it. One marked line is
            // no section, and goes as a selected one does (below). While paused,
            // an explicit selection wins; with none, the playhead line is shown. Only listening to the
            // song (the key that started it is held) is no different from being paused: the playhead
            // stays, so what is selected does too. The first moments of the press count as that already,
            // as a line dropped then would not come back. Nor does a replay of a line (the R key), whose pre-roll and
            // end lie in the lines beside it.
            bool playing = editorClock.IsRunning && editorClock.HeldFrom == null && replayed == null;

            if (ordered.Count > 0 && (active == null || playing))
            {
                double now = editorClock.HeldFrom ?? editorClock.CurrentTime;
                var playheadLine = replayed ?? ordered.LastOrDefault(o => o.Line.StartTime <= now) ?? ordered[0];

                if (playing && active != null && active != playheadLine)
                    state.SelectedLine.Value = null;

                active = playheadLine;
            }

            if (state.ActiveLine.Value != active)
            {
                if (playing && active != null && active != replacement)
                    state.DropSingleMark(active);

                state.ActiveLine.Value = active;

                // Reset word focus on line change (keeping a word one click on another line asked
                // for, backlog 343); keep the list following along. The same line after an undo or redo keeps its words.
                if (active != null && active == replacement)
                    state.KeepUnitSelectionFor(active);
                else
                    state.ResetUnitSelectionFor(active);

                if (active != null && lastAutoScrolled != active)
                {
                    lastAutoScrolled = active;
                    lineList.ScrollToActive();
                }
            }
        }

        /// <summary>
        /// Another editor screen asks for a line by selecting it in the beatmap (the setup screen's WPM chart does), which
        /// works whether or not this screen was loaded by then. It is gone to as a click on its row goes to it, and the
        /// request is spent: the selection here is <see cref="LyricEditState"/>'s own.
        /// </summary>
        private void presentRequestedLine()
        {
            if (EditorBeatmap.SelectedHitObjects.Count == 0)
                return;

            var requested = EditorBeatmap.SelectedHitObjects.OfType<TypeBeatHitObject>().FirstOrDefault();
            EditorBeatmap.SelectedHitObjects.Clear();

            // A tap pass holds the surface on the section it is recording.
            if (requested == null || tapOverlay.Active)
                return;

            state.SelectLine(requested);
            editorClock.SeekSmoothlyTo(requested.Line.StartTime);
        }

        /// <summary>
        /// Goes to the place the player stepped to in the question about the same mistake elsewhere (see <see cref="ReviewRepeatCard"/>),
        /// as going to a search match does, but to the word's start.
        /// </summary>
        private void presentRepeat()
        {
            var place = review.Session?.TakeRepeatToShow(EditorBeatmap.BeatmapInfo.OnlineID);

            // Two compared difficulties are both on show, and nothing is selected then.
            if (CompareState.Active)
            {
                if (CompareState.Other != null)
                    place ??= review.Session?.TakeRepeatToShow(CompareState.Other.OnlineID);

                if (place?.WordStartMs is double start)
                    CompareState.ShowWord(start);

                return;
            }

            if (place == null)
                return;

            var ordered = EditorLineSnapshot.For(EditorBeatmap).Lines;

            if (place.LineIndex is not int line || line < 0 || line >= ordered.Count)
                return;

            double time = place.WordStartMs ?? ordered[line].Line.StartTime;

            state.SelectLine(ordered[line]);
            editorClock.SeekSmoothlyTo(time);
            state.RequestViewSnap(time);
            lineList.ScrollToActive();
        }

        internal void QuantizeAll()
        {
            if (MenuCanEdit)
                detailPanel.QuantizeLines(TypeBeatEditorOperations.OrderedLines(EditorBeatmap));
        }

        protected override bool OnKeyDown(KeyDownEvent e)
        {
            // Record-then-commit: no stamping hotkey may mutate the beatmap mid-pass. The overlay
            // holds focus and normally eats these first; this is the belt-and-braces guard.
            if (tapOverlay.Active)
                return base.OnKeyDown(e);

            // A map under review: only replaying, which does not edit it.
            if (state.ReadOnly.Value && e.Key != Key.R)
                return base.OnKeyDown(e);

            if (e.Key == Key.Q && e.ControlPressed && e.ShiftPressed && !e.AltPressed && !e.SuperPressed
                && !e.Repeat && GetContainingInputManager()?.FocusedDrawable is not TextBox)
            {
                QuantizeAll();
                return true;
            }

            if (e.Repeat || e.ControlPressed || e.AltPressed || e.SuperPressed)
                return base.OnKeyDown(e);

            var line = state.ActiveLine.Value;

            switch (e.Key)
            {
                case Key.R when line != null:
                    replayLine(line);
                    return true;

                case Key.Enter when line != null:
                case Key.KeypadEnter when line != null:
                    // Stamp the line boundary at the playhead (moves prev line's end too).
                    TypeBeatEditorOperations.SetLineStart(EditorBeatmap, line, gridTime);
                    return true;

                case Key.T when line != null && state.BackingTrackSelected:
                    detailPanel.StampSelectedBackingWord(line);
                    return true;

                case Key.T when line != null:
                {
                    // Tap-to-time: stamp the focused word (or the first) and advance focus.
                    if (state.SelectedUnitIndex.Value < 0 && state.IsStampedToEnd(line, gridTime))
                    {
                        state.Refuse();
                        return true;
                    }

                    int index = state.SelectedUnitIndex.Value < 0 ? 0 : state.SelectedUnitIndex.Value;

                    if (index < line.Line.Units.Count)
                    {
                        TypeBeatEditorOperations.StampUnitStart(EditorBeatmap, line, index, gridTime);
                        state.SelectUnit(index + 1 < line.Line.Units.Count ? index + 1 : -1);

                        if (index + 1 >= line.Line.Units.Count)
                            state.NoteStampedToEnd(line, gridTime);
                    }

                    return true;
                }

                case Key.S when line != null && state.SelectedUnitIndex.Value > 0:
                    detailPanel.SplitAtSelectedWord();
                    return true;

                case Key.M when line != null:
                    TypeBeatEditorOperations.MergeWithNext(EditorBeatmap, line);
                    return true;

                case Key.D when line != null && state.BackingTrackSelected && state.SelectedBackingInOrder(line.Line.BackingVocals.Count).Length > 0:
                    detailPanel.SubdivideSelectedBackingWords(line);
                    return true;

                case Key.D when line != null && (state.SelectedUnitIndices.Count > 0 || state.SelectedUnitIndex.Value >= 0):
                    subdivideSelectedWords(line);
                    return true;

                case Key.Q when line != null && GetContainingInputManager()?.FocusedDrawable is not TextBox:
                    detailPanel.QuantizeSelectedWords();
                    return true;

                case Key.P when line != null && state.SelectedUnitsInOrder(line.Line.Units.Count).Length > 0
                                && GetContainingInputManager()?.FocusedDrawable is not TextBox:
                    detailPanel.InsertPauseOnSelectedWords();
                    return true;

                case Key.W when line != null && GetContainingInputManager()?.FocusedDrawable is not TextBox:
                    detailPanel.RippleTrim();
                    return true;
            }

            return base.OnKeyDown(e);
        }

        /// <summary>
        /// The back key (Escape): drops the selected lines and words, going back to following the playhead. Returns false
        /// with nothing selected, when the press leaves the editor instead. Not in <see cref="OnKeyDown"/>, which a key
        /// bound to a global action never reaches.
        /// </summary>
        private bool dropSelection()
        {
            if (tapOverlay.Active || (state.SelectedLine.Value == null && state.MultiSelectedLines.Count == 0
                                                                       && state.SelectedUnitIndex.Value < 0 && state.SelectedBackingIndex.Value < 0))
                return false;

            state.DropSelection();
            return true;
        }

        /// <summary>How long after its line a replay (the R key) pauses.</summary>
        private const double replay_tail = 200;

        // A track lands on the sample at or before the time it is sought to, and the clock may still settle by a few milliseconds.
        private const double seek_tolerance = 50;

        private double replayFrom;

        // Whether the song has been seen playing since the replay began, and whether it was sought since.
        private bool replayRunning;
        private bool replaySought;

        // The line being replayed. Where nothing is selected it also stays the one shown after the replay, until the
        // playhead leaves the place the replay paused at.
        private TypeBeatHitObject? replayedLine;
        private double? replayPausedAt;

        private IBindable<bool> seekingOrStopped = null!;

        /// <summary>The R key: plays <paramref name="line"/> from a short pre-roll and pauses just after it ends.</summary>
        private void replayLine(TypeBeatHitObject line)
        {
            replayFrom = Math.Max(0, line.Line.StartTime - 600);
            editorClock.Seek(replayFrom);
            editorClock.Start();

            replayRunning = replaySought = false;
            state.ReplayStopTime = line.Line.EndTime + replay_tail;
            replayedLine = line;
            replayPausedAt = null;
        }

        /// <summary>
        /// Pauses at the end of a replay. A replay that was paused by hand, or left by a seek out of its line or by a tap
        /// pass, is over: what plays after it plays on.
        /// </summary>
        private void updateReplay()
        {
            if (state.ReplayStopTime is not double stop)
                return;

            if (tapOverlay.Active)
            {
                endReplay();
                return;
            }

            if (!editorClock.IsRunning)
            {
                if (replayRunning)
                    endReplay();

                return;
            }

            replayRunning = true;

            // A seek, the one the replay begins with too, reaches the clock's time a frame later.
            if (seekingOrStopped.Value)
                return;

            if (replaySought)
            {
                replaySought = false;

                if (editorClock.CurrentTime < replayFrom - seek_tolerance || editorClock.CurrentTime >= stop - replay_tail - seek_tolerance)
                {
                    endReplay();
                    return;
                }
            }

            if (editorClock.CurrentTime >= stop)
            {
                editorClock.Stop();
                state.ReplayStopTime = null;

                if (state.SelectedLine.Value != null)
                    replayedLine = null;
            }
        }

        private void endReplay()
        {
            state.ReplayStopTime = null;
            replayedLine = null;
        }

        /// <summary>The line a replay is playing, or has just played (see <see cref="replayedLine"/>), or null.</summary>
        private TypeBeatHitObject? lineOfReplay(IReadOnlyList<TypeBeatHitObject> ordered)
        {
            if (replayedLine == null)
                return null;

            bool paused = !editorClock.IsRunning || editorClock.HeldFrom != null;

            if (state.ReplayStopTime == null && (paused || replayPausedAt != null))
            {
                double now = editorClock.HeldFrom ?? editorClock.CurrentTime;
                replayPausedAt ??= now;

                if (!paused || Math.Abs(now - replayPausedAt.Value) > seek_tolerance)
                    return replayedLine = null;
            }

            if (!EditorBeatmap.HitObjects.Contains(replayedLine))
                replayedLine = state.Rebound(ordered, replayedLine);

            return replayedLine;
        }

        protected override void PopOut()
        {
            base.PopOut();

            // The song may play on while another screen is shown, where nothing pauses it.
            endReplay();
        }

        /// <summary>
        /// Deletes the current selection, the same mutations the panel's own buttons make: selected
        /// WORDS go through <see cref="TypeBeatEditorOperations.RemoveWords"/> ("remove word"),
        /// selected LINES through <see cref="TypeBeatEditorOperations.DeleteLines"/> ("delete line"),
        /// either way as one undo step.
        ///
        /// <para>Precedence is <see cref="Copy"/>'s: two or more lines multi-selected means the user
        /// is operating on lines; below that a word selection wins (one exists implicitly whenever a
        /// word is focused); below that the explicitly selected line. Nothing EXPLICITLY selected
        /// deletes NOTHING: with no selection the active line is merely the one the playhead is
        /// passing through, and a stray Delete must not eat it. Selecting EVERY word of a line and deleting them
        /// deletes the line, as the format has no wordless one; so does selecting all but a dash with nothing to type.</para>
        ///
        /// <para>Returns whether anything was deleted, so an unhandled press stays available to the
        /// rest of the editor.</para>
        /// </summary>
        private bool deleteSelection() => selectedDeletion() is Func<bool> delete && delete();

        /// <summary>
        /// The deletion <see cref="deleteSelection"/> would make right now, or null when it would delete nothing. Kept
        /// apart from running it so the right-click menu's Delete is greyed exactly when the key would do nothing.
        /// </summary>
        private Func<bool>? selectedDeletion()
        {
            // Record-then-commit: no hotkey may mutate the beatmap mid-pass (the overlay swallows
            // this action for the duration too; this is the belt-and-braces guard).
            if (tapOverlay.Active || state.ReadOnly.Value)
                return null;

            var active = state.ActiveLine.Value;

            // Selected BACKING words (backlog 445) go the way "remove word" takes them on that track.
            if (state.MultiSelectedLines.Count < 2 && active != null && state.BackingTrackSelected
                && state.SelectedBackingInOrder(active.Line.BackingVocals.Count).Length > 0)
                return () => detailPanel.RemoveSelectedBackingVocals(active);

            if (state.MultiSelectedLines.Count < 2 && active != null)
            {
                int words = TypeBeatEditorOperations.WordCount(active.Line);
                int[] targets = state.SelectedUnitsInOrder(words);

                if (targets.Length > 0)
                {
                    if (targets.Length >= words || TypeBeatEditorOperations.LeavesNothingToType(active.Line, targets))
                    {
                        return () =>
                        {
                            deleteLines(new[] { active });
                            return true;
                        };
                    }

                    return () =>
                    {
                        TypeBeatEditorOperations.RemoveWords(EditorBeatmap, active, targets);

                        // Keep the focus where the deletion happened, as the button does.
                        state.SelectUnit(Math.Min(targets[0], active.Line.Units.Count - 1));
                        return true;
                    };
                }
            }

            if (state.SelectedLine.Value == null && state.MultiSelectedLines.Count == 0)
                return null;

            var lines = state.SelectedLinesInOrder(TypeBeatEditorOperations.OrderedLines(EditorBeatmap));

            if (lines.Count == 0)
                return null;

            return () =>
            {
                deleteLines(lines);
                return true;
            };
        }

        /// <summary>
        /// Deletes <paramref name="lines"/> as one undo step and goes back to playhead-follow, since nothing selected is
        /// left to point at (as "delete line" does).
        /// </summary>
        private void deleteLines(IReadOnlyList<TypeBeatHitObject> lines)
        {
            TypeBeatEditorOperations.DeleteLines(EditorBeatmap, lines);

            state.SelectedLine.Value = null;
            state.ClearMultiLineSelection();
        }

        /// <summary>
        /// Adds one syllable subdivision to every selected word of <paramref name="line"/> (the
        /// primary word alone when there is no multi-selection), as a single undo. A word the caret
        /// is currently inside is cut AT the caret; every other word bisects its widest remaining
        /// segment, so pressing D repeatedly keeps splitting. On a hold it drops a tick instead.
        /// </summary>
        private void subdivideSelectedWords(TypeBeatHitObject line)
        {
            int[] targets = state.SelectedUnitIndices.Count > 0
                ? state.SelectedUnitIndices.OrderBy(i => i).ToArray()
                : state.SelectedUnitIndex.Value >= 0
                    ? new[] { state.SelectedUnitIndex.Value }
                    : System.Array.Empty<int>();

            if (targets.Length == 0)
                return;

            bool refused = false;

            EditorBeatmap.BeginChange();

            foreach (int i in targets)
            {
                if (!TypeBeatEditorOperations.SubdivideWord(EditorBeatmap, line, i, gridTime, state.ShowOriginalLyrics.Value))
                    refused = true;
            }

            EditorBeatmap.EndChange();

            if (refused)
                state.Refuse();
        }

        protected override void Dispose(bool isDisposing)
        {
            // The bottom-bar button belongs to the editor, not to this screen: leaving compose just
            // empties the slot. Nothing has to be removed from the game's drawable tree.
            // It is not set yet when the editor closes before this screen begins to load.
            if (rulesetAction.IsNotNull())
                rulesetAction.Withdraw();

            if (changeHandler != null)
                changeHandler.OnStateChange -= onHistoryStateChanged;

            base.Dispose(isDisposing);
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input.Events;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Fonts;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Edit.Compare;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// Everything about the ACTIVE line, sandwiched between two categorised action rows:
    /// LINE-level actions on top (add at playhead, split before word, merge, delete), then the
    /// line view (index, text and the WPM it asks for),
    /// then the interactive fine-timing surface (<see cref="LyricTimeline"/>), and WORD-level
    /// actions on the bottom (add word, remove word, subdivide, unsubdivide, insert pause, freestyle) right
    /// beside the word blocks they act on. A line with an ORIGINAL text (backlog 330) also gets the
    /// two-row word editor (<see cref="WordScriptEditor"/>) between the readouts and the strip.
    /// The word actions address the TRACK picked on the strip (backlog 445): on the backing track
    /// "add word", "remove word" and the subdivision pair act on backing vocals, and the pause
    /// actions, which only a typed word has, grey out.
    /// </summary>
    public partial class ActiveLineDetailPanel : CompositeDrawable
    {
        [Resolved]
        private EditorTimingSettings timingSettings { get; set; } = null!;

        [Resolved(CanBeNull = true)]
        private TypeBeatRulesetConfigManager? lyricFontConfig { get; set; }

        [Resolved(CanBeNull = true)]
        private LyricFontManager? lyricFontManager { get; set; }

        [Resolved]
        private BindableBeatDivisor beatDivisor { get; set; } = null!;

        public void QuantizeSelectedWords()
        {
            if (state.ReadOnly.Value || state.ActiveLine.Value is not { } line)
                return;

            if (state.BackingTrackSelected)
            {
                quantizeSelectedBackingWords(line);
                return;
            }

            TypeBeatEditorOperations.QuantizeWords(editorBeatmap, line, state.SelectedUnitsInOrder(line.Line.Units.Count), quantizeSnap);
        }

        private void quantizeSelectedBackingWords(TypeBeatHitObject line)
        {
            int[] selected = state.SelectedBackingInOrder(line.Line.BackingVocals.Count);

            if (selected.Length == 0)
                return;

            // The words can swap places on the way to the grid: the selection follows them.
            int primary = System.Math.Max(0, System.Array.IndexOf(selected, state.SelectedBackingIndex.Value));
            int[] quantized = TypeBeatEditorOperations.QuantizeBackingVocals(editorBeatmap, line, selected, quantizeSnap);
            state.SetBackingSelection(quantized, quantized[primary]);
        }

        /// <summary>Quantizes every word of <paramref name="lines"/> to the grid Quantize snaps to, as one undo step (the line list's "Quantize line").</summary>
        internal void QuantizeLines(IReadOnlyList<TypeBeatHitObject> lines)
        {
            if (state.ReadOnly.Value)
                return;

            editorBeatmap.BeginChange();

            if (TypeBeatEditorOperations.QuantizeLines(editorBeatmap, lines, quantizeSnap))
                ReviewEditLog.Quantized(editorBeatmap, lines, timingSettings.GridOption(beatDivisor.Value));

            editorBeatmap.EndChange();
        }

        private double quantizeSnap(double time) => timingSettings.Snap(time, editorBeatmap.ControlPointInfo, beatDivisor.Value, force: true);

        private double gridTime => timingSettings.Snap(editorClock.CurrentTime, editorBeatmap.ControlPointInfo, beatDivisor.Value);

        [Resolved]
        private EditorBeatmap editorBeatmap { get; set; } = null!;

        [Resolved]
        private LyricEditState state { get; set; } = null!;

        [Resolved]
        private EditorClock editorClock { get; set; } = null!;

        [Resolved]
        private LyricComposeScreen compose { get; set; } = null!;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        [Resolved(canBeNull: true)]
        private LyricCompareState? compare { get; set; }

        private FreestyleTextFlow header = null!;
        private IBindable<Colour4?> freestyleColour = null!;
        private OsuSpriteText originalHeader = null!;
        private OsuSpriteText pace = null!;
        private OsuSpriteText otherPace = null!;
        private WordScriptEditor wordScript = null!;

        /// <summary>Commits the word box being typed in, which keeps its focus.</summary>
        public void CommitPendingText() => wordScript.CommitPendingText();

        /// <summary>Whether the cursor is in a word box.</summary>
        public bool IsTyping => wordScript.IsTyping;
        private RoundedButton addLineButton = null!;
        private RoundedButton splitLineButton = null!;
        private RoundedButton mergeNextButton = null!;
        private RoundedButton quantizeButton = null!;
        private RoundedButton deleteLineButton = null!;
        private RoundedButton addWordButton = null!;
        private RoundedButton removeWordButton = null!;
        private RoundedButton subdivideButton = null!;
        private RoundedButton unsubdivideButton = null!;
        private RoundedButton insertPauseButton = null!;
        private RoundedButton freestyleButton = null!;
        private Box background = null!;
        private readonly EditorLyricFontResolutionCache lyricFontResolution = new EditorLyricFontResolutionCache();
        private string? resolvedLyricFont;

        public ActiveLineDetailPanel()
        {
            RelativeSizeAxes = Axes.Both;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            state.ActionRefused += flashRefusal;

            // The preview follows the map's freestyle colour (backlog 384) as the setup screen edits it.
            freestyleColour = editorBeatmap.FreestyleColour.GetBoundCopy();
            freestyleColour.BindValueChanged(c => header.FreestyleColour = FreestyleColourKey.Resolve(c.NewValue), true);
        }

        /// <summary>The panel's error flash, for an action the editor refused (see <see cref="LyricEditState.Refuse"/>).</summary>
        private void flashRefusal() => background.FlashColour(TypeBeatStyle.ErrorChar, 400, Easing.OutQuint);

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (state.IsNotNull())
                state.ActionRefused -= flashRefusal;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            InternalChildren = new Drawable[]
            {
                background = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = TypeBeatStyle.Background,
                    Alpha = 0.4f,
                },
                new GridContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding(padding),
                    RowDimensions = new[]
                    {
                        // Sandwich: LINE-level actions on top, then the readouts, then the
                        // fine-timing word strip, and WORD-level actions on the bottom (so the
                        // word buttons sit right under the word blocks they act on).
                        new Dimension(GridSizeMode.Absolute, 30),
                        new Dimension(GridSizeMode.Absolute, 52),
                        // The two-row word editor for the original text (backlog 330): no room at all
                        // on a line without one.
                        new Dimension(GridSizeMode.AutoSize),
                        new Dimension(),
                        new Dimension(GridSizeMode.Absolute, 30),
                    },
                    Content = new[]
                    {
                        new Drawable[]
                        {
                            // The R hotkey still replays the active line (see LyricComposeScreen);
                            // the button was dropped to declutter the row.
                            // Copy/paste timing stays on the standard ^C/^V hotkeys
                            // (LyricComposeScreen.Copy/Paste); the buttons were dropped.
                            shield(inset(actionRow("line", new Drawable[]
                            {
                                // Named for what they make; WHERE is in the tooltip (the playhead, the
                                // selected word), since the "@" labels read as jargon (backlog 336).
                                addLineButton = actionButton("add line", () => AddLineAt(gridTime), line_button_width, "Adds a new line at the playhead"),
                                splitLineButton = actionButton("split line (S)", SplitAtSelectedWord, line_button_width, "Splits the line in two at the selected word"),
                                mergeNextButton = actionButton("merge next (M)", MergeNext, line_button_width),
                                // Wider than the rest, so that the gear is clear of the text.
                                withGear(quantizeButton = actionButton("Quantize (Q)", QuantizeSelectedWords, line_button_width + 20, "Snap selected words to the current timing grid"),
                                    new QuantizeSettingsButton(() =>
                                    {
                                        compose.CommitPendingText();
                                        compose.QuantizeAll();
                                    })),
                                deleteLineButton = actionButton("delete line", deleteLines, line_button_width),
                            }))),
                        },
                        new Drawable[]
                        {
                            inset(new FillFlowContainer
                            {
                                RelativeSizeAxes = Axes.Both,
                                Direction = FillDirection.Vertical,
                                Spacing = new Vector2(0, 4),
                                Padding = new MarginPadding { Vertical = 8 },
                                Children = new Drawable[]
                                {
                                    // Per-character flow rather than a plain label: the line preview
                                    // is where a mapper checks their '&' authoring, so freestyle
                                    // slots shimmer here in the freestyle colour exactly as they
                                    // will in gameplay.
                                    header = new FreestyleTextFlow(18, TypeBeatStyle.TypedChar),
                                    originalHeader = new OsuSpriteText
                                    {
                                        Font = TypeBeatStyle.Lyric(18),
                                        Colour = TypeBeatStyle.TypedChar,
                                        Alpha = 0,
                                    },
                                    new FillFlowContainer
                                    {
                                        AutoSizeAxes = Axes.Both,
                                        Direction = FillDirection.Horizontal,
                                        Spacing = new Vector2(12, 0),
                                        Children = new Drawable[]
                                        {
                                            pace = new OsuSpriteText { Font = TypeBeatStyle.Mono(13) },
                                            otherPace = new OsuSpriteText
                                            {
                                                Font = TypeBeatStyle.Mono(13),
                                                Colour = TypeBeatStyle.ComparedOther,
                                            },
                                        },
                                    },
                                },
                            }),
                        },
                        new Drawable[]
                        {
                            shield(inset(wordScript = new WordScriptEditor(), autoSizeY: true), autoSizeY: true),
                        },
                        new Drawable[]
                        {
                            new Container
                            {
                                RelativeSizeAxes = Axes.Both,
                                Padding = new MarginPadding { Vertical = 6 },
                                Children = new Drawable[]
                                {
                                    strip = new LyricTimeline(),
                                    // In the middle of the blocks beside the list: the list's toggle, which the rows step around, is higher up.
                                    inset(RepeatCard = new ReviewRepeatCard { X = -(LineListSidebar.TOGGLE_GUTTER + padding) / 2 }),
                                },
                            },
                        },
                        new Drawable[]
                        {
                            shield(inset(actionRow("word", new Drawable[]
                            {
                                addWordButton = actionButton("add word", addWord),
                                removeWordButton = actionButton("remove word", removeWord),
                                subdivideButton = actionButton("subdivide (D)", SubdivideSelectedWords),
                                // Directly right of its inverse: both act on the word selection, and
                                // both grey out (and go inert) when nothing is selected (backlog 390),
                                // this one also when no selected word has a subdivision to take out.
                                unsubdivideButton = actionButton("unsubdivide", UnsubdivideSelectedWords),
                                // The authored rest (see InsertWordPause): a tap-edge, not a text
                                // edit, so it lives beside the subdivision buttons that it is clamped
                                // and dragged like. Also gated on a word being selected (backlog 390).
                                insertPauseButton = actionButton("insert pause (P)", InsertPauseOnSelectedWords),
                                withGear(freestyleButton = actionButton("freestyle", ConvertSelectedWordsToFreestyle), new FreestyleSettingsButton()),
                            }))),
                        },
                    },
                },
            };
        }

        private const float padding = 8;

        /// <summary>The song times the word blocks show right of <see cref="ControlsInset"/>.</summary>
        public (double From, double To) TimesInView
            => (strip.TimeAt(Math.Clamp(strip.ToLocalSpace(ToScreenSpace(new Vector2(ControlsInset, 0))).X, 0, strip.DrawWidth)), strip.TimeAt(strip.DrawWidth));

        private LyricTimeline strip = null!;

        /// <summary>The question about the same mistake elsewhere, under the word blocks (test support).</summary>
        public ReviewRepeatCard RepeatCard { get; private set; } = null!;

        private readonly List<Container> insetRows = new List<Container>();
        private float controlsInset;

        /// <summary>
        /// Left inset, in pixels, for every row EXCEPT the word block timeline: the line and word
        /// buttons, the readouts and the script editor. The compose screen sets it to the width the line
        /// list sidebar covers, so those controls stay clear of an open sidebar while the word blocks
        /// keep spanning the whole width under it.
        /// </summary>
        public float ControlsInset
        {
            get => controlsInset;
            set
            {
                if (controlsInset == value)
                    return;

                controlsInset = value;

                foreach (var row in insetRows)
                    row.Padding = new MarginPadding { Left = value };
            }
        }

        private Container inset(Drawable content, bool autoSizeY = false)
        {
            var row = autoSizeY
                ? new Container { RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Child = content }
                : new Container { RelativeSizeAxes = Axes.Both, Child = content };
            row.Padding = new MarginPadding { Left = controlsInset };
            insetRows.Add(row);
            return row;
        }

        /// <summary>
        /// Shields a row of editing controls while the map is read-only for a review. Only the action rows and the script
        /// editor are shielded: the word strip is a row of this panel too, and a reviewer picks words on it.
        /// </summary>
        private Drawable shield(Drawable row, bool autoSizeY = false)
        {
            var shielded = new ReadOnlyShield(state.ReadOnly) { Child = row };

            if (autoSizeY)
            {
                shielded.RelativeSizeAxes = Axes.X;
                shielded.AutoSizeAxes = Axes.Y;
            }
            else
                shielded.RelativeSizeAxes = Axes.Both;

            return shielded;
        }

        /// <summary>Width of the four LINE action buttons (see the note where they are built).</summary>
        private const float line_button_width = 100;

        private RoundedButton actionButton(string text, System.Action action, float width = 108, string? tooltip = null) => new InertWhenDisabledButton
        {
            Text = text,
            Action = () =>
            {
                // A click takes the focus only after it was handled, so the text being typed is not in the map yet.
                compose.CommitPendingText();
                action();
            },
            Width = width,
            Height = 30,
            TooltipText = tooltip ?? string.Empty,
        };

        /// <summary>
        /// A button that takes NO positional input at all while <see cref="ClickableContainer.Enabled"/>
        /// is false (backlog 390): no press, no hover, and therefore no click or hover sample. The
        /// stock chain only skips the button's own <see cref="ClickableContainer.Action"/> when
        /// disabled, and the click SOUND is played by a separate <c>HoverClickSounds</c> child whose
        /// hit-test still reaches the button, so a disabled button would otherwise stay clickable and
        /// play the (quiet) disabled select sample. The panel's buttons are meant to be silent and
        /// inert while they have nothing to act on, so they refuse the input outright instead. The greyed
        /// render is unchanged and comes from <c>OsuButton</c>'s own disabled tint, so this class
        /// adds no colour of its own.
        /// </summary>
        private partial class InertWhenDisabledButton : RoundedButton
        {
            public override bool ReceivePositionalInputAt(Vector2 screenSpacePos)
                => Enabled.Value && base.ReceivePositionalInputAt(screenSpacePos);
        }

        /// <summary><paramref name="button"/> with <paramref name="gear"/> in its top right corner, which works also while the button is greyed out.</summary>
        private static Drawable withGear(Drawable button, GearButton gear)
        {
            gear.Anchor = gear.Origin = Anchor.TopRight;
            return new Container { AutoSizeAxes = Axes.Both, Children = new[] { button, gear } };
        }

        /// <summary>The gear on an action button, which opens what else there is to the button.</summary>
        internal abstract partial class GearButton : OsuClickableContainer, IHasPopover
        {
            private SpriteIcon icon = null!;

            [BackgroundDependencyLoader]
            private void load()
            {
                Size = new Vector2(20, 16);
                Action = this.ShowPopover;

                Add(icon = new SpriteIcon
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Size = new Vector2(10),
                    Icon = FontAwesome.Solid.Cog,
                    Alpha = 0.7f,
                });
            }

            protected override bool OnHover(HoverEvent e)
            {
                icon.FadeIn(100);
                return base.OnHover(e);
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                icon.FadeTo(0.7f, 100);
                base.OnHoverLost(e);
            }

            public abstract Popover GetPopover();
        }

        /// <summary>The gear on the quantize button: the same for every line of the map.</summary>
        internal partial class QuantizeSettingsButton : GearButton
        {
            private readonly Action quantizeAll;

            public QuantizeSettingsButton(Action quantizeAll)
            {
                this.quantizeAll = quantizeAll;
            }

            public override Popover GetPopover() => new QuantizePopover(quantizeAll);

            private partial class QuantizePopover : OsuPopover
            {
                public QuantizePopover(Action quantizeAll)
                {
                    // Below, clear of the button it is about, which is at the top.
                    AllowableAnchors = new[] { Anchor.BottomCentre };

                    Child = new RoundedButton
                    {
                        Text = "Quantize all (Ctrl+Shift+Q)",
                        Width = 220,
                        Height = 30,
                        Action = () =>
                        {
                            quantizeAll();
                            this.HidePopover();
                        },
                    };
                }
            }
        }

        /// <summary>The gear on the freestyle button: what the button makes of a word.</summary>
        internal partial class FreestyleSettingsButton : GearButton
        {
            public override Popover GetPopover() => new SettingsPopover();

            private partial class SettingsPopover : OsuPopover
            {
                [BackgroundDependencyLoader]
                private void load(OsuConfigManager config)
                {
                    // Above, clear of the button it is about.
                    AllowableAnchors = new[] { Anchor.TopCentre };

                    Child = new Container
                    {
                        Width = 260,
                        AutoSizeAxes = Axes.Y,
                        Child = new FormCheckBox
                        {
                            Caption = "One character per syllable",
                            Current = config.GetBindable<bool>(OsuSetting.EditorFreestylePerSyllable),
                        },
                    };
                }
            }
        }

        /// <summary>
        /// One categorised action row: a small caption ("line" / "word") then its buttons, flowing
        /// from the left, scaled down to fit the panel. Editing modes live in the shared timing toolbar.
        /// </summary>
        private static Drawable actionRow(string category, Drawable[] buttons)
        {
            var row = new FillFlowContainer
            {
                AutoSizeAxes = Axes.Both,
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(6, 0),
            };

            row.Add(new Container
            {
                Width = 36,
                Height = 30,
                Child = new OsuSpriteText
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Text = category,
                    Font = TypeBeatStyle.Mono(11),
                    Colour = TypeBeatStyle.UntypedChar,
                },
            });

            row.AddRange(buttons);

            return new FitToWidthContainer(row);
        }

        protected override void Update()
        {
            base.Update();

            strip.CoveredBelow = RepeatCard.CoveredHeight;

            string? nextLyricFont = lyricFontResolution.ResolveForEditor(lyricFontConfig, lyricFontManager);

            if (!string.Equals(nextLyricFont, resolvedLyricFont, System.StringComparison.Ordinal))
            {
                resolvedLyricFont = nextLyricFont;
                header.FontFamily = resolvedLyricFont;
                originalHeader.Font = TypeBeatStyle.Lyric(18, resolvedLyricFont);
            }

            var lineActions = AvailableLineActions();

            addLineButton.Enabled.Value = lineActions.AddLine;
            splitLineButton.Enabled.Value = lineActions.SplitLine;
            mergeNextButton.Enabled.Value = lineActions.MergeNext;
            deleteLineButton.Enabled.Value = lineActions.DeleteLine;

            var actions = AvailableWordActions();

            quantizeButton.Enabled.Value = actions.Quantize;
            addWordButton.Enabled.Value = actions.AddWord;
            removeWordButton.Enabled.Value = actions.RemoveWord;
            subdivideButton.Enabled.Value = actions.Subdivide;
            unsubdivideButton.Enabled.Value = actions.Unsubdivide;
            insertPauseButton.Enabled.Value = actions.InsertPause;
            freestyleButton.Enabled.Value = actions.Freestyle;

            var line = state.ActiveLine.Value;
            bool live = line != null && editorBeatmap.HitObjects.Contains(line);

            if (line == null || !live)
            {
                header.Alpha = 1;
                originalHeader.Alpha = 0;
                // A BLANK map (an audio-only import) has no lines at all, so "click one" would be
                // advice about something that does not exist: point at the two ways to author the
                // very first line instead.
                header.Text = editorBeatmap.HitObjects.Count == 0
                    ? "no lyrics yet, press \"add line\" above (or double-click the timeline) to write the first line"
                    : "no line selected";
                pace.Text = otherPace.Text = string.Empty;
                return;
            }

            // A tap-timing pass shows only the section it is recording, and the preview is the one
            // place a whole line's text is spelled out. If the pinned active line happens to sit
            // outside the pass, its lyric goes away with the rest until the pass ends.
            if (state.HiddenByTapScope(line))
            {
                header.Alpha = 1;
                originalHeader.Alpha = 0;
                header.Text = "tap timing: timing another section";
                pace.Text = otherPace.Text = string.Empty;
                return;
            }

            var l = line.Line;
            string? original = state.ShowOriginalLyrics.Value ? TypeBeatEditorOperations.OriginalCaption(l) : null;
            header.Alpha = original == null ? 1 : 0;
            originalHeader.Alpha = original == null ? 0 : 1;

            if (original == null)
                header.Text = $"line {line.LineIndex + 1}: {l.RawText}";
            else
                originalHeader.Text = $"line {line.LineIndex + 1}: {LyricEscapes.Escape(original)}";

            (pace.Text, otherPace.Text) = pacesOf(line);
            pace.Colour = measuredComparison == null ? TypeBeatStyle.UntypedChar : TypeBeatStyle.ComparedOpen;
        }

        private LyricLine? measuredLine;
        private bool measuredLiterate;
        private LyricComparison? measuredComparison;
        private (string, string) measuredPaces = (string.Empty, string.Empty);

        /// <summary>
        /// The line's WPM, and in a comparison that of the other difficulty over the same words. Lines that the two break up
        /// differently are measured together. An edit replaces the line's record, so it is only measured again once that or
        /// the comparison changes.
        /// </summary>
        private (string Open, string Other) pacesOf(TypeBeatHitObject line)
        {
            var comparison = compare?.Typed;

            if (ReferenceEquals(measuredLine, line.Line) && measuredLiterate == line.Literate && measuredComparison == comparison)
                return measuredPaces;

            measuredLine = line.Line;
            measuredLiterate = line.Literate;
            measuredComparison = comparison;

            return measuredPaces = comparison?.LinesWith(line.Line) is ComparedLines lines
                ? (paceOf(linesOf(comparison.Open, lines.Open), line.Literate), paceOf(linesOf(comparison.Other, lines.Other), line.Literate))
                : (paceOf(new[] { line.Line }, line.Literate), string.Empty);
        }

        private static IEnumerable<LyricLine> linesOf(ComparedSide side, IReadOnlyList<int> lines) => lines.Select(i => side.Lines[i]);

        /// <summary>
        /// The WPM of <paramref name="lines"/> as the map's Average WPM would count them alone: their characters over the time
        /// they are sung, each rest counting for at most a second. Empty when they ask for no typing speed.
        /// </summary>
        private static string paceOf(IEnumerable<LyricLine> lines, bool literate)
        {
            double wpm = LyricPaceStatistics.Compute(lines, literate).AverageWpm;
            return wpm > 0 ? $"{wpm:0} WPM" : string.Empty;
        }

        /// <summary>Which line actions apply right now (see <see cref="AvailableLineActions"/>).</summary>
        internal readonly record struct LineActions(bool AddLine, bool SplitLine, bool MergeNext, bool DeleteLine);

        /// <summary>
        /// Which of the line buttons would do something right now, by the rules the right-click menus grey out by. While the
        /// song plays "add line" stays lit: it would blink at every line the playhead passes.
        /// </summary>
        internal LineActions AvailableLineActions()
        {
            // As the word actions: nothing changes the sheet a tap pass is timing.
            if (state.TapSession != null)
                return default;

            var lines = EditorLineSnapshot.For(editorBeatmap).Lines;
            var line = state.ActiveLine.Value;
            bool live = line != null && editorBeatmap.HitObjects.Contains(line);

            return new LineActions(
                AddLine: editorClock.IsRunning || TypeBeatEditorOperations.CanAddLineAt(lines, gridTime),
                SplitLine: live && TypeBeatEditorOperations.CanSplitLine(line!, state.SelectedUnitIndex.Value),
                MergeNext: live && lines[^1] != line,
                DeleteLine: live);
        }

        /// <summary>Which word actions apply right now (see <see cref="AvailableWordActions"/>).</summary>
        internal readonly record struct WordActions(bool AddWord, bool RemoveWord, bool Subdivide, bool Unsubdivide, bool InsertPause, bool Freestyle, bool Quantize);

        /// <summary>
        /// Which of the word actions apply to the active line and its selection right now: what greys the word buttons
        /// out, and the word strip's right-click menu with them.
        /// </summary>
        internal WordActions AvailableWordActions()
        {
            var line = state.ActiveLine.Value;
            bool live = line != null && editorBeatmap.HitObjects.Contains(line);

            // Word mutation needs a live line, and never runs mid tap-pass: a pass is
            // record-then-commit, so the sheet it is timing must not change under it.
            bool editable = live && state.TapSession == null;

            // A word is selected when the active line's word selection is non-empty: the shared
            // predicate the four word-edit buttons greys out on (backlog 390), so none of them can
            // edit the map (or make a click sound) with nothing selected. "add word" is exempt: it
            // appends to the line's end with nothing selected, so it needs only a live editable line.
            // "remove word" additionally needs a removal target (a whole-line selection is refused).
            bool wordSelected = editable && line != null && selectedWords(line).Length > 0;

            // On the BACKING track (backlog 445) "remove word" needs a selected backing word as well, and
            // the typed-word actions have nothing to act on.
            bool backing = state.BackingTrackSelected;
            bool backingWordSelected = backing && editable && line != null && state.SelectedBackingInOrder(line.Line.BackingVocals.Count).Length > 0;

            return new WordActions(
                AddWord: editable,
                RemoveWord: backing ? backingWordSelected : wordSelected && line != null && removalTargets(line).Length > 0,
                Subdivide: backing ? backingWordSelected : wordSelected,
                Unsubdivide: editable && hasSubdivisionToRemove(),
                InsertPause: wordSelected && !backing,
                Freestyle: wordSelected && !backing,
                Quantize: backing ? backingWordSelected : wordSelected);
        }

        /// <summary>
        /// Whether "unsubdivide" would take anything out: a selected word with a subdivision, or on the backing track a
        /// selected word in more than one piece.
        /// </summary>
        private bool hasSubdivisionToRemove()
        {
            if (state.ActiveLine.Value is not TypeBeatHitObject line)
                return false;

            if (state.BackingTrackSelected)
            {
                var words = line.Line.BackingVocals;
                return state.SelectedBackingInOrder(words.Count).Any(i => BackingVocals.RunEnd(words, i) > BackingVocals.RunStart(words, i));
            }

            return selectedWords(line).Any(i => i < line.Line.Units.Count && line.Line.Units[i].SyllableBoundaries.Count > 0);
        }

        /// <summary>"add line": a new line at <paramref name="time"/>, selected (the button passes the snapped playhead).</summary>
        internal void AddLineAt(double time)
        {
            if (TypeBeatEditorOperations.AddLine(editorBeatmap, time) is TypeBeatHitObject added)
                state.SelectLine(added);
            else
                state.Refuse();
        }

        /// <summary>
        /// "split line (S)": splits the active line before the selected word, which stays selected as the first word of the
        /// new line. Left on the old line, the selection would point past its end, and Delete would take the whole line.
        /// </summary>
        internal void SplitAtSelectedWord()
        {
            if (state.ActiveLine.Value is not TypeBeatHitObject line || state.SelectedUnitIndex.Value <= 0)
                return;

            int count = editorBeatmap.HitObjects.Count;

            TypeBeatEditorOperations.SplitLine(editorBeatmap, line, state.SelectedUnitIndex.Value);

            if (editorBeatmap.HitObjects.Count == count)
                return;

            var ordered = TypeBeatEditorOperations.OrderedLines(editorBeatmap);

            state.DropSection();
            state.ClearUnitSelection();
            state.SelectLineAtWord(ordered[ordered.IndexOf(line) + 1], 0);
        }

        /// <summary>
        /// The words a word-level action addresses: the multi-selection when there is one, else the
        /// primary focused word, else none (each action decides what "nothing selected" means for
        /// it). Ascending, and never past the end of the line's word list.
        /// </summary>
        private int[] selectedWords(TypeBeatHitObject line) => state.SelectedUnitsInOrder(wordCount(line));

        /// <summary>
        /// The words "remove word" would delete: the selection, or the LAST word when nothing is
        /// selected. EMPTY when the deletion would leave the line wordless, or with nothing to type (the
        /// format has no such line), which is exactly what greys the button out.
        /// </summary>
        private int[] removalTargets(TypeBeatHitObject line)
        {
            int words = wordCount(line);
            int[] targets = selectedWords(line);

            if (targets.Length == 0 && words > 0)
                targets = new[] { words - 1 };

            return targets.Length < words && !TypeBeatEditorOperations.LeavesNothingToType(line.Line, targets) ? targets : System.Array.Empty<int>();
        }

        private static int wordCount(TypeBeatHitObject line) => TypeBeatEditorOperations.WordCount(line.Line);

        private void addWord()
        {
            if (state.ActiveLine.Value is not TypeBeatHitObject line)
                return;

            // The backing track: a backing word at the playhead (after the last one when the playhead
            // is outside the line), selected so its block lights up where it landed.
            if (state.BackingTrackSelected)
            {
                int added = TypeBeatEditorOperations.AddBackingVocal(editorBeatmap, line, gridTime);

                if (added >= 0)
                    state.SelectBackingWord(added);

                return;
            }

            // Inserted after the PRIMARY selected word (the anchor of any multi-selection);
            // nothing selected appends at the line's end.
            int after = state.SelectedUnitIndex.Value;
            int inserted = after >= 0 ? after + 1 : line.Line.Units.Count;

            if (TypeBeatEditorOperations.AddWord(editorBeatmap, line, after))
                state.SelectUnit(System.Math.Min(inserted, line.Line.Units.Count - 1));
        }

        private void removeWord()
        {
            if (state.ActiveLine.Value is not TypeBeatHitObject line)
                return;

            if (state.BackingTrackSelected)
            {
                RemoveSelectedBackingVocals(line);
                return;
            }

            int[] targets = removalTargets(line);

            if (targets.Length == 0)
                return;

            // Every selected word goes as ONE undo (same idiom as subdivide). Shared with the
            // Delete key, which runs the same op over the same selection (LyricComposeScreen).
            TypeBeatEditorOperations.RemoveWords(editorBeatmap, line, targets);

            // Keep the focus where the deletion happened: whatever shifted into the lowest removed
            // slot, clamped to the line's new end.
            state.SelectUnit(System.Math.Min(targets[0], line.Line.Units.Count - 1));
        }

        /// <summary>
        /// Removes the selected backing words of <paramref name="line"/>, as one undo step, keeping the
        /// selection on whatever took the first one's place. Shared with the Delete key on the backing track.
        /// </summary>
        public bool RemoveSelectedBackingVocals(TypeBeatHitObject line)
        {
            int count = line.Line.BackingVocals.Count;

            if (count == 0 || state.TapSession != null || state.ReadOnly.Value)
                return false;

            int[] targets = state.SelectedBackingInOrder(count);

            if (targets.Length == 0)
                return false;

            TypeBeatEditorOperations.RemoveBackingVocals(editorBeatmap, line, targets);

            if (line.Line.BackingVocals.Count > 0)
                state.SelectBackingWord(BackingVocals.RunStart(line.Line.BackingVocals, System.Math.Min(targets[0], line.Line.BackingVocals.Count - 1)));
            else
                state.SelectBackingTrack();

            return true;
        }

        /// <summary>
        /// Tap-to-time on the backing track (the T key): the selected backing word, else the line's first, starts at the
        /// playhead and the next one is selected, as T does with typed words. Never touches the typed words.
        /// </summary>
        public void StampSelectedBackingWord(TypeBeatHitObject line)
        {
            var words = line.Line.BackingVocals;

            if (words.Count == 0 || (state.SelectedBackingIndex.Value < 0 && state.IsStampedToEnd(line, gridTime)))
            {
                state.Refuse();
                return;
            }

            int head = BackingVocals.RunStart(words, System.Math.Clamp(state.SelectedBackingIndex.Value, 0, words.Count - 1));
            int after = BackingVocals.RunEnd(words, head) + 1;

            // Stamped past the words after it, it leaves them its place.
            int next = TypeBeatEditorOperations.StampBackingVocalStart(editorBeatmap, line, head, gridTime) > head ? head : after;

            if (after < words.Count)
                state.SelectBackingWord(next);
            else
            {
                state.SelectBackingTrack();
                state.NoteStampedToEnd(line, gridTime);
            }
        }

        /// <summary>
        /// "subdivide" on the backing track (backlog 452), for the button and the D key: every selected
        /// backing word gets one more piece, as one undo, and stays selected. A word with nothing left to
        /// cut flashes the panel.
        /// </summary>
        public void SubdivideSelectedBackingWords(TypeBeatHitObject line)
        {
            if (state.ReadOnly.Value)
                return;

            editBackingWords(line, (head, caret) => TypeBeatEditorOperations.SubdivideBackingVocal(editorBeatmap, line, head, caret), refuses: true);
        }

        /// <summary>
        /// Applies a piece-count edit to every selected backing word, last first so the earlier indices
        /// hold, then selects the same words again where they ended up.
        /// </summary>
        private void editBackingWords(TypeBeatHitObject line, System.Func<int, double?, bool> edit, bool refuses)
        {
            var words = line.Line.BackingVocals;
            int[] heads = state.SelectedBackingInOrder(words.Count).Select(i => BackingVocals.RunStart(words, i)).Distinct().OrderBy(i => i).ToArray();

            if (heads.Length == 0)
                return;

            int ordinalOf(IReadOnlyList<BackingVocal> list, int head) => Enumerable.Range(0, head).Count(i => !list[i].Joined);

            int[] ordinals = heads.Select(h => ordinalOf(words, h)).ToArray();
            bool refused = false;

            editorBeatmap.BeginChange();

            foreach (int head in Enumerable.Reverse(heads))
            {
                if (!edit(head, gridTime))
                    refused = true;
            }

            editorBeatmap.EndChange();

            var edited = line.Line.BackingVocals;
            int[] editedHeads = Enumerable.Range(0, edited.Count).Where(i => !edited[i].Joined).ToArray();

            state.SelectBackingTrack();

            foreach (int ordinal in ordinals)
            {
                if (ordinal < editedHeads.Length)
                    state.ToggleBackingWord(editedHeads[ordinal]);
            }

            if (refused && refuses)
                state.Refuse();
        }

        /// <summary>"subdivide (D)" on either track.</summary>
        internal void SubdivideSelectedWords()
        {
            if (state.ActiveLine.Value is not TypeBeatHitObject line)
                return;

            if (state.BackingTrackSelected)
            {
                SubdivideSelectedBackingWords(line);
                return;
            }

            // Every selected word gets a subdivision (the primary alone when nothing is multi-selected),
            // as one undo. A word the caret is currently inside is cut AT the caret; every other word
            // (and a caret that is outside the active words) bisects its widest remaining segment, so
            // pressing again keeps splitting. The draggable dotted lines appear in the timeline.
            int[] targets = selectedWords(line);

            if (targets.Length == 0)
                return;

            // On a hold this drops a tick instead; a refused tick flashes the panel.
            bool refused = false;

            editorBeatmap.BeginChange();

            foreach (int i in targets)
            {
                if (!TypeBeatEditorOperations.SubdivideWord(editorBeatmap, line, i, gridTime, state.ShowOriginalLyrics.Value))
                    refused = true;
            }

            editorBeatmap.EndChange();

            if (refused)
                state.Refuse();
        }

        /// <summary>"unsubdivide" on either track.</summary>
        internal void UnsubdivideSelectedWords()
        {
            if (state.ActiveLine.Value is not TypeBeatHitObject line)
                return;

            if (state.BackingTrackSelected)
            {
                editBackingWords(line, (head, _) => TypeBeatEditorOperations.UnsubdivideBackingVocal(editorBeatmap, line, head), refuses: false);
                return;
            }

            // The inverse press of "subdivide", over the same selection and as one undo: each
            // selected word loses ONE boundary, the one merging its narrowest adjacent pair, so a
            // word subdivided N times comes back after N presses. A plain word is left alone.
            int[] targets = selectedWords(line);

            if (targets.Length == 0)
                return;

            bool refused = false;
            editorBeatmap.BeginChange();

            foreach (int i in targets)
            {
                if (line.Line.Units[i].SyllableBoundaries.Count > 0
                    && !TypeBeatEditorOperations.RemoveNarrowestSyllableBoundary(editorBeatmap, line, i))
                    refused = true;
            }

            editorBeatmap.EndChange();
            if (refused)
                state.Refuse();
        }

        /// <summary>
        /// Inserts a rest at the playhead for one selected word. Multiple selected words instead
        /// join at their existing seams: timing gaps become pauses and touching words subdivisions.
        /// The button and P shortcut share this action and its single undo step.
        /// </summary>
        public void InsertPauseOnSelectedWords()
        {
            if (state.TapSession != null || state.ReadOnly.Value || state.ActiveLine.Value is not TypeBeatHitObject line
                || !editorBeatmap.HitObjects.Contains(line))
                return;

            int[] targets = selectedWords(line);

            if (targets.Length == 0)
                return;

            if (targets.Length == 1)
            {
                if (TypeBeatEditorOperations.InsertWordPause(editorBeatmap, line, targets[0], gridTime) == null)
                    state.Refuse();

                return;
            }

            int[] mergedSelection = TypeBeatEditorOperations.MergeSelectedWords(editorBeatmap, line, targets);

            if (mergedSelection.Length == 0)
            {
                state.Refuse();
                return;
            }

            state.SelectUnit(mergedSelection[0]);
            state.SelectedUnitIndices.UnionWith(mergedSelection);
        }

        /// <summary>
        /// The word a ripple trim would cut: the active line's word under the playhead, which must be one of the selected
        /// words when any are. -1 when there is none.
        /// </summary>
        internal int RippleTrimTarget()
        {
            if (state.TapSession != null || state.ReadOnly.Value || state.BackingTrackSelected
                || state.ActiveLine.Value is not TypeBeatHitObject line || !editorBeatmap.HitObjects.Contains(line))
                return -1;

            double playhead = editorClock.CurrentTime;
            int[] selected = selectedWords(line);

            for (int i = 0; i < line.Line.Units.Count; i++)
            {
                if (line.Line.Units[i].StartTime < playhead && playhead < line.Line.Units[i].EndTime)
                    return selected.Length == 0 || selected.Contains(i) ? i : -1;
            }

            return -1;
        }

        /// <summary>
        /// "ripple trim", for the W key and the word menu: cuts <see cref="RippleTrimTarget"/> at the playhead and pulls the
        /// rest of the line in behind it. A selection moves on to the next word, as tap-to-time's does, so the key can be
        /// pressed at the end of one word after another while the song plays.
        /// </summary>
        internal void RippleTrim()
        {
            int target = RippleTrimTarget();

            if (target < 0 || state.ActiveLine.Value is not TypeBeatHitObject line
                || !TypeBeatEditorOperations.RippleTrimWord(editorBeatmap, line, target, gridTime))
            {
                state.Refuse();
                return;
            }

            if (selectedWords(line).Length > 0)
                state.SelectUnit(target + 1 < line.Line.Units.Count ? target + 1 : -1);
        }

        /// <summary>"freestyle": the selected words become freestyle slots.</summary>
        internal void ConvertSelectedWordsToFreestyle()
        {
            if (state.ActiveLine.Value is TypeBeatHitObject line)
                TypeBeatEditorOperations.ConvertWordsToFreestyle(editorBeatmap, line, selectedWords(line), config.Get<bool>(OsuSetting.EditorFreestylePerSyllable));
        }

        /// <summary>"merge next (M)": the active line takes in the one after it.</summary>
        internal void MergeNext()
        {
            if (state.ActiveLine.Value is TypeBeatHitObject line)
                TypeBeatEditorOperations.MergeWithNext(editorBeatmap, line);
        }

        /// <summary>"delete line": every line of a multi-line selection, else the line shown, as one undo step.</summary>
        private void deleteLines()
        {
            if (state.ActiveLine.Value is not TypeBeatHitObject line)
                return;

            TypeBeatEditorOperations.DeleteLines(editorBeatmap, state.MultiSelectedLines.Count > 0
                ? state.SelectedLinesInOrder(TypeBeatEditorOperations.OrderedLines(editorBeatmap))
                : new List<TypeBeatHitObject> { line });

            state.SelectedLine.Value = null;
            state.ClearMultiLineSelection();
        }
    }
}

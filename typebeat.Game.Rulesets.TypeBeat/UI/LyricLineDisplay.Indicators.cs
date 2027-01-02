// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.IO.Stores;
using osu.Framework.Text;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Rulesets.Scoring;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    // The sung highlight the stage feeds every frame and the judgement indicators drawn from it:
    // the indicator modes (fade-in and bottom-to-top fill), the approach bars, the
    // judgement-coloured bars, the pace bar reveal, the sung brightness and text pop-in.
    public partial class LyricLineDisplay
    {
        /// <summary>Index into the shown grouping's <see cref="SyllableGrouping.Groups"/> of the group currently being sung,
        /// -1 = none. Stage-fed (see <see cref="SetSungSyllable"/>); time-driven state, so it lives
        /// beside the sung sweep rather than in the pull-based cell states.</summary>
        private int sungSyllable = -1;
        private readonly bool[] litCells;
        private readonly float[] litAmounts;
        private readonly float[] indicatorProgress;
        private readonly float[] indicatorRelease;
        private JudgementIndicatorMode judgementIndicator;
        private bool approachBarsEnabled;
        private PaceBarRevealMode paceBarReveal = PaceBarRevealMode.Off;
        private bool judgementColouredBarsEnabled;
        // Per-cell indicator drawables, made only for the cells that draw one (see
        // updateIndicatorsBeforeChildren). A null entry is a cell with nothing on screen.
        private JudgementColourBar?[] judgementColourBars = Array.Empty<JudgementColourBar?>();
        private float revealedPaceWidth;
        private float paceColourGradient = 100f;
        private FloatingIndicatorBar?[] floatingBars = Array.Empty<FloatingIndicatorBar?>();
        private Box?[] flatApproachBars = Array.Empty<Box?>();
        private readonly Stack<Box> idleFlatApproachBars = new Stack<Box>();
        private int shownFlatApproachBars;
        public const double INDICATOR_RELEASE_DURATION_MS = 100;
        private const double approach_bar_fade_in_duration_ms = 100;
        private bool syllableFadeInEnabled;
        private bool syllableColourFillEnabled;
        private float syllableFadeInDuration = TypeBeatRulesetConfigManager.DEFAULT_SYLLABLE_FADE_IN_DURATION_MS;
        private float indicatorAlignment = TypeBeatRulesetConfigManager.DEFAULT_ALIGNMENT_PERCENT;
        private float approachBarAlignment = TypeBeatRulesetConfigManager.DEFAULT_ALIGNMENT_PERCENT;
        private GlyphColourFill?[] glyphColourFills = Array.Empty<GlyphColourFill?>();
        private readonly Stack<GlyphColourFill> idleGlyphColourFills = new Stack<GlyphColourFill>();
        private int shownGlyphColourFills;

        // Each cell's ink as last measured for the fill, and the text it was measured on.
        private string?[] glyphInkTexts = Array.Empty<string?>();
        private (float Top, float Bottom)?[] glyphInks = Array.Empty<(float Top, float Bottom)?>();
        private readonly bool[] popInApplied;
        private bool textPopInEnabled;
        private float textPopInAmount = TypeBeatRulesetConfigManager.DEFAULT_TEXT_POP_IN_AMOUNT;
        private double sungTime = double.NaN;

        public const float TEXT_POP_IN_MIN_SCALE = 1 - TypeBeatRulesetConfigManager.DEFAULT_TEXT_POP_IN_AMOUNT / 100f;
        public const double TEXT_POP_IN_DURATION_MS = 140;
        private float sungBrightness = 50f;

        /// <summary>Light exactly one syllable, or clear all groups with -1.</summary>
        public void SetSungSyllable(int index)
        {
            sungSyllable = index;
            if (index < 0)
                sungTime = double.NaN;
            for (int i = 0; i < litCells.Length; i++)
            {
                bool lit = index >= 0 && grouping.IndexOf(i) == index;
                indicatorProgress[i] = indicatorRelease[i] = lit ? 1 : 0;
                setCellLit(i, lit);
            }
        }

        /// <summary>Absolute song-time indicators; pauses, rates and seeks cannot accumulate animation drift.
        /// Each cell's span and Great window are the judge's own, read on every feed.</summary>
        public void SetSungWindow(double time)
        {
            sungTime = time;
            int primary = -1;

            for (int i = 0; i < litCells.Length; i++)
            {
                var (start, end) = sungSpan(i);
                var windows = windowsFor(i);
                // The bottom-to-top fill rises letter by letter on each cell's own target, kept inside its
                // judged span. Its release stays on the span's end, since the cell grades Great until
                // then. Fade-in and pop-in keep the span's start. Indicator Alignment moves only the
                // completion (and with it the lead-in's start), never the release.
                double completion = indicatorCompletion(i, glyphFillMode);
                double approachStart = judgementIndicator == JudgementIndicatorMode.None ? start - windows.GreatEarly : completion - syllableFadeInDuration;
                float release = IndicatorRelease(time, end + windows.GreatLate);
                bool lit = Line.Cells[i].IsCountable && time >= approachStart && release > 0;
                float progress = lit ? judgementIndicator == JudgementIndicatorMode.None ? 1 : SyllableFadeInProgress(time, completion, syllableFadeInDuration) : 0;
                indicatorProgress[i] = progress;
                indicatorRelease[i] = lit ? release : 0;
                float amount = judgementIndicator == JudgementIndicatorMode.FadeIn ? ExponentialIndicatorProgress(progress) : progress;
                int group = grouping.IndexOf(i);
                if (lit && group >= 0 && (primary < 0 || time >= start && time <= end))
                    primary = group;
                setCellLit(i, lit, amount * release);
                applyTextPopIn(i);
            }
            sungSyllable = primary;
            updatePaceRail(time);
        }

        private SyncWindows windowsFor(int index) => judge.WindowsFor(Line.Cells[index]);

        public static float ExponentialIndicatorProgress(float progress) =>
            (float)((Math.Pow(2, 10 * Math.Clamp(progress, 0, 1)) - 1) / 1023);

        public static float IndicatorRelease(double time, double greatWindowEnd) =>
            (float)Math.Clamp(1 - (time - greatWindowEnd) / INDICATOR_RELEASE_DURATION_MS, 0, 1);

        private bool glyphFillMode => judgementIndicator == JudgementIndicatorMode.BottomToTopFill;

        private float textHighlightAmount(int index) => glyphFillMode && indicatorProgress[index] < 1 ? 0 : litAmounts[index];

        private (double start, double end) sungSpan(int index) => judge.JudgedSpanOf(Line, index);

        private void setCellLit(int index, bool lit, float amount = 1f)
        {
            amount = lit ? amount : 0f;
            if (litCells[index] == lit && litAmounts[index] == amount)
                return;
            litCells[index] = lit;
            litAmounts[index] = amount;
            // Only the untyped fill changes during the approach; judgement feedback keeps its colour.
            if (index < cells.Length && Line.Cells[index].State == CellState.Untyped && !Line.Cells[index].IsAutoCompleted)
            {
                if (Line.Cells[index].IsFreestyle)
                {
                    paintFreestyleCell(index);
                    return;
                }

                float brightnessAmount = textHighlightAmount(index);
                cells[index].Colour = Line.Cells[index].IsOnset
                    ? textColours.ShorthandOnset(sungBrightness * brightnessAmount)
                    : textColours.Sung(sungBrightness * brightnessAmount);
            }
        }

        /// <summary>Compatibility for older test scenes; the mode is the authoritative selection.</summary>
        public void SetSyllableFadeInEnabled(bool enabled) => SetJudgementIndicator(enabled
            ? syllableColourFillEnabled ? JudgementIndicatorMode.BottomToTopFill : JudgementIndicatorMode.FadeIn
            : JudgementIndicatorMode.None);

        public void SetJudgementIndicator(JudgementIndicatorMode mode)
        {
            if (judgementIndicator == mode)
                return;
            judgementIndicator = mode;
            syllableFadeInEnabled = mode != JudgementIndicatorMode.None;
            syllableColourFillEnabled = glyphFillMode;
            if (IsLoaded)
            {
                createIndicatorDrawables();
                measureAndLayout();
            }
            refreshApproach();
        }

        public void SetApproachBarsEnabled(bool enabled)
        {
            if (approachBarsEnabled == enabled)
                return;
            approachBarsEnabled = enabled;
            if (IsLoaded)
            {
                createIndicatorDrawables();
                measureAndLayout();
            }
        }

        public void SetPaceBarReveal(PaceBarRevealMode mode)
        {
            paceBarReveal = mode;
            if (IsLoaded)
                updatePaceRail(Time.Current);
        }

        public void SetJudgementColouredBarsEnabled(bool enabled)
        {
            judgementColouredBarsEnabled = enabled;
            if (IsLoaded)
                createIndicatorDrawables();
        }

        // The rail is revealed from absolute song time, including seeks and off-screen lines.
        // Only its mask changes; glyph positions, band geometry and flashlight fades stay fixed.
        private void updatePaceRail(double time)
        {
            if (paceRail.IsNull())
                return;
            bool revealing = paceBarReveal != PaceBarRevealMode.Off && approachBarsEnabled;
            int arrived = 0;
            if (revealing && !double.IsNaN(time))
            {
                for (int i = 0; i < Line.Cells.Count; i++)
                {
                    if (Line.Cells[i].IsCountable)
                    {
                        // Revealed as each bar arrives, so Approach Bar Alignment moves the reveal too.
                        if (time < approachBarArrival(i, approachBarSpan(i).start))
                            break;
                        arrived = i + 1;
                    }
                    else if (arrived > 0)
                        arrived = i + 1;
                }
            }
            revealedPaceWidth = revealing ? cellX[Math.Min(arrived, cellX.Length - 1)] : FullSweepWidth;
            paceRail.Masking = revealing;
            paceRail.Width = revealedPaceWidth;
            unrevealedPaceBar.X = revealedPaceWidth;
            unrevealedPaceBar.Width = Math.Max(0, FullSweepWidth - revealedPaceWidth);
            // Share the rail's flashlight fade so the gray preview cannot reveal hidden lines.
            unrevealedPaceBar.Alpha = revealing && paceBarReveal == PaceBarRevealMode.ColourIn ? sweepFill.Alpha : 0;
        }

        public void SetPaceColourGradient(float percent)
        {
            paceColourGradient = Math.Clamp(percent, 0, 100);
            if (IsLoaded)
                measureAndLayout();
        }

        /// <summary>
        /// Prepares the per-cell indicator slots for the modes that are on. Only a hold's approach ramp
        /// is made here (it animates its own track for the whole hold); the glyph fills, flat approach
        /// bars and judgement bars are made on the frame a cell first draws one, so a line holds a
        /// handful of them rather than three or four always-present drawables per character, and a
        /// row mounted ahead of the caret costs nothing for them until it is played.
        /// </summary>
        private void createIndicatorDrawables()
        {
            if (glyphFillMode && glyphColourFills.Length != cells.Length)
            {
                glyphColourFills = new GlyphColourFill?[cells.Length];
                glyphInkTexts = new string?[cells.Length];
                glyphInks = new (float Top, float Bottom)?[cells.Length];
            }

            if (judgementColouredBarsEnabled && judgementColourBars.Length != cells.Length)
                judgementColourBars = new JudgementColourBar?[cells.Length];

            if (approachBarsEnabled && floatingBars.Length != cells.Length)
            {
                floatingBars = new FloatingIndicatorBar?[cells.Length];
                flatApproachBars = new Box?[cells.Length];

                for (int i = 0; i < cells.Length; i++)
                {
                    if (holdDurations[i] > 0)
                        content.Add(floatingBars[i] = new FloatingIndicatorBar(this, i));
                }
            }
        }

        /// <summary>
        /// Lends and reclaims the indicator drawables for this frame. Runs from <see cref="Update"/>,
        /// before the line's own drawables update, so a drawable lent here loads, updates and draws on
        /// this same frame, exactly as an always-present one would have.
        /// </summary>
        private void updateIndicatorsBeforeChildren()
        {
            if (glyphColourFills.Length > 0 && (glyphFillMode || shownGlyphColourFills > 0))
            {
                for (int i = 0; i < glyphColourFills.Length; i++)
                {
                    bool shown = glyphColourFillShown(i);
                    var fill = glyphColourFills[i];

                    if (shown && fill == null)
                        lendGlyphColourFill(i);
                    else if (!shown && fill != null)
                        reclaimGlyphColourFill(i, fill);
                }
            }

            if (judgementColouredBarsEnabled)
            {
                for (int i = 0; i < judgementColourBars.Length; i++)
                {
                    if (judgementColourBars[i] != null || judgementBarTier(i) == null || judgementBarWidth(i) <= 0)
                        continue;

                    if (!pool.JudgementColourBars.TryPop(out var bar))
                        bar = new JudgementColourBar();

                    content.Add(judgementColourBars[i] = bar);
                }
            }

            // The flat bars read each cell's alpha as the cells left it last frame (they used to
            // update before the cells, by depth), so they are painted here and not after children.
            if (flatApproachBars.Length > 0 && (approachBarsEnabled || shownFlatApproachBars > 0))
                updateFlatApproachBars();
        }

        /// <summary>Paints the glyph fills and judgement bars from the cells as they are this frame.</summary>
        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            if (shownGlyphColourFills > 0)
            {
                for (int i = 0; i < glyphColourFills.Length; i++)
                {
                    if (glyphColourFills[i] is { } fill)
                        paintGlyphColourFill(fill, i);
                }
            }

            for (int i = 0; i < judgementColourBars.Length; i++)
            {
                if (judgementColourBars[i] is { } bar)
                    paintJudgementColourBar(bar, i);
            }
        }

        private bool glyphColourFillShown(int index)
        {
            if (!glyphFillMode || !litCells[index] || indicatorRelease[index] <= 0)
                return false;

            var source = Line.Cells[index];
            float amount = indicatorProgress[index];

            return source.State == CellState.Untyped && !source.IsAutoCompleted
                   && amount > 0 && amount < 1;
        }

        private GlyphColourFill? glyphColourFillAt(int index) => index < glyphColourFills.Length ? glyphColourFills[index] : null;

        private void lendGlyphColourFill(int index)
        {
            if (!idleGlyphColourFills.TryPop(out var fill))
                content.Add(fill = pool.GlyphColourFills.TryPop(out var shared) ? shared : new GlyphColourFill());

            fill.Assign(cells[index]);

            // Present for this frame's update, so a fill made just now loads its glyph before it is
            // drawn; the paint after children sets the alpha it is really drawn at.
            fill.Alpha = 1;

            glyphColourFills[index] = fill;
            shownGlyphColourFills++;
        }

        private void reclaimGlyphColourFill(int index, GlyphColourFill fill)
        {
            fill.Alpha = 0;
            glyphColourFills[index] = null;
            idleGlyphColourFills.Push(fill);
            shownGlyphColourFills--;
        }

        private void paintGlyphColourFill(GlyphColourFill fill, int index)
        {
            var source = cells[index];
            bool visible = glyphColourFillShown(index);

            fill.Alpha = visible ? source.Alpha : 0;

            if (!visible)
                return;

            float brightness = sungBrightness * indicatorRelease[index];

            if (Line.Cells[index].IsFreestyle && showsFrozenStatic(Line.Cells[index]))
            {
                var patch = freestylePatches[Array.IndexOf(freestyleCells, index)];

                fill.Position = patch.Position;
                fill.Size = patch.Size;
                fill.Scale = patch.Scale;
                fill.PaintPatch(patch, judgementIndicator, indicatorProgress[index], freestyleColours.Sung(brightness));
                return;
            }

            fill.Position = source.Position;
            fill.Size = source.DrawSize;
            fill.Scale = source.Scale;

            // The fill rises over the letter's INK, not its box: the box is the font's whole line
            // height, so a lowercase letter looked completely filled at about half progress, long
            // before its target (backlog 467).
            string text = source.Text.ToString();

            if (glyphInkTexts[index] != text)
            {
                glyphInkTexts[index] = text;
                glyphInks[index] = InkExtent(fontStore, source, text);
            }

            fill.Paint(source, judgementIndicator, indicatorProgress[index], glyphInks[index],
                Line.Cells[index].IsFreestyle ? freestyleColours.Sung(brightness) : textColours.Sung(brightness));
        }

        private JudgementType? judgementBarTier(int index)
        {
            var source = Line.Cells[index];

            if (!source.IsCountable)
                return null;

            return source.State switch
            {
                CellState.Correct => source.JudgedTier,
                CellState.Wrong => source.JudgedTier ?? JudgementType.WrongChar,
                CellState.Missed => source.JudgedTier ?? JudgementType.Miss,
                _ => null,
            };
        }

        private float judgementBarWidth(int index) => Math.Clamp(revealedPaceWidth - cellX[index], 0, advances[index]);

        [Resolved(CanBeNull = true)]
        private ScoreProcessor? judgementProcessor { get; set; }

        private void paintJudgementColourBar(JudgementColourBar bar, int index)
        {
            JudgementType? tier = judgementColouredBarsEnabled ? judgementBarTier(index) : null;

            if (tier == null)
            {
                bar.Alpha = 0;
                return;
            }

            float width = judgementBarWidth(index);
            bar.Position = new Vector2(cellX[index], sweepFill.Y);
            bar.Size = new Vector2(width, SWEEP_RAIL_HEIGHT * SizeRatio);
            var cell = Line.Cells[index];
            bool perfect = judgementProcessor is TypeBeatScoreProcessor { PerfectJudgements: true }
                           && tier == JudgementType.Great
                           && TypeBeatScoreProcessor.Grade(HitResult.Great, cell.JudgedDelta, true) == HitResult.Perfect;
            bar.Colour = perfect ? new Color4(255, 213, 95, 255) : JudgementBarColourFor(tier.Value);
            bar.Alpha = width > 0 ? sweepFill.Alpha * cells[index].Alpha : 0;
        }

        public static float SyllableFadeInProgress(double time, double completion, double duration) =>
            duration <= 0 ? time >= completion ? 1f : 0f : (float)Math.Clamp((time - completion + duration) / duration, 0, 1);

        /// <summary>
        /// The moment an indicator or approach bar completes for an alignment (backlog 475):
        /// <paramref name="centre"/> at 100%, the opening of the Great window (<paramref name="centre"/>
        /// minus <paramref name="greatEarly"/>) at 0%, linear between.
        /// </summary>
        public static double AlignedCompletion(double centre, double greatEarly, float alignmentPercent) =>
            centre - Math.Max(0, greatEarly) * (1 - Math.Clamp(alignmentPercent, 0, 100) / 100.0);

        /// <summary>Where a cell's approach bar arrives, for a bar that would land on <paramref name="centre"/> at 100%.</summary>
        private double approachBarArrival(int index, double centre) =>
            AlignedCompletion(centre, windowsFor(index).GreatEarly, approachBarAlignment);

        /// <summary>Indicator Alignment: when the fade or fill and the text pop-in complete. Display only.</summary>
        public void SetIndicatorAlignment(float percent)
        {
            float value = Math.Clamp(percent, 0, 100);
            if (indicatorAlignment == value)
                return;
            indicatorAlignment = value;
            refreshApproach();
        }

        /// <summary>Approach Bar Alignment: where approach bars (and the pace bar reveal) arrive. Display only.</summary>
        public void SetApproachBarAlignment(float percent)
        {
            float value = Math.Clamp(percent, 0, 100);
            if (approachBarAlignment == value)
                return;
            approachBarAlignment = value;
            // The bars read it every frame; the reveal is fed with the sung window, so redraw it now.
            if (IsLoaded && !double.IsNaN(sungTime))
                updatePaceRail(sungTime);
        }

        public void SetSyllableColourFillEnabled(bool enabled)
        {
            syllableColourFillEnabled = enabled;
            if (syllableFadeInEnabled)
                SetJudgementIndicator(enabled ? JudgementIndicatorMode.BottomToTopFill : JudgementIndicatorMode.FadeIn);
        }

        public void SetSyllableFadeInDuration(float milliseconds)
        {
            syllableFadeInDuration = Math.Clamp(milliseconds, 0, TypeBeatRulesetConfigManager.MAX_SYLLABLE_FADE_IN_DURATION_MS);
            refreshApproach();
        }

        private void refreshApproach()
        {
            if (!double.IsNaN(sungTime))
                SetSungWindow(sungTime);
            for (int i = 0; i < cells.Length; i++)
                RefreshCell(i);
        }

        // A second copy of a glyph, clipped in the selected direction. The mask contains text only.
        // Kept out of layout, lent to a cell only while its fill is rising (see
        // updateIndicatorsBeforeChildren) and painted by the line after its cells have updated.
        internal sealed partial class GlyphColourFill : Container
        {
            private readonly Container clip;
            private readonly OsuSpriteText glyph;

            // A frozen static patch, in two halves that meet at the fill's edge. Its pixels are
            // see-through, so the fill can't simply lie over the patch as it lies over a glyph.
            private readonly Sprite filledPatch;
            private readonly Container restClip;
            private readonly Sprite restPatch;

            // The glyph's ink, top and bottom in its unscaled bounds, as last painted.
            private (float Top, float Bottom)? ink;

            public GlyphColourFill()
            {
                Origin = Anchor.Centre;
                Depth = -2;
                BypassAutoSizeAxes = Axes.Both;
                Alpha = 0;
                Children = new Drawable[]
                {
                    clip = new Container
                    {
                        Masking = true,
                        Children = new Drawable[]
                        {
                            glyph = new OsuSpriteText
                            {
                                Shadow = false,
                            },
                            filledPatch = new Sprite { Alpha = 0 },
                        },
                    },
                    restClip = new Container
                    {
                        Masking = true,
                        Alpha = 0,
                        Child = restPatch = new Sprite(),
                    },
                };
            }

            /// <summary>Takes on a cell's font and glyph for the run it is lent to that cell.</summary>
            public void Assign(OsuSpriteText source)
            {
                glyph.Font = source.Font;

                if (!glyph.Text.Equals(source.Text))
                    glyph.Text = source.Text;

                ink = null;
            }

            public void Paint(OsuSpriteText source, JudgementIndicatorMode mode, float amount, (float Top, float Bottom)? measuredInk, ColourInfo colour)
            {
                if (!glyph.Text.Equals(source.Text))
                    glyph.Text = source.Text;
                glyph.Colour = colour;
                glyph.Alpha = 1;
                filledPatch.Alpha = restClip.Alpha = 0;

                ink = measuredInk;
                var (inkTop, inkBottom) = measuredInk ?? (0, source.DrawSize.Y);
                var mask = IndicatorMaskGeometry(mode, source.DrawSize, amount, inkTop, inkBottom);
                clip.Position = mask.Position;
                clip.Size = mask.Size;
                glyph.Position = -mask.Position;
            }

            /// <summary>Paints a frozen static patch in place of a glyph, filled from its own bottom edge to its top.</summary>
            public void PaintPatch(Sprite source, JudgementIndicatorMode mode, float amount, ColourInfo colour)
            {
                glyph.Alpha = 0;
                glyph.Colour = colour;
                filledPatch.Alpha = restClip.Alpha = 1;

                filledPatch.Texture = restPatch.Texture = source.Texture;
                filledPatch.Size = restPatch.Size = source.Size;
                filledPatch.Colour = colour;
                restPatch.Colour = source.Colour;

                ink = (0, source.Size.Y);
                var mask = IndicatorMaskGeometry(mode, source.Size, amount);
                clip.Position = mask.Position;
                clip.Size = mask.Size;
                filledPatch.Position = -mask.Position;
                restClip.Size = new Vector2(source.Size.X, mask.Position.Y);
            }

            public ColourInfo FillColour => glyph.Colour;
            public string GlyphText => glyph.Text.ToString();
            /// <summary>How much of the letter's ink the fill covers, 0 to 1.</summary>
            public float FillFraction
            {
                get
                {
                    var (top, bottom) = ink ?? (0, Size.Y);
                    float covered = Math.Clamp(bottom - clip.Y, 0, bottom - top);
                    return bottom > top && clip.Width > 0 ? covered / (bottom - top) : 0;
                }
            }

            public osu.Framework.Graphics.Primitives.Quad ClipScreenQuad => clip.ScreenSpaceDrawQuad;
        }

        /// <summary>
        /// Clip geometry in the glyph's unscaled bounds. The fill rises from the bottom of the ink
        /// (<paramref name="inkBottom"/>) to its top (<paramref name="inkTop"/>), so it reads complete
        /// exactly at progress 1; without ink bounds it spans the whole box. The ink may reach past the
        /// box (a tall font's descenders, an accent above a capital), and the clip follows it there.
        /// </summary>
        public static (Vector2 Position, Vector2 Size) IndicatorMaskGeometry(JudgementIndicatorMode mode, Vector2 glyphSize, float progress,
                                                                             float inkTop = 0, float? inkBottom = null)
        {
            if (mode != JudgementIndicatorMode.BottomToTopFill)
                return (Vector2.Zero, Vector2.Zero);

            float amount = Math.Clamp(progress, 0, 1);
            float bottom = inkBottom ?? glyphSize.Y;
            float top = Math.Min(inkTop, bottom);

            // Anchored on whichever is lower, the box's bottom edge or the ink's (nothing is drawn below
            // the ink, so covering it from the start changes nothing); only the top moves.
            float floor = Math.Max(glyphSize.Y, bottom);
            float y = amount >= 1 ? Math.Min(0, top) : bottom - (bottom - top) * amount;
            return (new Vector2(0, y), new Vector2(glyphSize.X, floor - y));
        }

        /// <summary>
        /// The top and bottom of <paramref name="text"/>'s ink in <paramref name="source"/>'s unscaled
        /// bounds, laid out by the framework's own text builder exactly as the sprite lays it out. Null
        /// when there is no store or no ink (whitespace), and the fill then spans the box.
        /// </summary>
        internal static (float Top, float Bottom)? InkExtent(FontStore? store, OsuSpriteText source, string text)
        {
            if (store == null || string.IsNullOrEmpty(text))
                return null;

            var glyphs = new List<TextBuilderGlyph>();
            // Wrapped as OsuSpriteText wraps it, so an emoji measures as the placeholder the sprite draws.
            var builder = new TextBuilder(new SurrogatePlaceholderGlyphStore(store), source.Font, float.MaxValue, source.UseFullGlyphHeight,
                new Vector2(source.Padding.Left, source.Padding.Top), source.Spacing, glyphs, Array.Empty<char>(), '?', 'm');
            builder.AddText(text);

            float top = float.PositiveInfinity;
            float bottom = float.NegativeInfinity;

            foreach (var g in glyphs)
            {
                if (g.Height <= 0 || char.IsWhiteSpace(g.Character))
                    continue;

                var rectangle = g.DrawRectangle;
                top = Math.Min(top, rectangle.Top);
                bottom = Math.Max(bottom, rectangle.Bottom);
            }

            return float.IsPositiveInfinity(top) ? null : (top, bottom);
        }

        /// <summary>A judged cell's bar on the rail, made the first frame it shows and painted by the line.</summary>
        internal sealed partial class JudgementColourBar : Box
        {
            public JudgementColourBar()
            {
                BypassAutoSizeAxes = Axes.Both;
                Depth = -1;
                Alpha = 0;
            }
        }

        // Use the gameplay result mapping: correct off-time inputs score Meh, and a recoverable
        // wrong input has no result yet. Neither is a Miss.
        public static Color4 JudgementBarColourFor(JudgementType tier) => TypeBeatResultMapping.CellResult(tier, TypoRule.Deferred) switch
        {
            HitResult.Great => TypeBeatStyle.SungAccent,
            HitResult.Ok => TypeBeatStyle.PaceSlowAccent,
            HitResult.Meh => Color4.Orange,
            HitResult.Miss => TypeBeatStyle.ErrorChar,
            _ => TypeBeatStyle.UntypedChar,
        };

        private Color4 paceColourFor(int index)
        {
            if (selectedPaceBands?.Count == sweepTracks.Length)
                foreach (var band in selectedPaceBands)
                    if (index >= band.StartCell && index < band.EndCellExclusive)
                        return band.Colour;
            return UnderlinePace.NeutralColour;
        }

        /// <summary>Adjust the highlight colour during play without changing cell states.</summary>
        public void SetSungBrightness(float percent)
        {
            float value = Math.Clamp(percent, 0f, 100f);
            if (sungBrightness == value)
                return;
            sungBrightness = value;
            for (int i = 0; i < litCells.Length; i++)
                if (litCells[i] && Line.Cells[i].State == CellState.Untyped)
                    RefreshCell(i);
        }

        public void SetTextPopInEnabled(bool enabled)
        {
            textPopInEnabled = enabled;
            for (int i = 0; i < cells.Length; i++)
                applyTextPopIn(i);
        }

        public void SetTextPopInAmount(float amount)
        {
            textPopInAmount = Math.Clamp(amount, 0, TypeBeatRulesetConfigManager.MAX_TEXT_POP_IN_AMOUNT);
            for (int i = 0; i < cells.Length; i++)
                applyTextPopIn(i);
        }

        /// <summary>Absolute song-time easing, so pauses, playback rates and seeks cannot delay the finish.</summary>
        public static float TextPopInScale(double time, double windowOpens, float amount = TypeBeatRulesetConfigManager.DEFAULT_TEXT_POP_IN_AMOUNT)
        {
            float minScale = 1 - Math.Clamp(amount, 0, TypeBeatRulesetConfigManager.MAX_TEXT_POP_IN_AMOUNT) / 100f;
            if (double.IsNaN(time))
                return minScale;
            double progress = Math.Clamp((time - windowOpens + TEXT_POP_IN_DURATION_MS) / TEXT_POP_IN_DURATION_MS, 0, 1);
            double eased = 1 - Math.Pow(1 - progress, 3);
            return (float)(minScale + (1 - minScale) * eased);
        }

        private void applyTextPopIn(int index)
        {
            if (index < 0 || index >= cells.Length)
                return;
            var source = Line.Cells[index];
            bool apply = textPopInEnabled && source.IsCountable && source.State == CellState.Untyped;
            if (apply)
            {
                cells[index].Scale = new Vector2(TextPopInScale(sungTime,
                    indicatorCompletion(index), textPopInAmount));
                popInApplied[index] = true;
            }
            else if (popInApplied[index])
            {
                cells[index].Scale = Vector2.One;
                popInApplied[index] = false;
            }
        }
    }
}

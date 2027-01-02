// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Globalization;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Online.Leaderboards;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Skinning;
using osuTK;
using osuTK.Graphics;
using Streak = typebeat.Game.Rulesets.TypeBeat.Scoring.TypeBeatScoreProcessor.ArcadeStreak;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    public partial class ArcadeRankAccuracyBar : CompositeDrawable, ISerialisableDrawable
    {
        public bool UsesFixedAnchor { get; set; } = true;
        public bool CanPinOrigin => true;

        [Resolved(canBeNull: true)]
        private ScoreProcessor? processor { get; set; }

        [SettingSource("Spectrum", "Keep each rank's colour up to the next eligible rank. Turn off for a single fill colour.", -2)]
        public BindableBool Spectrum { get; } = new BindableBool(true);

        [SettingSource("Grow only", "Fill from zero in the earned rank colour. Locked badges move left as you pass their accuracy targets.", -1)]
        public BindableBool GrowOnly { get; } = new BindableBool();

        [SettingSource("Minimum achievable bar", "Earned accuracy is solid. Remaining achievable accuracy is at 50% opacity. Hidden in Grow only and Layered ranks.", 0)]
        public BindableBool ShowMinimum { get; } = new BindableBool(true);

        [SettingSource("Layered ranks", "Fill between the two rank cutoffs using attainable accuracy, or earned accuracy with Grow only.", 1)]
        public BindableBool LayeredRanks { get; } = new BindableBool();

        [SettingSource("Layered length", "Track width in Layered ranks, including Grow only. Independent of all rank lengths.", 2)]
        public BindableInt LayeredLength { get; } = new BindableInt(336) { MinValue = 120, MaxValue = 840, Precision = 1 };

        [SettingSource("Easing", "Smooth fill movement between judgements. Rank badges slide over 250 ms independently.", 3)]
        public BindableBool BarEasing { get; } = new BindableBool(true);

        [SettingSource("Number easing", "Smooth both accuracy numbers. The rank badge always updates immediately.", 4)]
        public BindableBool NumberEasing { get; } = new BindableBool();

        private static BindableInt length(int initialLength) => new BindableInt(initialLength) { MinValue = 40, MaxValue = 160, Precision = 1 };

        [SettingSource("D length", "Width from D to C.", 5)]
        public BindableInt DLength { get; } = length(100);

        [SettingSource("C length", "Width from C to B.", 6)]
        public BindableInt CLength { get; } = length(80);

        [SettingSource("B length", "Width from B to A.", 7)]
        public BindableInt BLength { get; } = length(64);

        [SettingSource("A length", "Width from A to S.", 8)]
        public BindableInt ALength { get; } = length(56);

        [SettingSource("S length", "Width from S to SS.", 9)]
        public BindableInt SLength { get; } = length(50);

        [SettingSource("SS length", "Width from SS to SSS.", 10)]
        public BindableInt SSLength { get; } = length(45);

        [SettingSource("SSS length", "Width from SSS to X with Perfect Judgements.", 11)]
        public BindableInt SSSLength { get; } = length(40);

        private static readonly ScoreRank[] grades =
        {
            ScoreRank.D, ScoreRank.C, ScoreRank.B, ScoreRank.A, ScoreRank.S, ScoreRank.X, ScoreRank.SSS, ScoreRank.EX,
        };

        private static readonly Color4[] justice =
        {
            Color4Extensions.FromHex("#F18A16"), Color4Extensions.FromHex("#FFC83D"), Color4Extensions.FromHex("#FFF89A"),
            Color4Extensions.FromHex("#FFFEEF"), Color4Extensions.FromHex("#FFE66C"), Color4Extensions.FromHex("#FFB222"),
        };

        private static readonly Color4[] perfect =
        {
            Color4Extensions.FromHex("#FFE66C"), Color4Extensions.FromHex("#FF91CC"), Color4Extensions.FromHex("#B78AFF"),
            Color4Extensions.FromHex("#65C8FF"), Color4Extensions.FromHex("#83ED9B"),
        };

        private static readonly Color4[] combo =
        {
            // Match the PERFECT lettering in ComboStatistic (DrawableRank.PerfectGradient).
            Color4Extensions.FromHex("#66FFCC"), Color4Extensions.FromHex("#FF9AD7"),
        };

        private const float inset = 18;
        private readonly BindableInt[] lengths;
        private readonly double[] cutoffs = new double[grades.Length];
        private readonly float[] positions = new float[grades.Length];
        private readonly Container[] notches = new Container[grades.Length];
        private readonly Box[] highlights = new Box[12];
        private readonly Box[] waves = new Box[12];
        private readonly Container badge;
        private readonly OsuSpriteText low;
        private readonly OsuSpriteText high;
        private readonly Container justiceAura;
        internal bool HasJusticeGlow => justiceAura.Alpha > 0;
        private readonly Box[] earnedBands = new Box[grades.Length - 1];
        private readonly Box[] possibleBands = new Box[grades.Length - 1];
        private readonly Box rail;
        private readonly Box fill;
        private readonly Box remaining;
        private readonly Box marker;
        private readonly Box floorMarker;
        private ScoreRank? lastRank;
        internal bool MinimumVisible => ShowMinimum.Value && !LayeredRanks.Value && !GrowOnly.Value;
        internal bool LayersVisible => LayeredRanks.Value;
        internal float FilledWidth => fill.Width;

        private double shownMin, shownMax, barMin, barMax;
        private int lastMin = -1, lastMax = -1;
        private bool initial = true;
        private double lastTime;
        private int previousLayer = -1;
        private bool previousGrowth;
        private const double slide_duration = 250;
        private double slideElapsed = slide_duration;
        private double lockFrom, lockTarget, lockElapsed = slide_duration;
        internal ScoreRank? DisplayedRank => lastRank;
        internal bool MinimumNumberVisible => low.Alpha > 0;
        internal bool PredictionVisible => badge.Alpha > 0;
        internal bool MaximumVisible => high.Alpha > 0;
        internal bool ShowsRank(int index) => notches[index].Alpha > 0;

        public ArcadeRankAccuracyBar()
        {
            lengths = new[] { DLength, CLength, BLength, ALength, SLength, SSLength, SSSLength };
            float initialWidth = 2 * inset;
            for (int i = 0; i < lengths.Length - 1; i++)
                initialWidth += lengths[i].Value;
            Size = new Vector2(initialWidth, 56);
            AddInternal(low = label(Anchor.TopLeft, inset, 18));
            AddInternal(high = label(Anchor.TopRight, -inset, 18));
            AddInternal(badge = new Container { Anchor = Anchor.TopCentre, Origin = Anchor.TopCentre, Size = new Vector2(48, 24) });
            AddInternal(justiceAura = new Container
            {
                X = inset,
                Y = 28,
                Height = 7,
                Alpha = 0,
                Masking = true,
                CornerRadius = 3,
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Glow,
                    Colour = Color4Extensions.FromHex("#FFBD24"),
                    Radius = 11,
                    Roundness = 4,
                },
            });
            AddInternal(rail = new Box { X = inset, Y = 28, Height = 7, Alpha = 0.25f });
            AddInternal(fill = new Box { X = inset, Y = 28, Height = 7 });
            for (int i = 0; i < earnedBands.Length; i++)
            {
                AddInternal(earnedBands[i] = new Box { Alpha = 0 });
                AddInternal(possibleBands[i] = new Box { Alpha = 0 });
            }

            for (int i = 0; i < waves.Length; i++)
                AddInternal(waves[i] = new Box { Y = 28, Height = 7, Alpha = 0 });

            for (int i = 0; i < highlights.Length; i++)
                AddInternal(highlights[i] = new Box { Y = 28, Height = 7, Alpha = 0 });

            AddInternal(remaining = new Box { Y = 28, Height = 7, Alpha = 0 });
            for (int i = 0; i < grades.Length; i++)
            {
                AddInternal(notches[i] = new Container
                {
                    Origin = Anchor.TopCentre,
                    Size = new Vector2(32, 31),
                    Y = 25,
                    Children = new Drawable[]
                    {
                        new Box
                        {
                            Anchor = Anchor.TopCentre, Origin = Anchor.TopCentre, Size = new Vector2(5, 13),
                            Colour = OsuColour.ForRank(grades[i]),
                        },
                        new Container
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                            Y = 14,
                            RelativeSizeAxes = Axes.X,
                            Height = 17,
                            Child = new DrawableRank(grades[i]),
                        },
                    },
                });
            }

            AddInternal(floorMarker = new Box { Origin = Anchor.TopCentre, Y = 26, Size = new Vector2(3, 11), Colour = Color4Extensions.FromHex("#BFFFFA") });
            AddInternal(marker = new Box { Origin = Anchor.TopCentre, Y = 25, Size = new Vector2(2, 13) });
        }

        private static OsuSpriteText label(Anchor anchor, float x, float size) => new OsuSpriteText
        {
            Anchor = anchor,
            Origin = anchor,
            X = x,
            Y = 4,
            Font = TypeBeatStyle.Mono(size),
            Shadow = true,
            ShadowColour = TypeBeatStyle.TextShadow,
            ShadowOffset = TypeBeatStyle.TEXT_SHADOW_OFFSET,
        };

        internal static double TrackPosition(double accuracy, double[] thresholds, int count, float[] offsets)
        {
            for (int i = 1; i < count; i++)
            {
                if (accuracy >= thresholds[i])
                    continue;

                double fraction = (accuracy - thresholds[i - 1]) / (thresholds[i] - thresholds[i - 1]);
                return offsets[i - 1] + Math.Clamp(fraction, 0, 1) * (offsets[i] - offsets[i - 1]);
            }

            return offsets[count - 1];
        }

        internal static double Approach(double from, double to, double elapsed, bool ease)
            => !ease || Math.Abs(to - from) < 0.000001 ? to : to + (from - to) * Math.Exp(-Math.Max(0, elapsed) / 65);

        private static void display(OsuSpriteText text, double accuracy, ref int previous)
        {
            int value = (int)Math.Floor(accuracy * 100000 + 1e-8);
            if (previous == value)
                return;

            previous = value;
            text.Text = (value / 100000d).ToString("0.000%", CultureInfo.InvariantCulture);
        }

        protected override void Update()
        {
            base.Update();
            var scoring = processor as TypeBeatScoreProcessor;
            var next = scoring?.ProjectArcadeFinish() ?? default;
            bool preview = next.Limit <= 0;
            if (preview)
                next = LayersVisible
                    ? new TypeBeatScoreProcessor.ArcadeProjection(0.96, 1.01, ScoreRank.S, true, 0.47, Streak.FullCombo)
                    : new TypeBeatScoreProcessor.ArcadeProjection(1.01, 1.01, ScoreRank.EX, true, 0.47, Streak.AllJustice);

            int count = next.Precision && next.Limit > 1 ? grades.Length : grades.Length - 1;
            bool layered = LayersVisible;
            int active = 0;
            for (int i = 0; i < count; i++)
            {
                if (grades[i] <= next.Rank)
                    active = i;
                if (i > 0)
                    positions[i] = layered
                        ? (float)LayeredLength.Value * i / (count - 1)
                        : positions[i - 1] + lengths[i - 1].Value;
                cutoffs[i] = grades[i] == ScoreRank.EX ? next.Limit : (scoring?.AccuracyCutoffFromRank(grades[i]) ?? previewCutoffs[i]);
            }

            float width = positions[count - 1];
            if (Width != width + 2 * inset || layered != (previousLayer >= 0))
            {
                Width = width + 2 * inset;
                // Reserve room for both 100.000% labels even at the shortest layered length.
                float scale = Math.Min(1f, Width / 254f);
                badge.Scale = new Vector2(scale);
                badge.Y = 12 * (1 - scale);
                low.X = Math.Min(inset, Math.Max(2, (Width - 218) / 2));
                high.X = -low.X;
                low.Font = high.Font = TypeBeatStyle.Mono(18 * scale);
            }

            bool seek = initial || preview || Time.Current < lastTime || Time.Current - lastTime > 300;
            bool snap = seek || scoring?.HasCompleted.Value == true;
            bool growth = GrowOnly.Value;
            int current = growth ? EarnedIndex(next.Minimum, cutoffs, active) : active;
            // A completed PF play can qualify for X below the map ceiling after lost ticks.
            if (next.Minimum == next.Accuracy)
                current = active;
            ScoreRank displayed = current == active ? next.Rank : grades[current];
            // The final grade has no interval of its own. X stays at the right edge
            // of SSS/X even after it lights up. Without PF the last pair is SS/SSS.
            int left = Math.Min(current, count - 2);
            int right = left + 1;
            if (!layered || seek || previousGrowth != growth || previousLayer < 0)
                slideElapsed = slide_duration;
            else if (left != previousLayer)
                slideElapsed = left - previousLayer == (growth ? 1 : -1) ? 0 : slide_duration;
            else
                slideElapsed = Math.Min(slide_duration, slideElapsed + Math.Max(0, Time.Elapsed));

            // Never carry the old interval's eased fill into the next rank.
            bool changeBand = layered && (left != previousLayer || growth != previousGrowth);
            bool resetLock = seek || previousGrowth != growth || layered != (previousLayer >= 0);
            previousLayer = layered ? left : -1;
            previousGrowth = growth;
            var (lowerX, upperX) = BadgePositions(width, slideElapsed, growth);
            barMin = Approach(barMin, next.Minimum, Time.Elapsed, !snap && !changeBand && BarEasing.Value);

            // Move the locked badge, never the scoring thresholds or the actual fill.
            // The last badge has no following band and remains pinned at the right.
            float lockedX = positions[right];
            bool locked = growth && current == active && right < count - 1;
            double lockAccuracy = easeLock(next.Minimum, resetLock || !locked);
            if (locked)
            {
                if (layered)
                    upperX = LockedBadgePosition(lockAccuracy, cutoffs[right], cutoffs[right + 1], lowerX, width, 38);
                else
                    lockedX = LockedBadgePosition(lockAccuracy, cutoffs[right], cutoffs[right + 1], positions[left], positions[right], 28);
            }
            for (int i = 0; i < grades.Length; i++)
            {
                var notch = notches[i];
                if (i >= count || (layered && (i < left || i > right)))
                {
                    notch.Alpha = 0;
                    continue;
                }

                // Keep a four-unit gap even with both adjacent sliders at their minimum.
                float gap = layered ? width : Math.Min(i == 0 ? 160 : lengths[i - 1].Value,
                    i == count - 1 ? 160 : lengths[i].Value);
                if (!layered && (i == left || i == right))
                    gap = Math.Min(gap, lockedX - positions[left]);
                notch.Width = Math.Min(34, gap - 4);
                notch.Alpha = growth ? (i <= current ? 1 : 0.32f) : (grades[i] <= next.Rank ? 1 : 0.32f);
                float fullX = i == right ? lockedX : positions[i];
                notch.X = inset + (layered ? (i == left ? lowerX : upperX) : fullX);
            }

            if (lastRank != displayed)
            {
                badge.Clear();
                badge.Add(new DrawableRank(displayed));
                lastRank = displayed;
            }

            fill.Colour = OsuColour.ForRank(displayed);
            initial = preview;
            lastTime = Time.Current;
            shownMin = Approach(shownMin, next.Minimum, Time.Elapsed, !snap && NumberEasing.Value);
            shownMax = Approach(shownMax, next.Accuracy, Time.Elapsed, !snap && NumberEasing.Value);
            barMax = Approach(barMax, next.Accuracy, Time.Elapsed, !snap && !changeBand && BarEasing.Value);
            display(low, shownMin, ref lastMin);
            display(high, shownMax, ref lastMax);

            float earned = layered ? 0 : (float)TrackPosition(barMin, cutoffs, count, positions);
            float end;
            if (layered)
            {
                // The final badge has no separate interval. A qualifying X can have
                // less than the nominal PF ceiling when the map contains hold ticks.
                double progress = current == count - 1 ? 1 : LayerProgress(growth ? barMin : barMax, cutoffs[left], cutoffs[right]);
                end = width * (float)progress;
            }
            else
                end = growth ? earned : (float)TrackPosition(barMax, cutoffs, count, positions);

            bool dual = MinimumVisible;
            bool animatedSplit = dual && next.Streak != Streak.None;
            // Keep each section on a separate span. A rail or second fill behind
            // the half-opacity span would make the combined result too opaque.
            float solid = dual ? Math.Min(earned, end) : end;
            rail.X = inset + (dual ? end : 0);
            rail.Width = dual ? Math.Max(0, width - end) : width;
            fill.Width = solid;
            bool spectrum = Spectrum.Value && displayed != ScoreRank.F;
            fill.Alpha = animatedSplit || spectrum ? 0 : 1;
            remaining.X = inset + solid;
            remaining.Width = end - solid;
            remaining.Colour = fill.Colour;
            remaining.Alpha = dual && !animatedSplit && !spectrum ? 0.5f : 0;
            // Reserve the top two units for streaks so the animated accent and
            // rank colours never stack two translucent layers on the same pixels.
            float accent = spectrum && next.Streak != Streak.None ? 2 : 0;
            for (int i = 0; i < earnedBands.Length; i++)
            {
                if (!spectrum || (layered ? i != left : i >= count - 1))
                {
                    earnedBands[i].Alpha = possibleBands[i].Alpha = 0;
                    continue;
                }

                float start = layered ? 0 : positions[i];
                float stop = Math.Min(end, layered ? width : positions[i + 1]);
                var colour = OsuColour.ForRank(grades[Math.Min(i, active)]);
                paintBand(earnedBands[i], start, Math.Min(stop, solid), colour, 1, accent);
                paintBand(possibleBands[i], Math.Max(start, solid), stop, colour, 0.5f, accent);
            }
            marker.X = inset + end;
            floorMarker.X = inset + solid;
            floorMarker.Alpha = dual ? 1 : 0;
            animate(next.Streak, width, end, solid, dual);
        }

        private static void paintBand(Box box, float start, float stop, Color4 colour, float opacity, float accent)
        {
            if (stop <= start)
            {
                box.Alpha = 0;
                return;
            }

            box.X = inset + start;
            box.Y = 28 + accent;
            box.Width = stop - start;
            box.Height = 7 - accent;
            box.Colour = colour;
            box.Alpha = opacity;
        }

        internal static double LayerProgress(double accuracy, double lower, double upper)
            => Math.Clamp((accuracy - lower) / (upper - lower), 0, 1);

        internal static float LockedBadgePosition(double earned, double cutoff, double following, float left, float right, float spacing)
        {
            double fraction = Math.Clamp((earned - cutoff) / (following - cutoff), 0, 1);
            return right - (float)fraction * Math.Max(0, right - left - spacing);
        }

        internal static int EarnedIndex(double minimum, double[] thresholds, int attainable)
        {
            // Cap progress at the rank permitted by miss limits and PF eligibility.
            int index = 0;
            while (index < attainable && minimum >= thresholds[index + 1])
                index++;
            return index;
        }

        internal static (float Lower, float Upper) BadgePositions(float width, double elapsed, bool growth)
        {
            float distance = NextBadgePosition(width, elapsed);
            return growth ? (width - distance, width) : (0f, distance);
        }

        private double easeLock(double target, bool reset)
        {
            if (reset)
            {
                lockFrom = lockTarget = target;
                lockElapsed = slide_duration;
                return target;
            }

            lockElapsed = Math.Min(slide_duration, lockElapsed + Math.Max(0, Time.Elapsed));
            double value = lockFrom + (lockTarget - lockFrom) * slideFraction(lockElapsed);
            if (target != lockTarget)
            {
                lockFrom = value;
                lockTarget = target;
                lockElapsed = 0;
            }
            return value;
        }

        private static double slideFraction(double elapsed)
        {
            double t = Math.Clamp(elapsed / slide_duration, 0, 1);
            return t * (2 - t);
        }

        internal static float NextBadgePosition(float width, double elapsed)
        {
            // Leave space for the new 34-unit badge and a four-unit gap throughout the slide.
            float start = Math.Min(width, 38);
            return start + (width - start) * (float)slideFraction(elapsed);
        }

        private static readonly double[] previewCutoffs = { 0, 0.60, 0.75, 0.85, 0.92, 0.98, 1, 1.01 };

        private void animate(Streak streak, float width, float end, float solid, bool dual)
        {
            bool aj = streak == Streak.AllJustice;
            justiceAura.Width = width;
            justiceAura.Alpha = aj ? 0.67f + 0.18f * (float)Math.Sin(Time.Current * Math.PI / 850) : 0;

            if (streak == Streak.None)
            {
                foreach (var highlight in highlights)
                    highlight.Alpha = 0;
                foreach (var wave in waves)
                    wave.Alpha = 0;
                return;
            }

            bool ap = streak == Streak.AllPerfect;
            var colours = aj ? justice : ap ? perfect : combo;
            double phase = Time.Current / (aj ? 1450 : ap ? 2400 : 1650);
            float intensity = aj ? 1f : ap ? 0.95f : 0.94f + 0.06f * (float)Math.Sin(phase * Math.PI * 2);
            var start = sample(colours, -phase);
            for (int i = 0; i < waves.Length; i++)
            {
                var wave = waves[i];
                // Keep the earned rank visible under a thin AP or FC accent.
                wave.Height = highlights[i].Height = Spectrum.Value || (GrowOnly.Value && !aj) ? 2 : 7;
                if (dual)
                {
                    // Sample the same moving gradient on both sides of the boundary.
                    float x = width * i / waves.Length;
                    float stop = Math.Min(end, width * (i + 1) / waves.Length);
                    float split = Math.Min(solid, stop);
                    paintSegment(highlights[i], x, split, width, colours, phase, 1);
                    paintSegment(wave, Math.Max(x, split), stop, width, colours, phase, 0.5f);
                    continue;
                }

                var finish = sample(colours, (i + 1d) / waves.Length - phase);
                wave.X = inset + width * i / waves.Length;
                wave.Width = width / waves.Length;
                wave.Colour = ColourInfo.GradientHorizontal(start, finish);
                // Keep a faint sweep across the complete track and a bright sweep up to the ceiling.
                wave.Alpha = aj ? 0.32f : 0.18f;
                var highlight = highlights[i];
                highlight.X = wave.X;
                highlight.Width = Math.Clamp(end - (wave.X - inset), 0, wave.Width);
                highlight.Colour = wave.Colour;
                highlight.Alpha = intensity;
                start = finish;
            }
        }

        private static void paintSegment(Box box, float start, float end, float width, Color4[] palette, double phase, float opacity)
        {
            if (end <= start)
            {
                box.Alpha = 0;
                return;
            }

            box.X = inset + start;
            box.Width = end - start;
            box.Colour = ColourInfo.GradientHorizontal(sample(palette, start / width - phase), sample(palette, end / width - phase));
            box.Alpha = opacity;
        }

        private static Color4 sample(Color4[] palette, double phase)
        {
            double t = (phase - Math.Floor(phase)) * palette.Length;
            int i = (int)t % palette.Length;
            var a = palette[i];
            var b = palette[(i + 1) % palette.Length];
            float f = (float)(t - Math.Floor(t));
            return new Color4(a.R + (b.R - a.R) * f, a.G + (b.G - a.G) * f, a.B + (b.B - a.B) * f, 1f);
        }
    }
}

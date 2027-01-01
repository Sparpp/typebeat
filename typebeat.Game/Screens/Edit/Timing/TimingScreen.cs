// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input.Events;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Edit.Compose.Components.Timeline;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Screens.Edit.Timing
{
    /// <summary>Editor BPM/offset authoring based on lazer timing control points.</summary>
    public partial class TimingScreen : EditorScreenWithTimeline
    {
        public const string BPM_CAPTION = "BPM";
        public const string OFFSET_CAPTION = "Offset (ms)";
        public const string METER_CAPTION = "Beats per bar";

        private const string invalid = "Invalid BPM, offset or beats per bar";

        [Resolved]
        private EditorClock clock { get; set; } = null!;

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        private FormDropdown<TimingControlPoint?> points = null!;
        private FormTextBox bpm = null!;
        private FormTextBox offset = null!;
        private FormTextBox meter = null!;
        private OsuSpriteText status = null!;
        private readonly List<double> taps = new List<double>();
        private TimingControlPoint[] lastPoints = Array.Empty<TimingControlPoint>();
        private bool refreshing;

        /// <summary>Whether the BPM box holds what was last typed or tapped, rather than what the chosen section has. "Add at playhead" takes it then.</summary>
        private bool bpmEntered;

        /// <summary>Whether the BPM box holds a tapped BPM the chosen section does not have yet.</summary>
        private bool bpmTapped;

        public TimingScreen() : base(EditorScreenMode.Timing)
        {
        }

        protected override void ConfigureTimeline(TimelineArea timelineArea)
        {
            timelineArea.Timeline.AlwaysShowControlPoints = true;
            timelineArea.Timeline.WaveformOpacityOverride = 1;
        }

        protected override Drawable CreateMainContent()
        {
            points = new PointDropdown { Caption = "Timing section" };
            bpm = new FormTextBox { Caption = BPM_CAPTION, SelectAllOnFocus = true };
            offset = new FormTextBox { Caption = OFFSET_CAPTION, SelectAllOnFocus = true };
            meter = new FormTextBox { Caption = METER_CAPTION, SelectAllOnFocus = true };
            status = new OsuSpriteText { Font = OsuFont.Default.With(size: 16) };
            points.Current.BindValueChanged(v =>
            {
                if (!refreshing)
                    display(v.NewValue);
            });
            bpm.Current.BindValueChanged(_ => bpmEntered = true);
            bpm.OnCommit += (_, changed) => { if (changed) apply(); };
            offset.OnCommit += (_, changed) => { if (changed) apply(); };
            meter.OnCommit += (_, changed) => { if (changed) apply(); };

            display(null);

            // The setup screen's solid fill, so the map background does not show through here either.
            return new Container
            {
                RelativeSizeAxes = Axes.Both,
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = colourProvider.Background3,
                    },
                    new OsuScrollContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        Child = new FillFlowContainer
                        {
                            RelativeSizeAxes = Axes.X,
                            AutoSizeAxes = Axes.Y,
                            Direction = FillDirection.Vertical,
                            Padding = new MarginPadding(20),
                            Spacing = new Vector2(0, 10),
                            Children = new Drawable[]
                            {
                                points,
                                offset,
                                row(button("Use current time", () => { offset.Current.Value = clock.CurrentTimeAccurate.ToString("R", CultureInfo.InvariantCulture); apply(); }),
                                    button("Offset −1 ms", () => adjust(offset, -1)), button("Offset +1 ms", () => adjust(offset, 1))),
                                bpm,
                                row(button("BPM −0.1", () => adjust(bpm, -0.1)), button("BPM +0.1", () => adjust(bpm, 0.1)),
                                    new TapBpmButton(this) { Text = "Tap BPM", Width = 180, Height = 32 }, button("Reset taps", () => taps.Clear())),
                                meter,
                                row(button("Apply", apply), button("Add at playhead", add), button("Delete section", delete)),
                                status,
                            },
                        },
                    },
                },
            };
        }

        protected override void PopIn()
        {
            base.PopIn();
            if (points?.IsLoaded == true && !bpmTapped)
            {
                refresh(null);
                // The boxes are filled in anew, so what was said about the last ones no longer holds.
                status.Text = string.Empty;
            }
        }

        protected override void Update()
        {
            base.Update();
            // The boxes are loaded on another thread and must not be written to from here until that is done.
            if (points == null || !points.IsLoaded)
                return;
            var current = EditorBeatmap.ControlPointInfo.TimingPoints.ToArray();
            if (!current.SequenceEqual(lastPoints, ReferenceEqualityComparer.Instance))
                refresh(points.Current.Value);
        }

        private void refresh(TimingControlPoint? preferred)
        {
            refreshing = true;
            var previous = lastPoints;
            lastPoints = EditorBeatmap.ControlPointInfo.TimingPoints.ToArray();
            points.Items = lastPoints;
            points.Current.Value = lastPoints.FirstOrDefault(p => ReferenceEquals(p, preferred))
                                   ?? lastPoints.FirstOrDefault(p => p.Time == preferred?.Time)
                                   ?? standIn(previous, preferred)
                                   // The section at the playhead, whose grid is on screen. A track stops up to a sample before the time sought.
                                   ?? lastPoints.LastOrDefault(p => p.Time <= clock.CurrentTimeAccurate + 1)
                                   ?? lastPoints.FirstOrDefault();
            refreshing = false;
            display(points.Current.Value);
        }

        /// <summary>
        /// The section that stands where <paramref name="stale"/> stood before an undo or redo moved it: the one in its place
        /// while the number of sections is the same, else the nearest in time.
        /// </summary>
        private TimingControlPoint? standIn(TimingControlPoint[] previous, TimingControlPoint? stale)
        {
            if (stale == null)
                return null;

            int index = Array.FindIndex(previous, p => ReferenceEquals(p, stale));

            return index >= 0 && previous.Length == lastPoints.Length
                ? lastPoints[index]
                : lastPoints.MinBy(p => Math.Abs(p.Time - stale.Time));
        }

        private void display(TimingControlPoint? point)
        {
            // As in the list of sections. A map keeps the length of a beat, from which 98 BPM come back as 98.00000000000001.
            bpm.Current.Value = (point?.BPM ?? 120).ToString("0.######", CultureInfo.InvariantCulture);
            offset.Current.Value = (point?.Time ?? clock.CurrentTimeAccurate).ToString("R", CultureInfo.InvariantCulture);
            meter.Current.Value = (point?.TimeSignature.Numerator ?? 4).ToString(CultureInfo.InvariantCulture);
            bpmEntered = false;
            bpmTapped = false;
            taps.Clear();
        }

        private static bool number(FormTextBox box, out double value)
            => double.TryParse(box.Current.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

        private void apply()
        {
            if (!number(bpm, out double tempo) || !number(offset, out double time)
                || !int.TryParse(meter.Current.Value, out int beats) || tempo < 1 || tempo > 10000 || beats < 1 || beats > 32)
            {
                status.Text = invalid;
                return;
            }
            try
            {
                var point = TimingPointOperations.Set(EditorBeatmap, points.Current.Value, time, tempo, beats);
                bool entered = bpmEntered;
                refresh(point);
                bpmEntered = entered;
                status.Text = "Timing saved";
            }
            catch (InvalidOperationException e)
            {
                status.Text = e.Message;
            }
        }

        private void adjust(FormTextBox field, double amount)
        {
            if (number(field, out double value))
            {
                field.Current.Value = (value + amount).ToString("R", CultureInfo.InvariantCulture);
                apply();
            }
        }

        private void add()
        {
            double time = clock.CurrentTimeAccurate;
            var active = EditorBeatmap.ControlPointInfo.TimingPointAt(time);
            double tempo = EditorBeatmap.ControlPointInfo.TimingPoints.Count == 0 ? 120 : active.BPM;

            if (bpmEntered && (!number(bpm, out tempo) || tempo < 1 || tempo > 10000))
            {
                status.Text = invalid;
                return;
            }

            try
            {
                refresh(TimingPointOperations.Set(EditorBeatmap, null, time, tempo, active.TimeSignature.Numerator));
                status.Text = "Added a timing section at the playhead";
            }
            catch (InvalidOperationException e)
            {
                status.Text = e.Message;
            }
        }

        private void delete()
        {
            if (points.Current.Value is TimingControlPoint point)
            {
                TimingPointOperations.Delete(EditorBeatmap, point);
                refresh(null);
            }
        }

        private void tap()
        {
            // Use wall-clock spacing so tapping works during playback and while paused.
            double now = System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (taps.Count > 1)
            {
                // A missed beat, a break or a double tap starts over. Measured in beats, not ms, so slow songs and slow playback still count.
                double beats = (now - taps[^1]) * (taps.Count - 1) / (taps[^1] - taps[0]);
                if (beats > 1.75 || beats < 0.5)
                    taps.Clear();
            }
            taps.Add(now);
            if (taps.Count > 16)
                taps.RemoveAt(0);
            if (taps.Count > 1)
            {
                bpm.Current.Value = (60000 * (taps.Count - 1) / (now - taps[0]) / clock.PlaybackRate.Value).ToString("0.######", CultureInfo.InvariantCulture);
                bpmTapped = true;
            }
        }

        /// <summary>The tapping ended: the chosen section takes the tapped BPM, as it does a typed one.</summary>
        private void endTapping()
        {
            // Not by the number of taps: a stray last one starts the count over.
            if (bpmTapped)
                apply();

            bpmTapped = false;
            taps.Clear();
        }

        private static RoundedButton button(string text, Action action) => new RoundedButton { Text = text, Width = 180, Height = 32, Action = action };
        private static Drawable row(params Drawable[] children) => new FillFlowContainer
        {
            RelativeSizeAxes = Axes.X, AutoSizeAxes = Axes.Y, Direction = FillDirection.Full,
            Spacing = new Vector2(8), Children = children,
        };

        private partial class TapBpmButton : RoundedButton, IHasPopover
        {
            private readonly TimingScreen screen;

            public TapBpmButton(TimingScreen screen)
            {
                this.screen = screen;
                Action = this.ShowPopover;
            }

            public Popover GetPopover() => new TapBpmPopover(screen);
        }

        /// <summary>
        /// The tap session: the song plays while it is open and Space taps a beat, with the editor's word tick. It holds
        /// focus, which wins Space from the editor's play/pause; Escape closes it, as it does any popover, and closing it
        /// applies the tapped BPM.
        /// </summary>
        private partial class TapBpmPopover : OsuPopover
        {
            private readonly TimingScreen screen;
            private readonly EditorTick tick = new EditorTick();

            public TapBpmPopover(TimingScreen screen)
            {
                this.screen = screen;
            }

            [BackgroundDependencyLoader]
            private void load()
            {
                Children = new Drawable[]
                {
                    tick,
                    new OsuTextFlowContainer(t => t.Font = OsuFont.Default.With(size: 14))
                    {
                        Width = 300,
                        AutoSizeAxes = Axes.Y,
                        Text = "The song is playing. Tap Space on every beat to set the BPM.\n\nPress Esc to stop.",
                    },
                };
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                State.BindValueChanged(s =>
                {
                    if (s.NewValue == Visibility.Visible)
                    {
                        screen.taps.Clear();
                        screen.clock.Start();
                    }
                    else
                    {
                        screen.clock.Stop();
                        screen.endTapping();
                    }
                }, true);
            }

            protected override bool OnKeyDown(KeyDownEvent e)
            {
                if (e.Key != Key.Space)
                    return base.OnKeyDown(e);

                if (!e.Repeat)
                {
                    screen.tap();
                    tick.Play();
                }

                return true;
            }
        }

        private partial class PointDropdown : FormDropdown<TimingControlPoint?>
        {
            protected override osu.Framework.Localisation.LocalisableString GenerateItemText(TimingControlPoint? item)
                => item == null ? "No timing sections" : FormattableString.Invariant($"{item.Time:0.######} ms · {item.BPM:0.######} BPM · {item.TimeSignature}");
        }
    }
}

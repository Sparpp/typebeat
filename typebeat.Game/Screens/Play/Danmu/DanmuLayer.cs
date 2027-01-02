// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Pooling;

namespace typebeat.Game.Screens.Play.Danmu
{
    /// <summary>
    /// Danmu flying right to left across a band of lanes. Each one enters on the right at its time (a play's beatmap time, or
    /// the menu song's), and then moves on real time: the clock's time divided by its rate, so a speed
    /// mod or the replay speed does not stretch it, and it stands still while the clock does. After a jump of the clock (a
    /// seek, or time going backwards) what is on screen is worked out again from the times.
    /// </summary>
    public partial class DanmuLayer : CompositeDrawable
    {
        /// <summary>How long a danmu takes to cross the layer's width, in real milliseconds.</summary>
        public const double CROSSING_MS = 8000;

        /// <summary>A clock step longer than this (or backwards) is a jump rather than time passing.</summary>
        private const double jump_ms = 1000;

        /// <summary>The time danmu are placed by: a play's beatmap time, or the menu song's. The layer's own clock when not set.</summary>
        public Func<double>? TimeSource { get; set; }

        private double currentTime => TimeSource?.Invoke() ?? Clock.CurrentTime;

        /// <summary>The rate of the clock behind <see cref="TimeSource"/>, negative while it goes back; 1 unless a play says otherwise.</summary>
        public Func<double> Rate { get; set; } = () => 1;

        /// <summary>How much of the clock's time passes in one real millisecond, whichever way the clock goes.</summary>
        private double currentRate => Math.Max(Math.Abs(Rate()), 0.01);

        /// <summary>The top of the band, in this layer's space.</summary>
        public float BandTop { get; set; }

        /// <summary>The bottom of the band, in this layer's space.</summary>
        public float BandBottom { get; set; }

        /// <summary>How many lanes the band holds now.</summary>
        public int LaneCount => DanmuLanes.Count(BandTop, BandBottom);

        /// <summary>Pixels per real millisecond: the layer's width in <see cref="CROSSING_MS"/>.</summary>
        public float Speed => (float)(DrawWidth / CROSSING_MS);

        /// <summary>The danmu on screen.</summary>
        public IEnumerable<DanmuFlyer> Flying => flying;

        private readonly List<DanmuFlyer> flying = new List<DanmuFlyer>();

        /// <summary>Every danmu, by time.</summary>
        private readonly List<(double Time, string Text)> entries = new List<(double, string)>();

        private readonly DrawablePool<DanmuFlyer> pool = new DrawablePool<DanmuFlyer>(8);

        private double? lastTime;
        private bool rebuildPending = true;

        /// <summary>Real milliseconds moved this frame, read by every flyer in its own update.</summary>
        private double frameMovement;

        public DanmuLayer()
        {
            RelativeSizeAxes = Axes.Both;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            AddInternal(pool);
        }

        /// <summary>Replaces every danmu. What is on screen is worked out again.</summary>
        public void SetDanmu(IEnumerable<(double Time, string Text)> danmu)
        {
            entries.Clear();
            entries.AddRange(danmu.OrderBy(d => d.Time));
            Rebuild();
        }

        /// <summary>Adds one danmu at <paramref name="time"/>; one at a time already passed flies from where it would be.</summary>
        public void Add(double time, string text)
        {
            int index = entries.FindLastIndex(e => e.Time <= time) + 1;
            entries.Insert(index, (time, text));

            if (lastTime is double now && time <= now && !rebuildPending)
                spawn(time, text, now);
        }

        /// <summary>Adds one danmu now: it enters on the right at once.</summary>
        public void AddNow(string text) => Add(lastTime ?? currentTime, text);

        /// <summary>Works out again what is on screen at the clock's time, as after a seek.</summary>
        public void Rebuild() => rebuildPending = true;

        protected override void Update()
        {
            base.Update();

            double now = currentTime;
            double rate = currentRate;

            foreach (var passed in flying.Where(f => f.HasPassed || f.Lane >= LaneCount).ToArray())
                remove(passed);

            double last = lastTime ?? double.NegativeInfinity;

            if (lastTime == null || now < last || now - last > jump_ms * rate)
                rebuildPending = true;

            if (rebuildPending)
            {
                rebuildPending = false;
                frameMovement = 0;

                foreach (var flyer in flying.ToArray())
                    remove(flyer);

                double earliest = now - rate * CROSSING_MS * 2;

                foreach (var (time, text) in entries.Where(e => e.Time > earliest && e.Time <= now))
                    spawn(time, text, now);
            }
            else
            {
                frameMovement = (now - last) / rate;

                foreach (var (time, text) in entries.Where(e => e.Time > last && e.Time <= now))
                    spawn(time, text, now);
            }

            lastTime = now;

            foreach (var flyer in flying)
            {
                flyer.Speed = Speed;
                flyer.Y = BandTop + flyer.Lane * DanmuLanes.LANE_HEIGHT;
            }
        }

        private void spawn(double time, string text, double now)
        {
            float travelled = (float)((now - time) / currentRate) * Speed;

            var lanes = new DanmuFlyer?[LaneCount];

            foreach (var flyer in flying)
            {
                if (flyer.Lane < lanes.Length && (lanes[flyer.Lane] == null || flyer.EnteredAt > lanes[flyer.Lane]!.EnteredAt))
                    lanes[flyer.Lane] = flyer;
            }

            if (DanmuLanes.Choose(lanes.Length, lane => lanes[lane] is DanmuFlyer last ? last.Travelled - last.TextWidth : null, travelled) is not int chosen)
                return;

            var added = pool.Get(f =>
            {
                f.Text = text;
                f.Lane = chosen;
                f.EnteredAt = time;
                f.Speed = Speed;
                f.Movement = () => frameMovement;
                f.Y = BandTop + chosen * DanmuLanes.LANE_HEIGHT;
                f.Restart(travelled);
            });

            flying.Add(added);
            AddInternal(added);
        }

        private void remove(DanmuFlyer flyer)
        {
            flying.Remove(flyer);
            RemoveInternal(flyer, false);
        }
    }
}

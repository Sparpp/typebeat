// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input.Events;
using osu.Framework.Utils;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using osuTK;
using osuTK.Input;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The strip of group tabs in a row just above song select's hand, one tab per group in the list's order.
    /// It rests with the highlighted tab in the middle; the mouse wheel over a tab moves it along.
    /// </summary>
    public partial class HandGroupTabs : CompositeDrawable
    {
        /// <summary>
        /// A tab was clicked.
        /// </summary>
        public Action<GroupDefinition>? TabClicked { get; init; }

        private readonly Container<HandGroupTab> tabs;

        /// <summary>
        /// Where along the strip its middle is, and where it is heading.
        /// </summary>
        private float current;

        private float target;

        /// <summary>
        /// Whether the strip should head back to the highlighted tab (at once, when <see cref="snapPending"/>) once every tab knows its width.
        /// </summary>
        private bool recentrePending;

        private bool snapPending;

        private GroupDefinition? highlighted;

        public HandGroupTabs()
        {
            RelativeSizeAxes = Axes.Both;
            InternalChild = tabs = new Container<HandGroupTab> { RelativeSizeAxes = Axes.Both };
        }

        private float handScale = 1;

        /// <summary>
        /// The scale of the hand this sits in. The strip itself is not drawn at it.
        /// </summary>
        public float HandScale
        {
            get => handScale;
            set
            {
                handScale = value;
                Scale = new Vector2(1 / value);
                Size = new Vector2(value);
            }
        }

        /// <summary>
        /// The tabs, in the list's order.
        /// </summary>
        public IReadOnlyList<HandGroupTab> Tabs => tabs.Children;

        /// <summary>
        /// The span, in this strip's horizontal space, a tab has to lie in to be drawn: the gap between the panels either side of the hand.
        /// </summary>
        public (float Left, float Right) VisibleSpan { get; set; } = (float.NegativeInfinity, float.PositiveInfinity);

        /// <summary>
        /// The group whose tab is highlighted: the one the hand shows or is heading to. When it changes, the strip
        /// heads back to its tab.
        /// </summary>
        public GroupDefinition? Highlighted
        {
            get => highlighted;
            set
            {
                if (EqualityComparer<GroupDefinition>.Default.Equals(highlighted, value))
                    return;

                highlighted = value;
                recentrePending = true;
                updateHighlight();
            }
        }

        /// <summary>
        /// Sets the groups to show tabs for, with how many items each holds.
        /// </summary>
        public void SetGroups(IReadOnlyList<(GroupDefinition group, int count)> groups)
        {
            bool same = groups.Count == tabs.Count
                        && groups.Select((g, i) => g.group.Equals(tabs[i].Group) && g.count == tabs[i].Count).All(s => s);

            if (same)
            {
                // Keep the latest models, so a click finds the group in the latest result.
                for (int i = 0; i < groups.Count; i++)
                    tabs[i].Group = groups[i].group;

                return;
            }

            snapPending = tabs.Count == 0;
            recentrePending = true;

            tabs.Clear();

            foreach (var (group, count) in groups)
                tabs.Add(new HandGroupTab(group, count, this));

            updateHighlight();
        }

        internal void Click(HandGroupTab tab) => TabClicked?.Invoke(tab.Group);

        internal void ScrollBy(float distance)
        {
            if (centres.Count == 0)
                return;

            target = Math.Clamp(target + distance, centres[0], centres[^1]);
        }

        private readonly List<float> centres = new List<float>();

        protected override void Update()
        {
            base.Update();

            centres.Clear();

            if (tabs.Count == 0 || tabs.Any(t => !t.IsLoaded || t.DrawWidth == 0))
            {
                foreach (var tab in tabs)
                    tab.Alpha = 0;

                return;
            }

            float along = 0;

            foreach (var tab in tabs)
            {
                centres.Add(along + tab.DrawWidth / 2);
                along += tab.DrawWidth + HandGeometry.TAB_SPACING;
            }

            if (recentrePending)
            {
                int index = highlighted == null ? -1 : tabs.Children.ToList().FindIndex(t => t.Group.Equals(highlighted));

                if (index >= 0)
                    target = centres[index];

                if (snapPending)
                    current = target;

                recentrePending = false;
                snapPending = false;
            }

            current = (float)Interpolation.DampContinuously(current, target, HandGeometry.SETTLE_HALF_TIME, Time.Elapsed);

            for (int i = 0; i < tabs.Count; i++)
            {
                var tab = tabs[i];
                float distance = centres[i] - current;

                tab.Position = HandGeometry.TabPosition(distance, DrawSize, HandScale);

                bool withinDistance = Math.Abs(distance) <= HandGeometry.TAB_VISIBLE_DISTANCE;
                bool withinSpan = tab.X - tab.DrawWidth / 2 >= VisibleSpan.Left && tab.X + tab.DrawWidth / 2 <= VisibleSpan.Right;

                tab.Alpha = withinDistance && withinSpan ? 1 : 0;
            }
        }

        private void updateHighlight()
        {
            foreach (var tab in tabs)
                tab.Highlighted = highlighted != null && tab.Group.Equals(highlighted);
        }
    }

    /// <summary>
    /// One tab of <see cref="HandGroupTabs"/>: a pill with the group's title and how many items it holds.
    /// </summary>
    public partial class HandGroupTab : CompositeDrawable
    {
        public GroupDefinition Group { get; internal set; }

        public int Count { get; }

        private readonly HandGroupTabs strip;

        private readonly HandPill pill;

        public bool Highlighted
        {
            get => pill.Highlighted;
            internal set => pill.Highlighted = value;
        }

        public HandGroupTab(GroupDefinition group, int count, HandGroupTabs strip)
        {
            Group = group;
            Count = count;
            this.strip = strip;

            AutoSizeAxes = Axes.X;
            Height = HandGeometry.TAB_HEIGHT;
            Origin = Anchor.BottomCentre;

            InternalChild = pill = new HandPill(
                new OsuSpriteText
                {
                    Text = group.Title,
                    Font = HandPill.Font,
                },
                new OsuSpriteText
                {
                    Text = count.ToLocalisableString(@"N0"),
                    Font = OsuFont.GetFont(size: HandGeometry.TAB_COUNT_TEXT_SIZE),
                    Alpha = HandGeometry.TAB_COUNT_ALPHA,
                });
        }

        protected override bool OnHover(HoverEvent e)
        {
            pill.Hovered = true;
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            pill.Hovered = false;
            base.OnHoverLost(e);
        }

        // Taken so a press on a tab does not start turning the hand behind it.
        protected override bool OnMouseDown(MouseDownEvent e) => e.Button == MouseButton.Left;

        protected override bool OnClick(ClickEvent e)
        {
            strip.Click(this);
            return true;
        }

        protected override bool OnScroll(ScrollEvent e)
        {
            // Wheel down (towards the user) moves on to the tabs further right.
            if (e.ScrollDelta.Y != 0)
                strip.ScrollBy(-Math.Sign(e.ScrollDelta.Y) * HandGeometry.TAB_WHEEL_DISTANCE);

            return true;
        }
    }
}

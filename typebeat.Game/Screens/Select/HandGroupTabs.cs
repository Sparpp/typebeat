// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using osu.Framework.Utils;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The strip of group tabs along the arc just above song select's hand, one tab per group in the list's order.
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

        /// <summary>
        /// Which way the hand's arc is turned (see <see cref="HandGeometry"/>). The strip eases over to it.
        /// </summary>
        public bool ArcInverted { get; set; } = true;

        /// <summary>
        /// How far the strip is turned to the inverted arc, from 0 to 1.
        /// </summary>
        private float inversion = 1;

        public HandGroupTabs()
        {
            RelativeSizeAxes = Axes.Both;
            InternalChild = tabs = new Container<HandGroupTab> { RelativeSizeAxes = Axes.Both };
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

            inversion = (float)Interpolation.DampContinuously(inversion, ArcInverted ? 1 : 0, HandGeometry.SETTLE_HALF_TIME, Time.Elapsed);

            for (int i = 0; i < tabs.Count; i++)
            {
                var tab = tabs[i];
                var upright = HandGeometry.TabPose(centres[i] - current, DrawSize, false);
                var inverted = HandGeometry.TabPose(centres[i] - current, DrawSize, true);
                var pose = new HandPose(Vector2.Lerp(upright.Position, inverted.Position, inversion), upright.Rotation + (inverted.Rotation - upright.Rotation) * inversion);

                tab.Position = pose.Position;
                tab.Rotation = pose.Rotation;

                // How far the tilted tab reaches either side of its bottom centre.
                float rotation = MathHelper.DegreesToRadians(pose.Rotation);
                float halfExtent = tab.DrawWidth / 2 * MathF.Abs(MathF.Cos(rotation)) + tab.DrawHeight * MathF.Abs(MathF.Sin(rotation));

                bool withinAngle = Math.Abs((centres[i] - current) / HandGeometry.TabRadius(ArcInverted) * 180 / MathF.PI) <= HandGeometry.TAB_VISIBLE_DEGREES;
                bool withinSpan = pose.Position.X - halfExtent >= VisibleSpan.Left && pose.Position.X + halfExtent <= VisibleSpan.Right;

                tab.Alpha = withinAngle && withinSpan ? 1 : 0;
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
        private static readonly Color4 background_colour = Color4Extensions.FromHex(@"141824").Opacity(0.86f);
        private static readonly Color4 text_colour = Color4Extensions.FromHex(@"e8eaf2");
        private static readonly Color4 highlighted_colour = Color4Extensions.FromHex(@"4EBFFF");
        private static readonly Color4 highlighted_text_colour = Color4Extensions.FromHex(@"08121c");

        public GroupDefinition Group { get; internal set; }

        public int Count { get; }

        private readonly HandGroupTabs strip;

        private readonly Container pill;
        private readonly Box background;
        private readonly FillFlowContainer text;

        private bool highlightedState;

        public bool Highlighted
        {
            get => highlightedState;
            internal set
            {
                if (highlightedState == value)
                    return;

                highlightedState = value;
                updateState();
            }
        }

        public HandGroupTab(GroupDefinition group, int count, HandGroupTabs strip)
        {
            Group = group;
            Count = count;
            this.strip = strip;

            AutoSizeAxes = Axes.X;
            Height = HandGeometry.TAB_HEIGHT;
            Origin = Anchor.BottomCentre;

            InternalChild = pill = new Container
            {
                RelativeSizeAxes = Axes.Y,
                AutoSizeAxes = Axes.X,
                Masking = true,
                CornerRadius = HandGeometry.TAB_HEIGHT / 2,
                BorderThickness = 1,
                Children = new Drawable[]
                {
                    background = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                    },
                    text = new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.Y,
                        AutoSizeAxes = Axes.X,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(HandGeometry.TAB_COUNT_SPACING, 0),
                        Padding = new MarginPadding { Horizontal = HandGeometry.TAB_PADDING },
                        Children = new Drawable[]
                        {
                            new OsuSpriteText
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                Text = group.Title,
                                Font = OsuFont.GetFont(size: HandGeometry.TAB_TEXT_SIZE, weight: FontWeight.SemiBold),
                            },
                            new OsuSpriteText
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                Text = count.ToLocalisableString(@"N0"),
                                Font = OsuFont.GetFont(size: HandGeometry.TAB_COUNT_TEXT_SIZE),
                                Alpha = HandGeometry.TAB_COUNT_ALPHA,
                            },
                        }
                    },
                }
            };

            updateState();
        }

        protected override bool OnHover(HoverEvent e)
        {
            updateState();
            return true;
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            updateState();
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

        private void updateState()
        {
            background.Colour = Highlighted ? highlighted_colour : background_colour;
            text.Colour = Highlighted ? highlighted_text_colour : text_colour;

            if (IsHovered)
                pill.BorderColour = Color4.White.Opacity(0.6f);
            else
                pill.BorderColour = Highlighted ? highlighted_colour : Color4.White.Opacity(0.16f);
        }
    }
}

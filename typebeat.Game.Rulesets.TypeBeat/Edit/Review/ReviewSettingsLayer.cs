// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Input;
using osu.Framework.Input.Events;
using osu.Framework.Testing;
using osuTK;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// The review layer over the setup and timing screens (see <see cref="EditorReviewLayer"/>).
    /// <list type="bullet">
    /// <item>Whenever a review's flags are shown, each setting flag on the screen being shown is drawn as a flag icon in its
    /// field's top-right corner. Those on one field fan out to the right, each drawn over the one before, at most
    /// <see cref="MAX_STACK"/> of them. A flag whose field is not on the screen (renamed, removed or hidden) waits at the
    /// screen's top-right corner instead, so it can still be opened. Clicking an icon opens its flag. The setup and timing
    /// tabs show the same fan for their screen's flags whichever screen is open; those take no input.</item>
    /// <item>While a review is being placed, the layer takes every press on the setup and timing screens (a click, double
    /// click or drag), so nothing on them can change; hover and the wheel still reach them. A click on a field opens a new
    /// flag on it, a note; a click on anything else does nothing.</item>
    /// </list>
    /// Otherwise only the icons take input, so the owner edits the screens as always.
    /// </summary>
    /// <remarks>
    /// Icons are pooled and handed out again only when the shown flags or the screen change; in between they only move
    /// with their fields. Fields are found by walking the screen at those times too, never per frame. While a flag's field
    /// is missing (the timing screen loads its content late) the walk is repeated for a few seconds.
    /// </remarks>
    public partial class ReviewSettingsLayer : EditorReviewLayer
    {
        /// <summary>The most flags shown on one field or tab; the rest wait until one of those goes.</summary>
        public const int MAX_STACK = 5;

        private const float icon_size = 16;
        private const float tab_icon_size = 11;

        // Each flag in a fan sits this much of an icon to the right of the one before.
        private const float fan_step = 1 / 3f;

        // How far in from its field's corner a fan sits.
        private const float field_inset = 4;

        // How far in from the screen's corner the flags of missing fields sit, clear of a scroll bar, and the room
        // between their fans.
        private const float orphan_inset = 24;
        private const float orphan_gap = 6;

        // How much of a tab's fan sits over its text, and how far its foot reaches down into the text's top.
        private const float tab_overlap = tab_icon_size / 2;
        private const float tab_foot = 2;

        private const double rescan_interval = 250;
        private const double rescan_window = 5000;

        [Resolved]
        private IEditorReviewSurface surface { get; set; } = null!;

        [Resolved]
        private EditorReviewSession? session { get; set; }

        private readonly LyricReviewState review = new LyricReviewState();

        /// <summary>Where the layer shows a flag's popover from.</summary>
        public readonly ReviewPopoverAnchor PopoverAnchor;

        private readonly Container<ReviewFlagIcon> iconContainer;
        private readonly Container<ReviewFlagIcon> tabContainer;

        private readonly ReviewFlagIcon[] setupTabIcons = new ReviewFlagIcon[MAX_STACK];
        private readonly ReviewFlagIcon[] timingTabIcons = new ReviewFlagIcon[MAX_STACK];
        private int setupTabCount;
        private int timingTabCount;

        private readonly List<FieldStack> stacks = new List<FieldStack>();
        private readonly List<ReviewFlagIcon> icons = new List<ReviewFlagIcon>();
        private readonly Dictionary<string, Drawable> fields = new Dictionary<string, Drawable>();
        private int usedStacks;
        private int usedIcons;

        private int builtRevision = -1;
        private EditorScreen? builtScreen;
        private bool builtScreenLoaded;
        private string? builtScreenName;

        private int missingFields;
        private double rescanUntil;
        private double nextRescan;

        private InputManager? inputManager;

        // For a popover opened on a new flag, the field it hangs from; for one opened on a shown flag, the icon.
        private Drawable? openedOn;
        private ReviewFlagIcon? followed;

        public ReviewSettingsLayer()
        {
            InternalChildren = new Drawable[]
            {
                review,
                new PopoverContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Children = new Drawable[]
                    {
                        iconContainer = new Container<ReviewFlagIcon> { RelativeSizeAxes = Axes.Both },
                        PopoverAnchor = new ReviewPopoverAnchor(),
                    },
                },
                tabContainer = new Container<ReviewFlagIcon> { RelativeSizeAxes = Axes.Both },
            };

            for (int i = 0; i < MAX_STACK; i++)
            {
                tabContainer.Add(setupTabIcons[i] = new ReviewFlagIcon(tab_icon_size, false));
                tabContainer.Add(timingTabIcons[i] = new ReviewFlagIcon(tab_icon_size, false));
            }
        }

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
        {
            var dependencies = new DependencyContainer(base.CreateChildDependencies(parent));

            // The flag popover reads the shown flags through this, as it does on the compose screen.
            dependencies.Cache(review);

            return dependencies;
        }

        public override Drawable CreateTabProxy() => tabContainer.CreateProxy();

        protected override void LoadComplete()
        {
            base.LoadComplete();
            inputManager = GetContainingInputManager();
        }

        /// <summary>Whether a review is being placed: the setup and timing screens are read-only.</summary>
        private bool placing => session?.Locked.Value == true;

        #region Test support

        /// <summary>The showing icons of the flag with <paramref name="key"/> on the screen being shown.</summary>
        internal IEnumerable<ReviewFlagIcon> ShownIconsFor(long key)
        {
            for (int i = 0; i < usedIcons; i++)
            {
                if (icons[i].Key == key && icons[i].Alpha > 0)
                    yield return icons[i];
            }
        }

        /// <summary>
        /// The showing icons on the field with <paramref name="settingKey"/> (or on the screen's corner, if it is missing), in
        /// the order they are drawn.
        /// </summary>
        internal IReadOnlyList<ReviewFlagIcon> IconsOn(string settingKey)
        {
            var shown = new List<ReviewFlagIcon>();

            for (int s = 0; s < usedStacks; s++)
            {
                var stack = stacks[s];

                if (stack.Key != settingKey)
                    continue;

                for (int i = 0; i < stack.IconCount; i++)
                {
                    if (icons[stack.FirstIcon + i].Alpha > 0)
                        shown.Add(icons[stack.FirstIcon + i]);
                }
            }

            return shown;
        }

        /// <summary>The field the flags with <paramref name="settingKey"/> are drawn on, or null when it is missing.</summary>
        internal Drawable? FieldOn(string settingKey)
        {
            for (int s = 0; s < usedStacks; s++)
            {
                if (stacks[s].Key == settingKey)
                    return stacks[s].Field;
            }

            return null;
        }

        /// <summary>How many icons the tab of <paramref name="mode"/> shows.</summary>
        internal int ShownOnTab(EditorScreenMode mode)
        {
            var tab = mode == EditorScreenMode.SongSetup ? setupTabIcons : mode == EditorScreenMode.Timing ? timingTabIcons : Array.Empty<ReviewFlagIcon>();
            int shown = 0;

            for (int i = 0; i < tab.Length; i++)
            {
                if (tab[i].Alpha > 0)
                    shown++;
            }

            return shown;
        }

        /// <summary>The icons the tab of <paramref name="mode"/> shows, in the order they are drawn.</summary>
        internal IEnumerable<ReviewFlagIcon> TabIcons(EditorScreenMode mode) => mode == EditorScreenMode.Timing ? timingTabIcons : setupTabIcons;

        #endregion

        #region Layout

        protected override void Update()
        {
            base.Update();

            review.Refresh();

            var screen = surface.CurrentScreen;
            bool screenLoaded = screen?.IsLoaded == true;
            string? screenName = ReviewSettingFields.ScreenOf(surface.Mode.Value);

            // A popover belongs to the screen it was opened on.
            if (screen != builtScreen)
                PopoverAnchor.Close();

            if (review.Index.Revision != builtRevision || screen != builtScreen || screenLoaded != builtScreenLoaded || screenName != builtScreenName)
            {
                builtRevision = review.Index.Revision;
                builtScreen = screen;
                builtScreenLoaded = screenLoaded;
                builtScreenName = screenName;

                assign();
                findFields();
                rescanUntil = Time.Current + rescan_window;
            }
            else if (missingFields > 0 && Time.Current < rescanUntil && Time.Current >= nextRescan)
                findFields();
            else if (anyFieldGone())
            {
                findFields();
                rescanUntil = Time.Current + rescan_window;
            }

            layOutFields();
            layOutTab(EditorScreenMode.SongSetup, setupTabIcons, setupTabCount);
            layOutTab(EditorScreenMode.Timing, timingTabIcons, timingTabCount);
            followPopover();
        }

        /// <summary>
        /// Hands the pooled icons to the shown setting flags: those on the screen being shown, grouped by field in the order
        /// the flags come, and the first <see cref="MAX_STACK"/> of each screen to its tab.
        /// </summary>
        private void assign()
        {
            usedStacks = 0;
            usedIcons = 0;
            setupTabCount = 0;
            timingTabCount = 0;

            var entries = review.Index.SettingEntries;

            for (int e = 0; e < entries.Count; e++)
            {
                var flag = entries[e].Flag;

                if (flag.SettingScreen == MapReviewWire.SCREEN_SETUP)
                {
                    if (setupTabCount < MAX_STACK)
                        setupTabIcons[setupTabCount++].Set(flag);
                }
                else if (flag.SettingScreen == MapReviewWire.SCREEN_TIMING)
                {
                    if (timingTabCount < MAX_STACK)
                        timingTabIcons[timingTabCount++].Set(flag);
                }

                if (builtScreenName == null || flag.SettingScreen != builtScreenName)
                    continue;

                var stack = stackFor(flag.SettingKey ?? string.Empty);

                if (stack.Flags.Count < MAX_STACK)
                    stack.Flags.Add(flag);
            }

            // A field's icons are handed out together, so they follow one another in the pool and each is drawn over
            // the one before.
            for (int s = 0; s < usedStacks; s++)
            {
                var stack = stacks[s];

                stack.FirstIcon = usedIcons;
                stack.IconCount = stack.Flags.Count;

                for (int i = 0; i < stack.Flags.Count; i++)
                    nextIcon().Set(stack.Flags[i]);

                // The icons keep the key and the look; the flags themselves are not kept past this revision.
                stack.Flags.Clear();
            }

            for (int i = usedIcons; i < icons.Count; i++)
                icons[i].Alpha = 0;

            for (int i = setupTabCount; i < MAX_STACK; i++)
                setupTabIcons[i].Alpha = 0;

            for (int i = timingTabCount; i < MAX_STACK; i++)
                timingTabIcons[i].Alpha = 0;
        }

        private FieldStack stackFor(string key)
        {
            for (int s = 0; s < usedStacks; s++)
            {
                if (stacks[s].Key == key)
                    return stacks[s];
            }

            if (usedStacks == stacks.Count)
                stacks.Add(new FieldStack());

            var stack = stacks[usedStacks++];
            stack.Key = key;
            stack.Field = null;
            stack.Viewport = null;
            return stack;
        }

        private ReviewFlagIcon nextIcon()
        {
            if (usedIcons == icons.Count)
            {
                var icon = new ReviewFlagIcon(icon_size, true) { Clicked = iconClicked };
                icons.Add(icon);
                iconContainer.Add(icon);
            }

            return icons[usedIcons++];
        }

        /// <summary>
        /// Finds the field each fan belongs on, by walking the screen being shown.
        /// </summary>
        private void findFields()
        {
            nextRescan = Time.Current + rescan_interval;
            missingFields = 0;
            fields.Clear();

            var screen = builtScreen;

            if (screen != null && builtScreenName != null && usedStacks > 0)
            {
                foreach (var drawable in screen.ChildrenOfType<Drawable>())
                {
                    if (!ReviewSettingFields.IsCandidate(drawable) || ReviewSettingFields.FieldOf(drawable, screen) != drawable)
                        continue;

                    if (ReviewSettingFields.TryDescribe(drawable, builtScreenName, out string key, out _))
                        fields.TryAdd(key, drawable);
                }
            }

            for (int s = 0; s < usedStacks; s++)
            {
                var stack = stacks[s];

                stack.Field = fields.GetValueOrDefault(stack.Key);
                stack.Viewport = stack.Field?.FindClosestParent<ScrollContainer<Drawable>>();

                if (stack.Field == null)
                    missingFields++;
            }

            fields.Clear();
        }

        private bool anyFieldGone()
        {
            for (int s = 0; s < usedStacks; s++)
            {
                if (stacks[s].Field is Drawable field && field.Parent == null)
                    return true;
            }

            return false;
        }

        private void layOutFields()
        {
            if (usedStacks == 0)
                return;

            var screen = builtScreen;
            bool screenShown = screen != null && builtScreenName != null && screen.IsPresent;
            var area = ToLocalSpace(surface.ScreenArea.ScreenSpaceDrawQuad).AABBFloat;
            float orphanRight = area.Right - orphan_inset;

            for (int s = 0; s < usedStacks; s++)
            {
                var stack = stacks[s];
                bool shown = screenShown;
                Vector2 corner;

                if (shown && stack.Field is Drawable field && isShown(field, screen!))
                {
                    var topRight = field.ScreenSpaceDrawQuad.TopRight;

                    // Scrolled out of its screen's view, the field's flags go with it.
                    if (stack.Viewport != null && !contains(stack.Viewport.ScreenSpaceDrawQuad.AABBFloat, topRight))
                        shown = false;

                    corner = ToLocalSpace(topRight) + new Vector2(-field_inset, field_inset);
                }
                else
                {
                    corner = new Vector2(orphanRight, area.Top + field_inset);
                    orphanRight -= fanWidth(stack.IconCount, icon_size) + orphan_gap;
                }

                for (int i = 0; i < stack.IconCount; i++)
                {
                    var icon = icons[stack.FirstIcon + i];

                    icon.Alpha = shown ? 1 : 0;
                    icon.Position = corner - new Vector2((stack.IconCount - 1 - i) * icon_size * fan_step, 0);
                }
            }
        }

        /// <summary>
        /// Puts a tab's fan just above its text, at the text's top right, leaning to the right.
        /// </summary>
        private void layOutTab(EditorScreenMode mode, ReviewFlagIcon[] tabIcons, int count)
        {
            var label = count > 0 ? surface.TabLabelFor(mode) : null;

            if (label == null || !isShown(label, null))
            {
                for (int i = 0; i < count; i++)
                    tabIcons[i].Alpha = 0;

                return;
            }

            var textTopRight = ToLocalSpace(label.ScreenSpaceDrawQuad.TopRight);
            float firstRight = textTopRight.X - tab_overlap + tab_icon_size;
            float top = textTopRight.Y + tab_foot - tab_icon_size;

            for (int i = 0; i < count; i++)
            {
                tabIcons[i].Alpha = 1;
                tabIcons[i].Position = new Vector2(firstRight + i * tab_icon_size * fan_step, top);
            }
        }

        private static float fanWidth(int count, float size) => size + Math.Max(0, count - 1) * size * fan_step;

        private static bool contains(RectangleF rect, Vector2 point)
            => point.X >= rect.Left - 1 && point.X <= rect.Right + 1 && point.Y >= rect.Top - 1 && point.Y <= rect.Bottom + 1;

        /// <summary>
        /// Whether <paramref name="drawable"/> and everything above it, up to <paramref name="upTo"/> (or the top), is present.
        /// </summary>
        private static bool isShown(Drawable drawable, Drawable? upTo)
        {
            for (Drawable? d = drawable; d != null && d != upTo; d = d.Parent)
            {
                if (!d.IsPresent)
                    return false;
            }

            return true;
        }

        #endregion

        #region Popover

        private void iconClicked(ReviewFlagMarker icon)
        {
            openedOn = null;
            followed = icon as ReviewFlagIcon;
            PopoverAnchor.Open(ReviewFlagTarget.ForFlag(icon.Key), icon);
        }

        /// <summary>
        /// Opens a new flag on the field under the cursor, hanging from the field's foot. Nothing opens for a press that
        /// landed on no field.
        /// </summary>
        private void pickField()
        {
            var screen = surface.CurrentScreen;
            string? screenName = ReviewSettingFields.ScreenOf(surface.Mode.Value);

            if (session == null || screen == null || screenName == null || inputManager == null)
                return;

            Drawable? field = null;

            // Everything under the cursor, frontmost first, as it would have taken the press.
            foreach (var drawable in inputManager.PositionalInputQueue)
            {
                if ((field = ReviewSettingFields.FieldOf(drawable, screen)) != null)
                    break;
            }

            if (field == null || !ReviewSettingFields.TryDescribe(field, screenName, out string key, out string label))
                return;

            followed = null;
            openedOn = field;
            PopoverAnchor.Open(ReviewFlagTarget.ForNew(ReviewAnchors.CaptureSetting(screenName, key, label)), footOf(field));
        }

        /// <summary>
        /// Keeps an open popover on what it was opened on as the screen scrolls or resizes, within the screens' area.
        /// </summary>
        private void followPopover()
        {
            if (!PopoverAnchor.IsOpen || PopoverAnchor.Target is not ReviewFlagTarget target)
                return;

            if (target.IsNew)
            {
                if (openedOn?.Parent != null)
                    PopoverAnchor.Position = footOf(openedOn);

                return;
            }

            if (followed == null || followed.Key != target.Key || followed.Alpha <= 0)
                followed = shownIcon(target.Key);

            if (followed != null)
                PopoverAnchor.Position = withinScreens(ToLocalSpace(followed.ScreenSpaceDrawQuad.Centre));
        }

        private ReviewFlagIcon? shownIcon(long key)
        {
            for (int i = 0; i < usedIcons; i++)
            {
                if (icons[i].Key == key && icons[i].Alpha > 0)
                    return icons[i];
            }

            return null;
        }

        private Vector2 footOf(Drawable field)
        {
            var quad = field.ScreenSpaceDrawQuad;
            return withinScreens(ToLocalSpace((quad.BottomLeft + quad.BottomRight) / 2));
        }

        private Vector2 withinScreens(Vector2 position)
        {
            var area = ToLocalSpace(surface.ScreenArea.ScreenSpaceDrawQuad).AABBFloat;
            return new Vector2(Math.Clamp(position.X, area.Left, area.Right), Math.Clamp(position.Y, area.Top, area.Bottom));
        }

        #endregion

        #region Input

        // Not placing, only the icons take input (they are children, so they are asked regardless), and every other press
        // falls through to the screen as always.
        public override bool ReceivePositionalInputAt(Vector2 screenSpacePos)
            => placing && ReviewSettingFields.ScreenOf(surface.Mode.Value) != null && surface.ScreenArea.ReceivePositionalInputAt(screenSpacePos);

        // Claimed whatever it landed on: nothing on the screen gets the press, the click, a double click or a drag.
        protected override bool OnMouseDown(MouseDownEvent e) => true;

        protected override bool OnClick(ClickEvent e)
        {
            // Placing may have stopped since the press: flag nothing then.
            if (placing)
                pickField();

            return true;
        }

        protected override bool OnDoubleClick(DoubleClickEvent e) => true;

        protected override bool OnDragStart(DragStartEvent e) => true;

        #endregion

        /// <summary>
        /// The flags on one field: their pooled icons, and the field they are drawn on once it is found.
        /// </summary>
        private sealed class FieldStack
        {
            public string Key = string.Empty;
            public Drawable? Field;
            public Drawable? Viewport;
            public int FirstIcon;
            public int IconCount;
            public readonly List<APIMapReviewFlag> Flags = new List<APIMapReviewFlag>();
        }
    }
}

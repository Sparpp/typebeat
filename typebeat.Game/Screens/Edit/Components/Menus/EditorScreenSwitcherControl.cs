// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.UserInterface;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Overlays;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Edit.Components.Menus
{
    public partial class EditorScreenSwitcherControl : OsuTabControl<EditorScreenMode>
    {
        public EditorScreenSwitcherControl()
        {
            AutoSizeAxes = Axes.X;
            RelativeSizeAxes = Axes.Y;

            TabContainer.RelativeSizeAxes &= ~Axes.X;
            TabContainer.AutoSizeAxes = Axes.X;
            TabContainer.Spacing = Vector2.Zero;

            // The editor hides the tabs (alpha 0) while a review locks it on a ruleset with no review layer. Staying present
            // keeps their room in the top bar, so the review button beside them does not jump; the overrides below keep
            // hidden tabs inert.
            AlwaysPresent = true;
        }

        public override bool PropagatePositionalInputSubTree => Alpha > 0 && base.PropagatePositionalInputSubTree;

        public override bool PropagateNonPositionalInputSubTree => Alpha > 0 && base.PropagateNonPositionalInputSubTree;

        [BackgroundDependencyLoader]
        private void load(OverlayColourProvider colourProvider)
        {
            AccentColour = colourProvider.Light3;

            AddInternal(new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = colourProvider.Background2,
            });
        }

        protected override Dropdown<EditorScreenMode> CreateDropdown() => null!;

        /// <summary>
        /// The text of the tab for <paramref name="mode"/>, or null when there is no such tab.
        /// </summary>
        public Drawable? TabLabelFor(EditorScreenMode mode) => TabMap.TryGetValue(mode, out var tab) ? ((TabItem)tab).Label : null;

        protected override TabItem<EditorScreenMode> CreateTabItem(EditorScreenMode value) => new TabItem(value);

        private partial class TabItem : OsuTabItem
        {
            private readonly Box background;
            private Color4 backgroundIdleColour;
            private Color4 backgroundHoverColour;

            public TabItem(EditorScreenMode value)
                : base(value)
            {
                Text.Margin = new MarginPadding(10);
                Text.Anchor = Anchor.CentreLeft;
                Text.Origin = Anchor.CentreLeft;

                Text.Font = OsuFont.TorusAlternate;

                Add(background = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Depth = float.MaxValue,
                });

                Bar.Expire();
            }

            public Drawable Label => Text;

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                backgroundIdleColour = colourProvider.Background2;
                backgroundHoverColour = colourProvider.Background1;
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();
                background.Colour = backgroundIdleColour;
            }

            protected override void FadeHovered()
            {
                base.FadeHovered();
                background.FadeColour(backgroundHoverColour, TRANSITION_LENGTH, Easing.OutQuint);
            }

            protected override void FadeUnhovered()
            {
                base.FadeUnhovered();
                background.FadeColour(backgroundIdleColour, TRANSITION_LENGTH, Easing.OutQuint);
            }
        }
    }
}

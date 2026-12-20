// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input.Events;
using osu.Framework.Layout;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Overlays;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    public partial class BeatmapMetadataWedge
    {
        private partial class TagsLine : FillFlowContainer
        {
            private readonly LayoutValue drawSizeLayout = new LayoutValue(Invalidation.DrawSize);

            private (LocalisableString text, Action action)[] tags = [];

            private TagsOverflowButton? overflowButton;
            private readonly Bindable<int> tagsShownCount = new Bindable<int>();

            public (LocalisableString text, Action action)[] Tags
            {
                get => tags;
                set
                {
                    tags = value;
                    updateTags();
                }
            }

            [Resolved]
            private OverlayColourProvider colourProvider { get; set; } = null!;

            public TagsLine()
            {
                RelativeSizeAxes = Axes.X;
                AutoSizeAxes = Axes.Y;
                Direction = FillDirection.Horizontal;
                Spacing = new Vector2(4, 0);

                AddLayout(drawSizeLayout);
            }

            protected override void UpdateAfterChildren()
            {
                base.UpdateAfterChildren();

                if (!drawSizeLayout.IsValid)
                {
                    updateLayout();
                    drawSizeLayout.Validate();
                }
            }

            private void updateLayout()
            {
                if (tags.Length == 0)
                    return;

                Debug.Assert(overflowButton != null);

                float limit = DrawWidth - overflowButton.DrawWidth - 5;
                int totalTagsShown = 0;

                foreach (var child in Children)
                {
                    if (child is TagsOverflowButton) continue;

                    if (child.X + child.DrawWidth < limit)
                    {
                        child.AlwaysPresent = true;
                        child.Show();
                        totalTagsShown += 1;
                    }
                    else
                    {
                        child.AlwaysPresent = false;
                        child.Hide();
                    }
                }

                tagsShownCount.Value = totalTagsShown;

                if (totalTagsShown < tags.Length)
                    overflowButton.Show();
                else
                    overflowButton.Hide();
            }

            private void updateTags()
            {
                ChildrenEnumerable = tags.Select(t => new OsuHoverContainer
                {
                    AutoSizeAxes = Axes.Both,
                    Action = t.action,
                    IdleColour = colourProvider.Light2,
                    AlwaysPresent = true,
                    Alpha = 0f,
                    Child = new OsuSpriteText
                    {
                        Text = t.text,
                        Font = OsuFont.Style.Caption1,
                    },
                });

                Add(overflowButton = new TagsOverflowButton(tags)
                {
                    Alpha = 0f,
                    TagsShownCount = { BindTarget = tagsShownCount },
                });

                drawSizeLayout.Invalidate();
            }

            private partial class TagsOverflowButton : CompositeDrawable, IHasPopover, IHasLineBaseHeight
            {
                private readonly (LocalisableString text, Action action)[] tags;

                private Box box = null!;
                private OsuSpriteText text = null!;

                [Resolved]
                private OverlayColourProvider colourProvider { get; set; } = null!;

                public float LineBaseHeight => text.LineBaseHeight;

                public readonly Bindable<int> TagsShownCount = new Bindable<int>();

                public TagsOverflowButton((LocalisableString text, Action action)[] tags)
                {
                    this.tags = tags;
                }

                [BackgroundDependencyLoader]
                private void load()
                {
                    Size = new Vector2(OsuFont.Style.Caption1.Size);
                    CornerRadius = 1.5f;
                    Masking = true;

                    InternalChildren = new Drawable[]
                    {
                        box = new Box
                        {
                            Colour = colourProvider.Light1,
                            RelativeSizeAxes = Axes.Both,
                        },
                        text = new OsuSpriteText
                        {
                            Y = -2,
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                            Text = "...",
                            Colour = colourProvider.Background4,
                            Font = OsuFont.Style.Caption1.With(weight: FontWeight.Bold),
                        },
                        new HoverClickSounds(),
                    };
                }

                protected override bool OnHover(HoverEvent e)
                {
                    box.FadeColour(colourProvider.Content2, 300, Easing.OutQuint);
                    return base.OnHover(e);
                }

                protected override void OnHoverLost(HoverLostEvent e)
                {
                    box.FadeColour(colourProvider.Light1, 300, Easing.OutQuint);
                    base.OnHoverLost(e);
                }

                protected override bool OnClick(ClickEvent e)
                {
                    box.FlashColour(colourProvider.Content1, 300, Easing.OutQuint);
                    this.ShowPopover();
                    return true;
                }

                public Popover GetPopover() => new TagsOverflowPopover(tags)
                {
                    TagsShownCount = { BindTarget = TagsShownCount },
                };
            }

            public partial class TagsOverflowPopover : OsuPopover
            {
                public readonly Bindable<int> TagsShownCount = new Bindable<int>();

                private readonly (LocalisableString text, Action action)[] tags;

                private LinkFlowContainer textFlow = null!;

                public TagsOverflowPopover((LocalisableString text, Action action)[] tags)
                {
                    this.tags = tags;
                }

                [BackgroundDependencyLoader]
                private void load()
                {
                    Child = textFlow = new LinkFlowContainer(t => t.Font = OsuFont.Style.Caption1)
                    {
                        Width = 200,
                        AutoSizeAxes = Axes.Y,
                    };

                    updateTags();
                }

                private void updateTags()
                {
                    textFlow.Clear();

                    for (int i = TagsShownCount.Value; i < tags.Length; i++)
                    {
                        textFlow.AddLink(tags[i].text, tags[i].action);
                        textFlow.AddText(" ");
                    }
                }

                protected override void LoadComplete()
                {
                    base.LoadComplete();

                    TagsShownCount.BindValueChanged(_ => updateTags());
                }
            }
        }
    }
}

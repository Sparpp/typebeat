// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Overlays;
using typebeat.Game.Resources.Localisation.Web;
using osuTK;

namespace typebeat.Game.Graphics.UserInterfaceV2
{
    public partial class FormDropdown<T> : OsuDropdown<T>, IFormControl
    {
        /// <summary>
        /// Caption describing this control, displayed on top of the controls.
        /// </summary>
        public LocalisableString Caption { get; init; }

        /// <summary>
        /// Hint text containing an extended description of this control, displayed in a tooltip when hovering the caption.
        /// </summary>
        public LocalisableString HintText
        {
            get => header.HintText;
            set => header.HintText = value;
        }

        /// <summary>
        /// The maximum height of the dropdown's menu.
        /// By default, this is set to 200px high. Set to <see cref="float.PositiveInfinity"/> to remove such limit.
        /// </summary>
        public float MaxHeight { get; set; } = 200;

        private FormDropdownHeader header = null!;

        private const float header_menu_spacing = 5;

        [BackgroundDependencyLoader]
        private void load()
        {
            RelativeSizeAxes = Axes.X;

            header.Caption = Caption;
            header.HintText = HintText;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();
            Current.BindValueChanged(_ => ValueChanged?.Invoke());
        }

        public virtual IEnumerable<LocalisableString> FilterTerms
        {
            get
            {
                yield return Caption;
                yield return HintText;

                foreach (var item in MenuItems)
                    yield return item.Text.Value;
            }
        }

        public event Action? ValueChanged;

        public bool IsDefault => Current.IsDefault;

        public void SetDefault() => Current.SetDefault();

        public bool IsDisabled => Current.Disabled;

        public float MainDrawHeight => header.DrawHeight;

        protected override DropdownHeader CreateHeader() => header = new FormDropdownHeader
        {
            Dropdown = this,
        };

        protected override DropdownMenu CreateMenu() => new FormDropdownMenu
        {
            MaxHeight = MaxHeight,
        };

        /// <summary>
        /// Text the header shows in place of the selected item's, or null (the default) to show the selected item as
        /// every single-choice dropdown does. <see cref="FormMultiDropdown{T}"/> uses it to show its whole selection.
        /// </summary>
        protected virtual LocalisableString? HeaderLabelOverride => null;

        /// <summary>
        /// Whether the header keeps the line of the selected item's text while there is no text to show. Without that line
        /// (the default) the search box of the open menu has no room under the caption.
        /// </summary>
        protected virtual bool KeepsEmptyHeaderLine => false;

        /// <summary>Re-reads <see cref="HeaderLabelOverride"/> into the header after it changed.</summary>
        protected void RefreshHeaderLabel() => header.RefreshLabel();

        /// <summary>
        /// Handles Enter in the open menu's search box in place, or returns false (the default) for the framework's own
        /// commit: set <c>Current</c> to the preselected item and close the menu. When this returns true that commit is
        /// skipped entirely and the search box keeps focus, which is what keeps the menu open (the framework holds the
        /// menu open exactly while that box is focused). <see cref="FormMultiDropdown{T}"/> toggles the preselected item.
        /// </summary>
        protected virtual bool CommitPreselectionInPlace() => false;

        private partial class FormDropdownHeader : DropdownHeader
        {
            public FormDropdown<T> Dropdown { get; set; } = null!;

            // Dropdown is read at commit time, not here: CreateSearchBar runs in the base constructor, before the
            // object initializer that sets it.
            protected override DropdownSearchBar CreateSearchBar() => SearchBar = new FormDropdownSearchBar(() => Dropdown.CommitPreselectionInPlace());

            private LocalisableString captionText;
            private LocalisableString hintText;
            private LocalisableString labelText;

            public LocalisableString Caption
            {
                get => captionText;
                set
                {
                    captionText = value;

                    if (caption.IsNotNull())
                    {
                        caption.Caption = value;
                        updateState();
                    }
                }
            }

            public LocalisableString HintText
            {
                get => hintText;
                set
                {
                    hintText = value;

                    if (caption.IsNotNull())
                        caption.TooltipText = value;
                }
            }

            protected override LocalisableString Label
            {
                get => labelText;
                set
                {
                    labelText = value;
                    RefreshLabel();
                }
            }

            public void RefreshLabel()
            {
                if (label.IsNull())
                    return;

                label.Text = Dropdown.HeaderLabelOverride ?? labelText;

                // Text with nothing in it (or only spaces) has no height of its own.
                if (Dropdown.KeepsEmptyHeaderLine)
                    label.Margin = new MarginPadding { Bottom = LocalisableString.IsNullOrEmpty(label.Text) ? label.Font.Size : 0 };
            }

            protected new FormDropdownSearchBar SearchBar { get; set; } = null!;

            private FormFieldCaption caption = null!;
            private OsuSpriteText label = null!;
            private SpriteIcon chevron = null!;
            private FormControlBackground background = null!;

            [Resolved]
            private OverlayColourProvider colourProvider { get; set; } = null!;

            [BackgroundDependencyLoader]
            private void load()
            {
                // We use our own background for more control.
                Background.Alpha = 0;

                Foreground.Children = new Drawable[]
                {
                    background = new FormControlBackground(),
                    new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Padding = new MarginPadding(9),
                        Children = new Drawable[]
                        {
                            new FillFlowContainer
                            {
                                RelativeSizeAxes = Axes.X,
                                AutoSizeAxes = Axes.Y,
                                Direction = FillDirection.Vertical,
                                Spacing = new Vector2(0, 4),
                                Children = new Drawable[]
                                {
                                    caption = new FormFieldCaption
                                    {
                                        Caption = Caption,
                                        TooltipText = HintText,
                                    },
                                    label = new TruncatingSpriteText
                                    {
                                        RelativeSizeAxes = Axes.X,
                                        Padding = new MarginPadding { Right = 25 },
                                        AlwaysPresent = true,
                                    },
                                }
                            },
                            chevron = new SpriteIcon
                            {
                                Icon = FontAwesome.Solid.ChevronDown,
                                Anchor = Anchor.BottomRight,
                                Origin = Anchor.BottomRight,
                                Size = new Vector2(16),
                                Margin = new MarginPadding { Right = 5 },
                            },
                        }
                    },
                };
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                Dropdown.Current.BindDisabledChanged(_ => updateState());
                SearchBar.SearchTerm.BindValueChanged(_ => updateState(), true);
                Dropdown.Menu.StateChanged += _ =>
                {
                    updateState();
                    updateChevron();
                };
                SearchBar.TextBox.OnCommit += (_, _) =>
                {
                    Background.FlashColour(ColourInfo.GradientVertical(colourProvider.Background5, colourProvider.Dark2), 800, Easing.OutQuint);
                };
            }

            protected override bool OnHover(HoverEvent e)
            {
                updateState();
                return true;
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                base.OnHoverLost(e);
                updateState();
            }

            private void updateState()
            {
                caption.Colour = Dropdown.Current.Disabled ? colourProvider.Background1 : colourProvider.Content2;
                caption.Alpha = Caption == default ? 0 : 1;

                label.Colour = Dropdown.Current.Disabled ? colourProvider.Background1 : colourProvider.Content1;
                chevron.Colour = Dropdown.Current.Disabled ? colourProvider.Background1 : colourProvider.Content1;
                DisabledColour = Colour4.White;

                bool dropdownOpen = Dropdown.Menu.State == MenuState.Open;

                if (dropdownOpen)
                    label.Alpha = AlwaysShowSearchBar || !string.IsNullOrEmpty(SearchBar.SearchTerm.Value) ? 0 : 1;
                else
                    label.Alpha = 1;

                if (Dropdown.Current.Disabled)
                    background.VisualStyle = VisualStyle.Disabled;
                else if (dropdownOpen)
                    background.VisualStyle = VisualStyle.Focused;
                else if (IsHovered)
                    background.VisualStyle = VisualStyle.Hovered;
                else
                    background.VisualStyle = VisualStyle.Normal;
            }

            private void updateChevron()
            {
                bool open = Dropdown.Menu.State == MenuState.Open;
                chevron.ScaleTo(open ? new Vector2(1f, -1f) : Vector2.One, 300, Easing.OutQuint);
                chevron.MoveToY(open ? -chevron.DrawHeight : 0, 300, Easing.OutQuint);
            }
        }

        private partial class FormDropdownSearchBar : DropdownSearchBar
        {
            public FormTextBox.InnerTextBox TextBox { get; private set; } = null!;

            private readonly Func<bool> commitInPlace;

            public FormDropdownSearchBar(Func<bool> commitInPlace)
            {
                this.commitInPlace = commitInPlace;
            }

            protected override void PopIn() => this.FadeIn();
            protected override void PopOut() => this.FadeOut();

            protected override TextBox CreateTextBox() => TextBox = new SearchTextBox(commitInPlace)
            {
                PlaceholderText = HomeStrings.SearchPlaceholder,
            };

            /// <summary>
            /// Enter in the search box is the framework's ONLY keyboard commit path (the box holds focus whenever the menu
            /// is open, so it sees the key before anything else), and a text box commit releases focus and raises the
            /// search bar's own commit handler, which sets <c>Current</c> and closes the menu. Asking the dropdown first
            /// lets it handle the key in place and skip all of that.
            /// </summary>
            private partial class SearchTextBox : FormTextBox.InnerTextBox
            {
                private readonly Func<bool> commitInPlace;

                public SearchTextBox(Func<bool> commitInPlace)
                {
                    this.commitInPlace = commitInPlace;
                }

                protected override void Commit()
                {
                    if (commitInPlace())
                        return;

                    base.Commit();
                }
            }

            [BackgroundDependencyLoader]
            private void load()
            {
                TextBox.Anchor = Anchor.BottomLeft;
                TextBox.Origin = Anchor.BottomLeft;
                TextBox.RelativeSizeAxes = Axes.X;
                Padding = new MarginPadding { Left = 9, Bottom = 9, Right = 34 };
            }
        }

        protected partial class FormDropdownMenu : OsuDropdownMenu
        {
            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                ItemsContainer.Padding = new MarginPadding { Horizontal = 9, Vertical = 9 - FormControlBackground.BORDER_THICKNESS };

                MaskingContainer.BorderThickness = FormControlBackground.BORDER_THICKNESS;
                MaskingContainer.CornerExponent = FormControlBackground.CORNER_EXPONENT;
                MaskingContainer.BorderColour = colourProvider.Highlight1;

                ContentContainer.Masking = true;
                ContentContainer.RelativeSizeAxes = Axes.X;
                ContentContainer.Margin = new MarginPadding { Top = FormControlBackground.BORDER_THICKNESS };
            }

            protected override void AnimateOpen()
            {
                base.AnimateOpen();

                this.TransformTo(nameof(Margin), new MarginPadding
                {
                    Top = header_menu_spacing,
                }, 300, Easing.OutQuint);
            }

            protected override void AnimateClose()
            {
                base.AnimateClose();
                this.TransformTo(nameof(Margin), new MarginPadding(), 300, Easing.OutQuint);
            }

            protected override void Update()
            {
                base.Update();

                ContentContainer.Height = Math.Max(DrawHeight - FormControlBackground.BORDER_THICKNESS * 2.0f, 0.0f);
            }

            protected override void UpdateSize(Vector2 newSize)
            {
                if (newSize.Y > 0)
                    newSize.Y = Math.Min(newSize.Y + FormControlBackground.BORDER_THICKNESS * 2.0f, MaxHeight);

                base.UpdateSize(newSize);
            }
        }
    }

    public partial class FormEnumDropdown<T> : FormDropdown<T>
        where T : struct, Enum
    {
        public FormEnumDropdown()
        {
            Items = Enum.GetValues<T>();
        }
    }
}

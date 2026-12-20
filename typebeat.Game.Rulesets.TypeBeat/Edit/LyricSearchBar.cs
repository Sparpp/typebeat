// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets.TypeBeat.UI;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// The line list's find and replace, laid out as a code editor's: a magnifying glass at rest, which opens into the
    /// bar. This is only the controls; <see cref="LineListPanel"/> does the searching.
    /// </summary>
    public partial class LyricSearchBar : InputBlockingContainer
    {
        public const float ICON_SIZE = 26;

        private const float row_height = 26;
        private const float spacing = 4;
        private const float max_width = 400;

        /// <summary>Room right of the text boxes: the count and the buttons.</summary>
        private const float side_width = 156;

        private const double transition_duration = 200;

        public readonly BindableBool Open = new BindableBool();
        public readonly BindableBool ReplaceShown = new BindableBool();

        public readonly BindableBool MatchCase = new BindableBool();
        public readonly BindableBool WholeWord = new BindableBool();
        public readonly BindableBool UseRegex = new BindableBool();
        public readonly BindableBool InSelection = new BindableBool();
        public readonly BindableBool PreserveCase = new BindableBool();

        public Bindable<string> Query => FindBox.Current;
        public Bindable<string> Replacement => ReplaceBox.Current;

        public Action? Next { get; init; }
        public Action? Previous { get; init; }
        public Action? ReplaceOne { get; init; }
        public Action? ReplaceAll { get; init; }

        /// <summary>Height of the open bar.</summary>
        public float OpenHeight => ReplaceShown.Value ? row_height * 2 + spacing * 3 : row_height + spacing * 2;

        /// <summary>What the bar says about the matches, e.g. "2 of 5".</summary>
        public string ResultText => resultText.Text.ToString();

        internal readonly SearchTextBox FindBox;
        internal readonly SearchTextBox ReplaceBox;

        private float availableWidth;

        /// <summary>How wide the open bar may be.</summary>
        public float AvailableWidth
        {
            set
            {
                if (availableWidth == value)
                    return;

                availableWidth = value;
                content.Width = openWidth;

                if (Open.Value)
                    Width = openWidth;
            }
        }

        private float openWidth => Math.Max(ICON_SIZE, Math.Min(max_width, availableWidth));

        private readonly Box background;
        private readonly Container content;
        private readonly BarButton openButton;
        private readonly BarButton replaceToggle;
        private readonly SearchField findField;
        private readonly SearchField replaceField;
        private readonly OsuSpriteText resultText;
        private readonly BarButton previousButton;
        private readonly BarButton nextButton;
        private readonly BarButton replaceOneButton;
        private readonly BarButton replaceAllButton;
        private readonly Drawable replaceButtons;

        public LyricSearchBar()
        {
            Size = new Vector2(ICON_SIZE);
            Masking = true;
            CornerRadius = 5;

            Children = new Drawable[]
            {
                background = new Box { RelativeSizeAxes = Axes.Both },
                content = new Container
                {
                    Anchor = Anchor.TopRight,
                    Origin = Anchor.TopRight,
                    Height = row_height * 2 + spacing * 3,
                    Alpha = 0,
                    Children = new[]
                    {
                        replaceToggle = new BarButton("Toggle replace")
                        {
                            Position = new Vector2(2, spacing),
                            Size = new Vector2(18, row_height),
                            Icon = FontAwesome.Solid.ChevronRight,
                            Action = () =>
                            {
                                ReplaceShown.Toggle();
                                focus(ReplaceShown.Value ? ReplaceBox! : FindBox!);
                            },
                        },
                        findField = new SearchField("Find", new[]
                        {
                            toggle("Match case", "Aa", MatchCase, () => FindBox!),
                            toggle("Match whole word", "ab", WholeWord, () => FindBox!, underlined: true),
                            toggle("Use regular expression", ".*", UseRegex, () => FindBox!),
                        })
                        {
                            Y = spacing,
                        },
                        resultText = new OsuSpriteText
                        {
                            Anchor = Anchor.TopRight,
                            Origin = Anchor.CentreLeft,
                            Position = new Vector2(-side_width + 4, spacing + row_height / 2),
                            Font = OsuFont.Default.With(size: 13),
                            Text = "No results",
                        },
                        new FillFlowContainer
                        {
                            Anchor = Anchor.TopRight,
                            Origin = Anchor.TopRight,
                            Position = new Vector2(-spacing, spacing),
                            AutoSizeAxes = Axes.X,
                            Height = row_height,
                            Direction = FillDirection.Horizontal,
                            Children = new Drawable[]
                            {
                                previousButton = new BarButton("Previous match")
                                {
                                    Icon = FontAwesome.Solid.ArrowUp,
                                    Action = () => thenFocus(Previous, FindBox!),
                                },
                                nextButton = new BarButton("Next match")
                                {
                                    Icon = FontAwesome.Solid.ArrowDown,
                                    Action = () => thenFocus(Next, FindBox!),
                                },
                                new BarButton("Find in selection")
                                {
                                    Icon = FontAwesome.Solid.AlignLeft,
                                    Toggled = InSelection,
                                    Action = () => thenFocus(InSelection.Toggle, FindBox!),
                                },
                                new BarButton("Close")
                                {
                                    Icon = FontAwesome.Solid.Times,
                                    Action = Close,
                                },
                            },
                        },
                        replaceField = new SearchField("Replace", new[]
                        {
                            toggle("Preserve case", "AB", PreserveCase, () => ReplaceBox!),
                        })
                        {
                            Y = spacing * 2 + row_height,
                            Alpha = 0,
                        },
                        replaceButtons = new FillFlowContainer
                        {
                            Anchor = Anchor.TopRight,
                            Origin = Anchor.TopLeft,
                            Position = new Vector2(-side_width, spacing * 2 + row_height),
                            AutoSizeAxes = Axes.X,
                            Height = row_height,
                            Direction = FillDirection.Horizontal,
                            Alpha = 0,
                            Children = new Drawable[]
                            {
                                replaceOneButton = new BarButton(string.Empty)
                                {
                                    Width = 64,
                                    Text = "Replace",
                                    Action = () => thenFocus(ReplaceOne, ReplaceBox!),
                                },
                                replaceAllButton = new BarButton("Replace all")
                                {
                                    Width = 34,
                                    Text = "All",
                                    Action = () => thenFocus(ReplaceAll, ReplaceBox!),
                                },
                            },
                        },
                    },
                },
                openButton = new BarButton("Find")
                {
                    Anchor = Anchor.TopRight,
                    Origin = Anchor.TopRight,
                    Size = new Vector2(ICON_SIZE),
                    Icon = FontAwesome.Solid.Search,
                    Action = () => OpenRequested?.Invoke(),
                },
            };

            FindBox = findField.TextBox;
            ReplaceBox = replaceField.TextBox;

            FindBox.Entered = e => (e.ShiftPressed ? Previous : Next)?.Invoke();
            ReplaceBox.Entered = _ => ReplaceOne?.Invoke();
            FindBox.Tabbed = () => focus(ReplaceShown.Value ? ReplaceBox : FindBox);
            ReplaceBox.Tabbed = () => focus(FindBox);
            FindBox.Dismissed = ReplaceBox.Dismissed = Close;
        }

        /// <summary>The magnifying glass was pressed.</summary>
        public Action? OpenRequested { get; init; }

        private BarButton toggle(LocalisableString tooltip, string text, BindableBool value, Func<SearchTextBox> box, bool underlined = false) => new BarButton(tooltip)
        {
            Size = new Vector2(20),
            Text = text,
            Underlined = underlined,
            Toggled = value,
            Action = () => thenFocus(value.Toggle, box()),
        };

        [BackgroundDependencyLoader]
        private void load(OverlayColourProvider colourProvider)
        {
            background.Colour = colourProvider.Background4;
            EdgeEffect = new EdgeEffectParameters
            {
                Type = EdgeEffectType.Shadow,
                Colour = Color4.Black.Opacity(0.3f),
                Radius = 4,
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            Open.BindValueChanged(_ => updateLayout());
            ReplaceShown.BindValueChanged(e =>
            {
                replaceToggle.Icon = e.NewValue ? FontAwesome.Solid.ChevronDown : FontAwesome.Solid.ChevronRight;

                // Folded away, the second row must not be reached by a click or Tab.
                replaceField.Alpha = replaceButtons.Alpha = e.NewValue ? 1 : 0;
                updateLayout();
            });
        }

        private void updateLayout()
        {
            this.ResizeTo(Open.Value ? new Vector2(openWidth, OpenHeight) : new Vector2(ICON_SIZE), transition_duration, Easing.OutQuint);

            // Present from the first frame on, as only a present text box can take the focus opening gives it.
            content.AlwaysPresent = Open.Value;
            content.FadeTo(Open.Value ? 1 : 0, transition_duration, Easing.OutQuint);
            openButton.FadeTo(Open.Value ? 0 : 1, transition_duration, Easing.OutQuint);
        }

        /// <summary>Opens the bar and puts the caret in it, on <paramref name="query"/> when there is one and on the last search otherwise.</summary>
        public void Show(string? query)
        {
            Open.Value = true;

            if (!string.IsNullOrEmpty(query))
                Query.Value = query;

            focus(FindBox, selectAll: true);
        }

        public void Close()
        {
            if (FindBox.HasFocus || ReplaceBox.HasFocus)
                GetContainingFocusManager()?.ChangeFocus(null);

            Open.Value = false;
        }

        /// <summary>Shows which match is the current one (counted from 1) and how many there are.</summary>
        public void SetResult(int current, int total, bool invalid, bool canReplace)
        {
            resultText.Text = total == 0 ? "No results" : $"{current} of {total}";
            resultText.Colour = total == 0 && Query.Value.Length > 0 ? TypeBeatStyle.ErrorChar.Lighten(0.5f) : Color4.White;
            findField.Invalid = invalid;

            previousButton.Enabled.Value = nextButton.Enabled.Value = total > 0;
            replaceOneButton.Enabled.Value = replaceAllButton.Enabled.Value = total > 0 && canReplace;
        }

        // A press anywhere but on a text box takes the focus out of it. Each button gives it back, so Enter and Escape go
        // on working as they did before the press.
        private void thenFocus(Action? action, SearchTextBox box)
        {
            action?.Invoke();
            focus(box);
        }

        private void focus(SearchTextBox box, bool selectAll = false) => Schedule(() =>
        {
            GetContainingFocusManager()?.ChangeFocus(box);

            if (selectAll)
                box.SelectAll();
        });

        /// <summary>A text box with its toggles inside its right end.</summary>
        private partial class SearchField : Container
        {
            public readonly SearchTextBox TextBox;

            private readonly Container frame;
            private readonly Box background;
            private Color4 borderColour;
            private Color4 focusedColour;
            private bool invalid;

            public bool Invalid
            {
                set
                {
                    invalid = value;
                    updateBorder();
                }
            }

            public SearchField(string placeholder, BarButton[] toggles)
            {
                RelativeSizeAxes = Axes.X;
                Height = row_height;
                // Left of it is the replace toggle.
                Padding = new MarginPadding { Left = 22, Right = side_width };

                InternalChild = frame = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = 4,
                    BorderThickness = 1.5f,
                    Children = new Drawable[]
                    {
                        background = new Box { RelativeSizeAxes = Axes.Both },
                        new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            Padding = new MarginPadding { Right = toggles.Length * 20 + 3 },
                            Child = TextBox = new SearchTextBox
                            {
                                RelativeSizeAxes = Axes.Both,
                                Height = 1,
                                FontSize = 14,
                                PlaceholderText = placeholder,
                            },
                        },
                        new FillFlowContainer
                        {
                            Anchor = Anchor.CentreRight,
                            Origin = Anchor.CentreRight,
                            AutoSizeAxes = Axes.Both,
                            Margin = new MarginPadding { Right = 3 },
                            Direction = FillDirection.Horizontal,
                            Children = toggles,
                        },
                    },
                };

                TextBox.FocusChanged = updateBorder;
            }

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                background.Colour = colourProvider.Background6;
                borderColour = colourProvider.Background3;
                focusedColour = colourProvider.Highlight1;
                updateBorder();
            }

            private void updateBorder() => frame.BorderColour = invalid ? TypeBeatStyle.ErrorChar : TextBox.HasFocus ? focusedColour : borderColour;
        }

        internal partial class SearchTextBox : OsuTextBox, IKeyBindingHandler<GlobalAction>
        {
            public Action<KeyDownEvent>? Entered;
            public Action? Tabbed;
            public Action? Dismissed;
            public Action? FocusChanged;

            protected override float LeftRightPadding => 6;

            public SearchTextBox()
            {
                // The field around the box and its toggles draws the background and the border.
                DrawBorder = false;
                CornerRadius = 0;
            }

            [BackgroundDependencyLoader]
            private void load()
            {
                BackgroundUnfocused = BackgroundFocused = Color4.Transparent;
            }

            protected override void OnFocus(FocusEvent e)
            {
                base.OnFocus(e);
                FocusChanged?.Invoke();
            }

            protected override void OnFocusLost(FocusLostEvent e)
            {
                base.OnFocusLost(e);
                FocusChanged?.Invoke();
            }

            protected override bool OnKeyDown(KeyDownEvent e)
            {
                if (HasFocus && !ImeCompositionActive)
                {
                    switch (e.Key)
                    {
                        case Key.Enter:
                        case Key.KeypadEnter:
                            Entered?.Invoke(e);
                            return true;

                        case Key.Tab:
                            if (!e.Repeat)
                                Tabbed?.Invoke();
                            return true;

                        case Key.Escape:
                            // Left to OnPressed: Back is bound to it, and may be bound to something else.
                            return false;
                    }
                }

                return base.OnKeyDown(e);
            }

            public bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
            {
                if (!HasFocus || e.Action != GlobalAction.Back || ImeCompositionActive)
                    return false;

                if (!e.Repeat)
                    Dismissed?.Invoke();

                return true;
            }

            public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
            {
            }
        }

        /// <summary>A small flat button with an icon or a few letters, which can show the state of a toggle.</summary>
        internal partial class BarButton : OsuClickableContainer
        {
            private readonly Box background;
            private readonly Container face;
            private readonly SpriteIcon icon;
            private readonly OsuSpriteText label;
            private readonly Box underline;

            public IconUsage Icon
            {
                set => icon.Icon = value;
            }

            public string Text
            {
                get => label.Text.ToString();
                init => label.Text = value;
            }

            public bool Underlined
            {
                init => underline.Alpha = value ? 1 : 0;
            }

            public BindableBool? Toggled { get; init; }

            private Color4 accent;

            public BarButton(LocalisableString tooltip)
            {
                TooltipText = tooltip;
                Size = new Vector2(22, row_height);

                Children = new Drawable[]
                {
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = 3,
                        Child = background = new Box { RelativeSizeAxes = Axes.Both, Alpha = 0 },
                    },
                    face = new Container
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        AutoSizeAxes = Axes.Both,
                        Children = new Drawable[]
                        {
                            icon = new SpriteIcon { Size = new Vector2(11) },
                            label = new OsuSpriteText { Font = OsuFont.Default.With(size: 13, weight: FontWeight.SemiBold) },
                            underline = new Box
                            {
                                Anchor = Anchor.BottomLeft,
                                Origin = Anchor.BottomLeft,
                                RelativeSizeAxes = Axes.X,
                                Height = 1,
                                Alpha = 0,
                            },
                        },
                    },
                };
            }

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                accent = colourProvider.Highlight1;

                // An empty icon would still take its size next to a label.
                if (Text.Length > 0)
                    icon.Alpha = 0;
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                Toggled?.BindValueChanged(_ => updateState());
                Enabled.BindValueChanged(_ => updateState(), true);
            }

            protected override bool OnHover(HoverEvent e)
            {
                updateState();
                return base.OnHover(e);
            }

            protected override void OnHoverLost(HoverLostEvent e)
            {
                base.OnHoverLost(e);
                updateState();
            }

            private void updateState()
            {
                bool toggled = Toggled?.Value == true;

                face.Alpha = Enabled.Value ? 1 : 0.35f;
                background.Colour = toggled ? accent : Color4.White;
                background.Alpha = toggled ? 0.45f : IsHovered && Enabled.Value ? 0.12f : 0;
            }
        }
    }
}

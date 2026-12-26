// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Mods;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Screens.Footer;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Utils;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Screens.Select
{
    public partial class FooterButtonMods : ScreenFooterButton
    {
        public Action? RequestDeselectAllMods { get; init; }

        public const float BAR_HEIGHT = 30f;

        /// <summary>
        /// The selected-mods bar's width: what the button's was when the bar sat above it.
        /// </summary>
        public const float BAR_WIDTH = 116;

        private const float mod_display_portion = 0.65f;

        private readonly BindableWithCurrent<IReadOnlyList<Mod>> mods = new BindableWithCurrent<IReadOnlyList<Mod>>(Array.Empty<Mod>());

        public Bindable<IReadOnlyList<Mod>> Mods
        {
            get => mods.Current;
            set => mods.Current = value;
        }

        private readonly BindableWithCurrent<RulesetInfo?> ruleset = new BindableWithCurrent<RulesetInfo?>();

        public Bindable<RulesetInfo?> Ruleset
        {
            get => ruleset.Current;
            set => ruleset.Current = value;
        }

        private Container modDisplayBar = null!;

        private Container modDisplayContent = null!;

        private UnrankedBadge unrankedBadge = null!;

        private ModDisplay modDisplay = null!;

        private OsuSpriteText multiplierText { get; set; } = null!;

        private Container modContainer = null!;

        private ModCountText overflowModCountDisplay = null!;

        [Resolved]
        private OsuColour colours { get; set; } = null!;

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        [Resolved]
        private OsuGameBase game { get; set; } = null!;

        [Resolved]
        private IBindable<WorkingBeatmap> beatmap { get; set; } = null!;

        private IBindable<Language> currentLanguage = null!;

        public FooterButtonMods(ModSelectOverlay overlay)
            : base(overlay)
        {
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            Text = SongSelectStrings.Mods;
            Icon = FontAwesome.Solid.ExchangeAlt;
            AccentColour = colours.Lime1;

            Vector2 shear = StraightEdges ? Vector2.Zero : OsuGame.SHEAR;

            AddRange(new Drawable[]
            {
                unrankedBadge = new UnrankedBadge(shear),
                // Above the button before the footer turns it (see ScreenFooterButtonRow): upright again, so out from the button's top,
                // level with its top edge.
                modDisplayBar = new InputBlockingContainer
                {
                    Y = -5f,
                    Depth = float.MaxValue,
                    Origin = Anchor.TopLeft,
                    Rotation = -90,
                    Shear = shear,
                    CornerRadius = CORNER_RADIUS,
                    Size = new Vector2(BAR_WIDTH, BAR_HEIGHT),
                    Masking = true,
                    EdgeEffect = new EdgeEffectParameters
                    {
                        Type = EdgeEffectType.Shadow,
                        Radius = 4,
                        // Figma says 50% opacity, but it does not match up visually if taken at face value, and looks bad.
                        Colour = Colour4.Black.Opacity(0.25f),
                        Offset = new Vector2(0, 2),
                    },
                    // The bar is mirrored with the button at the right edge of the screen, what is on it is not.
                    Child = modDisplayContent = new Container
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        RelativeSizeAxes = Axes.Both,
                        Children = new Drawable[]
                        {
                            new Box
                            {
                                Colour = colourProvider.Background4,
                                RelativeSizeAxes = Axes.Both,
                            },
                            new Container
                            {
                                Anchor = Anchor.CentreRight,
                                Origin = Anchor.CentreRight,
                                RelativeSizeAxes = Axes.Both,
                                Width = 1f - mod_display_portion,
                                Masking = true,
                                Child = multiplierText = new OsuSpriteText
                                {
                                    Anchor = Anchor.Centre,
                                    Origin = Anchor.Centre,
                                    Shear = -shear,
                                    UseFullGlyphHeight = false,
                                    Font = OsuFont.Torus.With(size: 14f, weight: FontWeight.Bold)
                                }
                            },
                            modContainer = new Container
                            {
                                CornerRadius = CORNER_RADIUS,
                                RelativeSizeAxes = Axes.Both,
                                Width = mod_display_portion,
                                Masking = true,
                                Children = new Drawable[]
                                {
                                    new Box
                                    {
                                        Colour = colourProvider.Background3,
                                        RelativeSizeAxes = Axes.Both,
                                    },
                                    modDisplay = new ModDisplay(showExtendedInformation: true)
                                    {
                                        Anchor = Anchor.Centre,
                                        Origin = Anchor.Centre,
                                        Shear = -shear,
                                        Scale = new Vector2(0.5f),
                                        Current = { BindTarget = Mods },
                                        ExpansionMode = ExpansionMode.AlwaysContracted,
                                    },
                                    overflowModCountDisplay = new ModCountText
                                    {
                                        Mods = { BindTarget = Mods },
                                        StraightEdges = StraightEdges,
                                    },
                                }
                            },
                        }
                    }
                },
            });
        }

        private ModSettingChangeTracker? modSettingChangeTracker;

        protected override void LoadComplete()
        {
            base.LoadComplete();

            if (Column != null)
                unrankedBadge.Margin = new MarginPadding();

            currentLanguage = game.CurrentLanguage.GetBoundCopy();
            currentLanguage.BindValueChanged(_ => ScheduleAfterChildren(updateDisplay));

            Ruleset.BindValueChanged(_ => updateDisplay());
            beatmap.BindValueChanged(_ => updateDisplay());
            Mods.BindValueChanged(m =>
            {
                modSettingChangeTracker?.Dispose();

                updateDisplay();

                if (m.NewValue != null)
                {
                    modSettingChangeTracker = new ModSettingChangeTracker(m.NewValue);
                    modSettingChangeTracker.SettingChanged += _ => updateDisplay();
                }
            }, true);

            FinishTransforms(true);
        }

        protected override bool OnMouseDown(MouseDownEvent e)
        {
            // should probably be OnClick but right mouse button clicks isn't setup well.
            if (e.Button == MouseButton.Right)
            {
                RequestDeselectAllMods?.Invoke();
                return true;
            }

            return base.OnMouseDown(e);
        }

        private const double duration = 240;
        private const Easing easing = Easing.OutQuint;

        // Under the bar, or beside it where the button is no taller than the bar and the next one has a bar as well.
        private float unrankedBadgeY => Column == null ? -5 : -BAR_WIDTH - 10;

        private void updateDisplay()
        {
            if (Mods.Value.Count == 0)
            {
                modDisplayBar.MoveToY(20, duration, easing);
                modDisplayBar.FadeOut(duration, easing);
                modDisplay.FadeOut(duration, easing);
                overflowModCountDisplay.FadeOut(duration, easing);

                unrankedBadge.MoveToY(20, duration, easing);
                unrankedBadge.FadeOut(duration, easing);
            }
            else
            {
                bool earnsPerformancePoints = Ruleset.Value?.CreateInstance().ModsEarnPerformancePoints(Mods.Value, beatmap.Value.BeatmapInfo)
                                              ?? Mods.Value.All(m => m.IsRankedFor(beatmap.Value.BeatmapInfo));

                // The badge is under the bar, beside the column, so the button no longer widens to make room for it in the row.
                if (!earnsPerformancePoints)
                    unrankedBadge.FadeIn(duration, easing);
                else
                    unrankedBadge.FadeOut(duration, easing);

                modDisplayBar.MoveToY(-5, duration, Easing.OutQuint);
                unrankedBadge.MoveToY(unrankedBadgeY, duration, easing);
                modDisplayBar.FadeIn(duration, easing);
                modDisplay.FadeIn(duration, easing);
            }

            var scoreMultiplierCalculator = Ruleset.Value?.CreateInstance().CreateScoreMultiplierCalculator(new ScoreMultiplierContext(beatmap.Value.BeatmapInfo.Difficulty));
            double multiplier = scoreMultiplierCalculator?.CalculateFor(Mods.Value) ?? 1;
            multiplierText.Text = ModUtils.FormatScoreMultiplier(multiplier);

            if (multiplier > 1)
                multiplierText.FadeColour(colours.Red1, duration, easing);
            else if (multiplier < 1)
                multiplierText.FadeColour(colours.Lime1, duration, easing);
            else
                multiplierText.FadeColour(Color4.White, duration, easing);
        }

        protected override void Update()
        {
            base.Update();

            modDisplayContent.Scale = ReadableScale;
            unrankedBadge.TextScale = ReadableScale;

            if (Mods.Value.Count == 0)
                return;

            if (modDisplay.DrawWidth * modDisplay.Scale.X > modContainer.DrawWidth)
                overflowModCountDisplay.Show();
            else
                overflowModCountDisplay.Hide();
        }

        public partial class ModCountText : VisibilityContainer, IHasCustomTooltip<IReadOnlyList<Mod>>
        {
            public readonly Bindable<IReadOnlyList<Mod>> Mods = new Bindable<IReadOnlyList<Mod>>();

            private LocalisableString? customText;

            /// <summary>
            /// When set, this will be shown instead of a mod count.
            /// </summary>
            public LocalisableString? CustomText
            {
                get => customText;
                set
                {
                    customText = value;
                    if (IsLoaded)
                        updateText();
                }
            }

            private OsuSpriteText text = null!;

            /// <summary>
            /// Whether the button this sits in is drawn with straight edges (see <see cref="ScreenFooterButton.StraightEdges"/>), so the text needs no counter-shear.
            /// </summary>
            public bool StraightEdges { get; init; }

            [Resolved]
            private OverlayColourProvider colourProvider { get; set; } = null!;

            protected override void LoadComplete()
            {
                base.LoadComplete();

                RelativeSizeAxes = Axes.Both;

                InternalChildren = new Drawable[]
                {
                    new Box
                    {
                        Colour = colourProvider.Background3,
                        Alpha = 0.8f,
                        RelativeSizeAxes = Axes.Both,
                    },
                    text = new OsuSpriteText
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Font = OsuFont.Torus.With(size: 14f, weight: FontWeight.Bold),
                        Shear = StraightEdges ? Vector2.Zero : -OsuGame.SHEAR,
                    }
                };

                Mods.BindValueChanged(_ => updateText(), true);
            }

            public ITooltip<IReadOnlyList<Mod>> GetCustomTooltip() => new ModOverflowTooltip(colourProvider);

            public IReadOnlyList<Mod>? TooltipContent => Mods.Value;

            protected override void PopIn() => this.FadeIn(300, Easing.OutExpo);
            protected override void PopOut() => this.FadeOut(300, Easing.OutExpo);

            private void updateText()
            {
                if (CustomText != null)
                    text.Text = CustomText.Value;
                else
                    text.Text = ModSelectOverlayStrings.Mods(Mods.Value.Count).ToUpper();
            }

            public partial class ModOverflowTooltip : VisibilityContainer, ITooltip<IReadOnlyList<Mod>>
            {
                private ModFlowDisplay extendedModDisplay = null!;

                [Cached]
                private OverlayColourProvider colourProvider;

                public ModOverflowTooltip(OverlayColourProvider colourProvider)
                {
                    this.colourProvider = colourProvider;
                }

                [BackgroundDependencyLoader]
                private void load()
                {
                    AutoSizeAxes = Axes.Both;
                    CornerRadius = CORNER_RADIUS;
                    Masking = true;

                    InternalChildren = new Drawable[]
                    {
                        new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = colourProvider.Background5,
                        },
                        extendedModDisplay = new ModFlowDisplay
                        {
                            AutoSizeAxes = Axes.Both,
                            MaximumSize = new Vector2(400, 0),
                            Margin = new MarginPadding { Vertical = 2f, Horizontal = 10f },
                            Scale = new Vector2(0.6f),
                        },
                    };
                }

                public void SetContent(IReadOnlyList<Mod> content)
                {
                    extendedModDisplay.Current.Value = content;
                }

                public void Move(Vector2 pos) => Position = pos;

                protected override void PopIn() => this.FadeIn(240, Easing.OutQuint);
                protected override void PopOut() => this.FadeOut(240, Easing.OutQuint);
            }
        }

        internal partial class UnrankedBadge : InputBlockingContainer, IHasTooltip
        {
            public LocalisableString TooltipText { get; }

            private readonly OsuSpriteText text;

            public Vector2 TextScale
            {
                set => text.Scale = value;
            }

            public UnrankedBadge(Vector2 shear)
            {
                // Under the selected-mods bar, upright like it (see the bar).
                Margin = new MarginPadding { Left = BAR_HEIGHT + 5f };
                Y = -5f;
                Depth = float.MaxValue;
                Origin = Anchor.TopLeft;
                Rotation = -90;
                Shear = shear;
                CornerRadius = CORNER_RADIUS;
                AutoSizeAxes = Axes.X;
                Height = BAR_HEIGHT;
                Masking = true;
                BorderColour = Color4.White;
                BorderThickness = 2f;
                TooltipText = ModSelectOverlayStrings.UnrankedExplanation;

                text = new OsuSpriteText
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Shear = -Shear,
                    Text = ModSelectOverlayStrings.Unranked.ToUpper(),
                    Margin = new MarginPadding { Horizontal = 15 },
                    UseFullGlyphHeight = false,
                    Font = OsuFont.Torus.With(size: 14f, weight: FontWeight.Bold),
                    Colour = Color4.Black,
                };
            }

            [BackgroundDependencyLoader]
            private void load(OsuColour colours)
            {
                InternalChildren = new Drawable[]
                {
                    new Box
                    {
                        Colour = colours.Orange2,
                        RelativeSizeAxes = Axes.Both,
                    },
                    text,
                };
            }
        }
    }
}

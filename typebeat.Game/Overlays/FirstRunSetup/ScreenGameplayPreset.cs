// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Development;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Localisation;
using typebeat.Game.Configuration.Presets;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Screens.Play.Preview;
using osuTK;

namespace typebeat.Game.Overlays.FirstRunSetup
{
    /// <summary>
    /// The gameplay preset step (backlog 586): Minimal and Functional side by side, each a looping preview of gameplay
    /// under that preset (<see cref="GameplayPreview"/>) with its name under it. Clicking one selects it at once, through
    /// <see cref="GameplayPresetManager.Select"/>, exactly as picking it in Settings &gt; Gameplay does.
    ///
    /// <para>The highlight follows the manager's selection while that is one of the two, and shows neither while Custom or
    /// a named preset is selected: a new install, which starts on Minimal, sees Minimal picked, and a returning player
    /// with settings of their own sees nothing picked and keeps them unless they click. Opening the step changes no
    /// setting: the previews play on configs of their own.</para>
    /// </summary>
    [LocalisableDescription(typeof(FirstRunSetupOverlayStrings), nameof(FirstRunSetupOverlayStrings.GameplayPreset))]
    public partial class ScreenGameplayPreset : WizardScreen
    {
        [Resolved]
        private GameplayPresetManager presets { get; set; } = null!;

        private IBindable<GameplayPreset> current = null!;

        private PresetChoice minimal = null!;
        private PresetChoice functional = null!;

        [BackgroundDependencyLoader]
        private void load()
        {
            const float spacing = 20;

            Content.Children = new Drawable[]
            {
                new OsuTextFlowContainer(cp => cp.Font = OsuFont.Default.With(size: CONTENT_FONT_SIZE))
                {
                    Text = FirstRunSetupOverlayStrings.GameplayPresetDescription,
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                },
                new GridContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    ColumnDimensions = new[]
                    {
                        new Dimension(),
                        new Dimension(GridSizeMode.Absolute, spacing),
                        new Dimension(),
                    },
                    RowDimensions = new[] { new Dimension(GridSizeMode.AutoSize) },
                    Content = new[]
                    {
                        new Drawable[]
                        {
                            minimal = createChoice(presets.Minimal),
                            Empty(),
                            functional = createChoice(presets.Functional),
                        },
                    },
                },
            };
        }

        // A built-in's code reads no live setting, so asking for it while the step loads is safe.
        private PresetChoice createChoice(GameplayPreset preset) => new PresetChoice(preset, presets.Export(preset))
        {
            Action = () => presets.Select(preset),
        };

        protected override void LoadComplete()
        {
            base.LoadComplete();

            current = presets.Current.GetBoundCopy();
            current.BindValueChanged(_ => scheduleHighlight(), true);
        }

        // Right away on the update thread; a selection changed off it (a setting can be written from any thread) waits for it.
        private void scheduleHighlight()
        {
            if (ThreadSafety.IsUpdateThread)
                updateHighlight();
            else
                Scheduler.AddOnce(updateHighlight);
        }

        private void updateHighlight()
        {
            var selected = presets.Current.Value;

            minimal.Selected = selected == presets.Minimal;
            functional.Selected = selected == presets.Functional;
        }

        /// <summary>One preset's preview with its name under it, clickable, highlighted while it is the selected preset.</summary>
        public partial class PresetChoice : OsuClickableContainer
        {
            /// <summary>The width of the highlight's border, the one cards in this overlay show when picked out.</summary>
            private const float selected_border = 3;

            public readonly GameplayPreset Preset;

            private readonly string code;

            private bool selected;

            private Container previewFrame = null!;
            private Container highlight = null!;

            [Resolved]
            private OverlayColourProvider colourProvider { get; set; } = null!;

            /// <param name="preset">The preset this choice stands for.</param>
            /// <param name="code">Its share code, which the preview shows.</param>
            public PresetChoice(GameplayPreset preset, string code)
            {
                Preset = preset;
                this.code = code;

                RelativeSizeAxes = Axes.X;
                AutoSizeAxes = Axes.Y;
            }

            /// <summary>Whether this choice is highlighted as the selected preset.</summary>
            public bool Selected
            {
                get => selected;
                set
                {
                    if (selected == value)
                        return;

                    selected = value;

                    if (IsLoaded)
                        updateState();
                }
            }

            [BackgroundDependencyLoader]
            private void load()
            {
                Child = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(10),
                    Children = new Drawable[]
                    {
                        previewFrame = new Container
                        {
                            RelativeSizeAxes = Axes.X,
                            Children = new Drawable[]
                            {
                                new GameplayPreview(code) { RelativeSizeAxes = Axes.Both },
                                // On top of the preview, not around it: the preview masks what it draws, so a border around it is never drawn.
                                highlight = new Container
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Masking = true,
                                    BorderColour = colourProvider.Highlight1,
                                    // A border is only drawn where there is something inside it.
                                    Child = new Box
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Alpha = 0,
                                        AlwaysPresent = true,
                                    },
                                },
                            },
                        },
                        new OsuSpriteText
                        {
                            Anchor = Anchor.TopCentre,
                            Origin = Anchor.TopCentre,
                            Text = Preset.Name,
                            Font = OsuFont.Default.With(size: CONTENT_FONT_SIZE, weight: FontWeight.SemiBold),
                        },
                    },
                };
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();
                updateState();
                FinishTransforms(true);
            }

            protected override void Update()
            {
                base.Update();

                // The preview keeps its own aspect at whatever width the step gives it.
                previewFrame.Height = previewFrame.DrawWidth * GameplayPreview.VIRTUAL_SIZE.Y / GameplayPreview.VIRTUAL_SIZE.X;
            }

            private void updateState() => highlight.TransformTo(nameof(BorderThickness), selected ? selected_border : 0, 200, Easing.OutQuint);
        }
    }
}

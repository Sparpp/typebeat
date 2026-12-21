// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Utils;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The mods button as a wedge (see <see cref="HandWedge"/>), with the selected mods and their score
    /// multiplier beside it. As the mods button, a click opens mod select and a right click takes all the mods off.
    /// </summary>
    public partial class HandWedgeMods : HandWedge
    {
        public Action? RequestDeselectAllMods { get; init; }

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

        [Resolved]
        private OsuColour colours { get; set; } = null!;

        [Resolved]
        private IBindable<WorkingBeatmap> beatmap { get; set; } = null!;

        private FillFlowContainer selectedMods = null!;
        private OsuSpriteText multiplierText = null!;

        private ModSettingChangeTracker? modSettingChangeTracker;

        public HandWedgeMods()
            : base(HandWedgeEntry.Left)
        {
            Hotkey = GlobalAction.ToggleModSelection;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            Text = SongSelectStrings.Mods;
            Icon = FontAwesome.Solid.ExchangeAlt;
            AccentColour = colours.Lime1;

            Extra.Child = selectedMods = new FillFlowContainer
            {
                Anchor = Anchor.TopCentre,
                Origin = Anchor.TopCentre,
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(6, 0),
                Alpha = 0,
                Children = new Drawable[]
                {
                    new ModDisplay(showExtendedInformation: true)
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        Scale = new Vector2(0.5f),
                        Current = { BindTarget = Mods },
                        ExpansionMode = ExpansionMode.AlwaysContracted,
                    },
                    multiplierText = new OsuSpriteText
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        UseFullGlyphHeight = false,
                        Font = OsuFont.Torus.With(size: 14f, weight: FontWeight.Bold),
                    },
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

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
        }

        protected override bool OnMouseDown(MouseDownEvent e)
        {
            if (e.Button == MouseButton.Right)
            {
                RequestDeselectAllMods?.Invoke();
                return true;
            }

            return base.OnMouseDown(e);
        }

        private void updateDisplay()
        {
            const double duration = 240;

            selectedMods.FadeTo(Mods.Value.Count > 0 ? 1 : 0, duration, Easing.OutQuint);

            var calculator = Ruleset.Value?.CreateInstance().CreateScoreMultiplierCalculator(new ScoreMultiplierContext(beatmap.Value.BeatmapInfo.Difficulty));
            double multiplier = calculator?.CalculateFor(Mods.Value) ?? 1;

            multiplierText.Text = ModUtils.FormatScoreMultiplier(multiplier);
            multiplierText.FadeColour(multiplier > 1 ? colours.Red1 : multiplier < 1 ? colours.Lime1 : Color4.White, duration, Easing.OutQuint);
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);
            modSettingChangeTracker?.Dispose();
        }
    }
}

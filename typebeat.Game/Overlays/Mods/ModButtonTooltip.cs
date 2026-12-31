// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Shapes;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.Mods;
using osuTK;

namespace typebeat.Game.Overlays.Mods
{
    public partial class ModButtonTooltip : VisibilityContainer, ITooltip<Mod>
    {
        private readonly OsuSpriteText descriptionText;
        private readonly OsuSpriteText acronymText;

        protected override Container<Drawable> Content { get; }

        public ModButtonTooltip(OverlayColourProvider colourProvider)
        {
            AutoSizeAxes = Axes.Both;
            Masking = true;
            CornerRadius = 5;

            InternalChildren = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = colourProvider.Background6,
                },
                Content = new FillFlowContainer
                {
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Vertical,
                    Padding = new MarginPadding { Left = 10, Right = 10, Top = 5, Bottom = 5 },
                    Children = new Drawable[]
                    {
                        descriptionText = new OsuSpriteText
                        {
                            Colour = colourProvider.Content1,
                            Font = OsuFont.GetFont(weight: FontWeight.Regular),
                        },
                        acronymText = new OsuSpriteText
                        {
                            // The font has no italic of its own. The slant takes the foot of the text to the left, which the margin makes up for.
                            Shear = new Vector2(0.2f, 0),
                            Margin = new MarginPadding { Top = 5, Left = 3 },
                            Colour = colourProvider.Content2,
                            Font = OsuFont.GetFont(weight: FontWeight.Regular),
                        },
                    }
                },
            };
        }

        protected override void PopIn() => this.FadeIn(200, Easing.OutQuint);
        protected override void PopOut() => this.FadeOut(200, Easing.OutQuint);

        private Mod? lastMod;

        public void SetContent(Mod mod)
        {
            if (mod.Equals(lastMod))
                return;

            lastMod = mod;

            UpdateDisplay(mod);
        }

        protected virtual void UpdateDisplay(Mod mod)
        {
            descriptionText.Text = mod.Description;
            acronymText.Text = $"Referred to as {mod.Acronym}";
        }

        public void Move(Vector2 pos) => Position = pos;
    }
}

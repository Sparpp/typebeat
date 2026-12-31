// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Framework.Utils;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.Mods;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.Tutorial
{
    /// <summary>
    /// A mod's icon with its abbreviation in a pill below it, in the colours it has on the leaderboards, to stand in a line of text.
    /// </summary>
    internal partial class TutorialModIcon : CompositeDrawable, IHasLineBaseHeight
    {
        private const float width = 50;

        // As wide and high as the picture of the hexagon.
        private const float height = width * 100 / 135;

        // Level with the middle of the capitals beside it.
        public float LineBaseHeight => height / 2 + 9;

        private readonly Mod mod;

        public TutorialModIcon(Mod mod)
        {
            this.mod = mod;

            Size = new Vector2(width, height);
        }

        [BackgroundDependencyLoader]
        private void load(TextureStore textures, OsuColour colours)
        {
            Color4 light = colours.ForModType(mod.Type);
            Color4 dark = Interpolation.ValueAt<Colour4>(0.1f, Colour4.Black, light, 0, 1);

            InternalChildren = new Drawable[]
            {
                new Sprite
                {
                    RelativeSizeAxes = Axes.Both,
                    Texture = textures.Get(@"Icons/BeatmapDetails/mod-icon"),
                    Colour = light,
                },
                new SpriteIcon
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Y = -4.2f,
                    Size = new Vector2(31, 22),
                    Icon = mod.Icon ?? FontAwesome.Solid.Question,
                    Colour = dark,
                },
                new CircularContainer
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Y = 10.2f,
                    Size = new Vector2(21, 9),
                    Masking = true,
                    Children = new Drawable[]
                    {
                        new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = dark,
                        },
                        new OsuSpriteText
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            Text = mod.Acronym,
                            Font = OsuFont.GetFont(size: 8.5f, weight: FontWeight.Black),
                            UseFullGlyphHeight = false,
                            Shadow = false,
                            Colour = light,
                        },
                    },
                },
            };
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Sprites;
using osu.Framework.IO.Stores;
using osuTK;
using osuTK.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Screens.Menu;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    /// <summary>
    /// A freestyle character as it looks in a play: in the map's colour for them and changing its letter (<see cref="FreestyleGlyphs"/>),
    /// or as <see cref="FrozenStatic"/> with <see cref="TypeBeatRulesetSetting.AnimatedFreestyle"/> off, until it is typed.
    /// As nobody types it here, it then shows a letter at random.
    /// </summary>
    public partial class MenuFreestyleCharacter : FreestyleCharacter
    {
        /// <summary>
        /// The letter it shows, or null while it shows static.
        /// </summary>
        public char? Letter { get; private set; }

        private readonly FontUsage font;
        private readonly int position;
        private readonly IBindable<bool>? animated;

        private char[] pool = null!;

        // What it can be typed as: the small letters that fit in its width without leaving much of it empty.
        private char[] typeable = null!;

        private OsuSpriteText glyph = null!;
        private Sprite patch = null!;
        private char? typedLetter;

        /// <param name="colour">The map's colour for freestyle characters.</param>
        /// <param name="config">The settings of the ruleset.</param>
        /// <param name="font">The font of the line.</param>
        /// <param name="position">Where it is in the line, as neighbours should not show the same letter.</param>
        public MenuFreestyleCharacter(Color4 colour, TypeBeatRulesetConfigManager? config, FontUsage font, int position)
        {
            this.font = font;
            this.position = position;

            animated = config?.GetBindable<bool>(TypeBeatRulesetSetting.AnimatedFreestyle);
            Colour = colour;
        }

        [BackgroundDependencyLoader(true)]
        private void load(FontStore? fonts, IRenderer renderer)
        {
            pool = FreestylePool.ForFont(fonts, font.FontName);

            float width = widthOf(pool[0]);

            typeable = FreestyleGlyphs.CANDIDATES.Where(c => char.IsAsciiLetterLower(c) && widthOf(c) / width is >= 0.8f and <= 1.05f).ToArray();

            if (typeable.Length == 0)
                typeable = pool;

            float patchWidth = width * 0.86f;
            float patchHeight = patchWidth * FrozenStatic.PATCH_HEIGHT / FrozenStatic.PATCH_WIDTH;

            Size = new Vector2(width, font.Size);

            InternalChildren = new Drawable[]
            {
                glyph = new OsuSpriteText
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Shadow = false,
                    Font = font,
                },
                patch = new Sprite
                {
                    Anchor = Anchor.TopCentre,
                    Origin = Anchor.BottomCentre,
                    Y = LyricLineDisplay.Baseline(fonts, font, font.Size) ?? font.Size * 0.75f,
                    Size = new Vector2(patchWidth, patchHeight),
                    Texture = FrozenStatic.PatchFor(renderer, position),
                },
            };

            float widthOf(char c) => (fonts?.Get(font.FontName, c) ?? fonts?.Get(null, c))?.XAdvance * font.Size ?? font.Size / 2;
        }

        protected override void Update()
        {
            base.Update();

            int tick = FreestyleGlyphs.TickFor(Time.Current);

            if (Typed)
                Letter = typedLetter ??= FreestyleGlyphs.Glyph(typeable, tick, position);
            else
            {
                typedLetter = null;
                Letter = animated?.Value == false ? null : FreestyleGlyphs.Glyph(pool, tick, position);
            }

            glyph.Text = Letter is char letter ? GlyphStrings.For(letter) : string.Empty;
            patch.Alpha = Letter == null ? 1 : 0;
        }
    }
}

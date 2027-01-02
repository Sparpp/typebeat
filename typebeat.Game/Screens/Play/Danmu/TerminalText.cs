// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Play.Danmu
{
    /// <summary>
    /// A line of text as a terminal writes it: every letter takes the same width, in the game's own font. Text in a script whose
    /// letters can't be set apart (or whose characters are wider than a cell by nature) keeps its own widths. White: what holds
    /// it gives it its colour.
    /// </summary>
    public partial class TerminalText : CompositeDrawable
    {
        /// <summary>The colour of what is typed.</summary>
        public static readonly Color4 GREEN = new Color4(74, 246, 120, 255);

        /// <summary>The colour of an error.</summary>
        public static readonly Color4 RED = new Color4(255, 92, 87, 255);

        /// <summary>The width of one letter, as a multiple of the font size.</summary>
        private const float cell_width = 0.5f;

        public static float CellWidth(float size) => size * cell_width;

        public static FontUsage Font(float size) => OsuFont.GetFont(Typeface.Inter, size, FontWeight.SemiBold);

        /// <summary>One character on its own, for a text box, which holds each of its characters as a drawable.</summary>
        public static Drawable CreateCharacter(char c, float size) => isLetter(c)
            ? new Cell(c, size)
            : new OsuSpriteText { Text = c.ToString(), Font = Font(size) };

        /// <summary>Whether <paramref name="c"/> is a letter, digit or sign of an alphabet that stands in cells: Latin, Greek or Cyrillic.</summary>
        private static bool isLetter(char c) => c is (>= ' ' and < '\u0300') or (>= '\u0370' and < '\u0530') or (>= '\u1E00' and < '\u2070');

        private readonly LocalisableString text;
        private readonly float size;

        private ILocalisedBindableString localised = null!;

        public TerminalText(LocalisableString text, float size)
        {
            this.text = text;
            this.size = size;

            AutoSizeAxes = Axes.Both;
        }

        [BackgroundDependencyLoader]
        private void load(LocalisationManager localisation)
        {
            localised = localisation.GetLocalisedBindableString(text);
            localised.BindValueChanged(t => InternalChild = t.NewValue.All(isLetter)
                ? new FillFlowContainer
                {
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Horizontal,
                    ChildrenEnumerable = t.NewValue.Select(c => new Cell(c, size)),
                }
                : new OsuSpriteText { Text = t.NewValue, Font = Font(size) }, true);
        }

        /// <summary>One letter in the middle of its cell. One wider than the cell is narrowed to fit, as a font of one width draws it.</summary>
        private partial class Cell : CompositeDrawable
        {
            private readonly OsuSpriteText letter;

            public Cell(char c, float size)
            {
                Width = CellWidth(size);
                AutoSizeAxes = Axes.Y;

                InternalChild = letter = new OsuSpriteText
                {
                    Anchor = Anchor.TopCentre,
                    Origin = Anchor.TopCentre,
                    Text = c.ToString(),
                    Font = Font(size),
                };
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                if (letter.DrawWidth > Width)
                    letter.Scale = new Vector2(Width / letter.DrawWidth, 1);
            }
        }
    }
}

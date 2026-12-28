// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osuTK.Graphics;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// The mark behind a word of a line the player is asked about (see <see cref="EditorReviewSession.Repeats"/>), in the colours of a
    /// search: brighter on the one gone to, and grey and struck out once it was left out.
    /// </summary>
    public partial class ReviewRepeatMark : CompositeDrawable
    {
        private static readonly Color4 left_out_colour = new Color4(150, 150, 155, 255);
        private static readonly Color4 strike_colour = new Color4(170, 170, 175, 255);

        public ReviewRepeatMark(bool leftOut, bool current)
        {
            if (!leftOut)
            {
                InternalChild = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = current ? LineListPanel.CURRENT_MATCH_COLOUR : LineListPanel.MATCH_COLOUR,
                };

                return;
            }

            InternalChildren = new Drawable[]
            {
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Horizontal = -2, Vertical = -1 },
                    Child = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = 2,
                        BorderThickness = 1.5f,
                        BorderColour = left_out_colour,
                        // The outline is only drawn over something.
                        Child = new Box { RelativeSizeAxes = Axes.Both, Alpha = 0, AlwaysPresent = true },
                    },
                },
                new Box
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    RelativeSizeAxes = Axes.X,
                    Height = 1.5f,
                    Y = 1,
                    Colour = strike_colour,
                },
            };
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tutorial
{
    /// <summary>
    /// An outline a little around the container it is in, for something that is being talked about.
    /// </summary>
    internal partial class TutorialOutline : CompositeDrawable
    {
        private const float space = 8;

        public TutorialOutline()
        {
            RelativeSizeAxes = Axes.Both;
            Padding = new MarginPadding(-space);
            Alpha = 0;

            InternalChild = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = space,
                BorderThickness = 3,
                BorderColour = TypeBeatStyle.Caret,
                Child = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Alpha = 0,
                    AlwaysPresent = true,
                },
            };
        }

        public bool Shown
        {
            set => this.FadeTo(value ? 1 : 0, 250, Easing.OutQuint);
        }
    }
}

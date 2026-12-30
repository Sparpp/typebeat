// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;

namespace typebeat.Game.Rulesets.TypeBeat.Tutorial
{
    /// <summary>
    /// What of a play goes grey while the game plays it, for the player to see that it is not up to them.
    /// </summary>
    internal partial class TutorialGreyable : Container
    {
        private const float greyed_alpha = 0.55f;

        private readonly BufferedContainer? grey;
        private readonly Container content;

        protected override Container<Drawable> Content => content;

        /// <summary>
        /// Whether it is grey now.
        /// </summary>
        public bool Greyed { get; private set; }

        /// <param name="greyed">Whether it is grey until <see cref="BringBack"/>, rather than never.</param>
        public TutorialGreyable(bool greyed)
        {
            RelativeSizeAxes = Axes.Both;
            Greyed = greyed;

            content = new Container { RelativeSizeAxes = Axes.Both };

            if (greyed)
            {
                AddInternal(grey = new BufferedContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    GrayscaleStrength = 1,
                    Alpha = greyed_alpha,
                    Child = content,
                });
            }
            else
                AddInternal(content);
        }

        /// <summary>
        /// Brings the colours back, as the player goes on from here.
        /// </summary>
        public void BringBack()
        {
            Greyed = false;

            grey?.GrayscaleTo(0, 300, Easing.OutQuint);
            grey?.FadeIn(300, Easing.OutQuint);
        }
    }
}

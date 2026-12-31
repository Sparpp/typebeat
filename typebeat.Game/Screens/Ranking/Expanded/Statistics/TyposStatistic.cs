// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;

namespace typebeat.Game.Screens.Ranking.Expanded.Statistics
{
    /// <summary>
    /// The number of typos, or a dash for a play that did not count them.
    /// </summary>
    public partial class TyposStatistic : CounterStatistic
    {
        private readonly bool counted;

        public TyposStatistic(int? typos)
            : base("Typos", typos ?? 0)
        {
            counted = typos != null;
        }

        protected override Drawable CreateContent()
        {
            var counter = base.CreateContent();

            return counted ? counter : new OsuSpriteText { Text = "-", Font = OsuFont.Torus.With(size: 20) };
        }
    }
}

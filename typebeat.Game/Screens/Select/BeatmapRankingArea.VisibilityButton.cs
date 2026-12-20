// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Overlays;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    public partial class BeatmapRankingArea
    {
        /// <summary>
        /// Shows and hides the leaderboard: an eye while it is shown, crossed out while it is hidden.
        /// </summary>
        public partial class VisibilityButton : OsuHoverContainer
        {
            public readonly BindableBool Shown = new BindableBool(true);

            private SpriteIcon icon = null!;

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                IdleColour = colourProvider.Light2;

                Child = icon = new SpriteIcon
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Size = new Vector2(18),
                };

                Action = Shown.Toggle;
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                Shown.BindValueChanged(shown => icon.Icon = shown.NewValue ? FontAwesome.Solid.Eye : FontAwesome.Solid.EyeSlash, true);
            }
        }
    }
}

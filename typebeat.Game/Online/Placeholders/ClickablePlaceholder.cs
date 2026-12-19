// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.UserInterface;

namespace typebeat.Game.Online.Placeholders
{
    public class ClickablePlaceholder : Placeholder
    {
        public Action Action;

        public ClickablePlaceholder(LocalisableString actionMessage, IconUsage icon)
        {
            OsuAnimatedButton button;
            OsuTextFlowContainer textFlow;

            AddArbitraryDrawable(button = new OsuAnimatedButton
            {
                AutoSizeAxes = Axes.Both,
                Action = () => Action?.Invoke()
            });

            button.Add(textFlow = new OsuTextFlowContainer(cp => cp.Font = cp.Font.With(size: TEXT_SIZE))
            {
                AutoSizeAxes = Axes.Both,
                Margin = new MarginPadding(5)
            });

            textFlow.AddIcon(icon, i =>
            {
                i.Padding = new MarginPadding { Right = 10 };
            });

            textFlow.AddText(actionMessage);
        }
    }
}

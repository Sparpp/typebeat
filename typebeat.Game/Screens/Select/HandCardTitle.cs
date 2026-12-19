// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using typebeat.Game.Graphics.Containers;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// Wrapping text which shows at most <see cref="MaxLines"/> lines, cutting off the rest.
    /// </summary>
    public partial class HandCardTitle : CompositeDrawable
    {
        public int MaxLines { get; init; } = 2;

        private readonly OsuTextFlowContainer flow;

        private readonly List<float> lineTops = new List<float>();

        private float lastFlowHeight = -1;

        public HandCardTitle(FontUsage font)
        {
            RelativeSizeAxes = Axes.X;
            Masking = true;

            InternalChild = flow = new OsuTextFlowContainer(s => s.Font = font)
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
            };
        }

        public LocalisableString Text
        {
            set
            {
                flow.Text = value;
                lastFlowHeight = -1;
            }
        }

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            if (flow.DrawHeight == lastFlowHeight)
                return;

            lastFlowHeight = flow.DrawHeight;

            // The flow lays its words out in rows; cut at the top of the first row past the limit.
            lineTops.Clear();

            foreach (var word in flow.Children)
            {
                if (!lineTops.Contains(word.Y))
                    lineTops.Add(word.Y);
            }

            lineTops.Sort();

            Height = lineTops.Count > MaxLines ? lineTops[MaxLines] : flow.DrawHeight;
        }
    }
}

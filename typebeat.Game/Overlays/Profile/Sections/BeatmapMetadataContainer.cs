// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Containers;

namespace typebeat.Game.Overlays.Profile.Sections
{
    /// <summary>
    /// Display artist/title/mapper information, commonly used as the left portion of a profile or score display row.
    /// </summary>
    public abstract partial class BeatmapMetadataContainer : OsuHoverContainer
    {
        private readonly IBeatmapInfo beatmapInfo;

        private SpriteText[] text = Array.Empty<SpriteText>();

        /// <summary>
        /// How wide the text may be. The end of it is cut short where it is longer.
        /// </summary>
        public float MaxWidth { get; set; } = float.PositiveInfinity;

        protected BeatmapMetadataContainer(IBeatmapInfo beatmapInfo)
        {
            this.beatmapInfo = beatmapInfo;

            AutoSizeAxes = Axes.Both;
        }

        [BackgroundDependencyLoader]
        private void load(BeatmapSetOverlay? beatmapSetOverlay)
        {
            Action = () =>
            {
                beatmapSetOverlay?.FetchAndShowBeatmap(beatmapInfo.OnlineID);
            };

            Child = new FillFlowContainer
            {
                AutoSizeAxes = Axes.Both,
                Children = text = CreateText(beatmapInfo),
            };

            foreach (var part in text)
                part.Truncate = true;
        }

        protected override void Update()
        {
            base.Update();

            float room = MaxWidth;
            bool cutShort = false;

            foreach (var part in text)
            {
                part.Alpha = cutShort ? 0 : 1;
                part.MaxWidth = Math.Max(0, room);

                room -= part.DrawWidth;
                cutShort |= part.IsTruncated;
            }
        }

        protected abstract SpriteText[] CreateText(IBeatmapInfo beatmapInfo);
    }
}

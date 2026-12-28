// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.UserInterface;

namespace typebeat.Game.Screens.Edit.Components.Menus
{
    /// <summary>A difficulty to compare the open one with, ticked while it is.</summary>
    public class CompareMenuItem : StatefulMenuItem<bool>
    {
        public BeatmapInfo BeatmapInfo { get; }

        // The menu hangs over the lines the comparison is shown in.
        public override bool ClosesMenu => true;

        public CompareMenuItem(BeatmapInfo beatmapInfo, Action<BeatmapInfo> action)
            : base(EditorComparison.NameOf(beatmapInfo), null)
        {
            BeatmapInfo = beatmapInfo;
            Action.Value = () => action(beatmapInfo);
        }

        public override IconUsage? GetIconForState(bool state) => state ? FontAwesome.Solid.Check : null;
    }
}

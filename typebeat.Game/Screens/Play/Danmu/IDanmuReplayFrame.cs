// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Screens.Play.Danmu
{
    /// <summary>A replay frame that may record the danmu box (see <see cref="DanmuFrameKind"/>).</summary>
    public interface IDanmuReplayFrame
    {
        /// <summary>The time of the frame, on the run's own axis.</summary>
        double Time { get; }

        /// <summary>What the frame records of the box, or null for any other frame.</summary>
        DanmuFrameKind? DanmuKind { get; }

        /// <summary>The frame's value, as <see cref="DanmuFrameKind"/> describes it for each kind.</summary>
        int DanmuValue { get; }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Screens.Play.Danmu
{
    /// <summary>What a drawable ruleset offers the danmu of a play.</summary>
    public interface IDanmuGameplay
    {
        /// <summary>The top of the lyric stack in screen space, or null while there is none to go by.</summary>
        float? LyricStackTopScreenSpace { get; }

        /// <summary>Records one frame of the danmu box into the run being recorded (nothing when none is).</summary>
        void RecordDanmuFrame(DanmuFrameKind kind, int value);
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Screens.Play.Danmu
{
    /// <summary>
    /// What a replay frame of the danmu box records. The values are the frame's code on the wire (the legacy encoding's
    /// MouseX), so they are never renumbered. 0x0D is left out on purpose. Every value stays within 0 to 65535, as the legacy
    /// decoder refuses a whole replay with a value past 131072 in it.
    /// </summary>
    public enum DanmuFrameKind
    {
        /// <summary>
        /// The box opened. The value is 0: the danmu's time would not fit there in a long song, and playback goes by the frames'
        /// own times.
        /// </summary>
        Open = 0x0B,

        /// <summary>One UTF-16 code unit was added at the end of the box's text. The value is the code unit.</summary>
        Char = 0x0C,

        /// <summary>The box's text was cut from its end. The value is the text's new length.</summary>
        Cut = 0x0E,

        /// <summary>The danmu was sent. The value is 0.</summary>
        Send = 0x0F,

        /// <summary>The box was closed without sending. The value is 0.</summary>
        Cancel = 0x10,
    }

    public static class DanmuFrameKinds
    {
        /// <summary>Whether <paramref name="code"/> is the code of a danmu box frame.</summary>
        public static bool IsDanmu(int code) => code is (int)DanmuFrameKind.Open or (int)DanmuFrameKind.Char or (int)DanmuFrameKind.Cut
            or (int)DanmuFrameKind.Send or (int)DanmuFrameKind.Cancel;
    }
}

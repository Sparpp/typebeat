// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

namespace typebeat.Game.Screens.Edit
{
    /// <summary>
    /// Structure used to convey the general state of an <see cref="Editor"/> instance.
    /// </summary>
    public class EditorState
    {
        /// <summary>
        /// The current editor mode.
        /// </summary>
        public EditorScreenMode Mode { get; set; }

        /// <summary>
        /// The current audio time.
        /// </summary>
        public double Time { get; set; }

        /// <summary>
        /// The selected editor playback speed, independent of gameplay mods.
        /// </summary>
        public double PlaybackRate { get; set; } = 1;

        /// <summary>
        /// The editor clipboard content.
        /// </summary>
        public string ClipboardContent { get; set; } = string.Empty;

        /// <summary>
        /// The comparison with another difficulty, or null when there is none.
        /// </summary>
        public EditorComparison.State? Comparison { get; set; }
    }
}

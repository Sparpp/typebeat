// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Text;

namespace typebeat.Game.Screens.Play.Danmu
{
    /// <summary>
    /// The danmu box as a replay records it: which frames an edit of its text becomes, and what a run of frames makes
    /// of the box. Pure, so the recording and the playback are tested without a play.
    /// </summary>
    public sealed class DanmuTape
    {
        /// <summary>
        /// The frames that turn <paramref name="from"/> into <paramref name="to"/>: a cut to their common prefix when
        /// <paramref name="from"/> goes past it, then each code unit of <paramref name="to"/> after it.
        /// </summary>
        public static IEnumerable<(DanmuFrameKind Kind, int Value)> EditFrames(string from, string to)
        {
            int common = 0;

            while (common < from.Length && common < to.Length && from[common] == to[common])
                common++;

            if (from.Length > common)
                yield return (DanmuFrameKind.Cut, common);

            for (int i = common; i < to.Length; i++)
                yield return (DanmuFrameKind.Char, to[i]);
        }

        private readonly StringBuilder text = new StringBuilder();

        /// <summary>Whether the box is open.</summary>
        public bool IsOpen { get; private set; }

        /// <summary>What the box holds.</summary>
        public string Text => text.ToString();

        /// <summary>The time on the run's axis of the frame the box opened at.</summary>
        public double OpenedAt { get; private set; }

        /// <summary>Plays one frame. A frame that makes no sense where it is (typing into a shut box) changes nothing.</summary>
        /// <returns>The text sent, when the frame is a send of an open box with something in it; null otherwise.</returns>
        public string? Apply(DanmuFrameKind kind, int value, double time)
        {
            switch (kind)
            {
                case DanmuFrameKind.Open:
                    IsOpen = true;
                    OpenedAt = time;
                    text.Clear();
                    return null;

                case DanmuFrameKind.Char:
                    if (IsOpen && value is >= 0 and <= char.MaxValue && text.Length < DanmuText.MAX_LENGTH * 2)
                        text.Append((char)value);
                    return null;

                case DanmuFrameKind.Cut:
                    if (IsOpen && value >= 0 && value < text.Length)
                        text.Length = value;
                    return null;

                case DanmuFrameKind.Send:
                {
                    string? sent = IsOpen && text.Length > 0 ? Text : null;
                    close();
                    return sent;
                }

                case DanmuFrameKind.Cancel:
                    close();
                    return null;

                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
            }
        }

        /// <summary>Back to a shut, empty box, as a run starts.</summary>
        public void Reset() => close();

        private void close()
        {
            IsOpen = false;
            OpenedAt = 0;
            text.Clear();
        }
    }
}

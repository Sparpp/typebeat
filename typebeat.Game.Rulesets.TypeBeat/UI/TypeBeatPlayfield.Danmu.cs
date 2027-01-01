// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Graphics;
using typebeat.Game.Screens.Play.Danmu;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    public partial class TypeBeatPlayfield
    {
        /// <summary>
        /// How far above the top row's centre the stack is taken to begin, as a multiple of the lyric font size: half a row
        /// of glyphs, the rail under it, and some room for the backing vocals that pop up over a row.
        /// </summary>
        internal const float STACK_TOP_ROOM = 1f;

        /// <summary>
        /// The top of the lyric stack in screen space, worked out from the stack's live row pitch and font size, or null before
        /// the stack is laid out.
        /// </summary>
        internal float? LyricStackTopScreenSpace
        {
            get
            {
                if (!IsLoaded || !stage.IsLoaded || stage.DrawHeight <= 0)
                    return null;

                float top = stage.DrawHeight / 2 - stage.RowPitch - stage.FontSize * STACK_TOP_ROOM;
                return stage.ToScreenSpace(new Vector2(stage.DrawWidth / 2, top)).Y;
            }
        }

        /// <summary>Records one frame of the danmu box into the run, on its own time axis (see <see cref="DanmuFrameKind"/>).</summary>
        internal void RecordDanmuFrame(DanmuFrameKind kind, int value) => keyHandler.RecordDanmuFrame(kind, value);

        private partial class TypeBeatKeyHandler
        {
            /// <summary>
            /// Writes a frame of the danmu box at the lyric time of now, the axis every keystroke is stamped on. The box has the
            /// keyboard while it is open, so no press of the play waits behind it, and the key frames still held are written
            /// first, keeping the stream in time order.
            /// </summary>
            internal void RecordDanmuFrame(DanmuFrameKind kind, int value)
            {
                // Under Puppeteer the first frame of a run decides its axis, which a danmu must not do before the tape is anchored.
                if (drawableRuleset?.ReplayScore != null || (puppeteer != null && puppeteer.AnchorMs == null))
                    return;

                double time = Math.Round(Time.Current);

                writeKeyFrames();
                drawableRuleset?.RecordDanmuFrame(kind, value, time, wallStampNow);
            }
        }
    }
}

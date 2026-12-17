// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    public partial class TypeBeatPlayfield
    {
        private partial class TypeBeatKeyHandler
        {
            /// <summary>
            /// This run's key frames (<see cref="TypeBeatReplayFrame.KEY_DOWN"/> and
            /// <see cref="TypeBeatReplayFrame.KEY_UP"/>), so a replay holds the run's whole input: every key
            /// this handler receives going down and coming up, numbered for the run. They are written
            /// through the recorder alongside the typed characters and never reach the engine. A new
            /// run is a new handler, so the numbering starts again with it.
            /// </summary>
            private readonly ReplayKeyFrames keyFrames = new ReplayKeyFrames();

            /// <summary>
            /// The place in the event order (<see cref="ReplayKeyFrames.Pending.Order"/>) of every frame
            /// recorded while a waiting press is resolved: right after that press's own key went down.
            /// Null otherwise, when a frame belongs after the newest key event.
            /// </summary>
            private long? resolvingOrder;

            /// <summary>
            /// Whether a key going down is recorded right now. Not while a replay is attached (this
            /// handler receives nothing then anyway). Not while the gameplay clock is stopped: a
            /// multiplayer play holds its clock until the match starts, and the first frame a run
            /// records opens it with its header, which a spectator stream only takes once the play has
            /// begun. And not under Puppeteer before its tape is anchored, when the run has no wall axis
            /// to stamp on yet and a key frame would be the one to decide its axis. A key coming up is
            /// recorded whenever its going down was.
            /// </summary>
            private bool recordsKeyDowns => drawableRuleset?.ReplayScore == null
                                            && gameplayClock?.IsRunning != false
                                            && (puppeteer == null || puppeteer.AnchorMs != null);

            /// <summary>A fresh press of <paramref name="key"/> at <paramref name="time"/>.</summary>
            private void keyWentDown(Key key, double time)
            {
                if (!recordsKeyDowns)
                    return;

                keyFrames.Down(key, time, wallStampNow);
                writeKeyFrames();
            }

            /// <summary>
            /// <paramref name="key"/> came up at <paramref name="time"/>. A key whose going down was not
            /// recorded in this run writes nothing.
            /// </summary>
            private void keyCameUp(Key key, double time)
            {
                keyFrames.Up(key, time, wallStampNow);
                writeKeyFrames();
            }

            /// <summary>
            /// Writes every held key frame the stream can take now: all of them, unless a press is still
            /// waiting for its text commit, in which case only those that come before that press's
            /// frames (see <see cref="ReplayKeyFrames"/>).
            /// </summary>
            private void writeKeyFrames()
            {
                if (keyFrames.PendingCount == 0)
                    return;

                bool wallAxis = drawableRuleset?.RecordsOnWallAxis == true;

                write(waitingPress() is PendingPress press && waitingStamp(press, wallAxis) is double stamp
                    ? keyFrames.TakeBefore(stamp, press.Order, wallAxis)
                    : keyFrames.TakeAll());
            }

            /// <summary>
            /// Writes the held key frames that come before a frame about to be recorded at
            /// <paramref name="time"/> (see <see cref="resolvingWallStamp"/> and <see cref="resolvingOrder"/>
            /// for where that frame lands), so the stream stays in order.
            /// </summary>
            private void writeKeyFramesBefore(double time)
            {
                if (keyFrames.PendingCount == 0)
                    return;

                bool wallAxis = drawableRuleset?.RecordsOnWallAxis == true;
                double stamp = wallAxis ? resolvingWallStamp ?? wallStampNow ?? time : time;

                write(keyFrames.TakeBefore(stamp, resolvingOrder ?? keyFrames.LastOrder, wallAxis));
            }

            private void write(IReadOnlyList<ReplayKeyFrames.Pending> frames)
            {
                foreach (var frame in frames)
                    drawableRuleset?.RecordKeyFrame(frame);
            }

            /// <summary>The oldest press still waiting for its text commit that will record something, or null.</summary>
            private PendingPress? waitingPress()
            {
                foreach (var press in waitingPresses)
                {
                    if (press.Plan != PressPlan.Drop)
                        return press;
                }

                return null;
            }

            /// <summary>
            /// Where on the run's axis <paramref name="press"/> will be written at the earliest
            /// (<see cref="judgedTimeOf"/>, or its wall stamp), or null when it cannot be written earlier
            /// than now: without <see cref="Gameplay.TypingEngine.KeyTimeJudgement"/> a waiting press is
            /// written at the time it resolves.
            /// </summary>
            private double? waitingStamp(PendingPress press, bool wallAxis)
            {
                if (!engine.KeyTimeJudgement)
                    return null;

                return wallAxis ? judgedWallStampOf(press) : judgedTimeOf(press);
            }
        }
    }
}

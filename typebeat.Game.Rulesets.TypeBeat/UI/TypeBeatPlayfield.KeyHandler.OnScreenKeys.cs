// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Input.Events;
using osuTK;
using osuTK.Input;
using typebeat.Game.Input;
using typebeat.Game.Screens.Play;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    public partial class TypeBeatPlayfield
    {
        [Resolved(canBeNull: true)]
        private IOnScreenKeyboard? onScreenKeyboard { get; set; }

        /// <summary>
        /// Whether this play may be typed on a phone's or a tablet's own keyboard, whose keys arrive
        /// unlike a real one's (see <see cref="TypeBeatKeyHandler.typeOnScreenKeys"/>).
        /// </summary>
        internal bool OnScreenKeys => onScreenKeyboard != null;

        /// <summary>
        /// Opens the phone's keyboard if it is closed. The play does so by itself as it starts, but a resume
        /// wants it before the clock runs, and the player may close it where the play cannot pause.
        /// </summary>
        internal void OpenOnScreenKeyboard()
        {
            // Asked for already, but not there: only asking anew brings it back.
            if (onScreenKeyboard?.CoveredHeight.Value == 0)
                keyHandler.DeactivateTextInput();

            keyHandler.ActivateTextInput();
        }

        internal void CloseOnScreenKeyboardIfPaused()
        {
            if (drawableRuleset?.IsPaused.Value == true)
                keyHandler.DeactivateTextInput();
        }

        /// <summary>A tap anywhere on the play opens the keyboard.</summary>
        private partial class KeyboardOpener : Drawable
        {
            private readonly TypeBeatPlayfield playfield;

            public KeyboardOpener(TypeBeatPlayfield playfield)
            {
                this.playfield = playfield;
                RelativeSizeAxes = Axes.Both;
            }

            protected override bool OnMouseDown(MouseDownEvent e)
            {
                playfield.keyHandler.OpenOnScreenKeyboardOnTap();
                return false;
            }
        }

        private partial class TypeBeatKeyHandler
        {
            /// <summary>How long the keyboard may take to show once asked for. Asking again sooner cancels it on its way up.</summary>
            private const double keyboard_opens_within_ms = 1000;

            /// <summary>When the keyboard was last asked for (<see cref="Stopwatch.GetTimestamp"/>).</summary>
            private long keyboardAskedForAt;

            [Resolved]
            private GameplayState? gameplayState { get; set; }

            /// <summary>There is nothing left to type.</summary>
            private bool playIsOver => gameplayState?.HasPassed == true;

            internal void OpenOnScreenKeyboardOnTap()
            {
                if (playfield.onScreenKeyboard?.CoveredHeight.Value == 0 && !isPaused.Value && !playIsOver
                    && Stopwatch.GetElapsedTime(keyboardAskedForAt).TotalMilliseconds > keyboard_opens_within_ms)
                    playfield.OpenOnScreenKeyboard();
            }

            /// <summary>
            /// The longest an on-screen key can seem to have been down. Both halves of its press are sent
            /// at once, but can be read a frame apart; no finger lets go of a real key this fast.
            /// </summary>
            private const double on_screen_key_ms = 25;

            /// <summary>
            /// Where the system is told the text goes. A phone shifts the whole picture up to keep that clear of
            /// its keyboard, so there it is the top corner: the play makes room for the keyboard by itself
            /// (<see cref="Graphics.Containers.OnScreenKeyboardAvoidingContainer"/>).
            /// </summary>
            private RectangleF textRectangle => playfield.OnScreenKeys ? new RectangleF(0, 0, 1, 1) : playfield.imeRectangle;

            /// <summary>The last key to go down, and when it did on <see cref="pairingClock"/>. Kept only for on-screen keys.</summary>
            private (Key key, double since) newestKey;

            /// <summary>
            /// Whether <paramref name="key"/>, coming up now, was an on-screen one. Those are never held, so
            /// one coming up ends no hold: the hold runs until the next key, or to its own end, as it does
            /// for a phone on the website's player.
            /// </summary>
            private bool wasOnScreen(Key key) => playfield.OnScreenKeys && newestKey.key == key && pairingNow - newestKey.since < on_screen_key_ms;

            /// <summary>A fresh key other than a modifier went down: what the keys before it typed goes first, so it is judged on the line as they left it.</summary>
            private void onScreenKeyDown(Key key)
            {
                newestKey = (key, pairingNow);

                if (latinTextInputActive)
                    typeOnScreenKeys(before: key);
            }

            /// <summary>
            /// The pairing (<see cref="pairing_grace_ms"/>) for a phone's own keyboard, in place of
            /// <see cref="pairWaitingPresses"/>. That keyboard edits a text field SDL keeps for it, and SDL
            /// reports every edit as a Backspace for each character taken away, then the US key of each ASCII
            /// character added, down and straight up again, then ONE text event with everything added. So one
            /// event can carry several characters (a swiped or suggested word) with a press for each of them,
            /// and a character outside ASCII ('é', 'д') comes with no press at all.
            ///
            /// <para>Commits are therefore cut into characters as they arrive, every press waits for the end
            /// of the frame, and the characters are typed in the order they came: an ASCII one for the oldest
            /// waiting press, any other on its own, just ahead of that press. A press whose key is still down
            /// by then is a real keyboard's, connected to the phone, and takes its commit as on a computer.</para>
            /// </summary>
            /// <param name="before">The key being pressed right now, if any. Only presses made before it are resolved then, and a character with no press is left for the end of the frame.</param>
            private void typeOnScreenKeys(Key? before = null)
            {
                while (before == null || waitingPresses.Count > 0)
                {
                    var press = waitingPresses.FirstOrDefault();
                    bool connected = press?.Key is Key key && isDown(key);

                    string? text = connected ? claimCommittedText() : claimOnScreenCharacter(press != null, before);

                    if (text == null)
                        return;

                    if (press != null && (connected || char.IsAscii(text[0])))
                        waitingPresses.RemoveAt(0);
                    else
                        press = pressWithNoKey(press);

                    resolveAll(new List<(PendingPress press, string? text)> { (press, text) });
                }
            }

            /// <summary>
            /// The oldest character committed, if it can be typed now. An ASCII one with no press waiting, and
            /// any other while a key is down, repeat a connected keyboard's held key and are left to expire.
            /// </summary>
            private string? claimOnScreenCharacter(bool pressWaiting, Key? before)
            {
                lock (committedLock)
                {
                    if (committed.Count == 0)
                        return null;

                    string text = committed[0].Text;

                    if (char.IsAscii(text[0]) ? !pressWaiting : anyKeyDown(before))
                        return null;

                    committed.RemoveAt(0);
                    return text;
                }
            }

            /// <summary>Stands in for the press of a character that came with none: right before <paramref name="next"/>, or now.</summary>
            private PendingPress pressWithNoKey(PendingPress? next) => new PendingPress
            {
                Plan = PressPlan.Type,
                KeyTime = next?.KeyTime ?? Math.Round(Time.Current),
                WallStamp = next != null ? next.WallStamp : wallStampNow,
                Order = next != null ? next.Order - 1 : keyFrames.LastOrder,
            };

            private bool anyKeyDown(Key? besides)
                => GetContainingInputManager()?.CurrentState.Keyboard.Keys.Any(k => k != besides && !isModifier(k)) == true;
        }
    }
}

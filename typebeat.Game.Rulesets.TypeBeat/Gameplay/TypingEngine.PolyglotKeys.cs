// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

// TypingEngine, POLYGLOT KEYS: a script typed on the plain keyboard, several keys to a character or one key to a letter of
// another alphabet, for the languages that have a PolyglotKeyMethod.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay.PolyglotKeys;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay
{
    public sealed partial class TypingEngine
    {
        private readonly PolyglotKeyMethod? keyMethod;

        private readonly IReadOnlyList<PolyglotKeyPlan>? keyPlans;

        /// <summary>
        /// Whether this map's script is typed on the plain keyboard: its language has a <see cref="PolyglotKeyMethod"/> and every
        /// line can be spelled with it.
        /// </summary>
        public bool UsesPolyglotKeys => keyPlans != null;

        /// <summary>Whether the play takes plain key presses rather than what an OS input method composes of them.</summary>
        public bool ReadsPlainKeys => !Polyglot || UsesJapaneseRomaji || UsesPolyglotKeys;

        /// <summary>
        /// Whether the presses of this run are plain keys, read through the language's <see cref="PolyglotKeyMethod"/>.
        ///
        /// <para>An ERA, bit 1 of the THIRD CONFIG flags word (<see cref="Replays.TypeBeatReplayFrame.CONFIG_THIRD"/>). Clear,
        /// which is every replay stored before it, a press is the character the OS committed and is matched as it is.</para>
        /// </summary>
        public bool PolyglotKeys
        {
            get => polyglotKeys;
            set
            {
                if (polyglotKeys == value)
                    return;

                polyglotKeys = value;
                clearPendingKeys();
            }
        }

        private bool polyglotKeys;

        private string pendingKeys = string.Empty;

        private readonly List<double> pendingKeyTimes = new List<double>();

        private int pendingKeysLine = -1;

        private int pendingKeysCell = -1;

        private bool committingKeys;

        /// <summary>The time of the last key of the group being committed, which is the one that is down.</summary>
        private double? committedKeysEnd;

        private (int Line, int Cell) confirmableAt = (-1, -1);

        /// <summary>The keys pressed of a character that is not finished yet (empty when none).</summary>
        public string PendingInput => JapanesePending.Length > 0 ? JapanesePending
            : pendingKeysLine == activeLineIndex && pendingKeysCell == caretIndex ? pendingKeys : string.Empty;

        private static IReadOnlyList<PolyglotKeyPlan>? createKeyPlans(PolyglotKeyMethod? method, LyricBeatmap beatmap, IReadOnlyList<TypingLine> lines, bool caseSensitive)
            => method?.PlansFor(beatmap.Lines, lines, caseSensitive);

        private bool readsPolyglotKeysAt(TypingLine line, int cell)
            => PolyglotKeys && UsesPolyglotKeys && !committingKeys && !MashingEnabled && cell < line.Cells.Count && !line.Cells[cell].IsFreestyle;

        private PolyglotKeyGroup? keyGroupAtCaret() => keyPlans![activeLineIndex].GroupAt(caretIndex);

        /// <summary>Whether the press means nothing here (<see cref="PolyglotKeyPlan.Ignores"/>). It then changes nothing either, so it is not recorded.</summary>
        private bool ignoresPolyglotKey(char c)
        {
            if (!PolyglotKeys || !UsesPolyglotKeys || committingKeys || MashingEnabled || isFinished || activeLineIndex < 0 || PendingInput.Length > 0
                || !keyPlans![activeLineIndex].Ignores(c, caretIndex))
                return false;

            var cells = lines[activeLineIndex].Cells;
            return caretIndex >= cells.Count || (!cells[caretIndex].IsFreestyle && !charMatches(c, cells[caretIndex].Expected));
        }

        private void clearPendingKeys()
        {
            pendingKeys = string.Empty;
            pendingKeyTimes.Clear();
            pendingKeysLine = pendingKeysCell = -1;
        }

        /// <summary>
        /// Reads a press as a key of the language's method. Null when it is an ordinary press after all, of the character
        /// <paramref name="c"/> now is.
        /// </summary>
        private bool? processPolyglotKey(ref char c, double time, TypingLine line)
        {
            if (!readsPolyglotKeysAt(line, caretIndex))
                return null;

            if (pendingKeysLine != activeLineIndex || pendingKeysCell != caretIndex)
                clearPendingKeys();

            bool confirms = c == ' ' && keyMethod!.SpaceConfirms && confirmableAt == (activeLineIndex, caretIndex) && line.Cells[caretIndex].Expected != ' ';
            confirmableAt = (-1, -1);

            // Taken, so that a replay has it too.
            if (confirms)
                return true;

            if (c == ' ')
                return finishPendingKeys() ? ProcessKey(' ', time) : null;

            var group = keyGroupAtCaret();
            string keys = pendingKeys + c;
            var match = group?.Read(keys) ?? PolyglotKeyMatch.NONE;

            // A character that arrived composed. One the group reads itself is a key: a plain letter whose accent is the next cell.
            if (match.IsNone && charMatches(c, line.Cells[caretIndex].Expected))
            {
                clearPendingKeys();
                return null;
            }

            if (group == null)
            {
                c = keyPlans![activeLineIndex].Translate(c, caretIndex);
                return null;
            }

            if (match.IsNone)
            {
                // Gatekeeper keeps what was right when it rejects a wrong key.
                if (pendingKeys.Length > 0 && (AllowWrongInput || group.Read(pendingKeys).CellKeys != null) && finishPendingKeys())
                    return ProcessKey(c, time);

                if (AllowWrongInput)
                    clearPendingKeys();

                c = keyPlans![activeLineIndex].Translate(c, caretIndex);
                return null;
            }

            pushRollingSample();
            pendingKeys = keys;
            pendingKeyTimes.Add(time);
            pendingKeysLine = activeLineIndex;
            pendingKeysCell = caretIndex;

            if (match is { CanContinue: false, CellKeys: not null })
                commitKeys(match.CellKeys, null, match.KeptKeys);

            return true;
        }

        /// <summary>
        /// The character <paramref name="press"/> types on <paramref name="cell"/> of its line. A word can mix scripts (OK는), so under
        /// <see cref="AnyOrderWithinWord"/> that is not always the one it types at the caret.
        /// </summary>
        private char characterOn(in KeyPress press, int cell)
            => readsPolyglotKeysAt(press.Line, cell) ? keyPlans![activeLineIndex].Translate(press.Key, cell) : press.Char;

        /// <summary>
        /// Settles the pending keys because something else comes next: typed as they stand when they spell their cells, and
        /// otherwise as the unfinished letters they are. False when there are none, or they are no letters yet.
        /// </summary>
        private bool finishPendingKeys()
        {
            if (!PolyglotKeys || !UsesPolyglotKeys || committingKeys || pendingKeys.Length == 0
                || pendingKeysLine != activeLineIndex || pendingKeysCell != caretIndex || keyGroupAtCaret() is not { } group)
                return false;

            if (group.Read(pendingKeys) is { CellKeys: { } cells } match)
            {
                commitKeys(cells, null, match.KeptKeys);
                finishPendingKeys();
                return true;
            }

            if (!AllowWrongInput || group.Unfinished(pendingKeys) is not { Count: > 0 } letters)
                return false;

            var keys = new int[letters.Count];
            for (int i = 0; i < keys.Length; i++)
                keys[i] = letters[i].Key;

            commitKeys(keys, letters);
            return true;
        }

        /// <summary>Whether the pending keys spell their cells as they stand, and were typed into them.</summary>
        private bool tryCommitPendingKeys()
            => pendingKeys.Length > 0 && PolyglotKeys && UsesPolyglotKeys && pendingKeysLine == activeLineIndex && pendingKeysCell == caretIndex
               && keyGroupAtCaret()?.Read(pendingKeys).CellKeys != null && finishPendingKeys();

        /// <summary>
        /// Types the cells from the caret, each judged at the time of its own key: with the character it expects, or with
        /// <paramref name="letters"/>. The <paramref name="kept"/> keys then wait on the cell after them.
        /// </summary>
        private void commitKeys(int[] cellKeys, IReadOnlyList<(char Letter, int Key)>? letters, int[]? kept = null)
        {
            int line = activeLineIndex;
            int end = keyGroupAtCaret()!.EndCellExclusive;
            string keys = pendingKeys;
            double[] times = pendingKeyTimes.ToArray();

            clearPendingKeys();
            committingKeys = true;

            try
            {
                for (int i = 0; i < cellKeys.Length && activeLineIndex == line && caretIndex < lines[line].Cells.Count; i++)
                {
                    double time = times[Math.Min(cellKeys[i], times.Length - 1)];
                    committedKeysEnd = i == cellKeys.Length - 1 ? times[^1] : time;
                    ProcessKey(letters == null ? lines[line].Cells[caretIndex].Expected : letters[i].Letter, time);
                }
            }
            finally
            {
                committingKeys = false;
                committedKeysEnd = null;
            }

            // A group with cells still to type is not finished.
            if (activeLineIndex != line || caretIndex >= end)
                confirmableAt = (activeLineIndex, caretIndex);

            if (kept is { Length: > 0 } && activeLineIndex == line && caretIndex < lines[line].Cells.Count)
            {
                pendingKeys = string.Concat(kept.Select(k => keys[k]));
                pendingKeyTimes.AddRange(kept.Select(k => times[k]));
                pendingKeysLine = line;
                pendingKeysCell = caretIndex;
            }
        }

        /// <summary>Takes back the last pending key.</summary>
        private bool tryErasePendingKey()
        {
            confirmableAt = (-1, -1);

            if (!PolyglotKeys || !UsesPolyglotKeys || pendingKeys.Length == 0 || pendingKeysLine != activeLineIndex || pendingKeysCell != caretIndex)
                return false;

            pendingKeys = pendingKeys[..^1];
            pendingKeyTimes.RemoveAt(pendingKeyTimes.Count - 1);
            return true;
        }

        /// <summary>Whether <paramref name="c"/> can be the first key of <paramref name="cell"/> on <paramref name="lineIndex"/>.</summary>
        private bool startsPolyglotKeys(char c, int lineIndex, int cell)
        {
            if (!readsPolyglotKeysAt(lines[lineIndex], cell))
                return false;

            var plan = keyPlans![lineIndex];

            return plan.GroupAt(cell) is { } group
                ? !group.Read(c.ToString()).IsNone
                : charMatches(plan.Translate(c, cell), lines[lineIndex].Cells[cell].Expected);
        }

        /// <summary>
        /// What to show under the caret of a play typed with several keys to a character: the keys pressed, the keys still to press
        /// (empty when the method does not show them), and the cells they spell. Null when there is nothing to show.
        /// </summary>
        public (string Typed, string Remaining, int StartCell, int EndCellExclusive)? PolyglotKeyGuide(int lineIndex, int caret)
        {
            if (!readsPolyglotKeysAt(lines[lineIndex], caret) || keyPlans![lineIndex].GroupAt(caret) is not { } group)
                return null;

            string keys = lineIndex == activeLineIndex && caret == caretIndex ? PendingInput : string.Empty;
            string remaining = keyMethod!.ShowsRemainingKeys ? group.Remaining(keys) : string.Empty;

            if (keys.Length == 0 && remaining.Length == 0)
                return null;

            return (keys.Length == 0 ? string.Empty : group.Typed(keys), remaining, group.StartCell, group.EndCellExclusive);
        }
    }
}

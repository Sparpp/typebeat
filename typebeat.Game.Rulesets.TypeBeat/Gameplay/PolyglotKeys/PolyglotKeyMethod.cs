// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Gameplay.PolyglotKeys
{
    /// <summary>
    /// How the original script of one language is typed on the PLAIN KEYBOARD, with no OS input method: each key press reaches
    /// the engine at its own time (<see cref="TypingEngine.PolyglotKeys"/>). An input method commits a whole syllable or word
    /// at once, so its letters are all judged at the moment of the commit, however well each was timed.
    ///
    /// <para>The cells of the line are not changed, so neither are the ratings nor the maximum combo. A character that arrives
    /// already composed (an input method the OS keeps on, a phone's keyboard, autoplay) still matches its cell as it is.</para>
    ///
    /// <para>Japanese is not one of these: it has <see cref="JapaneseInputPlan"/>.</para>
    /// </summary>
    internal abstract class PolyglotKeyMethod
    {
        /// <summary>The method of <paramref name="language"/> (a romanisation name, see <see cref="LyricOriginals.RomanisationLanguage"/>), or null for a language typed through the OS.</summary>
        public static PolyglotKeyMethod? For(string? language) => language switch
        {
            "korean" => new KoreanKeyMethod(),
            "vietnamese" => new VietnameseKeyMethod(),
            "chinese" => new ChineseKeyMethod(),
            "taiwanese" => new TaiwaneseKeyMethod(),
            _ => null,
        };

        /// <summary>
        /// The plan of one line, or null when the line has a character this method cannot spell. One such line and the whole map
        /// is typed through the OS instead, since the OS input method is either on or off for a play.
        /// </summary>
        /// <param name="line">The cells of the line.</param>
        /// <param name="words">Its words, in order.</param>
        /// <param name="caseSensitive">Whether capitals count (the Literate mod).</param>
        public abstract PolyglotKeyPlan? PlanFor(TypingLine line, IReadOnlyList<PolyglotKeyWord> words, bool caseSensitive);

        /// <summary>
        /// Whether the keys still to press are shown under the lyric, as the romaji of a Japanese play are. Without it only the
        /// keys already pressed are, while they wait for the rest (<see cref="PolyglotKeyGroup.Typed"/>).
        /// </summary>
        public virtual bool ShowsRemainingKeys => false;

        /// <summary>Whether a space straight after a finished group is the habit of confirming it, and so means nothing there.</summary>
        public virtual bool SpaceConfirms => false;

        /// <summary>The plans of every line of a map, or null when one of them has none.</summary>
        internal IReadOnlyList<PolyglotKeyPlan>? PlansFor(IReadOnlyList<LyricLine> authored, IReadOnlyList<TypingLine> lines, bool caseSensitive)
        {
            var plans = new List<PolyglotKeyPlan>(lines.Count);

            for (int i = 0; i < lines.Count; i++)
            {
                if (PlanFor(lines[i], PolyglotKeyWord.Of(authored[i], lines[i]), caseSensitive) is not { } plan)
                    return null;

                plans.Add(plan);
            }

            return plans;
        }
    }

    /// <summary>One word of a line under Polyglot: its cells, and what the map spells it with.</summary>
    /// <param name="StartCell">Its first cell.</param>
    /// <param name="EndCellExclusive">The cell after its last.</param>
    /// <param name="Original">The word in its original script, or null when the map has none and the romanised text is played.</param>
    /// <param name="Romanised">The mapper's romanised spelling, or null when the word has none.</param>
    internal readonly record struct PolyglotKeyWord(int StartCell, int EndCellExclusive, string? Original, string? Romanised)
    {
        public static IReadOnlyList<PolyglotKeyWord> Of(LyricLine authored, TypingLine line)
            => line.Words.Select(word =>
            {
                var played = line.Source.Units.FirstOrDefault(u => at(u, word));
                var source = authored.Units.FirstOrDefault(u => at(u, word) && (u.Original == null || u.Original == played?.Original));

                return new PolyglotKeyWord(word.StartCell, word.EndCellExclusive, played?.Original, source?.Text);
            }).ToArray();

        private static bool at(TimedUnit unit, WordGroup word) => unit.StartTime == word.StartTime && unit.EndTime == word.EndTime;
    }

    /// <summary>How the keys of one line are read.</summary>
    internal class PolyglotKeyPlan
    {
        /// <summary>
        /// The character <paramref name="key"/> types on <paramref name="cell"/>, for a layout where each key is one character.
        /// The answer is what gets judged, right or wrong, so a wrong key shows as the letter it types.
        /// </summary>
        public virtual char Translate(char key, int cell) => key;

        /// <summary>
        /// Whether <paramref name="key"/> means nothing with the caret on <paramref name="cell"/> (the cell count once the line is
        /// typed), such as a tone added to a character that was finished without it. Only asked while no keys are pending and the
        /// cell does not expect the key.
        /// </summary>
        public virtual bool Ignores(char key, int cell) => false;

        /// <summary>The group of keys the caret starts on <paramref name="cell"/>, or null when the cell takes one press as it is.</summary>
        public virtual PolyglotKeyGroup? GroupAt(int cell) => null;
    }

    /// <summary>One or more cells spelled by several keys, read from the first of them.</summary>
    internal abstract class PolyglotKeyGroup
    {
        protected PolyglotKeyGroup(int startCell, int endCellExclusive)
        {
            StartCell = startCell;
            EndCellExclusive = endCellExclusive;
        }

        public int StartCell { get; }

        /// <summary>The cell after the last the group can type.</summary>
        public int EndCellExclusive { get; }

        /// <summary>What the keys pressed so far (never empty) spell.</summary>
        public abstract PolyglotKeyMatch Read(string keys);

        /// <summary>
        /// What each cell holds when the player goes on without finishing: a letter and the index of the key it was typed with,
        /// for the typeable cells from <see cref="StartCell"/>. Each is then judged as an ordinary press of that letter. Null when
        /// an unfinished spelling is no letter at all, which leaves the next key to be judged on the first cell.
        /// </summary>
        public virtual IReadOnlyList<(char Letter, int Key)>? Unfinished(string keys) => null;

        /// <summary>The pressed keys as the player sees them.</summary>
        public virtual string Typed(string keys) => keys;

        /// <summary>The keys still to press, following the spelling the player has begun. Shown when <see cref="PolyglotKeyMethod.ShowsRemainingKeys"/>.</summary>
        public virtual string Remaining(string keys) => string.Empty;
    }

    /// <summary>What a run of keys means to a <see cref="PolyglotKeyGroup"/>.</summary>
    /// <param name="CanContinue">Another key can still belong to it.</param>
    /// <param name="CellKeys">
    /// When the keys finish cells: for each of those typeable cells in order, the index of the key whose time it is judged at.
    /// Null when nothing is finished. May finish fewer cells than the group has.
    /// </param>
    /// <param name="KeptKeys">The indices of the keys that go on waiting on the cell after the finished ones, when they already spell part of it.</param>
    internal readonly record struct PolyglotKeyMatch(bool CanContinue, int[]? CellKeys, int[]? KeptKeys = null)
    {
        /// <summary>The keys spell nothing here: the last one is a wrong key.</summary>
        public static readonly PolyglotKeyMatch NONE = new PolyglotKeyMatch(false, null);

        /// <summary>The start of a spelling.</summary>
        public static readonly PolyglotKeyMatch PREFIX = new PolyglotKeyMatch(true, null);

        public bool IsNone => !CanContinue && CellKeys == null;

        /// <summary>One character, spelled in full and judged at its first key.</summary>
        public static PolyglotKeyMatch Whole(bool canContinue = false) => new PolyglotKeyMatch(canContinue, new[] { 0 });
    }
}

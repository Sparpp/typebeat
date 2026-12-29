// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Replays;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;

namespace typebeat.Game.Rulesets.TypeBeat.Mods
{
    /// <summary>
    /// Polyglot (backlog 331): the lyric is typed in its ORIGINAL SCRIPT ("Привет", "こんにちは",
    /// "안녕") rather than the romanisation the map stores for everyone else.
    ///
    /// <list type="bullet">
    /// <item>THE CELL LIST changes, like <see cref="TypeBeatModLiterate"/>'s: each word that records an
    /// original plays it, at the word's own start and end, and the cells are re-spread over it (see
    /// <see cref="Gameplay.PolyglotLine"/>). A word with no original plays its romanised text, so a
    /// mixed line works, and a word the romaniser could not spell plays its original. Stamped on every
    /// line object in the one window where that is safe, after conversion and before ApplyDefaults,
    /// and read by both engine factories off the mod list.</item>
    /// <item>INPUT is the OS's committed text rather than the physical key map: whatever the player's
    /// layout or IME produces is the character judged (see the playfield's key handler), matched in
    /// NFC and case-insensitively unless Literate is on (<see cref="Gameplay.PolyglotText"/>).
    /// Japanese maps instead process romaji internally, accepting IME spelling variants and
    /// displaying furigana over kanji. Chinese maps display Hanzi and accept the chart's
    /// spaced pinyin. Neither language requires per-character IME submission.</item>
    /// <item>RANKED at 1.0x for every language except Chinese and Korean. Those two retain local-only
    /// scores and replays, without score submission, online boards or ranked pp.</item>
    /// <item>AVAILABLE only on a map that records originals (<see cref="IsAvailableFor"/>).</item>
    /// </list>
    ///
    /// <para>Star rating uses Latin/Cyrillic original-script characters and keyboard costs, or the
    /// shortest accepted romaji input for Japanese. Other scripts retain romanized SR and have no pp. Supported pace statistics count required inputs.</para>
    ///
    /// <para>A MOD, not an ERA: a replay is identified as a Polyglot play by the mod in its score, and
    /// no CONFIG frame bit is spent on the mod itself. Extended bit 5 separately records the
    /// Japanese romaji input era so older committed-text Polyglot replays stay unchanged.</para>
    ///
    /// <para>THE JAPANESE SPACE ERA (backlog 415). Since extended bit 8 an original-script space
    /// between Japanese words is joined away; a replay recorded without the bit was played on cells
    /// that kept it. That changes the CELL LIST, which the nested scoring objects are built from with
    /// the playable beatmap, so it cannot be applied from the replay header like the other eras: the
    /// replay is read before the beatmap is built (<see cref="ApplyToStoredReplay"/>, called by the
    /// player), and <see cref="LegacyJapaneseSpaces"/> is stamped on the line objects with
    /// <see cref="TypeBeatHitObject.Polyglot"/>. No new bit: bit 8 and the join shipped together.</para>
    /// </summary>
    public class TypeBeatModPolyglot : Mod, IApplicableAfterBeatmapConversion, IApplicableToStoredReplay
    {
        public override string Name => "Polyglot";

        public override string Acronym => "PG";

        public override LocalisableString Description => "Play the lyrics under their original language";

        /// <summary>CONVERSION: the question the game asks changes (which text), nothing is tightened or loosened.</summary>
        public override ModType Type => ModType.Conversion;

        // Legacy self-report only; the authoritative multiplier lives in
        // TypeBeatScoreMultiplierCalculator, which leaves this mod unlisted (1.0x) on purpose.
#pragma warning disable CS0672 // Member overrides obsolete member
        public override double ScoreMultiplier => 1.0;
#pragma warning restore CS0672

        // Chinese PG always uses the chart's saved pinyin for new plays. Only legacy recordings
        // can contain committed Hanzi, which need the original-script cells for playback.
        private bool legacyHanziReplay;

        internal bool UsesPinyin(IBeatmap map) => map.BeatmapInfo.Metadata.Language == BeatmapLanguage.Chinese
                                                && !legacyHanziReplay;

        // Older recordings predate Pinyin, including plays with only Latin keys or no input.
        internal static bool UsesOriginalChineseCells(Replay replay)
            => !replay.Frames.OfType<TypeBeatReplayFrame>().Any(f => f.IsConfigThird && f.ChinesePinyin);

        internal static bool AllowsMandarinCaption(System.Collections.Generic.IEnumerable<Mod> mods)
            => !mods.Any(mod => mod is TypeBeatModRecite or TypeBeatModFlashlight);
        internal static bool HasHanziInput(Replay replay)
            => replay.Frames.OfType<TypeBeatReplayFrame>().Any(f => f.Character is '〇' or >= '\u3400' and <= '\u4dbf'
                or >= '\u4e00' and <= '\u9fff' or >= '\uf900' and <= '\ufaff');

        public override bool Ranked => true;

        public override bool IsRankedFor(BeatmapInfo? beatmap) => !IsLocalOnlyFor(beatmap);

        public override bool IsLocalOnlyFor(BeatmapInfo? beatmap)
            => beatmap?.Metadata.Language is BeatmapLanguage.Chinese or BeatmapLanguage.Korean;

        /// <summary>See <see cref="TypeBeatModShorthand.IncompatibleMods"/> and <see cref="TypeBeatModSpaceless.IncompatibleMods"/>.</summary>
        public override Type[] IncompatibleMods => new[] { typeof(TypeBeatModShorthand), typeof(TypeBeatModSpaceless) };

        public override bool ValidForMultiplayer => false;

        public override bool ValidForMultiplayerAsFreeMod => false;

        public override LocalisableString UnavailableReason => "This map has no original-script lyrics";

        /// <summary>Whether each decoded beatmap records originals, computed once per beatmap instance.</summary>
        private static readonly ConditionalWeakTable<IBeatmap, object> has_originals = new ConditionalWeakTable<IBeatmap, object>();

        /// <summary>
        /// Available only on a map that records an original somewhere
        /// (<see cref="LyricOriginals.HasOriginals(IBeatmap)"/>), cached per beatmap. No beatmap known
        /// at all is answered available, as the base does; a beatmap that cannot be read is not.
        /// </summary>
        public override bool IsAvailableFor(IWorkingBeatmap? beatmap)
        {
            if (beatmap == null)
                return true;

            try
            {
                return HasOriginals(beatmap.Beatmap);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary><see cref="LyricOriginals.HasOriginals(IBeatmap)"/>, cached per beatmap instance.</summary>
        public static bool HasOriginals(IBeatmap? beatmap)
        {
            if (beatmap == null)
                return false;

            return (bool)has_originals.GetValue(beatmap, b => LyricOriginals.HasOriginals(b));
        }

        /// <summary>
        /// The language a map's originals romanise under: its own <c>Language:</c> when it names one,
        /// else the one read off the originals themselves. Both engine factories and
        /// <see cref="ApplyToBeatmap"/> ask this one question, so the cells and the nested scoring
        /// objects carry the same syllable cuts.
        /// </summary>
        public static string? LanguageFor(IBeatmap beatmap)
        {
            var lines = beatmap.HitObjects.OfType<TypeBeatHitObject>().Select(h => h.Line).ToList();
            var originals = lines.Select(l => l.Original)
                                 .Concat(lines.SelectMany(l => l.Units.Select(u => u.Original)))
                                 .Concat(lines.SelectMany(l => l.UnromanisedWords.Select(w => (string?)w.Original)));

            return LyricOriginals.RomanisationLanguage(beatmap.BeatmapInfo.Metadata.Language, originals);
        }

        /// <summary>
        /// Whether the beatmap is built for a replay recorded before the Japanese space join (see the
        /// class summary). Not a setting and never serialised: false for every live play, set only by
        /// <see cref="ApplyToStoredReplay"/> (or a headless caller) on the mod instance the playable
        /// beatmap is built with. A <see cref="Mod.DeepClone"/> does not carry it.
        /// </summary>
        public bool LegacyJapaneseSpaces { get; set; }

        /// <summary>
        /// The Japanese AUTHORED READING era of the stored replay this beatmap plays back: set, a Japanese word
        /// keeps the dictionary reading it was played on before extended bit 16 (see
        /// <see cref="Gameplay.TypingEngine.JapaneseAuthoredReadings"/>). The readings set each character's
        /// minimum romaji inputs, which the nested scoring objects are built with, so like
        /// <see cref="LegacyJapaneseSpaces"/> it is read before the beatmap is built and stamped on the line
        /// objects. A <see cref="Mod.DeepClone"/> does not carry it.
        /// </summary>
        public bool LegacyJapaneseReadings { get; set; }

        /// <summary>Older recordings played partially linked captions and the former subdivision projection.</summary>
        public bool LegacyJapaneseAlignment { get; set; }

        public static bool LegacyJapaneseAlignmentFor(Replay replay)
            => !replay.Frames.OfType<TypeBeatReplayFrame>().Any(f => f.Character == TypeBeatReplayFrame.JAPANESE_ALIGNMENT);

        /// <summary>
        /// Older recordings cut a Japanese word's reading inside a syllable (see
        /// <see cref="Gameplay.JapaneseCharacterReadings.Split"/>), which sets the characters each key is judged
        /// on and their minimum inputs, so it is read before the beatmap is built like the eras above.
        /// </summary>
        public bool LegacyJapaneseSyllables { get; set; }

        public static bool LegacyJapaneseSyllablesFor(Replay replay)
            => !replay.Frames.OfType<TypeBeatReplayFrame>().Any(f => f.JapaneseWholeSyllables);

        public void ApplyToStoredReplay(Replay replay)
        {
            legacyHanziReplay = UsesOriginalChineseCells(replay);
            legacyHanziReplay = HasHanziInput(replay);
            LegacyJapaneseSpaces = LegacyJapaneseSpacesFor(replay);
            LegacyJapaneseReadings = LegacyJapaneseReadingsFor(replay);
            LegacyJapaneseAlignment = LegacyJapaneseAlignmentFor(replay);
            LegacyJapaneseSyllables = LegacyJapaneseSyllablesFor(replay);
        }

        /// <summary>
        /// Whether <paramref name="replay"/> was recorded before the Japanese space join: its first
        /// extended CONFIG frame does not carry extended bit 8, or it has none.
        /// </summary>
        public static bool LegacyJapaneseSpacesFor(Replay replay)
            => replay.Frames.OfType<TypeBeatReplayFrame>().FirstOrDefault(f => f.IsConfigExtended)?.JapaneseInputEra3 != true;

        /// <summary>
        /// Whether <paramref name="replay"/> was recorded before the authored reading era: its first extended
        /// CONFIG frame does not carry extended bit 16, or it has none.
        /// </summary>
        public static bool LegacyJapaneseReadingsFor(Replay replay)
            => replay.Frames.OfType<TypeBeatReplayFrame>().FirstOrDefault(f => f.IsConfigExtended)?.JapaneseAuthoredReadings != true;

        public void ApplyToBeatmap(IBeatmap beatmap)
        {
            string? language = LanguageFor(beatmap);
            // The normal letter cells already contain the mapper's pronunciation, spaces and timing.
            bool useOriginalCells = !UsesPinyin(beatmap);

            foreach (var line in beatmap.HitObjects.OfType<TypeBeatHitObject>())
            {
                line.Polyglot = useOriginalCells;
                line.PolyglotLanguage = language;
                line.LegacyJapaneseSpaces = LegacyJapaneseSpaces;
                line.LegacyJapaneseReadings = LegacyJapaneseReadings;
                line.LegacyJapaneseAlignment = LegacyJapaneseAlignment;
                line.LegacyJapaneseSyllables = LegacyJapaneseSyllables;
            }
        }
    }
}

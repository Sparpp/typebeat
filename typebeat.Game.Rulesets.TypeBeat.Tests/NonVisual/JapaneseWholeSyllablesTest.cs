// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Replays;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Replays;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Scoring;
using typebeat.Game.Scoring.Legacy;
using typebeat.Game.Tests.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The reading of a Japanese word is divided over its characters between syllables: 今日 cut き and ょう
    /// refused "kyou" at the y and counted two mistakes.
    /// </summary>
    [TestFixture]
    public class JapaneseWholeSyllablesTest
    {
        [TestCase("今日", "きょう", "きょ|う", "き|ょう")]
        [TestCase("距離", "きょり", "きょ|り", "き|ょり")]
        [TestCase("狩人", "かりゅうど", "か|りゅうど", "かり|ゅうど")]
        [TestCase("化粧", "けしょう", "け|しょう", "けし|ょう")]
        [TestCase("釈迦", "しゃか", "しゃ|か", "し|ゃか")]
        [TestCase("阿修羅", "あしゅら", "あ|しゅ|ら", "あし|ゅ|ら")]
        [TestCase("小夜", "しょ", "", "し|ょ")]
        public void AReadingIsCutBetweenSyllables(string surface, string reading, string now, string before)
        {
            Assert.That(string.Join('|', JapaneseCharacterReadings.Split(surface, reading, legacySyllables: true)), Is.EqualTo(before));
            Assert.That(string.Join('|', JapaneseCharacterReadings.Split(surface, reading)), Is.EqualTo(now));
            Assert.That(string.Join('|', JapaneseCharacterReadings.Split(surface, reading, legacySyllables: true)), Is.EqualTo(before), "each has its own cache entry");
        }

        /// <summary>A division between syllables stays as it was, and a small kana the lyric itself holds stays a character of its own.</summary>
        [TestCase("衝撃", "しょうげき", "しょ|うげき")]
        [TestCase("少女", "しょうじょ", "しょう|じょ")]
        [TestCase("学校", "がっこう", "がっ|こう")]
        [TestCase("じゃない", "じゃない", "じ|ゃ|な|い")]
        [TestCase("ジャズ", "じゃず", "じ|ゃ|ず")]
        public void AReadingAlreadyCutBetweenSyllablesIsKept(string surface, string reading, string cut)
        {
            Assert.That(string.Join('|', JapaneseCharacterReadings.Split(surface, reading, legacySyllables: true)), Is.EqualTo(cut));
            Assert.That(string.Join('|', JapaneseCharacterReadings.Split(surface, reading)), Is.EqualTo(cut));
        }

        [TestCase("今日", "kyou", "kyou")]
        [TestCase("距離", "kyori", "kyori")]
        [TestCase("狩人", "karyuudo", "karyuudo")]
        [TestCase("化粧", "keshou", "keshou")]
        [TestCase("化粧", "keshou", "kesyou")]
        [TestCase("釈迦", "shaka", "shaka")]
        [TestCase("釈迦", "shaka", "syaka")]
        [TestCase("釈迦めく", "shakameku", "shakameku")]
        [TestCase("釈迦めく", "shakameku", "syakameku")]
        [TestCase("阿修羅", "ashura", "ashura")]
        [TestCase("阿修羅", "ashura", "asyura")]
        [TestCase("花鳥風月", "kachoufuugetsu", "kachoufuugetsu")]
        [TestCase("花鳥風月", "kachoufuugetsu", "katyouhuugetu")]
        [TestCase("衝撃", "shougeki", "syougeki")]
        [TestCase("100年", "hyakunen", "hyakunenn")]
        [TestCase("10年", "juunen", "juunenn")]
        [TestCase("10年", "juunen", "zyuunenn")]
        [TestCase("24時間", "nijuuyojikan", "nijuuyojikann")]
        [TestCase("24時間", "nijuuyojikan", "nizyuuyozikann")]
        [TestCase("365日", "sanbyakurokujuugonichi", "sanbyakurokujuugonichi")]
        [TestCase("365日", "sanbyakurokujuugonichi", "sannbyakurokuzyuugoniti")]
        [TestCase("99回", "kyuujuukyuukai", "kyuujuukyuukai")]
        [TestCase("99回", "kyuujuukyuukai", "kyuuzyuukyuukai")]
        [TestCase("運命じゃない人", "sadamejanaihito", "sadamejanaihito")]
        [TestCase("運命じゃない人", "sadamejanaihito", "sadamezyanaihito")]
        public void TheWordIsTypedWithoutAMistake(string original, string romaji, string typed)
        {
            var engine = create(lyricLine(original, romaji));
            type(engine, typed);

            Assert.That(engine.Mistypes, Is.Zero);
            Assert.That(engine.Lines[0].Cells.Select(c => c.State), Is.All.EqualTo(CellState.Correct));
        }

        /// <summary>A word of fewer syllables than characters is typed as one.</summary>
        [TestCase("小夜", "しょ", "sho")]
        [TestCase("100度", "ひゃくど", "hyakudo")]
        public void AWordThatCannotBeDividedStaysWhole(string original, string reading, string romaji)
        {
            var source = lyricLine(original, romaji);
            var group = JapaneseInputPlan.Create(original, source, characterTiming: true).At(0)!;
            Assert.That((group.StartCell, group.EndCellExclusive, group.Reading), Is.EqualTo((0, original.Length, reading)));

            var engine = create(source);
            type(engine, romaji);
            Assert.That(engine.Mistypes, Is.Zero);
            Assert.That(engine.Lines[0].Cells.Select(c => c.State), Is.All.EqualTo(CellState.Correct));
        }

        /// <summary>
        /// A mapper's reading fits kanji its syllables cannot be divided over, so a word missing its original
        /// still gets those kanji, and never kana that read otherwise.
        /// </summary>
        [TestCase("小夜", "小夜")]
        [TestCase("小よ", null)]
        public void ACaptionWordThatCannotBeDividedKeepsItsRomaji(string missing, string? recovered)
        {
            var line = new LyricLine
            {
                RawText = "sho no", Original = missing + "の", StartTime = 0, EndTime = 6000, SingEndTime = 5000,
                Units = new[]
                {
                    new TimedUnit { Text = "sho", StartTime = 1000, EndTime = 2000 },
                    new TimedUnit { Text = "no", Original = "の", StartTime = 3000, EndTime = 4000 },
                },
            };

            var unit = JapaneseCaption.Resolve(line).Units[0];
            Assert.That((unit.Text, unit.Original), Is.EqualTo(recovered == null ? (string.Empty, missing) : ("sho", recovered)));
        }

        /// <summary>
        /// The value survives the frame's stored form. A frame written before it has none, and a run keeps the
        /// division it was played on, on its own maximum.
        /// </summary>
        [TestCase(0, true, "kilyou", 6)]
        [TestCase(1, false, "kyou", 4)]
        public void AStoredReplayKeepsTheDivisionItWasPlayedOn(int value, bool legacy, string typed, int maximum)
        {
            var replay = stored(value, typed);

            var (stamped, mod) = polyglotMap(lyricLine("今日", "kyou"), replay);
            Assert.That(mod.LegacyJapaneseSyllables, Is.EqualTo(legacy));
            Assert.That(mod.LegacyJapaneseAlignment, Is.False);
            Assert.That(minimumInputs(stamped), Is.EqualTo(maximum), "the player's build");
            var account = TypeBeatReplayScorer.Score(stamped, new Mod[] { mod }, replay, TypoRule.Deferred, ComboRestoreRule.OnFix);
            Assert.That((account.MaxCombo, account.Statistics.GetValueOrDefault(HitResult.Miss)), Is.EqualTo((maximum, 0)));

            var (live, polyglot) = polyglotMap(lyricLine("今日", "kyou"));
            Assert.That(minimumInputs(live), Is.EqualTo(4));
            account = TypeBeatReplayScorer.Score(live, new Mod[] { polyglot }, replay, TypoRule.Deferred, ComboRestoreRule.OnFix);
            Assert.That(account.MaximumStatistics[HitResult.Great], Is.EqualTo(maximum), "the headless scorer's restamp");
            Assert.That((account.MaxCombo, account.Statistics.GetValueOrDefault(HitResult.Miss)), Is.EqualTo((maximum, 0)));
        }

        /// <summary>A replay with no alignment frame at all is older still, and is divided the older way too.</summary>
        [Test]
        public void AReplayWithoutTheAlignmentFrameKeepsTheOldDivision()
        {
            var replay = stored(1, "kyou");
            replay.Frames.RemoveAll(f => ((TypeBeatReplayFrame)f).Character == TypeBeatReplayFrame.JAPANESE_ALIGNMENT);
            var (map, mod) = polyglotMap(lyricLine("今日", "kyou"), replay);

            Assert.That((mod.LegacyJapaneseAlignment, mod.LegacyJapaneseSyllables), Is.EqualTo((true, true)));
            Assert.That(minimumInputs(map), Is.EqualTo(6));
            Assert.That(TypingLine.ForMods(lyricLine("今日", "kyou"), false, true, "japanese", japaneseCharacterTiming: true, legacyJapaneseAlignment: true)
                                  .JapaneseInput!.At(0)!.Reading, Is.EqualTo("き"));
        }

        [Test]
        public void TheValueSurvivesAReplayFile()
        {
            var (map, polyglot) = polyglotMap(lyricLine("今日", "kyou"));
            var score = new Score
            {
                ScoreInfo = new ScoreInfo
                {
                    Ruleset = new TypeBeatRuleset().RulesetInfo, BeatmapInfo = map.BeatmapInfo, User = new APIUser { Username = "Player" }, Mods = new Mod[] { polyglot },
                    Date = new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero),
                },
                Replay = stored(1, "kyou"),
            };
            using var stream = new MemoryStream();
            new LegacyScoreEncoder(score, map).Encode(stream, leaveOpen: true);
            stream.Position = 0;

            var read = new SingleBeatmapDecoder(new TestWorkingBeatmap(map)).Parse(stream).Replay.Frames.Cast<TypeBeatReplayFrame>().ToArray();
            Assert.That(read.Where(f => f.Character == TypeBeatReplayFrame.JAPANESE_ALIGNMENT).Select(f => f.JapaneseAlignmentEra), Is.EqualTo(new[] { 1 }));
            Assert.That(string.Concat(read.Where(f => f.Character >= ' ').Select(f => f.Character)), Is.EqualTo("kyou"));
        }

        [TestCase("今日", "kyou", "kyou")]
        [TestCase("釈迦めく", "shakameku", "syakameku")]
        [TestCase("阿修羅", "ashura", "asyura")]
        [TestCase("花鳥風月", "kachoufuugetsu", "katyouhuugetu")]
        [TestCase("99回", "kyuujuukyuukai", "kyuujuukyuukai")]
        public void AutoplayGetsEveryKeyRight(string original, string romaji, string typed)
        {
            var (map, polyglot) = polyglotMap(lyricLine(original, romaji));
            var replay = new TypeBeatAutoGenerator(map, authoredSyllablesOnly: true, alignSubdivisionTargets: true).Generate();

            Assert.That(replay.Frames.Cast<TypeBeatReplayFrame>().Count(f => f.JapaneseWholeSyllables), Is.EqualTo(1));
            Assert.That(replay.Frames.Cast<TypeBeatReplayFrame>().Count(f => f.Character >= ' '), Is.EqualTo(typed.Length));

            var account = TypeBeatReplayScorer.Score(map, new Mod[] { polyglot }, replay, TypoRule.Deferred, ComboRestoreRule.OnFix);
            Assert.That(account.Accuracy, Is.EqualTo(1));
            Assert.That(account.MaxCombo, Is.EqualTo(typed.Length));
        }

        /// <summary>Each character after the first of a word typed whole adds one judgement to the first one's keys.</summary>
        [Test]
        public void AutoplayTypesAWholeWordWithoutAMiss()
        {
            var (map, polyglot) = polyglotMap(lyricLine("小夜", "sho"));
            var replay = new TypeBeatAutoGenerator(map, authoredSyllablesOnly: true, alignSubdivisionTargets: true).Generate();
            var account = TypeBeatReplayScorer.Score(map, new Mod[] { polyglot }, replay, TypoRule.Deferred, ComboRestoreRule.OnFix);

            Assert.That(minimumInputs(map), Is.EqualTo(4));
            Assert.That((account.MaxCombo, account.Statistics.GetValueOrDefault(HitResult.Miss)), Is.EqualTo((4, 0)));
        }

        private static int minimumInputs(Beatmap map)
            => map.HitObjects.OfType<TypeBeatHitObject>().Single().NestedHitObjects.OfType<TypeBeatCharObject>().Where(c => c.Phase == 0).Sum(c => c.MinimumRomajiInputs);

        /// <summary>A run whose alignment frame carried <paramref name="value"/>, read back from its stored form.</summary>
        private static Replay stored(int value, string typed)
        {
            var frames = new[]
            {
                TypeBeatReplayFrame.CreateConfigFrame(1000, true, spaceSkipsWord: true),
                TypeBeatReplayFrame.CreateExtendedConfigFrame(1000, inputEra2: true, authoredSyllablesOnly: true, japaneseRomajiInput: true, japaneseInputEra2: true, japaneseInputEra3: true,
                    japaneseCharacterTiming: true, japaneseInputScoring: true, japaneseKanaInput: true, japaneseAuthoredReadings: true),
                new TypeBeatReplayFrame(1000, TypeBeatReplayFrame.JAPANESE_ALIGNMENT) { JapaneseAlignmentEra = value },
            }.Concat(typed.Select((c, i) => new TypeBeatReplayFrame(1100 + 100 * i, c)));

            var replay = new Replay();
            foreach (var frame in frames)
            {
                var decoded = new TypeBeatReplayFrame { Time = frame.Time };
                decoded.FromLegacy(frame.ToLegacy(new Beatmap()), new Beatmap());
                replay.Frames.Add(decoded);
            }
            return replay;
        }

        private static LyricLine lyricLine(string original, string romaji) => new LyricLine
        {
            RawText = romaji, Original = original, StartTime = 0, EndTime = 9000, SingEndTime = 8000,
            Units = new[] { new TimedUnit { Text = romaji, Original = original, StartTime = 1000, EndTime = 8000 } },
        };

        private static (Beatmap Map, TypeBeatModPolyglot Mod) polyglotMap(LyricLine line, Replay? stored = null)
        {
            var map = OriginalTextFormatTest.BuildBeatmap(new[] { line });
            map.BeatmapInfo.Metadata.Language = BeatmapLanguage.Japanese;
            var polyglot = new TypeBeatModPolyglot();
            if (stored != null)
                polyglot.ApplyToStoredReplay(stored);
            polyglot.ApplyToBeatmap(map);
            foreach (var hit in map.HitObjects)
                hit.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty());
            return (map, polyglot);
        }

        private static void type(TypingEngine engine, string keys)
        {
            for (int i = 0; i < keys.Length; i++)
                engine.ProcessKey(keys[i], 1100 + 100 * i);
        }

        private static TypingEngine create(LyricLine line)
        {
            var engine = new TypingEngine(new LyricBeatmap
            {
                Metadata = new LyricBeatmapMetadata { Artist = "A", Title = "T", AudioFileName = "a.mp3", FolderPath = string.Empty },
                Granularity = TimingGranularity.Word,
                Lines = new[] { line },
            }, polyglot: true, polyglotLanguage: "japanese")
            {
                SpaceSkipsWord = true, InputEra2 = true, AuthoredSyllablesOnly = true,
            };
            engine.Update(1000);
            return engine;
        }

        private sealed class SingleBeatmapDecoder(WorkingBeatmap beatmap) : LegacyScoreDecoder
        {
            protected override Ruleset GetRuleset(int rulesetId) => new TypeBeatRuleset();

            protected override WorkingBeatmap GetBeatmap(string md5Hash) => beatmap;
        }
    }
}

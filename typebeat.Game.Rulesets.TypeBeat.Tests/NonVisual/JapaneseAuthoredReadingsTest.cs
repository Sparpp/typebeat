// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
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

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Extended replay bit 16: a Japanese Polyglot word's reading spells the mapper's romaji. The dictionary
    /// reads the whole line, which can join two of the mapper's words into one compound or read a kanji
    /// differently in context, and the reading the player had to type (and autoplay typed) then disagreed
    /// with the romaji the mapper wrote, with nothing in the editor to change it.
    /// </summary>
    [TestFixture]
    public class JapaneseAuthoredReadingsTest
    {
        /// <summary>
        /// The reported lines: 力持ち read as the compound 力持 left 持 read on its own as じ under "mochi",
        /// 顔出して read as 顔出 left 出 read as いずる under "dashite", and a repeated 力もち read its second
        /// 力 as りょく under "chikara". Without the era each keeps the reading older replays were played on.
        /// </summary>
        [TestCase("力 持ち", "chikara mochi", 1, "も", "じ")]
        [TestCase("顔 出して", "kao dashite", 1, "だ", "いずる")]
        [TestCase("力 もち 力 もち", "chikara mochi chikara mochi", 3, "ちから", "りょく")]
        public void TheReadingSpellsTheMappersRomaji(string original, string romaji, int cell, string authored, string legacy)
        {
            var source = lyricLine(original, romaji);
            string text = original.Replace(" ", string.Empty);

            Assert.That(JapaneseInputPlan.Create(text, source).At(cell)!.Reading, Is.EqualTo(authored));
            Assert.That(JapaneseInputPlan.Create(text, source, authoredReadings: false).At(cell)!.Reading, Is.EqualTo(legacy));
        }

        [Test]
        public void AReadingThatAlreadySpellsTheRomajiIsKept()
        {
            var source = lyricLine("明日 と", "ashita to");

            Assert.That(JapaneseInputPlan.Create("明日と", source).At(0)!.Reading, Is.EqualTo("あした"));
            Assert.That(JapaneseInputPlan.Create("明日と", lyricLine("明日 と", "asu to")).At(0)!.Reading, Is.EqualTo("あす"), "and a different romaji is still read");
        }

        /// <summary>
        /// The romaniser spells a long vowel mark out (カレー as "karee") where typed input takes "-", so a word
        /// whose romaji was written by the romaniser keeps the dictionary's parts, and "-" still types the mark.
        /// </summary>
        [Test]
        public void ARomanisedLongVowelKeepsTheDictionaryParts()
        {
            var source = lyricLine("月とカレー", "tsukitokaree");

            Assert.That(JapaneseInputPlan.Create("月とカレー", source).Groups.Select(g => g.Reading),
                Is.EqualTo(JapaneseInputPlan.Create("月とカレー", source, authoredReadings: false).Groups.Select(g => g.Reading)));
            Assert.That(JapaneseInputPlan.Create("月とカレー", source).Groups.Select(g => g.Reading), Has.None.Contains("え"));
        }

        /// <summary>
        /// Punctuation in the mapper's romaji is no part of the reading: with it compared, the word below matched
        /// nothing and its kanji, kana and long vowel mark all went under one reading made from the romaji.
        /// </summary>
        [TestCase("違うがー", "chigaugaa?")]
        [TestCase("重すぎるっつーの", "omosugiruttsuuno!")]
        public void PunctuationInTheRomajiKeepsTheDictionaryParts(string original, string romaji)
        {
            var groups = JapaneseInputPlan.Create(original, lyricLine(original, romaji)).Groups;

            Assert.That(groups.Select(g => g.Reading), Is.EqualTo(JapaneseInputPlan.Create(original, lyricLine(original, romaji.TrimEnd('?', '!'))).Groups.Select(g => g.Reading)));
            Assert.That(groups.Select(g => g.Reading), Has.Member("ー"));
        }

        [TestCase(true, "chikara", "mochi")]
        [TestCase(false, "chikara", "jichi")]
        public void TheEngineTypesThePlanOfItsEra(bool era, string first, string second)
        {
            var engine = create(lyricLine("力 持ち", "chikara mochi"));
            engine.JapaneseAuthoredReadings = era;

            foreach (var (c, time) in keys(first, second))
                Assert.That(engine.ProcessKey(c, time), Is.True, c.ToString());

            Assert.That(engine.Lines[0].Cells.Select(c => c.State), Is.All.EqualTo(CellState.Correct));
            Assert.That(engine.Mistypes, Is.Zero);
        }

        /// <summary>
        /// A replay whose extended frame lacks bit 16 re-derives the readings it was played on, and one that
        /// carries it the mapper's.
        /// </summary>
        [TestCase(true, "chikara", "mochi")]
        [TestCase(false, "chikara", "jichi")]
        public void AReplayReDerivesThePlanOfItsEra(bool era, string first, string second)
        {
            var extended = TypeBeatReplayFrame.CreateExtendedConfigFrame(0, inputEra2: true, authoredSyllablesOnly: true, japaneseRomajiInput: true, japaneseWordTiming: true,
                japaneseInputEra2: true, japaneseInputEra3: true, japaneseCharacterTiming: true, japaneseInputScoring: true, japaneseKanaInput: true, japaneseAuthoredReadings: era);
            var decoded = new TypeBeatReplayFrame { Time = 0 };
            decoded.FromLegacy(extended.ToLegacy(new Beatmap()), new Beatmap());
            var frames = new ReplayFrame[] { TypeBeatReplayFrame.CreateConfigFrame(0, true, spaceSkipsWord: true), decoded }
                         .Concat(keys(first, second).Select(k => (ReplayFrame)new TypeBeatReplayFrame(k.Time, k.Character)))
                         .ToArray();

            var engine = create(lyricLine("力 持ち", "chikara mochi"));
            ReplayEngineFeed.RebuildTo(engine, frames, 5000);

            Assert.Multiple(() =>
            {
                Assert.That(engine.JapaneseAuthoredReadings, Is.EqualTo(era));
                Assert.That(engine.Lines[0].Cells.Select(c => c.State), Is.All.EqualTo(CellState.Correct));
                Assert.That(engine.Mistypes, Is.Zero);
            });
        }

        [Test]
        public void AutoplayTypesTheMappersRomajiAndCarriesTheEra()
        {
            var (map, polyglot) = polyglotMap(lyricLine("顔 出して", "kao dashite"));
            var replay = new TypeBeatAutoGenerator(map, authoredSyllablesOnly: true, alignSubdivisionTargets: true).Generate();

            Assert.That(replay.Frames.OfType<TypeBeatReplayFrame>().Where(f => f.IsConfigExtended).Select(f => f.JapaneseAuthoredReadings), Is.Not.Empty.And.All.EqualTo(true));
            Assert.That(new string(replay.Frames.OfType<TypeBeatReplayFrame>().Where(f => !f.IsConfig && !f.IsConfigExtended).Select(f => f.Character).ToArray()), Is.EqualTo("kaodasite"));

            var account = TypeBeatReplayScorer.Score(map, new Mod[] { polyglot }, replay, TypoRule.Deferred, ComboRestoreRule.OnFix);
            Assert.That(account.Accuracy, Is.EqualTo(1));
            Assert.That(account.MaxCombo, Is.EqualTo(9), "kao, da, si, te");
        }

        /// <summary>
        /// The readings set each character's minimum romaji inputs, and swapping the era lays them (and the
        /// end target a reading of more than two inputs gets) exactly as a build in that era does.
        /// </summary>
        [Test]
        public void SwappingTheEraLaysTheInputsAndEndTargetsOfABuildInThatEra()
        {
            var source = lyricLine("顔 出して", "kao dashite");
            var line = TypingLine.ForMods(source, false, true, "japanese", japaneseCharacterTiming: true);
            var legacy = TypingLine.ForMods(source, false, true, "japanese", japaneseCharacterTiming: true, japaneseAuthoredReadings: false);
            var fresh = TypingLine.ForMods(source, false, true, "japanese", japaneseCharacterTiming: true);

            Assert.That(fresh.Cells[1].MinimumRomajiInputs, Is.EqualTo(2), "だ");
            Assert.That(fresh.Cells[1].EndTargetTime, Is.Null);
            Assert.That(legacy.Cells[1].MinimumRomajiInputs, Is.EqualTo(5), "いずる");
            Assert.That(legacy.Cells[1].EndTargetTime, Is.Not.Null);

            line.SetJapaneseAuthoredReadings(false);
            Assert.That(endpoints(line), Is.EqualTo(endpoints(legacy)));

            line.SetJapaneseAuthoredReadings(true);
            Assert.That(endpoints(line), Is.EqualTo(endpoints(fresh)));
        }

        /// <summary>
        /// A stored replay from before the era is scored on the minimum inputs it was played on: the player
        /// stamps the line objects from the replay before the beatmap is built, and the headless scorer
        /// restamps a playable built without it.
        /// </summary>
        [TestCase(false, 9)]
        [TestCase(true, 12)]
        public void AStoredReplayIsScoredOnTheReadingsOfItsEra(bool legacy, int maximum)
        {
            var replay = new Replay();
            replay.Frames.Add(TypeBeatReplayFrame.CreateConfigFrame(0, true, spaceSkipsWord: true));
            replay.Frames.Add(TypeBeatReplayFrame.CreateExtendedConfigFrame(0, inputEra2: true, japaneseRomajiInput: true, japaneseWordTiming: true, japaneseInputEra2: true,
                japaneseInputEra3: true, japaneseCharacterTiming: true, japaneseInputScoring: true, japaneseKanaInput: true, japaneseAuthoredReadings: !legacy));

            var (stamped, mod) = polyglotMap(lyricLine("顔 出して", "kao dashite"), replay);
            Assert.That(stamped.HitObjects.OfType<TypeBeatHitObject>().Single().NestedHitObjects.OfType<TypeBeatCharObject>()
                               .Where(c => c.Phase == 0).Sum(c => c.MinimumRomajiInputs), Is.EqualTo(maximum), "the player's build");

            var (live, polyglot) = polyglotMap(lyricLine("顔 出して", "kao dashite"));
            var account = TypeBeatReplayScorer.Score(live, new Mod[] { polyglot }, replay, TypoRule.Deferred, ComboRestoreRule.OnFix);
            Assert.That(account.MaximumStatistics[HitResult.Great], Is.EqualTo(maximum), "the headless scorer's restamp");
        }

        private static (int, double?)[] endpoints(TypingLine line) => line.Cells.Select(c => (c.MinimumRomajiInputs, c.EndTargetTime)).ToArray();

        /// <summary>Each word's keys, typed inside its own sung span.</summary>
        private static (char Character, double Time)[] keys(params string[] words)
            => words.SelectMany((word, w) => word.Select((c, i) => (c, 1100 + 2000.0 * w + 100 * i))).ToArray();

        private static LyricLine lyricLine(string original, string romaji)
        {
            string[] words = romaji.Split(' ');
            string[] originals = original.Split(' ');
            return new LyricLine
            {
                RawText = romaji, Original = string.Concat(originals), StartTime = 0, EndTime = 1000 + 2000 * words.Length, SingEndTime = 800 + 2000 * words.Length,
                Units = words.Select((word, i) => new TimedUnit { Text = word, Original = originals[i], StartTime = 1000 + 2000 * i, EndTime = 2800 + 2000 * i }).ToArray(),
            };
        }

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
    }
}

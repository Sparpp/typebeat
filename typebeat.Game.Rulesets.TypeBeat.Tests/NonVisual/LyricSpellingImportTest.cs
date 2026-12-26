// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Import;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>How the importers and the editor's line box spell lyrics whose words the dictionary divides.</summary>
    [TestFixture]
    public class LyricSpellingImportTest
    {
        [SetUp]
        public void SetUp() => LyricBeatmapDecoder.Register();

        [TestCase("君と笑った日々", "kimi to warat ta hibi")]
        [TestCase("知っていた", "shit te i ta")]
        [TestCase("行っちゃった", "it chat ta")]
        [TestCase("待ってた", "mat te ta")]
        [TestCase("嬉しくって", "ureshikut te")]
        [TestCase("笑っ た", "wara ta")]
        [TestCase("今日もーいい", "kyou moo ii")]
        public void AWordThatEndsInASmallTsuKeepsTheConsonantItDoubles(string source, string text)
            => Assert.That(LyricOriginals.RomaniseLine(source, "japanese").Text, Is.EqualTo(text));

        [TestCase("当たり前の日々", "atarimae no hibi")]
        [TestCase("言い訳", "iiwake")]
        [TestCase("生まれ変わっても", "umarekawat te mo")]
        [TestCase("「話し言葉」、", "\"hanashikotoba\",")]
        [TestCase("木漏れ日", "komorebi")]
        [TestCase("気持ち良い", "kimochiyoi")]
        [TestCase("裏切り者", "uragirimono")]
        [TestCase("背負い投げ", "shoinage")]
        [TestCase("出会い頭", "deaigashira")]
        [TestCase("照る照る坊主を見た", "teruterubouzu o mi ta")]
        public void KanaBetweenKanjiKeepTheWordsReading(string source, string text)
        {
            var line = LyricOriginals.RomaniseLine(source, "japanese");
            Assert.That(line.AnyFlagged, Is.False);
            Assert.That(line.Text, Is.EqualTo(text));
        }

        [Test]
        public void SuchAWordCarriesTheSyllablesOfItsCharacters()
        {
            var word = JapaneseImport.Romanise("話し言葉", null, "japanese");
            Assert.That(word.MapSplits(new[] { 1, 2, 3 }), Is.EqualTo(new[] { (0, 4), (1, 7), (2, 11) }));

            var unit = ImportSyllables.Apply(new TimedUnit { Text = "atarimae", Original = "当たり前", StartTime = 0, EndTime = 1000 }, "japanese");
            Assert.That(SyllableSegments.SegmentTexts(unit.Text, unit.SyllableSplits), Is.EqualTo(new[] { "a", "ta", "ri", "mae" }));
        }

        [Test]
        public void EveryImportKeepsTheConsonantAndTheWordTimes()
        {
            string[] documents =
            {
                LyricMapImporter.SynthesizeTimingJsonFromEnhancedLrc("[00:01.00]<00:01.00>笑った<00:02.00>\n[00:05.00]\n", "japanese", out _)!,
                LyricMapImporter.SynthesizeTimingJsonFromTtml("<tt xmlns=\"http://www.w3.org/ns/ttml\" xml:lang=\"ja\"><body dur=\"9.000\"><div><p begin=\"1.000\" end=\"2.000\">"
                                                              + "<span begin=\"1.000\" end=\"1.600\">笑っ</span><span begin=\"1.600\" end=\"2.000\">た</span></p></div></body></tt>", language: "japanese")!,
                TimingJsonPostProcess.RomaniseLines("{\"version\":2,\"lines\":[{\"text\":\"笑った\",\"start_ms\":1000,\"end_ms\":2000,\"words\":[{\"text\":\"笑った\",\"start_ms\":1000,\"end_ms\":2000,\"syllables\":["
                                                    + "{\"text\":\"笑\",\"start_ms\":1000,\"end_ms\":1300},{\"text\":\"っ\",\"start_ms\":1300,\"end_ms\":1600},{\"text\":\"た\",\"start_ms\":1600,\"end_ms\":2000}]}]}]}", "japanese"),
            };

            foreach (string document in documents)
            {
                var line = load(document).First();
                Assert.That(line.RawText, Is.EqualTo("warat ta"));
                Assert.That(line.Original, Is.EqualTo("笑った"));
                Assert.That(line.Units.Select(u => u.Original), Is.EqualTo(new[] { "笑っ", "た" }));
                Assert.That(line.Units[0].StartTime, Is.EqualTo(1000));
                Assert.That(line.Units[1].EndTime, Is.EqualTo(2000));
            }
        }

        [Test]
        public void TheSyllablesOfSuchAWordStayLinkedToItsOriginal()
        {
            var word = ImportSyllables.Apply(new TimedUnit { Text = "wakat", Original = "分かっ", StartTime = 1000, EndTime = 2000 }, "japanese");
            Assert.That(SyllableSegments.SegmentTexts(word.Text, word.SyllableSplits), Is.EqualTo(new[] { "wa", "kat" }));

            const string plain = "{\"version\":2,\"lines\":[{\"text\":\"分かった\",\"start_ms\":1000,\"end_ms\":3000,\"words\":[{\"text\":\"分かった\",\"start_ms\":1000,\"end_ms\":3000}]}]}";
            const string sung = "{\"version\":2,\"lines\":[{\"text\":\"分かった\",\"start_ms\":1000,\"end_ms\":3000,\"words\":[{\"text\":\"分かった\",\"start_ms\":1000,\"end_ms\":3000,\"syllables\":["
                                + "{\"text\":\"分\",\"start_ms\":1000,\"end_ms\":1500},{\"text\":\"かっ\",\"start_ms\":1500,\"end_ms\":2500},{\"text\":\"た\",\"start_ms\":2500,\"end_ms\":3000}]}]}]}";

            foreach (string document in new[] { plain, sung })
            {
                var line = load(ImportSyllables.ApplyToTimingJson(TimingJsonPostProcess.RomaniseLines(document, "japanese"), "japanese")).Single();
                Assert.That(line.RawText, Is.EqualTo("wakat ta"), document);
                Assert.That(SyllableSegments.SegmentTexts("wakat", line.Units[0].SyllableSplits), Is.EqualTo(new[] { "wa", "kat" }), document);
                Assert.That(TypeBeatEditorOperations.OriginalPipeDisplayText(line, "japanese"), Does.StartWith("分|かっ"), document);
            }
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void PolyglotReadsBothSpellingsAlike(bool wordTiming, bool characterTiming)
        {
            var before = PolyglotLine.Derive(line(("wara", "笑っ"), ("ta", "た")), "japanese", wordTiming, characterTiming).Line;
            var after = PolyglotLine.Derive(line(("warat", "笑っ"), ("ta", "た")), "japanese", wordTiming, characterTiming).Line;

            Assert.That(after.RawText, Is.EqualTo(before.RawText));
            Assert.That(after.Units.Select(u => (u.Text, u.StartTime, u.EndTime)), Is.EqualTo(before.Units.Select(u => (u.Text, u.StartTime, u.EndTime))));
        }

        [TestCase("笑った顔", "warat ta kao")]
        [TestCase("笑った 顔", "warat ta kao")]
        public void TypingTheSameOriginalAgainInTheLineBoxKeepsTheWords(string again, string text)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Language = BeatmapLanguage.Japanese;
            var hitObject = new TypeBeatHitObject { StartTime = 1000, Granularity = TimingGranularity.Word, Line = line(("warat", "笑っ"), ("ta", "た"), ("kao", "顔")) };
            beatmap.HitObjects.Add(hitObject);
            var units = hitObject.Line.Units;

            TypeBeatEditorOperations.SetLineText(new EditorBeatmap(beatmap), hitObject, again);

            Assert.That(hitObject.Line.RawText, Is.EqualTo(text));
            Assert.That(hitObject.Line.Units.Select(u => (u.Text, u.Original, u.StartTime, u.EndTime)), Is.EqualTo(units.Select(u => (u.Text, u.Original, u.StartTime, u.EndTime))));
        }

        /// <summary>Play and stored replays read a saved map's lyric through these, so what they answer never changes.</summary>
        [Test]
        public void ASavedLyricIsReadAsBefore()
        {
            Assert.That(JapaneseReading.Segment("今日もー笑った", "japanese"), Is.EqualTo(new[] { "今日", "も", "ー", "笑っ", "た" }));
            Assert.That(LyricOriginals.RomaniseWord("笑っ", "japanese").Text, Is.EqualTo("wara"));
            Assert.That(LyricOriginals.RomaniseWord("話し言葉", "japanese").Text, Is.EqualTo("hanashikotobakotoba"));
        }

        private static IReadOnlyList<LyricLine> load(string timingJson)
        {
            Assert.That(TimingJsonLoader.TryParse(timingJson, out var lines), Is.True);
            return lines;
        }

        private static LyricLine line(params (string Text, string Original)[] words) => new LyricLine
        {
            RawText = string.Join(' ', words.Select(w => w.Text)),
            Original = string.Concat(words.Select(w => w.Original)),
            StartTime = 1000,
            EndTime = 9000,
            SingEndTime = 1000 + words.Length * 1000,
            Units = words.Select((w, i) => new TimedUnit { Text = w.Text, Original = w.Original, StartTime = 1000 + i * 1000, EndTime = 2000 + i * 1000 }).ToArray(),
        };
    }
}

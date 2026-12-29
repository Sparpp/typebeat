// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Import;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.ImportLyrics;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Backlog 330, the IMPORTER half: non-Latin lyrics are romanised instead of deleted, the source
    /// is kept as the original, the language is detected and offered, a source's own transliteration
    /// is preferred, syllable cuts are carried through the romaniser's units, and words the romaniser
    /// cannot spell import flagged (saved, listed, never submitted).
    /// </summary>
    [TestFixture]
    public class OriginalTextImportTest
    {
        private string tempRoot = null!;

        [SetUp]
        public void SetUp()
        {
            LyricBeatmapDecoder.Register();
            tempRoot = Path.Combine(Path.GetTempPath(), "typebeat_original_text_test", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                Directory.Delete(tempRoot, true);
            }
            catch
            {
                // best effort
            }
        }

        private static IReadOnlyList<LyricLine> load(string? timingJson)
        {
            Assert.That(timingJson, Is.Not.Null);
            Assert.That(TimingJsonLoader.TryParse(timingJson!, out var lines), Is.True);
            return lines;
        }

        private (LyricImportResult Result, Beatmap Beatmap, string Osu) package(string timingJson, string? language)
        {
            string audioPath = Path.Combine(tempRoot, "A - B.mp3");
            File.WriteAllText(audioPath, "fake audio");

            string oszPath = Path.Combine(tempRoot, Guid.NewGuid().ToString("N") + ".osz");
            var result = OszPackager.PackageOsz(oszPath, "A", "B", audioPath, timingJson, "unused", language: language);
            Assert.That(result.Success, Is.True, result.Error);

            using var archive = ZipFile.OpenRead(oszPath);
            using var reader = new StreamReader(archive.Entries.Single(e => e.FullName.EndsWith(".osu", StringComparison.OrdinalIgnoreCase)).Open());
            string osu = reader.ReadToEnd();

            return (result, OriginalTextFormatTest.Decode(osu), osu);
        }

        #region Russian LRC

        private const string russian_lrc = "[00:01.00]Расцветали яблони и груши\n[00:05.00]Поплыли туманы над рекой\n[00:09.00]\n";

        [Test]
        public void ARussianLrcImportsRomanisedWithItsOriginals()
        {
            string? language = LyricOriginals.DetectLanguage(new[] { russian_lrc });
            Assert.That(language, Is.EqualTo("russian"));

            var lines = load(LyricMapImporter.SynthesizeTimingJsonFromLrc(russian_lrc, language));

            Assert.That(lines.Select(l => l.RawText), Is.EqualTo(new[] { "Rastsvetali yabloni i grushi", "Poplyli tumany nad rekoy" }));
            Assert.That(lines[0].Original, Is.EqualTo("Расцветали яблони и груши"));
            Assert.That(lines[0].Units.Select(u => u.Original), Is.EqualTo(new[] { "Расцветали", "яблони", "и", "груши" }));
            Assert.That(lines[1].Units.Select(u => u.Original), Is.EqualTo(new[] { "Поплыли", "туманы", "над", "рекой" }));
            Assert.That(lines.SelectMany(l => l.UnromanisedWords), Is.Empty);

            // Timed exactly as the romanised text alone would be: an original never moves a time.
            var plain = load(LyricMapImporter.SynthesizeTimingJsonFromLrc("[00:01.00]Rastsvetali yabloni i grushi\n[00:05.00]Poplyli tumany nad rekoy\n[00:09.00]\n"));
            Assert.That(lines[0].Units.Select(u => u.StartTime), Is.EqualTo(plain[0].Units.Select(u => u.StartTime)));
            Assert.That(lines[0].SingEndTime, Is.EqualTo(plain[0].SingEndTime));
        }

        [Test]
        public void TheDetectedLanguageIsOfferedAsTheMapsLanguage()
        {
            var (result, beatmap, osu) = package(LyricMapImporter.SynthesizeTimingJsonFromLrc(russian_lrc, "russian")!, "russian");

            Assert.That(osu, Does.Contain("Language:russian"));
            Assert.That(beatmap.Metadata.Language, Is.EqualTo(BeatmapLanguage.Russian));
            Assert.That(result.Notice, Is.Null, "nothing was left unromanised");
            Assert.That(LyricOriginals.HasOriginals(beatmap), Is.True);

            // A language the list lacks is offered as Other, and a map with no originals gets none.
            Assert.That(LyricOriginals.OfferedLanguage("greek"), Is.EqualTo(BeatmapLanguage.Other));
            var (_, _, english) = package(LyricMapImporter.SynthesizeTimingJsonFromLrc("[00:01.00]hello world\n[00:03.00]\n")!, null);
            Assert.That(english, Does.Not.Contain("Language:"));
            Assert.That(english, Does.Not.Contain("original"));
        }

        [TestCase("Расцветали яблони", "russian")]
        [TestCase("Ще не вмерла України", "ukrainian")]
        [TestCase("Ђурђевдан је", "serbian")]
        [TestCase("さくら さくら 桜", "japanese")]
        [TestCase("我爱你", "chinese")]
        [TestCase("사랑해", "korean")]
        [TestCase("Καλημέρα κόσμε", "greek")]
        [TestCase("hello café", null)]
        public void TheLanguageIsDetectedFromTheScript(string text, string? expected)
            => Assert.That(LyricOriginals.DetectLanguage(new[] { text }), Is.EqualTo(expected));

        #endregion

        #region Japanese TTML

        private const string japanese_ttml =
            "<tt xmlns=\"http://www.w3.org/ns/ttml\" xmlns:itunes=\"http://music.apple.com/lyric-ttml-internal\" itunes:timing=\"Word\" xml:lang=\"ja\">"
            + "<head><metadata><iTunesMetadata xmlns=\"http://music.apple.com/lyric-ttml-internal\"><transliterations><transliteration xml:lang=\"ja-Latn\">"
            + "<text for=\"L1\"><span xmlns=\"http://www.w3.org/ns/ttml\" begin=\"1.000\" end=\"1.600\">sakura</span> <span xmlns=\"http://www.w3.org/ns/ttml\" begin=\"1.600\" end=\"2.400\">sakura</span></text>"
            + "<text for=\"L2\"><span xmlns=\"http://www.w3.org/ns/ttml\" begin=\"3.000\" end=\"3.500\">kimi</span> <span xmlns=\"http://www.w3.org/ns/ttml\" begin=\"3.500\" end=\"4.000\">ga</span> <span xmlns=\"http://www.w3.org/ns/ttml\" begin=\"4.000\" end=\"5.000\">suki</span></text>"
            + "</transliteration></transliterations></iTunesMetadata></metadata></head>"
            + "<body dur=\"12.000\"><div>"
            // A kana line WITH a transliteration, word for word.
            + "<p begin=\"1.000\" end=\"2.400\" itunes:key=\"L1\"><span begin=\"1.000\" end=\"1.200\">さ</span><span begin=\"1.200\" end=\"1.400\">く</span><span begin=\"1.400\" end=\"1.600\">ら</span> <span begin=\"1.600\" end=\"2.400\">さくら</span></p>"
            // A kanji line written without spaces, whose transliteration is spaced: paired by time.
            + "<p begin=\"3.000\" end=\"5.000\" itunes:key=\"L2\"><span begin=\"3.000\" end=\"3.500\">君</span><span begin=\"3.500\" end=\"4.000\">が</span><span begin=\"4.000\" end=\"5.000\">好き</span></p>"
            // A katakana line with NO transliteration: the romaniser, with the source's syllables.
            + "<p begin=\"6.000\" end=\"7.000\"><span begin=\"6.000\" end=\"6.300\">コー</span><span begin=\"6.300\" end=\"6.600\">ヒ</span><span begin=\"6.600\" end=\"7.000\">ー</span></p>"
            // A kanji the romaniser cannot read, with no transliteration: flagged.
            + "<p begin=\"8.000\" end=\"9.000\"><span begin=\"8.000\" end=\"8.500\">鿿</span> <span begin=\"8.500\" end=\"9.000\">さくら</span></p>"
            + "</div></body></tt>";

        [Test]
        public void AJapaneseTtmlPrefersItsOwnTransliteration()
        {
            var lines = load(LyricMapImporter.SynthesizeTimingJsonFromTtml(japanese_ttml, language: "japanese"));
            Assert.That(lines.Count, Is.EqualTo(4));

            // Word for word: each transliterated word takes its source word as the original.
            Assert.That(lines[0].RawText, Is.EqualTo("sakura sakura"));
            Assert.That(lines[0].Units.Select(u => u.Original), Is.EqualTo(new[] { "さくら", "さくら" }));
            Assert.That(lines[0].Units.Select(u => u.StartTime), Is.EqualTo(new[] { 1000.0, 1600.0 }));
            Assert.That(lines[0].Original, Is.EqualTo("さくら さくら"));

            // The kanji line reads through the transliteration (the romaniser could not), paired by time.
            Assert.That(lines[1].RawText, Is.EqualTo("kimi ga suki"));
            Assert.That(lines[1].Units.Select(u => u.Original), Is.EqualTo(new[] { "君", "が", "好き" }));
            Assert.That(lines[1].Units.Select(u => u.StartTime), Is.EqualTo(new[] { 3000.0, 3500.0, 4000.0 }));
            Assert.That(lines[1].Original, Is.EqualTo("君が好き"));
            Assert.That(lines[1].UnromanisedWords, Is.Empty);
        }

        /// <summary>
        /// THE SYLLABLE MAPPING, the long-vowel rule: コー|ヒ|ー is "koohii" with ONE carried cut,
        /// "koo|hii": the cut before the lone ー is dropped and that syllable merges backward, so its
        /// time boundary (6600) goes with it.
        /// </summary>
        [Test]
        public void ARomanisedWordCarriesTheSourceSyllablesThroughTheUnits()
        {
            var line = load(LyricMapImporter.SynthesizeTimingJsonFromTtml(japanese_ttml, language: "japanese"))[2];

            Assert.That(line.RawText, Is.EqualTo("koohii"));
            Assert.That(line.Units.Single().Original, Is.EqualTo("コーヒー"));
            Assert.That(line.Units.Single().SyllableBoundaries, Is.EqualTo(new[] { 6300.0 }));
            Assert.That(line.Units.Single().SyllableSplits, Is.EqualTo(new[] { 3 }));
            Assert.That(SyllableSegments.SegmentTexts("koohii", line.Units.Single().SyllableSplits), Is.EqualTo(new[] { "koo", "hii" }));
        }

        [Test]
        public void AKanjiWithNoReadingImportsFlagged()
        {
            string timing = LyricMapImporter.SynthesizeTimingJsonFromTtml(japanese_ttml, language: "japanese")!;
            var line = load(timing)[3];

            Assert.That(line.RawText, Is.EqualTo("sakura"));
            Assert.That(line.Units.Single().Original, Is.EqualTo("さくら"));
            Assert.That(line.UnromanisedWords, Is.EqualTo(new[] { new UnromanisedWord(0, "鿿", 8000, 8500) }));

            var (result, beatmap, _) = package(timing, "japanese");

            Assert.That(result.Notice, Does.Contain("鿿"));
            Assert.That(beatmap.Metadata.Language, Is.EqualTo(BeatmapLanguage.Japanese));
            Assert.That(new TypeBeatRuleset().GetSubmissionRefusal(beatmap), Does.Contain("鿿"));
        }

        #endregion

        /// <summary>A word that needs no respelling keeps the syllables the aligner measured, whatever stands beside it.</summary>
        [TestCase("café")]
        [TestCase("coffee")]
        public void APlainWordKeepsItsMeasuredSyllablesBesideAnyOther(string other)
        {
            string timing = "{\"version\":2,\"lines\":[{\"text\":\"" + other + " hello\",\"start_ms\":1000,\"end_ms\":4000,\"words\":["
                            + "{\"text\":\"" + other + "\",\"start_ms\":1000,\"end_ms\":2000},"
                            + "{\"text\":\"hello\",\"start_ms\":2500,\"end_ms\":3000,\"syllables\":[{\"text\":\"hel\",\"start_ms\":2500,\"end_ms\":2700},{\"text\":\"lo\",\"start_ms\":2700,\"end_ms\":3000}]}]}]}";

            var word = load(TimingJsonPostProcess.RomaniseLines(timing, null)).Single().Units[1];

            Assert.That(word.Text, Is.EqualTo("hello"));
            Assert.That(word.SyllableBoundaries, Is.EqualTo(new[] { 2700.0 }));
        }

        #region Korean timing.json

        private const string korean_timing =
            "{\"version\":2,\"lines\":[{\"text\":\"사랑해 아리랑\",\"start_ms\":1000,\"end_ms\":3000,\"words\":["
            + "{\"text\":\"사랑해\",\"start_ms\":1000,\"end_ms\":2000,\"syllables\":[{\"text\":\"사\",\"start_ms\":1000,\"end_ms\":1300},{\"text\":\"랑\",\"start_ms\":1300,\"end_ms\":1600},{\"text\":\"해\",\"start_ms\":1600,\"end_ms\":2000}]},"
            + "{\"text\":\"아리랑\",\"start_ms\":2000,\"end_ms\":3000}]}]}";

        /// <summary>
        /// An aligner document in hangul: one block is one syllable and maps to a known Latin run
        /// (사 sa, 랑 rang, 해 hae), so the aligner's own syllables land at "sa|rang|hae".
        /// </summary>
        [Test]
        public void AKoreanTimingJsonImportsWithItsSyllablesCarried()
        {
            string romanised = TimingJsonPostProcess.RomaniseLines(korean_timing, LyricOriginals.DetectLanguage(new[] { korean_timing }));
            var line = load(romanised).Single();

            Assert.That(line.RawText, Is.EqualTo("saranghae arirang"));
            Assert.That(line.Original, Is.EqualTo("사랑해 아리랑"));
            Assert.That(line.Units.Select(u => u.Original), Is.EqualTo(new[] { "사랑해", "아리랑" }));
            Assert.That(line.Units[0].SyllableBoundaries, Is.EqualTo(new[] { 1300.0, 1600.0 }));
            Assert.That(line.Units[0].SyllableSplits, Is.EqualTo(new[] { 2, 6 }));
            Assert.That(SyllableSegments.SegmentTexts("saranghae", line.Units[0].SyllableSplits), Is.EqualTo(new[] { "sa", "rang", "hae" }));
            Assert.That(line.Units[1].StartTime, Is.EqualTo(2000));

            // The line key sits straight after the text, as every writer puts it.
            Assert.That(romanised, Does.Contain("\"text\":\"saranghae arirang\",\"original\":"));
        }

        [Test]
        public void ADocumentWithNothingToRomaniseIsReturnedVerbatim()
        {
            const string english = "{\"version\":2,\"lines\":[{\"text\":\"hello world\",\"start_ms\":1000,\"end_ms\":2000,\"words\":[{\"text\":\"hello\",\"start_ms\":1000,\"end_ms\":1500}]}]}";
            Assert.That(TimingJsonPostProcess.RomaniseLines(english, null), Is.SameAs(english));
        }

        /// <summary>
        /// THE SOKUON RULE on the aligner path: か|っ|た is "katta" cut "kat|ta", the lone っ merging
        /// BACKWARD (its cut dropped, the syllable before it taking its end).
        /// </summary>
        [Test]
        public void ALoneSokuonMergesIntoTheSyllableBeforeIt()
        {
            const string json = "{\"version\":2,\"lines\":[{\"text\":\"かった\",\"start_ms\":0,\"end_ms\":900,\"words\":["
                                + "{\"text\":\"かった\",\"start_ms\":0,\"end_ms\":900,\"syllables\":[{\"text\":\"か\",\"start_ms\":0,\"end_ms\":300},{\"text\":\"っ\",\"start_ms\":300,\"end_ms\":600},{\"text\":\"た\",\"start_ms\":600,\"end_ms\":900}]}]}]}";

            var unit = load(TimingJsonPostProcess.RomaniseLines(json, "japanese")).Single().Units.Single();

            Assert.That(unit.Text, Is.EqualTo("katta"));
            Assert.That(unit.SyllableBoundaries, Is.EqualTo(new[] { 600.0 }));
            Assert.That(SyllableSegments.SegmentTexts("katta", unit.SyllableSplits), Is.EqualTo(new[] { "kat", "ta" }));
        }

        #endregion

        #region Words the aligner could not hear

        private static string afterAligner(string json, string? language) => TimingJsonPostProcess.AfterAligner(json, language);

        private static string untimed(string text, double at) => $"{{\"text\":\"{text}\",\"start_ms\":{at},\"end_ms\":{at},\"untimed\":true,\"syllables\":[]}}";

        /// <summary>
        /// The aligner reads a to z only. It writes a line in any other script, or of freestyle letters, at 0 ms,
        /// which also left the line before it no time to be typed in.
        /// </summary>
        [Test]
        public void LinesTheAlignerCouldNotHearArePlacedBetweenTheLinesItTimed()
        {
            string json = "{\"version\":2,\"song_end_ms\":20000,\"lines\":["
                          + "{\"text\":\"hello world\",\"start_ms\":1000,\"end_ms\":2000,\"words\":[{\"text\":\"hello\",\"start_ms\":1000,\"end_ms\":1400},{\"text\":\"world\",\"start_ms\":1400,\"end_ms\":2000}]},"
                          + $"{{\"text\":\"사랑해 아리랑\",\"start_ms\":0,\"end_ms\":0,\"words\":[{untimed("사랑해", 2000)},{untimed("아리랑", 2000)}]}},"
                          + "{\"text\":\"good night\",\"start_ms\":5000,\"end_ms\":6000,\"words\":[{\"text\":\"good\",\"start_ms\":5000,\"end_ms\":5400},{\"text\":\"night\",\"start_ms\":5400,\"end_ms\":6000}]},"
                          + $"{{\"text\":\"&&&\",\"start_ms\":0,\"end_ms\":0,\"ref_ms\":8000,\"words\":[{untimed("&&&", 6000)}]}},"
                          + $"{{\"text\":\"안녕 baby\",\"start_ms\":10000,\"end_ms\":10500,\"words\":[{untimed("안녕", 6000)},{{\"text\":\"baby\",\"start_ms\":10000,\"end_ms\":10500}}]}}]}}";

            var lines = load(afterAligner(json, "korean"));

            Assert.That(lines.Select(l => l.RawText), Is.EqualTo(new[] { "hello world", "saranghae arirang", "good night", "&&&", "annyeong baby" }));
            Assert.That(lines.Select(l => l.StartTime), Is.EqualTo(new[] { 1000.0, 2000, 5000, 8000, 9300 }), "the fourth line sits on its own stamp");
            Assert.That(lines.All(l => l.EndTime > l.StartTime), "every line has a window");
            Assert.That(lines.Select(l => l.Estimated), Is.EqualTo(new[] { false, true, false, true, false }));
            Assert.That(lines[1].Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (2000.0, 3050.0), (3050, 4100) }));
            Assert.That(lines[4].Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (9300.0, 10000.0), (10000, 10500) }), "a word ahead of a timed one leads up to it");
            Assert.That(lines[0].Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (1000.0, 1400.0), (1400, 2000) }), "a timed word keeps its times");
        }

        /// <summary>Lines before the first word the aligner timed are sung just ahead of it, not at the start of the audio.</summary>
        [TestCase("")]
        [TestCase("\"ref_ms\":37000,")]
        public void LinesBeforeTheFirstTimedWordLeadUpToIt(string secondLineStamp)
        {
            string json = "{\"version\":2,\"song_end_ms\":60000,\"lines\":["
                          + $"{{\"text\":\"사랑해 아리랑\",\"start_ms\":0,\"end_ms\":0,\"words\":[{untimed("사랑해", 0)},{untimed("아리랑", 0)}]}},"
                          + $"{{\"text\":\"안녕\",\"start_ms\":0,\"end_ms\":0,{secondLineStamp}\"words\":[{untimed("안녕", 0)}]}},"
                          + "{\"text\":\"good night\",\"start_ms\":40000,\"end_ms\":41000,\"words\":[{\"text\":\"good\",\"start_ms\":40000,\"end_ms\":40400},{\"text\":\"night\",\"start_ms\":40400,\"end_ms\":41000}]}]}";

            var lines = load(afterAligner(json, "korean"));
            double second = secondLineStamp.Length == 0 ? 39300 : 37000;

            Assert.That(lines.Select(l => l.StartTime), Is.EqualTo(new[] { second - 2100, second, 40000 }));
            Assert.That(lines[0].Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (second - 2100, second - 1050), (second - 1050, second) }));
        }

        /// <summary>The aligner stretches a word over the voice up to the next one it knows, so the word between them has no room left.</summary>
        [Test]
        public void AWordTheAlignerCouldNotHearSharesTheWordStretchedOverIt()
        {
            string json = "{\"version\":2,\"song_end_ms\":20000,\"lines\":[{\"text\":\"hello 사랑 - baby\",\"start_ms\":1000,\"end_ms\":3500,\"words\":["
                          + $"{{\"text\":\"hello\",\"start_ms\":1000,\"end_ms\":3000}},{untimed("사랑", 3000)},{untimed("-", 3000)},{{\"text\":\"baby\",\"start_ms\":3000,\"end_ms\":3500}}]}}]}}";

            var units = load(afterAligner(json, "korean")).Single().Units;

            Assert.That(units.Select(u => u.Text), Is.EqualTo(new[] { "hello", "sarang", "-", "baby" }));
            Assert.That(units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (1000.0, 2429.0), (2429, 3000), (3000, 3000), (3000, 3500) }));
        }

        [Test]
        public void ADocumentWhoseUntimedWordsHoldNothingToTypeIsReturnedVerbatim()
        {
            string json = $"{{\"version\":2,\"lines\":[{{\"text\":\"oh -\",\"start_ms\":1000,\"end_ms\":2000,\"words\":[{{\"text\":\"oh\",\"start_ms\":1000,\"end_ms\":2000}},{untimed("-", 2000)}]}},"
                          + $"{{\"text\":\"...\",\"start_ms\":0,\"end_ms\":0,\"words\":[{untimed("...", 2000)}]}}]}}";

            Assert.That(afterAligner(json, null), Is.SameAs(json));
        }

        #endregion

        #region Aligned times kept

        /// <summary>The aligner writes one word per token, a lone symbol included, and the line text loses the symbol on decode.</summary>
        [Test]
        public void ALineWithALoneSymbolKeepsItsAlignedTimes()
        {
            const string json = "{\"version\":2,\"lines\":[{\"text\":\"♪ hello ♪ world\",\"start_ms\":1000,\"end_ms\":3000,\"words\":["
                                + "{\"text\":\"♪\",\"start_ms\":1000,\"end_ms\":1000,\"untimed\":true},{\"text\":\"hello\",\"start_ms\":1000,\"end_ms\":1400},"
                                + "{\"text\":\"♪\",\"start_ms\":1400,\"end_ms\":1400,\"untimed\":true},{\"text\":\"world\",\"start_ms\":2500,\"end_ms\":2900}]}]}";

            var line = load(afterAligner(json, null)).Single();

            Assert.That(line.RawText, Is.EqualTo("hello world"));
            Assert.That(line.Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (1000.0, 1400.0), (2500, 2900) }));

            // A bracketed word beside the symbol still becomes a backing vocal at its own time.
            var bracketed = load(afterAligner(json.Replace("hello", "(hello)"), null)).Single();
            Assert.That(bracketed.Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (2500.0, 2900.0) }));
            Assert.That(bracketed.BackingVocals, Is.EqualTo(new[] { new BackingVocal("hello", 1000, 1400) }));
        }

        /// <summary>Japanese is cut at its dictionary words, where a heart touching the last one becomes a word of its own.</summary>
        [Test]
        public void AJapaneseLineEndingInAHeartKeepsItsAlignedTimes()
        {
            const string json = "{\"version\":2,\"lines\":[{\"text\":\"君が好き♡\",\"start_ms\":1000,\"end_ms\":3000,\"words\":[{\"text\":\"君が好き♡\",\"start_ms\":1000,\"end_ms\":3000,\"syllables\":["
                                + "{\"text\":\"君\",\"start_ms\":1000,\"end_ms\":1200},{\"text\":\"が\",\"start_ms\":1200,\"end_ms\":2300},{\"text\":\"好\",\"start_ms\":2300,\"end_ms\":2600},"
                                + "{\"text\":\"き\",\"start_ms\":2600,\"end_ms\":2900},{\"text\":\"♡\",\"start_ms\":2900,\"end_ms\":3000}]}]}]}";

            var line = load(afterAligner(json, "japanese")).Single();

            Assert.That(line.RawText, Is.EqualTo("kimi ga suki"));
            Assert.That(line.Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (1000.0, 1200.0), (1200, 2300), (2300, 2900) }));
        }

        /// <summary>The authoring marks of a word that needs no romanising survive on a line where another word does, as they do from an LRC.</summary>
        [Test]
        public void ALineWithAnAccentKeepsItsFreestyleLettersAndCuts()
        {
            const string json = "{\"version\":2,\"lines\":[{\"text\":\"café WORD\",\"start_ms\":1000,\"end_ms\":3000,\"words\":["
                                + "{\"text\":\"café\",\"start_ms\":1000,\"end_ms\":1400},{\"text\":\"WORD\",\"start_ms\":2000,\"end_ms\":3000}]}]}";

            var freestyle = load(afterAligner(json.Replace("WORD", "&&&"), null)).Single();
            Assert.That(freestyle.RawText, Is.EqualTo("cafe &&&"));
            Assert.That(freestyle.Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (1000.0, 1400.0), (2000, 3000) }));

            var cut = load(afterAligner(json.Replace("WORD", "hel|lo"), null)).Single();
            Assert.That(cut.RawText, Is.EqualTo("cafe hello"));
            Assert.That(cut.Units[1].SyllableSplits, Is.EqualTo(new[] { 3 }));
            Assert.That(cut.Units[1].SyllableBoundaries, Is.EqualTo(new[] { 2500.0 }));
        }

        #endregion

        #region Mandarin

        [TestCase("我爱你", "wo ai ni")]
        [TestCase("我愛你", "wo ai ni")]
        [TestCase("银行行长", "yin hang hang zhang")]
        [TestCase("銀行行長", "yin hang hang zhang")]
        [TestCase("行", "xing")]
        [TestCase("音乐快乐", "yin yue kuai le")]
        [TestCase("重慶音樂", "chong qing yin yue")]
        [TestCase("长大", "zhang da")]
        [TestCase("女孩綠", "nv hai lv")]
        [TestCase("Hello你好，世界！42", "Hello ni hao, shi jie! 42")]
        [TestCase("二〇二六", "er ling er liu")]
        [TestCase("看着", "kan zhe")]
        [TestCase("看著銀行", "kan zhe yin hang")]

        [TestCase("银 行", "yin hang")]
        [TestCase("银，行", "yin, xing")]
        public void MandarinLine(string source, string expected)
        {
            var line = LyricOriginals.RomaniseLine(source, "zh");
            Assert.That(line.Text, Is.EqualTo(expected));
            Assert.That(line.Original, Is.EqualTo(source));
            Assert.That(line.AnyFlagged, Is.False);
        }

        [Test]
        public void ChinesePackageKeepsBothScripts()
        {
            const string lrc = "[00:01.00]我爱你\n[00:04.00]hello 世界 world\n[00:08.00]\n";
            string timing = LyricMapImporter.SynthesizeTimingJsonFromLrc(lrc, LyricOriginals.DetectLanguage(new[] { lrc }))!;
            var (result, beatmap, _) = package(timing, "chinese");
            Assert.That(result.Notice, Is.Null);
            Assert.That(beatmap.Metadata.Language, Is.EqualTo(BeatmapLanguage.Chinese));
            var reloaded = OriginalTextFormatTest.Decode(OriginalTextFormatTest.Encode(beatmap));
            var lines = reloaded.HitObjects.OfType<TypeBeatHitObject>().Select(h => h.Line).ToList();
            Assert.That(lines.Select(line => line.RawText), Is.EqualTo(new[] { "wo ai ni", "hello shi jie world" }));
            Assert.That(lines[0].Original, Is.EqualTo("我爱你"));
            Assert.That(lines[0].Units.Select(u => u.Original), Is.EqualTo(new[] { "我", "爱", "你" }));
            Assert.That(new TypeBeatRuleset().GetSubmissionRefusal(reloaded), Is.Null);
        }

        [Test]
        public void ChineseTimingSurvivesPhraseMatching()
        {
            const string lrc = "[00:01.00]<00:01.00>银<00:01.35>行<00:02.00>\n[00:02.00]\n";
            const string ttml = """<tt><body><p begin="1s" end="2s"><span begin="1s" end="1.35s">银</span><span begin="1.35s" end="2s">行</span></p></body></tt>""";
            const string parts = """[{"text":"银","start_ms":1000,"end_ms":1350},{"text":"行","start_ms":1350,"end_ms":2000}]""";
            const string json = """{"version":2,"lines":[{"text":"银行","start_ms":1000,"end_ms":2000,"words":PARTS}]}""";
            foreach (string? timing in new[]
                     {
                         LyricMapImporter.SynthesizeTimingJsonFromEnhancedLrc(lrc, "chinese", out _),
                         LyricMapImporter.SynthesizeTimingJsonFromTtml(ttml, language: "chinese"),
                         TimingJsonPostProcess.RomaniseLines(json.Replace("PARTS", parts), "chinese"),
                         TimingJsonPostProcess.RomaniseLines(json.Replace("PARTS", """[{"text":"银行","start_ms":1000,"end_ms":2000,"syllables":PARTS}]""").Replace("PARTS", parts), "chinese"),
                     })
            {
                var units = load(timing).Single().Units;
                Assert.That(units.Select(u => (u.Text, u.Original, u.StartTime, u.EndTime)),
                    Is.EqualTo(new[] { ("yin", "银", 1000d, 1350d), ("hang", "行", 1350d, 2000d) }), timing);
            }
        }

        [Test]
        public void ChineseLineOnlyJsonKeepsOriginals()
        {
            const string json = """{"version":2,"lines":[{"text":"银行鿿","start_ms":1000,"end_ms":2000}]}""";
            var line = load(TimingJsonPostProcess.RomaniseLines(json, "chinese")).Single();
            Assert.That(line.RawText, Is.EqualTo("yin hang"));
            Assert.That(line.Units.Select(u => u.Original), Is.EqualTo(new[] { "银", "行" }));
            Assert.That(line.UnromanisedWords.Single().Original, Is.EqualTo("鿿"));
            const string json = """{"version":2,"lines":[{"text":"银行㐂","start_ms":1000,"end_ms":2000}]}""";
            var line = load(TimingJsonPostProcess.RomaniseLines(json, "chinese")).Single();
            Assert.That(line.RawText, Is.EqualTo("yin hang"));
            Assert.That(line.Units.Select(u => u.Original), Is.EqualTo(new[] { "银", "行" }));
            Assert.That(line.UnromanisedWords.Single().Original, Is.EqualTo("㐂"));
        }

        [Test]
        public void MissingReadingDoesNotSwallowNeighbours()
        {
            var line = LyricOriginals.RomaniseLine("你鿿好", "chinese");
            Assert.That(line.Text, Is.EqualTo("ni hao"));
            Assert.That(line.Words.Single(w => w.Flagged).Source, Is.EqualTo("鿿"));
            var line = LyricOriginals.RomaniseLine("你㐂好", "chinese");
            Assert.That(line.Text, Is.EqualTo("ni hao"));
            Assert.That(line.Words.Single(w => w.Flagged).Source, Is.EqualTo("㐂"));
            Assert.That(LyricOriginals.RomaniseLine("銀行", "japanese").Text, Is.Not.EqualTo("yin hang"));
        }

        #endregion

        #region Flagged words

        [Test]
        public void UnknownReadingsSurviveSaveAndBlockSubmission()
        {
            const string lrc = "[00:01.00]鿿\n[00:04.00]hello 鿾 world\n[00:08.00]\n";
            const string lrc = "[00:01.00]㐂\n[00:04.00]hello 㐃 world\n[00:08.00]\n";

            string timing = LyricMapImporter.SynthesizeTimingJsonFromLrc(lrc, "chinese")!;
            var lines = load(timing);

            Assert.That(lines.Count, Is.EqualTo(2), "a line of nothing but unromanised words is kept, not dropped");
            Assert.That(lines[0].RawText, Is.Empty);
            Assert.That(lines[0].UnromanisedWords.Single().Original, Is.EqualTo("鿿"));
            Assert.That(lines[0].Original, Is.EqualTo("鿿"));

            Assert.That(lines[1].RawText, Is.EqualTo("hello world"));
            Assert.That(lines[1].UnromanisedWords.Single(), Is.EqualTo(lines[1].UnromanisedWords.Single() with { Position = 1, Original = "鿾" }));
            Assert.That(lines[0].UnromanisedWords.Single().Original, Is.EqualTo("㐂"));
            Assert.That(lines[0].Original, Is.EqualTo("㐂"));

            Assert.That(lines[1].RawText, Is.EqualTo("hello world"));
            Assert.That(lines[1].UnromanisedWords.Single(), Is.EqualTo(lines[1].UnromanisedWords.Single() with { Position = 1, Original = "㐃" }));
            Assert.That(lines[1].UnromanisedWords.Single().StartTime, Is.GreaterThanOrEqualTo(lines[1].Units[0].EndTime));
            Assert.That(lines[1].UnromanisedWords.Single().EndTime, Is.LessThanOrEqualTo(lines[1].Units[1].StartTime));

            var (result, beatmap, _) = package(timing, "chinese");

            Assert.That(result.Notice, Does.Contain("鿿, 鿾"));
            Assert.That(result.Notice, Does.Contain("㐂, 㐃"));
            Assert.That(beatmap.Metadata.Language, Is.EqualTo(BeatmapLanguage.Chinese));

            // SAVED: the map survives an editor save and reload with every flagged word in place.
            var reloaded = OriginalTextFormatTest.Decode(OriginalTextFormatTest.Encode(beatmap));
            Assert.That(LyricOriginals.UnromanisedWords(reloaded.HitObjects.OfType<TypeBeatHitObject>().Select(h => h.Line)), Is.EqualTo(new[] { "鿿", "鿾" }));

            // NOT SUBMITTED: the ruleset's veto names them.
            string? refusal = new TypeBeatRuleset().GetSubmissionRefusal(reloaded);
            Assert.That(refusal, Does.Contain("鿿"));
            Assert.That(LyricOriginals.UnromanisedWords(reloaded.HitObjects.OfType<TypeBeatHitObject>().Select(h => h.Line)), Is.EqualTo(new[] { "㐂", "㐃" }));

            // NOT SUBMITTED: the ruleset's veto names them.
            string? refusal = new TypeBeatRuleset().GetSubmissionRefusal(reloaded);
            Assert.That(refusal, Does.Contain("㐂"));
        }

        /// <summary>
        /// An aligner line with no words[] that the romaniser cannot spell at all keeps only its
        /// original: it still survives, is listed, and still blocks submission, exactly as the
        /// server's parse lists and refuses it.
        /// </summary>
        [Test]
        public void AWordlessLineTheRomaniserCannotSpellIsStillListed()
        {
            const string json = "{\"version\":2,\"lines\":[{\"text\":\"鿿\",\"start_ms\":0,\"end_ms\":900},{\"text\":\"yeah\",\"start_ms\":1000,\"end_ms\":1900}]}";
            const string json = "{\"version\":2,\"lines\":[{\"text\":\"㐂\",\"start_ms\":0,\"end_ms\":900},{\"text\":\"yeah\",\"start_ms\":1000,\"end_ms\":1900}]}";

            var lines = load(TimingJsonPostProcess.RomaniseLines(json, "chinese"));

            Assert.That(lines.Select(l => l.RawText), Is.EqualTo(new[] { string.Empty, "yeah" }));
            Assert.That(lines[0].Original, Is.EqualTo("鿿"));
            Assert.That(lines[0].UnromanisedWords, Is.Empty);
            Assert.That(LyricOriginals.UnromanisedWords(lines), Is.EqualTo(new[] { "鿿" }));

            var (result, beatmap, _) = package(TimingJsonPostProcess.RomaniseLines(json, "chinese"), "chinese");
            Assert.That(result.Notice, Does.Contain("鿿"));
            Assert.That(new TypeBeatRuleset().GetSubmissionRefusal(beatmap), Does.Contain("鿿"));
        }

        /// <summary>A line whose only Latin letters are in brackets is still a line to romanise, not a backing vocal.</summary>
        [TestCase("㐂 (yeah)", "㐂", "yeah")]
        [TestCase("(oh) 㐂", "㐂", "oh")]

        public void ALineTheRomaniserCannotSpellKeepsItsPlaceBesideABracket(string text, string unromanised, string backing)
        {
            string[] words = text.Split(' ');
            string json = $"{{\"version\":2,\"lines\":[{{\"text\":\"{text}\",\"start_ms\":1000,\"end_ms\":3000,\"words\":[{{\"text\":\"{words[0]}\",\"start_ms\":1000,\"end_ms\":2000}},{{\"text\":\"{words[1]}\",\"start_ms\":2000,\"end_ms\":3000}}]}},"
                          + "{\"text\":\"hello\",\"start_ms\":4000,\"end_ms\":5000}]}";

            // From the aligner with word times, from it without any, and from a line-timed TTML.
            foreach (string timing in new[]
                     {
                         TimingJsonPostProcess.RomaniseLines(json, "chinese"),
                         TimingJsonPostProcess.RomaniseLines($"{{\"version\":2,\"lines\":[{{\"text\":\"{text}\",\"start_ms\":1000,\"end_ms\":3000}},{{\"text\":\"hello\",\"start_ms\":4000,\"end_ms\":5000}}]}}", "chinese"),
                         LyricMapImporter.SynthesizeTimingJsonFromTtml($"<tt><body><p begin=\"1.0\" end=\"3.0\">{text}</p><p begin=\"4.0\" end=\"5.0\">hello</p></body></tt>", language: "chinese")!,
                     })
            {
                var lines = load(timing);

                Assert.That(lines.Select(l => l.RawText), Is.EqualTo(new[] { string.Empty, "hello" }));
                Assert.That(LyricOriginals.UnromanisedWords(lines).Single(), Does.Contain(unromanised));
                Assert.That(lines[0].BackingVocals.Select(w => w.Text), Is.EqualTo(new[] { backing }));
                Assert.That(package(timing, "chinese").Result.Notice, Does.Contain(unromanised));
            }
        }

        /// <summary>A line all in brackets stays a backing vocal when it had to be romanised, or could not be, or has an emoji beside it.</summary>
        [TestCase("(さくら)", "japanese")]
        [TestCase("(yeah 我爱你)", "chinese")]
        [TestCase("\u2764\uFE0F (yeah)", null)]
        public void ABackingLineInAnotherScriptIsStillNoLineToType(string text, string? language)
        {
            string words = string.Join(',', text.Split(' ').Select((w, i) => $"{{\"text\":\"{w}\",\"start_ms\":{4000 + 100 * i},\"end_ms\":{4100 + 100 * i}}}"));
            string json = $"{{\"version\":2,\"lines\":[{{\"text\":\"hello\",\"start_ms\":1000,\"end_ms\":3000}},{{\"text\":\"{text}\",\"start_ms\":4000,\"end_ms\":4200,\"words\":[{words}]}}]}}";

            Assert.That(load(TimingJsonPostProcess.RomaniseLines(json, language)).Select(l => l.RawText), Is.EqualTo(new[] { "hello" }));
        }

        /// <summary>A bracket on a line that also holds an unromanised word, which has no token in the line's text.</summary>
        [Test]
        public void ABracketBesideAnUnromanisedWordKeepsTheAlignedTimes()
        {
            const string json = "{\"version\":2,\"lines\":[{\"text\":\"Hello (oh) 鿿\",\"start_ms\":1000,\"end_ms\":2600,\"words\":["
                                + "{\"text\":\"Hello\",\"start_ms\":1000,\"end_ms\":1400},{\"text\":\"(oh)\",\"start_ms\":1400,\"end_ms\":1700},{\"text\":\"鿿\",\"start_ms\":1700,\"end_ms\":2600}]}]}";
            const string json = "{\"version\":2,\"lines\":[{\"text\":\"Hello (oh) 㐂\",\"start_ms\":1000,\"end_ms\":2600,\"words\":["
                                + "{\"text\":\"Hello\",\"start_ms\":1000,\"end_ms\":1400},{\"text\":\"(oh)\",\"start_ms\":1400,\"end_ms\":1700},{\"text\":\"㐂\",\"start_ms\":1700,\"end_ms\":2600}]}]}";

            var line = load(TimingJsonPostProcess.RomaniseLines(json, "chinese")).Single();

            Assert.That(line.Units.Select(u => (u.Text, u.StartTime, u.EndTime)), Is.EqualTo(new[] { ("Hello", 1000.0, 1400.0) }));
            Assert.That(line.BackingVocals, Is.EqualTo(new[] { new BackingVocal("oh", 1400, 1700) }));
            Assert.That(line.UnromanisedWords, Is.EqualTo(new[] { new UnromanisedWord(1, "鿿", 1700, 2600) }));
            Assert.That(line.UnromanisedWords, Is.EqualTo(new[] { new UnromanisedWord(1, "㐂", 1700, 2600) }));
        }

        [Test]
        public void AMapWithoutFlaggedWordsMaySubmit()
            => Assert.That(new TypeBeatRuleset().GetSubmissionRefusal(package(LyricMapImporter.SynthesizeTimingJsonFromLrc(russian_lrc, "russian")!, "russian").Beatmap), Is.Null);

        #endregion
    }
}

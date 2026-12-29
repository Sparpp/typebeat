// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Import;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>The auto aligner hears a to z only, so it is given the romanisation, and the map still gets the original beside it.</summary>
    [TestFixture]
    public class AlignerLyricsTest
    {
        [TestCase("korean", "사랑해 baby", "sa-rang-hae baby")]
        [TestCase("korean", "(사랑해)", "(sa-rang-hae)")]
        [TestCase("korean", "네", "ne")]
        [TestCase("japanese", "君が好き♡", "kimi ga suki ♡")]
        [TestCase("japanese", "笑った", "warat ta")]
        [TestCase("chinese", "我爱你，宝贝 oh", "wo ai ni, bao bei oh")]
        [TestCase("russian", "Привет, любимый café", "Pri-vet, lyu-bi-myy café")]
        [TestCase(null, "너를 我", "neo-reul 我")]
        public void EveryWordIsGivenInLettersTheAlignerHears(string? language, string written, string given)
            => Assert.That(AlignerLyrics.From($"[00:01.00] {written}\r\n\r\n[Chorus]\r\n[00:05.00]", language).Text, Is.EqualTo($"[00:01.00] {given}\r\n\r\n[Chorus]\r\n[00:05.00]"));

        [TestCase("[ti:사랑]\n[후렴]\n[00:01.00]hello wörld")]
        [TestCase("Ça va, straße &&& hel|lo")]
        public void TextTheAlignerHearsAlreadyIsGivenAsWritten(string lyrics)
            => Assert.That(AlignerLyrics.From(lyrics, "korean").Text, Is.EqualTo(lyrics));

        [Test]
        public void TheMapGetsTheOriginalTextAndTheMeasuredTimes()
        {
            var lines = import("oh baby\n사랑해, 너를\nyeah\n사랑해, 너를", "korean");

            Assert.That(lines.Select(l => l.RawText), Is.EqualTo(new[] { "oh baby", "saranghae, neoreul", "yeah", "saranghae, neoreul" }));
            Assert.That(lines.Select(l => l.Original), Is.EqualTo(new[] { null, "사랑해, 너를", null, "사랑해, 너를" }));
            Assert.That(lines.Any(l => l.Estimated), Is.False);

            var units = lines[1].Units;
            Assert.That(units.Select(u => u.Original), Is.EqualTo(new[] { "사랑해,", "너를" }));
            Assert.That(units.Select(u => u.StartTime), Is.EqualTo(new[] { 1000.0, 2000 }));
            Assert.That(units.Select(cut), Is.EqualTo(new[] { "sa|rang|hae,", "neo|reul" }));
            Assert.That(units[0].SyllableBoundaries, Is.EqualTo(new[] { 1200.0, 1600 }), "where the aligner heard them");
        }

        /// <summary>The aligner cuts romaji into its sounds. A cut inside the reading of one kanji cuts nothing in the original.</summary>
        [Test]
        public void JapaneseKeepsTheCutsItsOriginalHas()
        {
            var units = import("食べる 私", "japanese", new Dictionary<string, string> { ["taberu"] = "ta|be|ru", ["watashi"] = "wa|ta|shi" }).Single().Units;

            Assert.That(units.Select(cut), Is.EqualTo(new[] { "ta|be|ru", "watashi" }));
            Assert.That(units.Select(u => u.Original), Is.EqualTo(new[] { "食べる", "私" }));
        }

        /// <summary>Lyrics that carry the romaji below each line of Japanese: only the Japanese lines have an original.</summary>
        [Test]
        public void ALineTypedInRomajiTakesNoOriginalFromTheNextOne()
        {
            var lines = import("君が好き\nkimi ga suki\n君が好き\nkimi ga suki", "japanese");

            Assert.That(lines.Select(l => l.Original), Is.EqualTo(new[] { "君が好き", null, "君が好き", null }));
            Assert.That(lines.Select(l => l.RawText), Is.All.EqualTo("kimi ga suki"));
        }

        [Test]
        public void AChineseCharacterIsOneSyllable()
        {
            var line = import("我爱你，宝贝", "chinese", new Dictionary<string, string> { ["bao"] = "ba|o" }).Single();

            Assert.That(line.RawText, Is.EqualTo("wo ai ni, bao bei"));
            Assert.That(line.Original, Is.EqualTo("我爱你，宝贝"));
            Assert.That(line.Units.Select(u => u.Original), Is.EqualTo(new[] { "我", "爱", "你，", "宝", "贝" }));
            Assert.That(line.Units.Select(cut), Is.EqualTo(new[] { "wo", "ai", "ni,", "bao", "bei" }));
            Assert.That(line.Units.Select(u => u.StartTime), Is.EqualTo(new[] { 0.0, 200, 400, 600, 900 }));
        }

        /// <summary>What a word is stored as does not depend on whether the aligner or the lyrics file timed it.</summary>
        [TestCase("korean", "안녕 baby 2월 (사랑해)", "안녕 baby 2월 (사랑해)")]
        [TestCase("japanese", "あなたの笑った顔が、好き！ OK", null)]
        [TestCase("chinese", "Hello你好，世界！42 重庆", null)]
        [TestCase("russian", "Я люблю тебя, café &&&", null)]
        public void TheWordsAreTheOnesALyricsFileGives(string language, string lyrics, string? caption)
        {
            var aligned = import(lyrics, language).Single();
            string timing = TimingJsonPostProcess.ExtractBackingVocalLines(LyricMapImporter.SynthesizeTimingJsonFromLrc($"[00:00.00]{lyrics}\n[00:09.00]", language)!);
            Assert.That(TimingJsonLoader.TryParse(timing, out var stamped), Is.True);

            Assert.That(aligned.RawText, Is.EqualTo(stamped.Single().RawText));
            Assert.That(aligned.Original, Is.EqualTo(caption ?? stamped.Single().Original));
            Assert.That(aligned.Units.Select(u => (u.Text, u.Original)), Is.EqualTo(stamped.Single().Units.Select(u => (u.Text, u.Original))));
            Assert.That(aligned.BackingVocals.Count, Is.EqualTo(stamped.Single().BackingVocals.Count));
        }

        private static string cut(TimedUnit unit) => string.Join('|', SyllableSegments.SegmentTexts(unit.Text, SyllableSegments.SplitsFor(unit)));

        /// <summary>
        /// Imports <paramref name="lyrics"/> from an aligner that hears every letter 100 ms after the one before it, starts
        /// a line on each second and cuts words at their hyphens or as <paramref name="syllables"/> says.
        /// </summary>
        private static IReadOnlyList<LyricLine> import(string lyrics, string language, Dictionary<string, string>? syllables = null)
        {
            var sent = AlignerLyrics.From(lyrics, language);
            double at = 0;

            string answer = JsonSerializer.Serialize(new
            {
                version = 2,
                lines = sent.Text.Split('\n').Select(line =>
                {
                    at = System.Math.Ceiling(at / 1000) * 1000;
                    double start = at;
                    var words = line.Split(' ').Select(word =>
                    {
                        double from = at;
                        string letters = Regex.Replace(word.ToLowerInvariant(), "[^a-z'|-]", string.Empty);
                        var parts = (syllables?.GetValueOrDefault(letters)?.Split('|') ?? letters.Split('-')).Where(p => p.Length > 0).Select(p =>
                        {
                            double begin = at;
                            at += 100 * p.Length;
                            return new { text = p, start_ms = begin, end_ms = at };
                        }).ToArray();

                        // Room for "neoreul" on the next second.
                        if (word.EndsWith(',') && language == "korean")
                            at = System.Math.Ceiling(at / 1000) * 1000;

                        return parts.Length == 0
                            ? (object)new { text = word, start_ms = from, end_ms = from, untimed = true, syllables = parts }
                            : new { text = word, start_ms = from, end_ms = parts[^1].end_ms, syllables = parts };
                    }).ToArray();
                    return new { text = line, start_ms = start, end_ms = at, words };
                }).ToArray(),
            });

            string timing = ImportSyllables.ApplyToTimingJson(TimingJsonPostProcess.AfterAligner(answer, language, sent), language);
            Assert.That(TimingJsonLoader.TryParse(TimingJsonPostProcess.ExtractBackingVocalLines(timing), out var lines), Is.True);
            return lines;
        }
    }
}

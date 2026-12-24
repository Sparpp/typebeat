// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Import;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Song setup's Generate timing with no lyrics file: the aligner reads the map's own lines and only their times come
    /// back. An aligner is stood in for by a document built from the lyrics the run wrote, every word moved a fixed amount.
    /// </summary>
    [TestFixture]
    public class MapRealignmentTest
    {
        private const double shift = 200;

        // "Hello world (oh) again", the backing word sung between world and again; a subdivided, paused and held word; a
        // Japanese line with its original, a word with no romanisation and a backing word in kana; a typed bracket.
        private const string map =
            "{\"version\":2,\"song_end_ms\":20000,\"lines\":["
            + "{\"text\":\"Hello world again\",\"start_ms\":1000,\"end_ms\":3000,\"words\":["
            + "{\"text\":\"Hello\",\"start_ms\":1000,\"end_ms\":1600,\"syllables\":[{\"start_ms\":1000},{\"start_ms\":1300}],\"split_chars\":[3],"
            + "\"pauses\":[{\"start_ms\":1400,\"end_ms\":1500,\"split\":4}]},"
            + "{\"text\":\"world\",\"start_ms\":1600,\"end_ms\":2200,\"holds\":[{\"char\":1,\"start_ms\":1700,\"end_ms\":2000}]},"
            + "{\"text\":\"again\",\"start_ms\":2400,\"end_ms\":3000}],"
            + "\"backing\":[{\"text\":\"o\",\"start_ms\":2200,\"end_ms\":2300,\"anchor\":0.5},{\"text\":\"h\",\"start_ms\":2300,\"end_ms\":2400,\"joined\":true}]},"
            + "{\"text\":\"sakura sora\",\"original\":\"さくら 空\",\"start_ms\":5000,\"end_ms\":7000,\"words\":["
            + "{\"text\":\"sakura\",\"original\":\"さくら\",\"start_ms\":5000,\"end_ms\":5800},"
            + "{\"text\":\"\",\"original\":\"〆\",\"start_ms\":5800,\"end_ms\":6000},"
            + "{\"text\":\"sora\",\"original\":\"空\",\"start_ms\":6000,\"end_ms\":7000}],"
            + "\"backing\":[{\"text\":\"ねえ\",\"start_ms\":6500,\"end_ms\":6900}]},"
            + "{\"text\":\"(I) know\",\"start_ms\":9000,\"end_ms\":10000,\"words\":["
            + "{\"text\":\"(I)\",\"start_ms\":9000,\"end_ms\":9400},{\"text\":\"know\",\"start_ms\":9400,\"end_ms\":10000}]}]}";

        [Test]
        public void TheAlignerReadsTheMapsLinesWithTheBackingWordsWhereTheyAreSung()
        {
            var run = MapRealignment.From(lines(map), "japanese")!;

            Assert.That(run.Lyrics.Split('\n'), Is.EqualTo(new[]
            {
                "[00:01.00]Hello world (oh) again",
                "[00:05.00]sakura sora (nee)",
                "[00:09.00]I know",
                "",
            }));
        }

        [Test]
        public void OnlyTheTimesChange()
        {
            var before = lines(map);
            var run = MapRealignment.From(before, "japanese")!;
            var after = run.Apply(aligned(run, shift), before, "japanese")!;

            Assert.Multiple(() =>
            {
                Assert.That(after.Select(l => l.RawText), Is.EqualTo(before.Select(l => l.RawText)));
                Assert.That(after.Select(l => l.Original), Is.EqualTo(before.Select(l => l.Original)));

                for (int i = 0; i < before.Count; i++)
                {
                    Assert.That(after[i].Units.Select(u => (u.Text, u.Original, u.StartTime, u.EndTime)),
                        Is.EqualTo(before[i].Units.Select(u => (u.Text, u.Original, u.StartTime + shift, u.EndTime + shift))), $"line {i}");
                }

                var hello = after[0].Units[0];
                Assert.That(hello.SyllableBoundaries, Is.EqualTo(new[] { 1500.0 }), "the cut moved with its word");
                Assert.That(hello.SyllableSplits, Is.EqualTo(new[] { 3 }));
                Assert.That(hello.Pauses, Is.EqualTo(new[] { new WordPause(1600, 1700, 4) }), "and the rest");
                Assert.That(after[0].Units[1].Objects.Holds.Single(), Is.EqualTo(new WordHold(1, 1900, 2200)), "and the hold");

                Assert.That(after[0].BackingVocals, Is.EqualTo(new[]
                {
                    new BackingVocal("o", 2400, 2500, 0.5), new BackingVocal("h", 2500, 2600, null, true),
                }), "a subdivided backing word keeps its pieces and its anchor");
                Assert.That(after[1].BackingVocals, Is.EqualTo(new[] { new BackingVocal("ねえ", 6700, 7100) }), "a backing word in kana is aligned in romaji and keeps its text");
                Assert.That(after[1].UnromanisedWords.Single().Original, Is.EqualTo("〆"), "a word with no romanisation stays");
            });
        }

        [Test]
        public void AWordNobodyTimedIsTimedAndSubdividedAsAnImportWould()
        {
            const string lineTimed = "{\"version\":2,\"lines\":[{\"text\":\"hello world\",\"start_ms\":1000,\"end_ms\":3000}]}";
            var before = lines(lineTimed);
            Assert.That(before[0].Units.All(u => u.Source == TimingSource.Interpolated));

            var run = MapRealignment.From(before, null)!;
            var after = run.Apply(aligned(run, 0, new Dictionary<string, (double, double)> { ["hello"] = (1000, 1500), ["world"] = (1500, 2000) }), before, null)!;

            Assert.Multiple(() =>
            {
                Assert.That(after[0].Units.Select(u => (u.StartTime, u.Source)), Is.EqualTo(new[] { (1000.0, TimingSource.Explicit), (1500.0, TimingSource.Explicit) }));
                Assert.That(after[0].Units[0].SyllableSplits, Is.EqualTo(Syllabifier.SplitPoints("hello")));
                Assert.That(TypeBeatEditorOperations.InferGranularity(after), Is.EqualTo(TimingGranularity.Syllable));
            });
        }

        /// <summary>The aligner cannot hear freestyle letters: it writes them as a point, and a line of nothing else at 0 ms.</summary>
        [Test]
        public void FreestyleLettersKeepAPlaceTheAlignerCouldNotGiveThem()
        {
            const string freestyle = "{\"version\":2,\"song_end_ms\":30000,\"lines\":["
                                     + "{\"text\":\"hello world\",\"start_ms\":10000,\"end_ms\":11000,\"words\":[{\"text\":\"hello\",\"start_ms\":10000,\"end_ms\":10400},{\"text\":\"world\",\"start_ms\":10400,\"end_ms\":11000}]},"
                                     + "{\"text\":\"&&&\",\"freestyle\":true,\"start_ms\":15000,\"end_ms\":16000,\"words\":[{\"text\":\"&&&\",\"start_ms\":15000,\"end_ms\":16000}]},"
                                     + "{\"text\":\"good &&& night\",\"freestyle\":true,\"start_ms\":20000,\"end_ms\":23000,\"words\":[{\"text\":\"good\",\"start_ms\":20000,\"end_ms\":20500},"
                                     + "{\"text\":\"&&&\",\"start_ms\":20500,\"end_ms\":22000},{\"text\":\"night\",\"start_ms\":22000,\"end_ms\":23000}]}]}";
            var before = lines(freestyle);
            var run = MapRealignment.From(before, null)!;

            Assert.That(run.Lyrics.Split('\n')[1..3], Is.EqualTo(new[] { "[00:15.00]&&&", "[00:20.00]good &&& night" }));

            var answer = JsonNode.Parse(aligned(run, 0, new Dictionary<string, (double, double)>
            {
                ["hello"] = (10000, 10400), ["world"] = (10400, 11000), ["good"] = (20000, 20500), ["&&&"] = (20500, 20500), ["night"] = (22000, 23000),
            }))!;

            foreach (var word in answer["lines"]!.AsArray().SelectMany(l => l!["words"]!.AsArray()).Where(w => w!["text"]!.GetValue<string>() == "&&&"))
                word!["untimed"] = true;

            var alone = answer["lines"]![1]!;
            (alone["start_ms"], alone["end_ms"], alone["ref_ms"]) = (0, 0, 15000);
            answer["song_end_ms"] = 30000;

            var after = run.Apply(TimingJsonPostProcess.AfterAligner(answer.ToJsonString(), null), before, null)!;

            Assert.That(after.Select(l => l.RawText), Is.EqualTo(before.Select(l => l.RawText)));
            Assert.That(after[1].Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (15000.0, 16050.0) }));
            Assert.That(after[2].Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (20000.0, 20500.0), (20500, 21550), (22000, 23000) }));
        }

        [Test]
        public void ALineEditedWhileTheAlignerRanKeepsItsOwnTimes()
        {
            var before = lines(map);
            var run = MapRealignment.From(before, "japanese")!;

            // While the aligner ran: the first line was retyped, and a line was added after the last.
            const string edited =
                "{\"version\":2,\"song_end_ms\":20000,\"lines\":["
                + "{\"text\":\"Hello there\",\"start_ms\":1000,\"end_ms\":3000,\"words\":[{\"text\":\"Hello\",\"start_ms\":1000,\"end_ms\":1600},{\"text\":\"there\",\"start_ms\":1600,\"end_ms\":3000}]},"
                + "{\"text\":\"new line\",\"start_ms\":12000,\"end_ms\":13000}]}";
            var now = new List<LyricLine> { lines(edited)[0], before[1], before[2], lines(edited)[1] };

            var after = run.Apply(aligned(run, shift), now, "japanese")!;

            Assert.Multiple(() =>
            {
                Assert.That(after.Select(l => l.RawText), Is.EqualTo(new[] { "Hello there", "sakura sora", "(I) know", "new line" }));
                Assert.That(after[0].Units.Select(u => u.StartTime), Is.EqualTo(new[] { 1000.0, 1600 }), "the edited line is not timed");
                Assert.That(after[1].Units[0].StartTime, Is.EqualTo(5000 + shift), "the lines after it still are");
                Assert.That(after[2].Units[0].StartTime, Is.EqualTo(9000 + shift));
                Assert.That(after[3].Units.All(u => u.Source == TimingSource.Interpolated), "the added line stays line-timed");
            });
        }

        [Test]
        public void ALineRetimedWhileTheAlignerRanKeepsItsOwnTimes()
        {
            var before = lines(map);
            var run = MapRealignment.From(before, "japanese")!;

            // While the aligner ran: the second word of the first line was dragged later, and the last line was stored and read back.
            var now = lines(map.Replace("{\"text\":\"world\",\"start_ms\":1600", "{\"text\":\"world\",\"start_ms\":1650").Replace("\"start_ms\":9400", "\"start_ms\":9400.6"));

            var after = run.Apply(aligned(run, shift), now, "japanese")!;

            Assert.Multiple(() =>
            {
                Assert.That(after[0].Units.Select(u => u.StartTime), Is.EqualTo(new[] { 1000.0, 1650, 2400 }), "the retimed line keeps the mapper's times");
                Assert.That(after[1].Units[0].StartTime, Is.EqualTo(5000 + shift), "the others get the aligner's");
                Assert.That(after[2].Units[0].StartTime, Is.EqualTo(9000 + shift), "also one that only lost a fraction of a millisecond");
                Assert.That(run.TimedLines, Is.EqualTo(2));
            });
        }

        [Test]
        public void AnAlignerDocumentThatDoesNotPairIsRefused()
        {
            var before = lines(map);
            var run = MapRealignment.From(before, "japanese")!;
            var root = JsonNode.Parse(aligned(run, 0))!;
            ((JsonArray)root["lines"]![0]!["words"]!).RemoveAt(0);

            Assert.That(run.Apply(root.ToJsonString(), before, "japanese"), Is.Null);
            Assert.That(run.Apply("not json", before, "japanese"), Is.Null);
        }

        [Test]
        public void NothingToTypeIsNothingToAlign() => Assert.That(MapRealignment.From(Array.Empty<LyricLine>(), null), Is.Null);

        [Test]
        public async Task WithNoAlignerTheMapsStampsAreNotUsedInstead()
        {
            string audio = Path.Combine(Path.GetTempPath(), $"tb_audio_{Guid.NewGuid():N}.mp3");
            await File.WriteAllBytesAsync(audio, new byte[16]).ConfigureAwait(false);

            try
            {
                (var result, string? timing) = await LyricMapImporter.ProduceTimingJsonAsync(audio, MapRealignment.From(lines(map), null)!.Lyrics, "Artist", "Title",
                    configuredLyricLabPath: null, startDirectories: new[] { Path.GetTempPath() }, progress: _ => { }, token: CancellationToken.None,
                    allowLineFallback: false, requireAligner: true).ConfigureAwait(false);

                Assert.That(result.Success, Is.False);
                Assert.That(timing, Is.Null);
                Assert.That(result.Error, Is.EqualTo(LyricMapImporter.ALIGNER_NOT_INSTALLED));
            }
            finally
            {
                File.Delete(audio);
            }
        }

        [Test]
        public void AnEarlierRunsResultsAreNotReadAsThisOnes()
        {
            // The editor names each run's audio afresh, so two runs for one song leave two timing documents in one folder.
            string dir = Path.Combine(Path.GetTempPath(), $"tb_aligner_out_{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);

            try
            {
                File.WriteAllText(Path.Combine(dir, "0aaa.timing.json"), "{}");
                File.WriteAllText(Path.Combine(dir, "vocals.wav"), "");
                File.WriteAllText(Path.Combine(dir, "0aaa.lrc"), "");

                LyricMapImporter.DeleteEarlierRunOutputs(dir);

                Assert.That(Directory.EnumerateFiles(dir).Select(Path.GetFileName), Is.EqualTo(new[] { "0aaa.lrc" }));
                Assert.DoesNotThrow(() => LyricMapImporter.DeleteEarlierRunOutputs(Path.Combine(dir, "missing")));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        /// <summary>Lines as a stored map holds them (brackets literal).</summary>
        private static List<LyricLine> lines(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var raws = new List<TimingJsonLoader.RawLine>();

            foreach (var line in doc.RootElement.GetProperty("lines").EnumerateArray())
            {
                if (TimingJsonLoader.TryParseRawLine(line, out var raw))
                    raws.Add(raw);
            }

            double? end = doc.RootElement.TryGetProperty("song_end_ms", out var e) ? e.GetDouble() : null;
            return TimingJsonLoader.BuildLines(raws, end).ToList();
        }

        /// <summary>The words of <see cref="map"/> where the mapper put them, by the text the aligner reads.</summary>
        private static readonly Dictionary<string, (double Start, double End)> mapped = new Dictionary<string, (double, double)>
        {
            ["Hello"] = (1000, 1600), ["world"] = (1600, 2200), ["oh"] = (2200, 2400), ["again"] = (2400, 3000),
            ["sakura"] = (5000, 5800), ["sora"] = (6000, 7000), ["nee"] = (6500, 6900), ["I"] = (9000, 9400), ["know"] = (9400, 10000),
        };

        /// <summary>
        /// The document an aligner writes for the run's lyrics: one word per whitespace token, brackets gone, each word at
        /// the time <paramref name="times"/> gives its text (<see cref="mapped"/> moved by <paramref name="delta"/> when none).
        /// </summary>
        private static string aligned(MapRealignment run, double delta, Dictionary<string, (double Start, double End)>? times = null)
        {
            var lines = new JsonArray();

            foreach (string row in run.Lyrics.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string text = row[(row.IndexOf(']') + 1)..];
                var words = new JsonArray();
                double first = double.MaxValue, last = double.MinValue;

                foreach (string token in text.Split(' '))
                {
                    string word = token.Trim('(', ')');
                    var (start, end) = (times ?? mapped)[word];
                    (start, end) = (start + delta, end + delta);
                    (first, last) = (Math.Min(first, start), Math.Max(last, end));
                    words.Add(new JsonObject { ["text"] = word, ["start_ms"] = start, ["end_ms"] = end, ["score"] = 0.9 });
                }

                lines.Add(new JsonObject { ["text"] = text, ["start_ms"] = first, ["end_ms"] = last, ["words"] = words });
            }

            return new JsonObject { ["version"] = 2, ["song_end_ms"] = 20000, ["lines"] = lines }.ToJsonString();
        }
    }
}

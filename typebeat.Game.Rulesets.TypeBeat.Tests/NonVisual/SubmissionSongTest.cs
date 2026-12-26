// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using osu.Framework.Extensions;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Extensions;
using typebeat.Game.Models;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit.Submission;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Pins what goes to the server about a map's song: the question (<see cref="FindSongsRequest"/>), which has to stay
    /// small, and the pick in the submission request.
    /// </summary>
    [TestFixture]
    public class SubmissionSongTest
    {
        private static readonly BeatmapMetadata metadata = new BeatmapMetadata
        {
            Title = "Kimi no Uta",
            TitleUnicode = "君の歌",
            Artist = "Someone",
            ArtistUnicode = "誰か",
        };

        [SetUp]
        public void SetUp() => LyricBeatmapDecoder.Register();

        [Test]
        public void BodyForAMap()
        {
            var body = parse(FindSongsRequest.ForMap(697, metadata, new[] { ("kimi no\nuta", "君の\n歌"), ("kimi no\nuta", "君の\n歌"), ("kimi", "") }));

            Assert.That(JToken.DeepEquals(body, JObject.Parse("""
                                                              {
                                                                "beatmapset_id": 697,
                                                                "title": "Kimi no Uta",
                                                                "title_unicode": "君の歌",
                                                                "artist": "Someone",
                                                                "artist_unicode": "誰か",
                                                                "lyrics": ["kimi no\nuta", "kimi"],
                                                                "lyrics_original": ["君の\n歌"]
                                                              }
                                                              """)), body.ToString());
        }

        [Test]
        public void BodyForANewMapNamesNoSet()
            => Assert.That(parse(FindSongsRequest.ForMap(null, metadata, Array.Empty<(string, string)>()))["beatmapset_id"]!.Type, Is.EqualTo(JTokenType.Null));

        [Test]
        public void BodyForASearch()
            => Assert.That(FindSongsRequest.ForSearch(697, "bohemian rapsody queen").CreateBody(), Is.EqualTo("""{"beatmapset_id":697,"query":"bohemian rapsody queen"}"""));

        [Test]
        public void LaterDifficultiesAreLeftOutOfALargeBodyFirst()
        {
            string[] difficulties = Enumerable.Range(0, 5).Select(i => string.Join('\n', Enumerable.Repeat($"difficulty {i} sings this", 200))).ToArray();

            var request = FindSongsRequest.ForMap(null, metadata, difficulties.Select(d => (d, string.Empty)));

            Assert.That(request.Lyrics, Is.EqualTo(difficulties.Take(2)));
            Assert.That(Encoding.UTF8.GetByteCount(request.CreateBody()), Is.LessThanOrEqualTo(FindSongsRequest.MAX_BODY_BYTES));
        }

        [Test]
        public void TheEndOfLongLyricsIsLeftOut()
        {
            string[] typed = Enumerable.Range(0, 1000).Select(i => $"kimi no uta {i}").ToArray();
            string[] original = Enumerable.Range(0, 1000).Select(i => $"君の歌 {i}").ToArray();

            var request = FindSongsRequest.ForMap(null, metadata, new[] { (string.Join('\n', typed), string.Join('\n', original)), ("another", "") });

            string[] sentTyped = request.Lyrics!.Single().Split('\n');
            string[] sentOriginal = request.LyricsOriginal!.Single().Split('\n');

            Assert.That(sentTyped, Is.EqualTo(typed.Take(sentTyped.Length)));
            Assert.That(sentOriginal, Is.EqualTo(original.Take(sentTyped.Length)));

            // One line more would not have fitted.
            Assert.That(Encoding.UTF8.GetByteCount(request.CreateBody()), Is.InRange(FindSongsRequest.MAX_BODY_BYTES - 40, FindSongsRequest.MAX_BODY_BYTES));
        }

        [Test]
        public void ALineTooLongToFitIsLeftOut()
            => Assert.That(FindSongsRequest.ForMap(null, metadata, new[] { (new string('a', 20000), "") }).Lyrics, Is.Empty);

        [Test]
        public void ReadsTheAnswer()
        {
            var answer = JsonConvert.DeserializeObject<FindSongsResponse>(
                """{"songs":[{"key":"247","title":"rises the moon","artist":"Liana Flores","maps":1},{"key":"new","title":"","artist":"","maps":0}],"selected":"247"}""")!;

            Assert.Multiple(() =>
            {
                Assert.That(answer.Songs!.Select(s => (s.Key, s.Title, s.Artist, s.Maps, s.IsNew)),
                    Is.EqualTo(new[] { ("247", "rises the moon", "Liana Flores", 1, false), ("new", "", "", 0, true) }));
                Assert.That(answer.Selected, Is.EqualTo("247"));
            });
        }

        [Test]
        public void SubmissionCarriesThePick()
        {
            var settings = new BeatmapSubmissionSettings { Song = { Value = new APISong { Key = "whereismymind/camel" } } };

            Assert.Multiple(() =>
            {
                Assert.That(serialise(PutBeatmapSetRequest.CreateNew(1, settings))["song"]!.Value<string>(), Is.EqualTo("whereismymind/camel"));
                Assert.That(serialise(PutBeatmapSetRequest.UpdateExisting(777, new uint[] { 1 }, 0, settings))["song"]!.Value<string>(), Is.EqualTo("whereismymind/camel"));
            });
        }

        [Test]
        public void SubmissionWithoutAPickLeavesTheSongOut()
        {
            Assert.Multiple(() =>
            {
                Assert.That(serialise(PutBeatmapSetRequest.CreateNew(1, new BeatmapSubmissionSettings())).ContainsKey("song"), Is.False);
                Assert.That(serialise(PutBeatmapSetRequest.UpdateExisting(777, new uint[] { 1 }, 0, new BeatmapSubmissionSettings())).ContainsKey("song"), Is.False);
            });
        }

        [Test]
        public void LyricsAreReadFromTheStoredFiles()
        {
            using var storage = new TemporaryNativeStorage($"submission-lyrics-{Guid.NewGuid()}");

            var set = new BeatmapSetInfo();

            store("easy.osu", line("hello world", 0), line("goodbye", 1));
            store("hard.osu", line("kimi no", 0, original: "君の"), line("yeah", 1), line("uta", 2, wordOriginal: "歌"));
            set.Beatmaps.Add(new BeatmapInfo(new TypeBeatRuleset().RulesetInfo) { Hash = "no such file", BeatmapSet = set });

            Assert.That(SubmissionLyrics.Read(set, storage.GetStorageForDirectory("files")), Is.EqualTo(new[]
            {
                ("hello world\ngoodbye", ""),
                ("kimi no\nyeah\nuta", "君の\n\n歌"),
            }));

            void store(string filename, params LyricLine[] lines)
            {
                var beatmap = new Beatmap { BeatmapInfo = { Ruleset = new TypeBeatRuleset().RulesetInfo } };

                for (int i = 0; i < lines.Length; i++)
                    beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = lines[i].StartTime, LineIndex = i, Line = lines[i], Granularity = TimingGranularity.Word });

                using var contents = new MemoryStream();

                using (var writer = new StreamWriter(contents, Encoding.UTF8, 1024, true))
                    TypeBeatBeatmapEncoder.Encode(beatmap, writer);

                contents.Seek(0, SeekOrigin.Begin);
                var file = new RealmFile { Hash = contents.ComputeSHA2Hash() };

                using (var stream = storage.GetStorageForDirectory("files").GetStream(file.GetStoragePath(), FileAccess.Write, FileMode.Create))
                    stream.Write(contents.ToArray());

                set.Files.Add(new RealmNamedFileUsage(file, filename));
                set.Beatmaps.Add(new BeatmapInfo(new TypeBeatRuleset().RulesetInfo) { Hash = file.Hash, BeatmapSet = set });
            }

            static LyricLine line(string text, int index, string? original = null, string? wordOriginal = null)
            {
                double start = 1000 + index * 2000;
                string[] words = text.Split(' ');

                return new LyricLine
                {
                    RawText = text,
                    Original = original,
                    StartTime = start,
                    EndTime = start + 2000,
                    SingEndTime = start + words.Length * 500,
                    Units = words.Select((w, i) => new TimedUnit
                    {
                        Text = w,
                        Original = wordOriginal,
                        StartTime = start + i * 500,
                        EndTime = start + (i + 1) * 500,
                        Source = TimingSource.Explicit,
                    }).ToArray(),
                };
            }
        }

        private static JObject parse(FindSongsRequest request) => JObject.Parse(request.CreateBody());

        private static JObject serialise(PutBeatmapSetRequest request) => JObject.Parse(JsonConvert.SerializeObject(request));
    }
}

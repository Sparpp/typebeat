// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;
using osu.Framework.Extensions;
using osu.Framework.Platform;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Storyboards;

namespace typebeat.Game.Rulesets.TypeBeat.Tests
{
    /// <summary>
    /// Uploads made in the test for the review copy: lyric charts with real ids, a real WAV track and a real PNG
    /// background (so a working beatmap can load both), zipped like the server's package, and the review listing
    /// that describes them.
    /// </summary>
    public static class ReviewCopyTestPackages
    {
        public const long SET_ID = 5501;

        public const long NORMAL_ID = 5511;
        public const long HARD_ID = 5512;

        public const string AUDIO = @"audio.wav";
        public const string BACKGROUND = @"bg.png";

        public const string NORMAL_FILE = @"Synth Rider - Neon Nights (mapper) [Normal].osu";
        public const string HARD_FILE = @"Synth Rider - Neon Nights (mapper) [Hard].osu";

        /// <summary>
        /// A one-line lyric chart of the test set.
        /// </summary>
        /// <param name="beatmapId">Its online id.</param>
        /// <param name="difficultyName">Its difficulty name.</param>
        /// <param name="firstWord">The line's first word.</param>
        /// <param name="secondWord">The line's second word.</param>
        /// <param name="audio">The audio file it names.</param>
        /// <param name="video">The video file its Video line names, or null for none.</param>
        public static string Chart(long beatmapId, string difficultyName, string firstWord, string secondWord = @"world", string audio = AUDIO, string? video = null)
        {
            var line = new LyricLine
            {
                RawText = $@"{firstWord} {secondWord}",
                StartTime = 100,
                EndTime = 900,
                SingEndTime = 800,
                Units = new[]
                {
                    new TimedUnit { Text = firstWord, StartTime = 100, EndTime = 400, Source = TimingSource.Explicit },
                    new TimedUnit { Text = secondWord, StartTime = 450, EndTime = 800, Source = TimingSource.Explicit },
                },
            };

            return Chart(beatmapId, difficultyName, new[] { line }, audio, video);
        }

        /// <summary>
        /// A lyric chart of the test set with <paramref name="lines"/>.
        /// </summary>
        public static string Chart(long beatmapId, string difficultyName, IReadOnlyList<LyricLine> lines, string audio = AUDIO, string? video = null)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.BeatmapInfo.DifficultyName = difficultyName;
            beatmap.BeatmapInfo.OnlineID = (int)beatmapId;
            beatmap.BeatmapInfo.BeatmapSet = new BeatmapSetInfo { OnlineID = (int)SET_ID };
            beatmap.Metadata.Artist = @"Synth Rider";
            beatmap.Metadata.Title = @"Neon Nights";
            beatmap.Metadata.Author.Username = @"mapper";
            beatmap.Metadata.AudioFile = audio;
            beatmap.Metadata.BackgroundFile = BACKGROUND;

            beatmap.HitObjects.AddRange(lines.Select((line, i) => new TypeBeatHitObject
            {
                StartTime = line.StartTime,
                LineIndex = i,
                Line = line,
                Granularity = TimingGranularity.Word,
            }));

            Storyboard? storyboard = null;

            if (video != null)
            {
                storyboard = new Storyboard();
                storyboard.GetLayer(@"Video").Elements.Add(new StoryboardVideo(StoryboardElementSource.Beatmap, video, 0));
            }

            var sb = new StringBuilder();
            using (var sw = new StringWriter(sb))
                TypeBeatBeatmapEncoder.Encode(beatmap, storyboard, sw);
            return sb.ToString();
        }

        public static byte[] Bytes(string text) => new UTF8Encoding(false).GetBytes(text);

        public static string MD5(string chart)
        {
            using (var stream = new MemoryStream(Bytes(chart)))
                return stream.ComputeMD5Hash();
        }

        public static string SHA256(byte[] content)
        {
            using (var stream = new MemoryStream(content))
                return stream.ComputeSHA2Hash();
        }

        /// <summary>
        /// Writes a package of <paramref name="files"/> to <paramref name="path"/> and returns the path.
        /// </summary>
        public static string Package(string path, IEnumerable<(string Name, byte[] Content)> files)
        {
            if (File.Exists(path))
                File.Delete(path);

            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                foreach (var (name, content) in files)
                {
                    using (var entry = zip.CreateEntry(name).Open())
                        entry.Write(content);
                }
            }

            return path;
        }

        /// <summary>
        /// Imports the test set into the game's own storage, as a player who downloaded the upload has it.
        /// </summary>
        public static void ImportOwnCopy(Storage storage, RealmAccess database, string normal, string hard, int seconds = 1)
            => ImportSet(storage, database, Media(seconds).Concat(new[] { (NORMAL_FILE, Bytes(normal)), (HARD_FILE, Bytes(hard)) }), (@"Normal", NORMAL_ID), (@"Hard", HARD_ID));

        /// <summary>
        /// The files every version of the test set carries besides its charts.
        /// </summary>
        public static IEnumerable<(string Name, byte[] Content)> Media(int seconds = 1) => new[]
        {
            (AUDIO, ToneWav(seconds)),
            (BACKGROUND, Png()),
        };

        /// <summary>
        /// Imports <paramref name="files"/> as the test set, its <paramref name="difficulties"/> having the online ids a download gives them.
        /// </summary>
        public static void ImportSet(Storage storage, RealmAccess database, IEnumerable<(string Name, byte[] Content)> files, params (string Name, long Id)[] difficulties)
        {
            string directory = Path.Combine(Path.GetTempPath(), "typebeat-review-own-copy-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            try
            {
                string package = Package(Path.Combine(directory, @"own.osz"), files);

                // An importer of its own on the game's storage and realm: the beatmap manager's would also look the map up
                // online, which a test must not.
                var imported = new BeatmapImporter(storage, database).Import(new ImportTask(package)).GetResultSafely();

                Assert.That(imported, Is.Not.Null, "the reviewer's own copy did not import");

                // As a downloaded map has them, whatever the import's online lookup made of them.
                database.Write(r =>
                {
                    var set = r.Find<BeatmapSetInfo>(imported!.ID)!;
                    set.OnlineID = (int)SET_ID;

                    foreach (var beatmap in set.Beatmaps)
                    {
                        beatmap.OnlineID = (int)difficulties.Single(d => d.Name == beatmap.DifficultyName).Id;
                        beatmap.OnlineMD5Hash = beatmap.MD5Hash;
                    }
                });
            }
            finally
            {
                try { Directory.Delete(directory, true); } catch { }
            }
        }

        public static APIMapReviewList Listing(int versionNo, params (long Id, string Chart)[] beatmaps) => new APIMapReviewList
        {
            SetId = SET_ID,
            OwnerId = 55,
            Reviewable = true,
            VersionNo = versionNo,
            Beatmaps = beatmaps.Select(b => new APIMapReviewBeatmap { Id = b.Id, Version = @"diff", Checksum = MD5(b.Chart) }).ToList(),
        };

        /// <summary>
        /// <paramref name="seconds"/> of a 440 Hz tone, 16 kHz mono PCM.
        /// </summary>
        public static byte[] ToneWav(int seconds = 1)
        {
            const int rate = 16000;
            int frames = rate * seconds;
            var pcm = new byte[frames * 2];

            for (int i = 0; i < frames; i++)
            {
                short value = (short)Math.Round(Math.Sin(2 * Math.PI * 440 * i / rate) * 0.2 * short.MaxValue);
                pcm[i * 2] = (byte)(value & 0xff);
                pcm[i * 2 + 1] = (byte)((value >> 8) & 0xff);
            }

            var wav = new MemoryStream();
            var writer = new BinaryWriter(wav);
            writer.Write("RIFF".ToCharArray());
            writer.Write(36 + pcm.Length);
            writer.Write("WAVE".ToCharArray());
            writer.Write("fmt ".ToCharArray());
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(rate);
            writer.Write(rate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data".ToCharArray());
            writer.Write(pcm.Length);
            writer.Write(pcm);
            writer.Flush();
            return wav.ToArray();
        }

        /// <summary>
        /// A small opaque PNG.
        /// </summary>
        public static byte[] Png()
        {
            using (var image = new Image<Rgba32>(8, 8, new Rgba32(40, 120, 200, 255)))
            using (var stream = new MemoryStream())
            {
                image.SaveAsPng(stream);
                return stream.ToArray();
            }
        }
    }
}

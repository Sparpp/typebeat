// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using osu.Framework.Graphics;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Storyboards;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Pins the editor SAVE path: an editor beatmap of <see cref="TypeBeatHitObject"/>s, encoded
    /// by <see cref="TypeBeatBeatmapEncoder"/> and decoded back by <see cref="LyricBeatmapDecoder"/>,
    /// must reproduce the same lyric lines. This is the round-trip the editor's save + undo/redo
    /// both rely on.
    /// </summary>
    [TestFixture]
    public class TypeBeatBeatmapEncoderTest
    {
        [SetUp]
        public void SetUp() => LyricBeatmapDecoder.Register();

        [Test]
        public void RealSpectatorEditorRoundTrip()
        {
            string timingPath = StandaloneMaps.Require("Friday Pilots Club - Spectator", "timing.json");
            Assert.That(TimingJsonLoader.TryLoad(timingPath, out var lines), Is.True);

            var source = buildBeatmap(lines, "Friday Pilots Club", "Spectator", "audio.mp3");

            var reloaded = roundTrip(source);
            var expected = source.HitObjects.OfType<TypeBeatHitObject>().ToList();
            var actual = reloaded.HitObjects.OfType<TypeBeatHitObject>().ToList();

            Assert.That(actual.Count, Is.EqualTo(expected.Count));
            Assert.That(reloaded.BeatmapInfo.Ruleset.ShortName, Is.EqualTo("typebeat"));
            Assert.That(reloaded.Metadata.Artist, Is.EqualTo("Friday Pilots Club"));
            Assert.That(reloaded.Metadata.Title, Is.EqualTo("Spectator"));

            for (int i = 0; i < expected.Count; i++)
                assertLinesEqual(expected[i].Line, actual[i], i);
        }

        [Test]
        public void EditedTimesSurviveRoundTrip()
        {
            // Two simple lines, on times that are not round; shift and re-word as an editor would, then round-trip.
            var lines = new List<LyricLine>
            {
                new LyricLine
                {
                    RawText = "hello world",
                    StartTime = 1003.25,
                    EndTime = 3007.5,
                    SingEndTime = 2803.5,
                    // Overlapping-vocals grace: derived from raw overruns at import time, but the
                    // editor model only holds clamped unit times; must persist explicitly.
                    SealGraceMs = 600,
                    Units = new[]
                    {
                        new TimedUnit { Text = "hello", StartTime = 1003.25, EndTime = 1907, Source = TimingSource.Explicit },
                        new TimedUnit { Text = "world", StartTime = 1907, EndTime = 2803.5, Source = TimingSource.Explicit },
                    },
                },
                new LyricLine
                {
                    RawText = "yeaaaaaaaah",
                    StartTime = 3007.5,
                    EndTime = 6011.75,
                    SingEndTime = 5509.25,
                    Units = new[] { new TimedUnit { Text = "yeaaaaaaaah", StartTime = 3007.5, EndTime = 5509.25, Source = TimingSource.Explicit } },
                },
            };

            var source = buildBeatmap(lines, "Artist", "Title", "song.mp3");
            var actual = roundTrip(source).HitObjects.OfType<TypeBeatHitObject>().ToList();

            Assert.That(actual.Count, Is.EqualTo(2));
            Assert.That(actual[1].Line.RawText, Is.EqualTo("yeaaaaaaaah"));
            assertLinesEqual(lines[0], actual[0], 0);
            assertLinesEqual(lines[1], actual[1], 1);
        }

        [Test]
        public void IntroBeatdropSurvivesRoundTrip()
        {
            var source = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            source.IntroBeatdropTime = 45210;

            var reloaded = roundTrip(source);

            Assert.That(reloaded.IntroBeatdropTime, Is.EqualTo(45210));

            // A second pass must be byte-stable (the editor's undo stack diffs encoded states).
            var sb1 = new StringBuilder();
            using (var sw = new StringWriter(sb1))
                TypeBeatBeatmapEncoder.Encode(source, sw);

            var sb2 = new StringBuilder();
            using (var sw = new StringWriter(sb2))
                TypeBeatBeatmapEncoder.Encode(reloaded, sw);

            Assert.That(sb2.ToString(), Is.EqualTo(sb1.ToString()));
        }

        [Test]
        public void FreestyleColourSurvivesRoundTripAsOneGeneralLine()
        {
            var source = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            source.FreestyleColour = new Colour4((byte)0x12, (byte)0xab, (byte)0xef, (byte)255);

            string osu = encode(source, null);
            string general = osu[osu.IndexOf("[General]", System.StringComparison.Ordinal)..osu.IndexOf("[Metadata]", System.StringComparison.Ordinal)];

            Assert.That(general, Does.Contain("FreestyleColour: #12abef"), "written once, lowercase, in [General]");
            Assert.That(osu.Split('\n').Count(l => l.StartsWith("FreestyleColour", System.StringComparison.Ordinal)), Is.EqualTo(1));

            var reloaded = decode(osu);
            Assert.That(reloaded.FreestyleColour, Is.EqualTo(source.FreestyleColour));

            // Byte-stable on a second pass (the editor's undo stack diffs encoded states).
            Assert.That(encode(reloaded, null), Is.EqualTo(osu));
        }

        [Test]
        public void UntouchedMapCarriesNoFreestyleKeyAndDecodesToTheDefault()
        {
            var source = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            string osu = encode(source, null);

            Assert.That(osu, Does.Not.Contain("FreestyleColour"));
            Assert.That(decode(osu).FreestyleColour, Is.Null);
            Assert.That(FreestyleColourKey.Resolve(decode(osu).FreestyleColour), Is.EqualTo(TypeBeatStyle.FreestyleChar));

            // Picking the default spelling writes nothing either, so the map's bytes do not move.
            source.FreestyleColour = (Colour4)TypeBeatStyle.FreestyleChar;
            Assert.That(encode(source, null), Is.EqualTo(osu));
        }

        [Test]
        public void MalformedFreestyleValueReadsAsAbsentWithoutDisturbingNeighbours()
        {
            var source = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            source.Metadata.LyricFont = "Some Font";
            string osu = encode(source, null).Replace("LyricFont: Some Font", "FreestyleColour: 12abef\nLyricFont: Some Font");

            var reloaded = decode(osu);

            Assert.That(reloaded.FreestyleColour, Is.Null, "no '#': not a stored colour");
            Assert.That(reloaded.Metadata.LyricFont, Is.EqualTo("Some Font"), "the next [General] key still parses");
            Assert.That(reloaded.HitObjects, Has.Count.EqualTo(1));
        }

        [Test]
        public void UnsetIntroBeatdropStaysUnset()
        {
            var source = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");

            Assert.That(roundTrip(source).IntroBeatdropTime, Is.Null);
        }

        [Test]
        public void BackgroundAndVideoSurviveRoundTrip()
        {
            var source = buildBeatmap(singleLine(), "Artist", "Title", "song.mp4");
            source.Metadata.BackgroundFile = "bg.jpg";

            var storyboard = new Storyboard();
            storyboard.GetLayer("Video").Elements.Add(new StoryboardVideo(StoryboardElementSource.Beatmap, "song.mp4", 0));

            string encoded = encode(source, storyboard);

            // Background round-trips through the inherited legacy [Events] beatmap parsing...
            var reloaded = decode(encoded);
            Assert.That(reloaded.Metadata.BackgroundFile, Is.EqualTo("bg.jpg"));

            // ...and the video through the registered legacy storyboard decoder.
            var reloadedStoryboard = decodeStoryboard(encoded);
            Assert.That(reloadedStoryboard.PrimaryVideo, Is.Not.Null);
            Assert.That(reloadedStoryboard.PrimaryVideo!.Path, Is.EqualTo("song.mp4"));
            Assert.That(reloadedStoryboard.PrimaryVideo!.StartTime, Is.EqualTo(0));

            // An unset offset writes the exact line this format has always written. The encoding is
            // what NativeEncodingsEquivalentForStatus compares, so a byte that moved here would
            // re-hash every installed map on its next save.
            Assert.That(encoded, Does.Contain("Video,0,\"song.mp4\""));

            // Lyric lines are unaffected by the [Events] section.
            Assert.That(reloaded.HitObjects, Has.Count.EqualTo(1));
        }

        [TestCase(1500)]
        [TestCase(-1500)]
        public void VideoOffsetSurvivesRoundTrip(int offsetMs)
        {
            // The video's offset against the song, set in the editor's setup tab. It used to be
            // hardcoded to 0 by the save writer, so a mapper's sync was destroyed on every save.
            // BOTH signs matter: a video that runs ahead of the song needs a negative one.
            var source = buildBeatmap(singleLine(), "Artist", "Title", "song.mp4");

            var storyboard = new Storyboard();
            storyboard.GetLayer("Video").Elements.Add(new StoryboardVideo(StoryboardElementSource.Beatmap, "song.mp4", offsetMs));

            string encoded = encode(source, storyboard);

            // Whole milliseconds, invariant: the decoder int-parses this field and swallows the
            // exception a decimal would throw, silently dropping the video element.
            Assert.That(encoded, Does.Contain($"Video,{offsetMs.ToString(CultureInfo.InvariantCulture)},\"song.mp4\""));

            var reloadedStoryboard = decodeStoryboard(encoded);
            Assert.That(reloadedStoryboard.PrimaryVideo, Is.Not.Null);
            Assert.That(reloadedStoryboard.PrimaryVideo!.Path, Is.EqualTo("song.mp4"));
            Assert.That(reloadedStoryboard.PrimaryVideo!.StartTime, Is.EqualTo(offsetMs));
        }

        [Test]
        public void NoEventsSectionWhenUnset()
        {
            var source = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");

            Assert.That(encode(source, new Storyboard()), Does.Not.Contain("[Events]"));
        }

        [Test]
        public void NotesForAReviewAreKeptButAreNoChangeOfTheMap()
        {
            var source = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            string without = encode(source, null);

            source.ReviewEdits = "some-notes_123";
            string with = encode(source, null);

            Assert.That(decode(with).ReviewEdits, Is.EqualTo("some-notes_123"));
            Assert.That(encode(decode(with), null), Is.EqualTo(with));

            Assert.That(without, Does.Not.Contain("ReviewEdits"));
            Assert.That(new TypeBeatRuleset().NativeEncodingsEquivalentForStatus(without, with), Is.True);
        }

        [TestCase(-1, -1, 0, -1)]
        [TestCase(0, 0, 0, -1)]
        [TestCase(555, 241, 555, 241)]
        public void OnlineIdFieldsSurviveEditorSave(int beatmapId, int setId, int expectedBeatmapId, int expectedSetId)
        {
            var source = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            source.BeatmapInfo.OnlineID = beatmapId;
            source.BeatmapInfo.BeatmapSet = new BeatmapSetInfo { OnlineID = setId };

            string encoded = encode(source, null);
            var reloaded = decode(encoded);

            Assert.That(encoded, Does.Contain($"BeatmapID:{expectedBeatmapId}"));
            Assert.That(encoded, Does.Contain($"BeatmapSetID:{expectedSetId}"));
            Assert.That(reloaded.BeatmapInfo.OnlineID, Is.EqualTo(expectedBeatmapId));
            Assert.That(reloaded.BeatmapInfo.BeatmapSet!.OnlineID, Is.EqualTo(expectedSetId));
            Assert.That(encode(reloaded, null), Is.EqualTo(encoded));
        }

        [Test]
        public void AddingUnsubmittedIdFieldsDoesNotDemoteAnOlderMap()
        {
            string encoded = encode(buildBeatmap(singleLine(), "Artist", "Title", "song.mp3"), null);
            string oldEncoding = encoded.Replace($"BeatmapID:0{Environment.NewLine}", string.Empty).Replace($"BeatmapSetID:-1{Environment.NewLine}", string.Empty);
            var ruleset = new TypeBeatRuleset();

            Assert.That(ruleset.NativeEncodingsEquivalentForStatus(oldEncoding, encoded), Is.True);
            Assert.That(ruleset.NativeEncodingsEquivalentForStatus(encoded, oldEncoding), Is.True);
            Assert.That(ruleset.NativeEncodingsEquivalentForStatus(oldEncoding, encoded.Replace("BeatmapSetID:-1", "BeatmapSetID:241")), Is.False);
        }

        [Test]
        public void BookmarksRoundTripAndAreNoChangeOfTheMap()
        {
            var beatmap = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            string without = encode(beatmap, null);

            beatmap.Bookmarks = new[] { 1200, 54000 };
            string with = encode(beatmap, null);

            Assert.That(without, Does.Not.Contain("Bookmarks"));
            Assert.That(with.ReplaceLineEndings("\n"), Does.Contain("\nBookmarks: 1200,54000\n"));
            Assert.That(decode(with).Bookmarks, Is.EqualTo(new[] { 1200, 54000 }));
            Assert.That(encode(decode(with), null), Is.EqualTo(with));

            var ruleset = new TypeBeatRuleset();
            Assert.That(ruleset.NativeEncodingsEquivalentForStatus(without, with), Is.True);
            Assert.That(ruleset.NativeEncodingsEquivalentForStatus(with, without), Is.True);
        }

        /// <summary>
        /// Files written before the [Editor] block existed, with another grid subdivision, or on another system, saved without a
        /// change to the map. The server's gameplay fingerprint is the same for all of them.
        /// </summary>
        [Test]
        public void TheEditorBlockAndLineEndingsAreNoChangeOfTheMap()
        {
            string encoded = encode(buildBeatmap(singleLine(), "Artist", "Title", "song.mp3"), null).ReplaceLineEndings("\n");
            string block = $"[Editor]\nBeatDivisor: {new BeatmapInfo().BeatDivisor}\n\n";
            var ruleset = new TypeBeatRuleset();

            Assert.That(encoded, Does.Contain(block));

            foreach (string same in new[] { encoded.Replace(block, string.Empty), encoded.Replace(block, "[Editor]\nBeatDivisor: 7\n\n"), encoded.Replace("\n", "\r\n") })
            {
                Assert.That(ruleset.NativeEncodingsEquivalentForStatus(same, encoded), Is.True);
                Assert.That(ruleset.NativeEncodingsEquivalentForStatus(encoded, same), Is.True);
            }

            // What follows the block still counts.
            Assert.That(encoded, Does.Contain("\"start_ms\":"));
            Assert.That(ruleset.NativeEncodingsEquivalentForStatus(encoded, encoded.Replace("\"start_ms\":", "\"start_ms\":1")), Is.False);
        }

        /// <summary>
        /// Another BPM, and a timing point more. The server's gameplay fingerprint holds the lyrics and the song, so the rank stays
        /// there, and the save keeps the status here.
        /// </summary>
        [Test]
        public void ATimingPointIsNoChangeOfTheMap()
        {
            var beatmap = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            string without = encode(beatmap, null);

            beatmap.ControlPointInfo.Add(0, new TimingControlPoint { BeatLength = 500 });
            string one = encode(beatmap, null);

            beatmap.ControlPointInfo.Add(9000, new TimingControlPoint { BeatLength = 400 });
            string two = encode(beatmap, null);

            Assert.That(new[] { without, one, two }, Is.Unique);

            var ruleset = new TypeBeatRuleset();

            foreach (string same in new[] { without, two })
            {
                Assert.That(ruleset.NativeEncodingsEquivalentForStatus(same, one), Is.True);
                Assert.That(ruleset.NativeEncodingsEquivalentForStatus(one, same), Is.True);
            }

            // The words after the block still count.
            string retimed = two.Replace("\"start_ms\":", "\"start_ms\":1");
            Assert.That(retimed, Is.Not.EqualTo(two));
            Assert.That(ruleset.NativeEncodingsEquivalentForStatus(one, retimed), Is.False);
        }

        [Test]
        public void DifficultyNameSurvivesRoundTrip()
        {
            // A set can hold several difficulties only if each encodes its own Version (the osu
            // identity key). A named difficulty must survive the encode/decode round-trip.
            var named = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            named.BeatmapInfo.DifficultyName = "Hard";

            string encoded = encode(named, null);
            Assert.That(encoded, Does.Contain("Version:Hard"));
            Assert.That(decode(encoded).BeatmapInfo.DifficultyName, Is.EqualTo("Hard"));

            // A blank difficulty name falls back to the format's default marker (never "Version:").
            var blank = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            blank.BeatmapInfo.DifficultyName = "";
            Assert.That(encode(blank, null), Does.Contain("Version:type!beat"));
        }

        [Test]
        public void MetadataTagsSurviveRoundTrip()
        {
            // The editor's Tags field must reach the submitted .osu (was hardcoded, so tags the
            // author set in-game never reached the website's beatmapsets.tags on upload).
            var source = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            source.Metadata.Tags = "cover acoustic slow";

            string encoded = encode(source, null);
            Assert.That(encoded, Does.Contain("Tags:cover acoustic slow"));
            Assert.That(decode(encoded).Metadata.Tags, Is.EqualTo("cover acoustic slow"));

            // Unset tags produce NO default tags: an empty Tags line, decoding to empty.
            var untagged = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            string untaggedOsu = encode(untagged, null);
            Assert.That(untaggedOsu, Does.Not.Contain("typebeat lyrics typing"));
            Assert.That(decode(untaggedOsu).Metadata.Tags, Is.Empty);
        }

        [Test]
        public void SourceSurvivesEditorSaveAndNewlinesStayInOneField()
        {
            var source = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            source.Metadata.Source = "album\r\nsource\nnotes";

            string encoded = encode(source, null);
            string expectedSource = "album  source notes";

            Assert.That(encoded.Split('\n').Count(line => line.TrimEnd('\r').StartsWith("Source:", StringComparison.Ordinal)), Is.EqualTo(1));
            Assert.That(encoded, Does.Contain($"Source:{expectedSource}"));

            var reloaded = decode(encoded);
            Assert.That(reloaded.Metadata.Source, Is.EqualTo(expectedSource));
            Assert.That(encode(reloaded, null), Is.EqualTo(encoded), "the value remains stable on the next editor save");
        }

        [Test]
        public void EmptySourceAddsNoMetadataLine()
        {
            var unset = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            var whitespace = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            whitespace.Metadata.Source = "\r\n  \t";

            string oldShape = encode(unset, null);
            string emptySourceShape = encode(whitespace, null);

            Assert.Multiple(() =>
            {
                Assert.That(oldShape, Does.Not.Contain("Source:"));
                Assert.That(emptySourceShape, Does.Not.Contain("Source:"));
                Assert.That(emptySourceShape, Is.EqualTo(oldShape), "an absent Source must preserve the previous map encoding");
                Assert.That(decode(emptySourceShape).Metadata.Source, Is.Empty);
            });
        }

        [Test]
        public void OriginalTitleAndArtistSurviveRoundTrip()
        {
            // The editor's romanised (Title/Artist) and original (TitleUnicode/ArtistUnicode)
            // fields are DISTINCT text boxes; the encoder was duplicating the romanised value
            // into both, so an author's entered original text never reached the website.
            var source = buildBeatmap(singleLine(), "Ultra Soul", "Neon Nights", "song.mp3");
            source.Metadata.ArtistUnicode = "ウルトラソウル";
            source.Metadata.TitleUnicode = "ネオンナイツ";

            string encoded = encode(source, null);

            Assert.Multiple(() =>
            {
                Assert.That(encoded, Does.Contain("Title:Neon Nights"));
                Assert.That(encoded, Does.Contain("TitleUnicode:ネオンナイツ"));
                Assert.That(encoded, Does.Contain("Artist:Ultra Soul"));
                Assert.That(encoded, Does.Contain("ArtistUnicode:ウルトラソウル"));
            });

            var reloaded = decode(encoded);

            Assert.Multiple(() =>
            {
                Assert.That(reloaded.Metadata.Title, Is.EqualTo("Neon Nights"));
                Assert.That(reloaded.Metadata.TitleUnicode, Is.EqualTo("ネオンナイツ"));
                Assert.That(reloaded.Metadata.Artist, Is.EqualTo("Ultra Soul"));
                Assert.That(reloaded.Metadata.ArtistUnicode, Is.EqualTo("ウルトラソウル"));
            });

            // No separate original set; TitleUnicode/ArtistUnicode fall back to the romanised
            // value rather than writing (and round-tripping) a blank line.
            var noOriginal = buildBeatmap(singleLine(), "Artist", "Title", "song.mp3");
            string noOriginalOsu = encode(noOriginal, null);

            Assert.Multiple(() =>
            {
                Assert.That(noOriginalOsu, Does.Contain("TitleUnicode:Title"));
                Assert.That(noOriginalOsu, Does.Contain("ArtistUnicode:Artist"));
            });
        }

        private static List<LyricLine> singleLine() => new List<LyricLine>
        {
            new LyricLine
            {
                RawText = "hello world",
                StartTime = 1000,
                EndTime = 3000,
                SingEndTime = 2800,
                Units = new[]
                {
                    new TimedUnit { Text = "hello", StartTime = 1000, EndTime = 1900, Source = TimingSource.Explicit },
                    new TimedUnit { Text = "world", StartTime = 1900, EndTime = 2800, Source = TimingSource.Explicit },
                },
            },
        };

        private static Beatmap buildBeatmap(IReadOnlyList<LyricLine> lines, string artist, string title, string audio)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = artist;
            beatmap.Metadata.Title = title;
            beatmap.Metadata.AudioFile = audio;

            bool anyWords = lines.Any(l => l.Units.Count > 1);

            for (int i = 0; i < lines.Count; i++)
            {
                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = lines[i].StartTime,
                    LineIndex = i,
                    Line = lines[i],
                    Granularity = anyWords ? TimingGranularity.Word : TimingGranularity.Line,
                });
            }

            return beatmap;
        }

        private static Beatmap roundTrip(Beatmap source) => decode(encode(source, null));

        private static string encode(Beatmap source, Storyboard? storyboard)
        {
            var sb = new StringBuilder();
            using (var sw = new StringWriter(sb))
                TypeBeatBeatmapEncoder.Encode(source, storyboard, sw);

            return sb.ToString();
        }

        private static Beatmap decode(string text)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
            using var reader = new typebeat.Game.IO.LineBufferedReader(stream);
            return (Beatmap)typebeat.Game.Beatmaps.Formats.Decoder.GetDecoder<Beatmap>(reader).Decode(reader);
        }

        private static Storyboard decodeStoryboard(string text)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
            using var reader = new typebeat.Game.IO.LineBufferedReader(stream);
            return typebeat.Game.Beatmaps.Formats.Decoder.GetDecoder<Storyboard>(reader).Decode(reader);
        }

        private static void assertLinesEqual(LyricLine expected, TypeBeatHitObject actual, int index)
        {
            var line = actual.Line;

            Assert.That(line.RawText, Is.EqualTo(expected.RawText), $"line {index} text");
            Assert.That(line.StartTime, Is.EqualTo(expected.StartTime), $"line {index} StartTime");
            Assert.That(line.EndTime, Is.EqualTo(expected.EndTime), $"line {index} EndTime");
            Assert.That(line.SingEndTime, Is.EqualTo(expected.SingEndTime), $"line {index} SingEndTime");
            Assert.That(line.SealGraceMs, Is.EqualTo(expected.SealGraceMs), $"line {index} SealGraceMs");
            Assert.That(line.Estimated, Is.EqualTo(expected.Estimated), $"line {index} Estimated");
            Assert.That(line.Units.Count, Is.EqualTo(expected.Units.Count), $"line {index} unit count");

            for (int u = 0; u < expected.Units.Count; u++)
            {
                Assert.That(line.Units[u].Text, Is.EqualTo(expected.Units[u].Text), $"line {index} unit {u} text");
                Assert.That(line.Units[u].StartTime, Is.EqualTo(expected.Units[u].StartTime).Within(1e-9), $"line {index} unit {u} start");
                Assert.That(line.Units[u].EndTime, Is.EqualTo(expected.Units[u].EndTime).Within(1e-9), $"line {index} unit {u} end");
            }
        }
    }
}

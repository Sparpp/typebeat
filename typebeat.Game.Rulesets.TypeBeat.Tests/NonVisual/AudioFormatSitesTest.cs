// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.IO;
using NUnit.Framework;
using osu.Framework.Extensions;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Extensions;
using typebeat.Game.Models;
using typebeat.Game.Rulesets.TypeBeat.Import;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Screens.Edit.Submission;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The two places besides the importer that apply the audio content rule: the editor's audio
    /// chooser (<see cref="ResourcesSection.UnsupportedAudioTrackMessage"/>) and the submission
    /// screen's check before export (<see cref="SubmissionAudioCheck"/>). Both judge by content, so a
    /// mislabeled file is the case that matters.
    /// </summary>
    [TestFixture]
    public class AudioFormatSitesTest
    {
        /// <summary>An M4A's opening ftyp box, which is what a renamed iTunes download starts with.</summary>
        private static readonly byte[] m4a_bytes =
        {
            0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'M', (byte)'4', (byte)'A', (byte)' ',
            0x00, 0x00, 0x00, 0x00, (byte)'M', (byte)'4', (byte)'A', (byte)' ', (byte)'i', (byte)'s', (byte)'o', (byte)'m',
        };

        private string tempRoot = null!;

        [SetUp]
        public void SetUp()
        {
            tempRoot = Path.Combine(Path.GetTempPath(), "tb_audio_sites_" + Guid.NewGuid().ToString("N"));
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

        [Test]
        public void TheEditorRefusesAMislabeledTrack()
        {
            string path = Path.Combine(tempRoot, "song.mp3");
            File.WriteAllBytes(path, m4a_bytes);

            string? message = ResourcesSection.UnsupportedAudioTrackMessage(new FileInfo(path));

            Assert.That(message, Is.Not.Null);
            Assert.That(message, Does.Contain("an MP4/M4A container"));
            Assert.That(message, Does.Contain("MP3, Ogg Vorbis or WAV"));
        }

        /// <summary>
        /// The refusal states the rule, not a platform limitation: no platform plays a renamed text
        /// file, and some refused codecs do play on some platforms.
        /// </summary>
        [Test]
        public void EveryRefusalStatesTheRuleRatherThanAPlatformLimit()
        {
            string m4a = Path.Combine(tempRoot, "song.mp3");
            File.WriteAllBytes(m4a, m4a_bytes);

            string text = Path.Combine(tempRoot, "notes.mp3");
            File.WriteAllText(text, "these are lyrics, not a song\n");

            using var storage = new TemporaryNativeStorage($"submission-audio-{Guid.NewGuid()}");

            string?[] formatMessages =
            {
                ResourcesSection.UnsupportedAudioTrackMessage(new FileInfo(m4a)),
                LyricMapImporter.UnsupportedAudioMessage(m4a),
                SubmissionAudioCheck.Check(setWithAudio(storage, "audio.mp3", m4a_bytes), storage.GetStorageForDirectory("files")),
            };

            string?[] notAudioMessages =
            {
                ResourcesSection.UnsupportedAudioTrackMessage(new FileInfo(text)),
                LyricMapImporter.UnsupportedAudioMessage(text),
                SubmissionAudioCheck.Check(setWithAudio(storage, "notes.mp3", File.ReadAllBytes(text)), storage.GetStorageForDirectory("files")),
            };

            Assert.Multiple(() =>
            {
                foreach (string? message in formatMessages)
                {
                    Assert.That(message, Does.Contain("contains an MP4/M4A container, which is not an audio format maps can use"));
                    Assert.That(message, Does.Not.Contain("platform"));
                }

                foreach (string? message in notAudioMessages)
                {
                    Assert.That(message, Does.Contain("does not look like audio (unrecognised data)"));
                    Assert.That(message, Does.Not.Contain("platform"));
                }
            });
        }

        [Test]
        public void TheEditorTakesARealMp3WhateverItIsCalled()
        {
            string path = Path.Combine(tempRoot, "song.ogg");
            AudioFixtures.WriteMinimalMp3(path);

            Assert.That(ResourcesSection.UnsupportedAudioTrackMessage(new FileInfo(path)), Is.Null);
        }

        [Test]
        public void SubmissionStopsOnAMislabeledTrack()
        {
            using var storage = new TemporaryNativeStorage($"submission-audio-{Guid.NewGuid()}");
            var set = setWithAudio(storage, "audio.mp3", m4a_bytes);

            string? message = SubmissionAudioCheck.Check(set, storage.GetStorageForDirectory("files"));

            Assert.That(message, Is.Not.Null);
            Assert.That(message, Does.Contain("audio.mp3"));
            Assert.That(message, Does.Contain("an MP4/M4A container"));
        }

        [Test]
        public void SubmissionPassesARealMp3()
        {
            using var storage = new TemporaryNativeStorage($"submission-audio-{Guid.NewGuid()}");
            var set = setWithAudio(storage, "audio.mp3", AudioFixtures.MinimalMp3());

            Assert.That(SubmissionAudioCheck.Check(set, storage.GetStorageForDirectory("files")), Is.Null);
        }

        [Test]
        public void SubmissionStopsWhenTheAudioIsNotInTheSet()
        {
            using var storage = new TemporaryNativeStorage($"submission-audio-{Guid.NewGuid()}");
            var set = setWithAudio(storage, "audio.mp3", AudioFixtures.MinimalMp3());
            set.Beatmaps[0].Metadata.AudioFile = "other.mp3";

            Assert.That(SubmissionAudioCheck.Check(set, storage.GetStorageForDirectory("files")), Does.Contain("other.mp3"));
        }

        private static BeatmapSetInfo setWithAudio(TemporaryNativeStorage storage, string filename, byte[] audio)
        {
            var beatmapInfo = new BeatmapInfo(new TypeBeatRuleset().RulesetInfo, metadata: new BeatmapMetadata { AudioFile = filename });
            var set = new BeatmapSetInfo(new[] { beatmapInfo });
            set.Files.Add(new RealmNamedFileUsage(new RealmFile { Hash = writeToFileStore(storage, audio) }, filename));
            return set;
        }

        private static string writeToFileStore(TemporaryNativeStorage storage, byte[] contents)
        {
            string hash;

            using (var ms = new MemoryStream(contents))
                hash = ms.ComputeSHA2Hash();

            using (var stream = storage.GetStorageForDirectory("files").GetStream(new RealmFile { Hash = hash }.GetStoragePath(), FileAccess.Write, FileMode.Create))
                stream.Write(contents);

            return hash;
        }
    }
}

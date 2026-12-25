// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Platform;
using typebeat.Game.Configuration;
using typebeat.Game.Extensions;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>A save that runs out of disk space leaves the settings of the save before it.</summary>
    [TestFixture]
    public class SettingsOnAFullDiskTest
    {
        private string directory = null!;

        [SetUp]
        public void SetUp() => directory = Path.Combine(Path.GetTempPath(), "typebeat-full-disk-" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown()
        {
            try { Directory.Delete(directory, true); } catch { }
        }

        [Test]
        public void AFailedSaveKeepsTheSettings()
        {
            var storage = new SmallStorage(directory);

            using (var config = new OsuConfigManager(storage))
            {
                config.SetValue(OsuSetting.Username, "someone");
                config.SetValue(OsuSetting.UIScale, 1.3f);
                Assert.That(config.Save(), Is.True);

                storage.Full = true;
                config.SetValue(OsuSetting.UIScale, 1.2f);
                Assert.That(config.Save(), Is.False);
                Assert.That(Directory.GetFiles(directory).Select(Path.GetFileName), Is.EqualTo(new[] { "game.ini" }), "and nothing half-written is left");
            }

            using var next = new OsuConfigManager(new NativeStorage(directory));

            Assert.That(next.Get<string>(OsuSetting.Username), Is.EqualTo("someone"));
            Assert.That(next.Get<float>(OsuSetting.UIScale), Is.EqualTo(1.3f));
        }

        [Test]
        public void AFailedWriteKeepsTheOldFile()
        {
            var storage = new SmallStorage(directory);
            string text = new string('a', 100_000);

            storage.WriteAllTextSafely("folder/file.json", text);

            storage.Full = true;
            Assert.Throws<IOException>(() => storage.WriteAllTextSafely("folder/file.json", "b"));
            Assert.That(File.ReadAllText(Path.Combine(directory, "folder", "file.json")), Is.EqualTo(text));

            storage.Full = false;
            storage.WriteAllTextSafely("folder/file.json", "c");
            Assert.That(File.ReadAllText(Path.Combine(directory, "folder", "file.json")), Is.EqualTo("c"));
            Assert.That(Directory.GetFiles(Path.Combine(directory, "folder")), Has.Length.EqualTo(1));
        }

        private class SmallStorage : NativeStorage
        {
            public bool Full;

            public SmallStorage(string path)
                : base(path)
            {
            }

            public override Stream GetStream(string path, FileAccess access = FileAccess.Read, FileMode mode = FileMode.OpenOrCreate)
                => access != FileAccess.Read && Full ? new FullStream(GetFullPath(path, true), mode, access) : base.GetStream(path, access, mode);
        }

        private class FullStream : FileStream
        {
            public FullStream(string path, FileMode mode, FileAccess access)
                : base(path, mode, access)
            {
            }

            public override void Write(byte[] buffer, int offset, int count) => throw new IOException("No space left on device");

            public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("No space left on device");
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Platform;
using typebeat.Game.Configuration;
using typebeat.Game.IO;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>Moving the data folder: the game finds everything at the next start, however far the move got.</summary>
    [TestFixture]
    [NonParallelizable]
    public class DataFolderMoveTest
    {
        private string directory = null!;
        private NativeStorage oldFolder = null!;
        private NativeStorage newFolder = null!;

        [SetUp]
        public void SetUp()
        {
            directory = Path.Combine(Path.GetTempPath(), "typebeat-data-move-" + Guid.NewGuid().ToString("N"));
            oldFolder = new NativeStorage(Path.Combine(directory, "old"));
            newFolder = new NativeStorage(Path.Combine(directory, "new"));

            File.WriteAllText(oldFolder.GetFullPath("client.realm", true), "maps");
            File.WriteAllText(oldFolder.GetFullPath("files/a/song", true), "song");
        }

        [TearDown]
        public void TearDown()
        {
            try { Directory.Delete(directory, true); } catch { }
        }

        [Test]
        public void EndedWhileTheOldFilesAreDeleted()
        {
            Assert.Throws<OperationCanceledException>(() => new InterruptedStorage(oldFolder).Migrate(newFolder));

            Assert.That(newFolder.Exists("client.realm") && newFolder.Exists("files/a/song"), Is.True);
            Assert.That(storedFolder(), Is.EqualTo(newFolder.GetFullPath(".")));
        }

        [Test]
        public void MovedInFull()
        {
            Assert.That(new OsuStorage(null!, oldFolder).Migrate(newFolder), Is.True);

            Assert.That(newFolder.Exists("client.realm") && newFolder.Exists("files/a/song"), Is.True);
            Assert.That(Directory.GetFileSystemEntries(oldFolder.GetFullPath(".")).Select(Path.GetFileName), Is.EqualTo(new[] { "storage.ini" }));
            Assert.That(storedFolder(), Is.EqualTo(newFolder.GetFullPath(".")));
        }

        /// <summary>Where the next start looks.</summary>
        private string storedFolder()
        {
            using var config = new StorageConfigManager(oldFolder);
            return config.Get<string>(StorageConfig.FullPath);
        }

        /// <summary>Stops as soon as the first old file is to be deleted.</summary>
        private class InterruptedStorage : OsuStorage
        {
            private readonly Storage original;

            public InterruptedStorage(Storage original)
                : base(null!, original)
            {
                this.original = original;
            }

            // Looked at for every file, both to copy it and to delete it.
            public override string[] IgnoreFiles => original != null && UnderlyingStorage != original ? throw new OperationCanceledException() : base.IgnoreFiles;
        }
    }
}

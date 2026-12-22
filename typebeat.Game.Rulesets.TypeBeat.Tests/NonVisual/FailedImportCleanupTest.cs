// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// An archive's files are written to the store before anything is recorded in realm, and startup
    /// cleanup only removes files it has a row for. An archive that fails part way (an entry name that
    /// is refused, an entry that does not decompress) must not leave what it had already written on
    /// disk for good: nothing in the game shows those files or offers to delete them.
    /// </summary>
    [TestFixture]
    public class FailedImportCleanupTest
    {
        private string directory = null!;

        [SetUp]
        public void SetUp()
        {
            directory = Path.Combine(Path.GetTempPath(), "typebeat-failed-import-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                Directory.Delete(directory, true);
            }
            catch
            {
                // a leftover temp directory is not worth failing a test over.
            }
        }

        [Test]
        public void FilesOfAnImportThatFailsPartWayAreRemovedByCleanup()
        {
            string oszPath = Path.Combine(directory, "set.osz");

            using (var zip = ZipFile.Open(oszPath, ZipArchiveMode.Create))
            {
                write(zip, "map.osu", "never parsed: the import fails before it reads a map");
                write(zip, "audio.mp3", "a payload the import never uses");
                write(zip, "../outside.txt", "refused by name, after the two above are already in the store");
            }

            using var context = new SynchronousRealmTestContext();
            var storage = new NativeStorage(Path.Combine(directory, "data"));
            using var realm = new RealmAccess(storage, "client.realm");

            var importer = new BeatmapImporter(storage, realm);

            Assert.ThrowsAsync<InvalidOperationException>(() => importer.Import(new ImportTask(oszPath)), "an archive with a refused name does not import");
            Assert.That(storedFiles(storage), Has.Length.EqualTo(2), "the entries ahead of the refused one were already written");

            new RealmFileStore(realm, storage).Cleanup();

            Assert.That(storedFiles(storage), Is.Empty, "nothing the failed import wrote outlives cleanup");
        }

        /// <summary>
        /// Each entry of an archive has a size limit, but nothing bounded their sum: a small archive of
        /// many well-compressed entries could write gigabytes into the store.
        /// </summary>
        [Test]
        public void AnArchiveThatUnpacksToMoreThanTheLimitStopsImporting()
        {
            string oszPath = Path.Combine(directory, "big.osz");

            using (var zip = ZipFile.Open(oszPath, ZipArchiveMode.Create))
            {
                write(zip, "map.osu", "never parsed: the import fails before it reads a map");

                for (int i = 0; i < 5; i++)
                    write(zip, $"file{i}.bin", new string((char)('a' + i), 1000));
            }

            using var context = new SynchronousRealmTestContext();
            var storage = new NativeStorage(Path.Combine(directory, "data"));
            using var realm = new RealmAccess(storage, "client.realm");

            var importer = new BeatmapImporter(storage, realm) { MaximumArchiveSize = 2500 };

            Assert.ThrowsAsync<InvalidOperationException>(() => importer.Import(new ImportTask(oszPath)));
            Assert.That(storedFiles(storage), Has.Length.EqualTo(3), "the import stopped at the entry that passed the limit");

            new RealmFileStore(realm, storage).Cleanup();

            Assert.That(storedFiles(storage), Is.Empty, "and what it had written is removed by cleanup");
        }

        private static string[] storedFiles(Storage storage)
        {
            string files = storage.GetFullPath("files");
            return Directory.Exists(files) ? Directory.EnumerateFiles(files, "*", SearchOption.AllDirectories).ToArray() : Array.Empty<string>();
        }

        private static void write(ZipArchive zip, string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(content);
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NUnit.Framework;
using typebeat.Game.IO;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Map, replay and skin files open the game: on Linux it registers itself as it starts, on macOS the bundle's Info.plist says so.
    /// </summary>
    [TestFixture]
    public class FileTypeRegistrationTest
    {
        private static readonly string[] own_extensions = { ".typb", TypeBeatFileExtensions.REPLAY, TypeBeatFileExtensions.SKIN };
        private static readonly string[] osu_extensions = { ".osz", TypeBeatFileExtensions.OSU_REPLAY, TypeBeatFileExtensions.OSU_SKIN };

        private string directory = null!;

        private string desktopFile => File.ReadAllText(Path.Combine(directory, "applications", LinuxFileAssociations.DESKTOP_FILE));

        [SetUp]
        public void SetUp() => Directory.CreateDirectory(directory = Path.Combine(Path.GetTempPath(), $"typebeat-files-{Guid.NewGuid()}"));

        [TearDown]
        public void TearDown() => Directory.Delete(directory, true);

        private bool install(string executable = "/home/me/typebeat.AppImage", params string[] others) => LinuxFileAssociations.Install(executable, "/nowhere/icon.png", directory, others);

        [Test]
        public void TestLinuxOpensEveryType()
        {
            Assert.That(install(), Is.True);

            var types = XDocument.Load(Path.Combine(directory, "mime", "packages", "typebeat.xml")).Root!.Elements()
                                 .ToDictionary(t => t.Elements().Single(e => e.Name.LocalName == "glob").Attribute("pattern")!.Value.TrimStart('*'), t => t.Attribute("type")!.Value);

            Assert.That(types.Keys, Is.EquivalentTo(own_extensions.Concat(osu_extensions)));
            Assert.That(desktopFile, Does.Contain($"MimeType={string.Join(';', types.Values)};\n"));
            Assert.That(desktopFile, Does.Contain("Exec=\"/home/me/typebeat.AppImage\" %f\n"));
        }

        [Test]
        public void TestLinuxWritesAgainOnlyAfterAMove()
        {
            install();
            Assert.That(install(), Is.False);
            Assert.That(install("/home/me/games/typebeat.AppImage"), Is.True);
            Assert.That(desktopFile, Does.Contain("TryExec=/home/me/games/typebeat.AppImage\n"));
        }

        [Test]
        public void TestLinuxPathWithSpecialCharacters()
        {
            install("/home/me/my $games\\50%.AppImage");
            Assert.That(desktopFile, Does.Contain(@"Exec=""/home/me/my \\$games\\\\50%%.AppImage"" %f"));
            Assert.That(desktopFile, Does.Contain(@"TryExec=/home/me/my $games\\50%.AppImage"));
        }

        /// <summary>
        /// osu!'s files stay with the program that opens them already, but not type!beat's own.
        /// </summary>
        [Test]
        public void TestLinuxLeavesOthersTheirFiles()
        {
            string system = Path.Combine(directory, "system");
            Directory.CreateDirectory(Path.Combine(system, "applications"));
            File.WriteAllText(Path.Combine(system, "applications", "mimeinfo.cache"),
                $"[MIME Cache]\napplication/x-osu-beatmap-archive=osu.desktop;\napplication/x-osu-replay={LinuxFileAssociations.DESKTOP_FILE};\n");

            install(others: system);

            Assert.That(desktopFile, Does.Not.Contain("x-osu-beatmap-archive"));
            Assert.That(desktopFile, Does.Contain("x-osu-replay").And.Contain("x-osu-skin-archive").And.Contain("x-typebeat-beatmap"));
        }

        [Test]
        public void TestMacBundleOpensEveryType()
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "typebeat.sln")))
                root = root.Parent;

            // Without the document type, which is not to be fetched.
            string plist = Regex.Replace(File.ReadAllText(Path.Combine(root!.FullName, "typebeat.Desktop", "MacOS", "Info.plist")), "<!DOCTYPE[^>]*>", string.Empty);
            var values = XDocument.Parse(plist).Root!.Element("dict")!;

            string[] extensions(string rank) => value(values, "CFBundleDocumentTypes").Elements("dict")
                                                                                      .Where(t => value(t, "LSHandlerRank").Value == rank)
                                                                                      .SelectMany(t => value(t, "CFBundleTypeExtensions").Elements("string"))
                                                                                      .Select(e => $".{e.Value}").ToArray();

            Assert.That(extensions("Owner"), Is.EquivalentTo(own_extensions));
            Assert.That(extensions("Alternate"), Is.EquivalentTo(osu_extensions));
            Assert.That(value(values, "CFBundleExecutable").Value, Is.EqualTo("type!beat"));

            static XElement value(XElement dict, string key) => (XElement)dict.Elements("key").Single(k => k.Value == key).NextNode!;
        }
    }
}

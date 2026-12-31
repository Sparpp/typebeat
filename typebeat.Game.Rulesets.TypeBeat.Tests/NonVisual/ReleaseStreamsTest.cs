// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Updater;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Which builds an install may take from the two release streams. The names are the ones the release scripts write.
    /// </summary>
    [TestFixture]
    public class ReleaseStreamsTest
    {
        [TestCase("2026.1226.0-tactile", ReleaseStream.Tactile)]
        [TestCase("2026.1226.0", ReleaseStream.Linear)]
        [TestCase("local debug", ReleaseStream.Linear)]
        public void ABuildIsToldByItsVersion(string version, ReleaseStream expected) => Assert.That(ReleaseStreams.OfBuild(version), Is.EqualTo(expected));

        [TestCase("typebeat-2026.1226.0-win-tactile-full.nupkg", ReleaseStream.Tactile)]
        [TestCase("typebeat-2026.1226.0-osx-x64-tactile-delta.nupkg", ReleaseStream.Tactile)]
        [TestCase("typebeat-2026.1226.0-full.nupkg", ReleaseStream.Linear)]
        [TestCase("typebeat-2026.1226.0-osx-x64-full.nupkg", ReleaseStream.Linear)]
        public void APackageIsToldByItsName(string name, ReleaseStream expected) => Assert.That(ReleaseStreams.OfPackage(name), Is.EqualTo(expected));

        /// <summary>
        /// The channel an install came from is not always the one it follows: a Tactile player gets Linear's builds too.
        /// </summary>
        [TestCase("win")]
        [TestCase("linux")]
        [TestCase("osx")]
        [TestCase("osx-x64")]
        public void BothStreamsAreFoundFromEither(string linear) => Assert.Multiple(() =>
        {
            Assert.That(ReleaseStreams.Channel(linear, ReleaseStream.Linear), Is.EqualTo(linear));
            Assert.That(ReleaseStreams.Channel(linear, ReleaseStream.Tactile), Is.EqualTo($"{linear}-tactile"));
            Assert.That(ReleaseStreams.Channel($"{linear}-tactile", ReleaseStream.Linear), Is.EqualTo(linear));
            Assert.That(ReleaseStreams.Channel($"{linear}-tactile", ReleaseStream.Tactile), Is.EqualTo($"{linear}-tactile"));
        });

        /// <summary>The website answers for every platform at once, by the names of Linear's channels.</summary>
        [TestCase(@"{""tactile"":[""win"",""osx-x64""]}", "win", true)]
        [TestCase(@"{""tactile"":[""win"",""osx-x64""]}", "win-tactile", true)]
        [TestCase(@"{""tactile"":[""win"",""osx-x64""]}", "osx-x64-tactile", true)]
        [TestCase(@"{""tactile"":[""win"",""osx-x64""]}", "osx", false)]
        [TestCase(@"{""tactile"":[]}", "win", false)]
        public void TactileDiffersWhereTheWebsiteSaysSo(string answer, string installed, bool expected)
            => Assert.That(ReleaseStreams.TactileDiffers(answer, installed), Is.EqualTo(expected));

        [Test]
        public void TheWebsiteIsAskedBesideTheFeed([Values("https://example.org/releases", "https://example.org/releases/")] string feed)
            => Assert.That(ReleaseStreams.ComparisonUrl(feed), Is.EqualTo("https://example.org/releases/streams"));

        /// <summary>
        /// Updates are downloaded and applied without asking. With older builds allowed for everybody, whoever controlled the feed could put
        /// every player back on a build with known holes.
        /// </summary>
        [Test]
        public void AnOlderBuildIsOnlyForLeavingTactile() => Assert.Multiple(() =>
        {
            Assert.That(ReleaseStreams.AllowsOlderBuild(ReleaseStream.Linear, ReleaseStream.Linear), Is.False);
            Assert.That(ReleaseStreams.AllowsOlderBuild(ReleaseStream.Linear, ReleaseStream.Tactile), Is.False);
            Assert.That(ReleaseStreams.AllowsOlderBuild(ReleaseStream.Tactile, ReleaseStream.Tactile), Is.False);
            Assert.That(ReleaseStreams.AllowsOlderBuild(ReleaseStream.Tactile, ReleaseStream.Linear), Is.True);
        });

        /// <summary>The updater's only downgrade switch is the rule above. Read from the source: this suite does not reference typebeat.Desktop.</summary>
        [Test]
        public void TheUpdaterAsksThatRule()
        {
            foreach (string file in Directory.GetFiles(Path.Combine(root(), "typebeat.Desktop"), "*.cs", SearchOption.AllDirectories))
            {
                foreach (Match match in Regex.Matches(File.ReadAllText(file), @"AllowVersionDowngrade\s*=\s*([^\r\n]*[^,\r\n])"))
                    Assert.That(match.Groups[1].Value, Is.EqualTo("ReleaseStreams.AllowsOlderBuild(running, chosen)"), file);
            }
        }

        [TestCase("Database version: 75", 75)]
        [TestCase("Database version: 75\r\n", 75)]
        [TestCase("Something else\n\nDatabase version: 76\nMore", 76)]
        [TestCase("Database version: new", null)]
        [TestCase("", null)]
        [TestCase(null, null)]
        public void TheDatabaseVersionIsReadFromTheReleaseNotes(string? notes, int? expected) => Assert.That(ReleaseStreams.DatabaseVersionOf(notes), Is.EqualTo(expected));

        /// <summary>
        /// A build that can't open the database starts with an empty library. That holds for a newer build as well: a fix released on Linear
        /// can come after a Tactile build with a newer database.
        /// </summary>
        [TestCase(75, 75, false, true)]
        [TestCase(76, 75, false, true)]
        [TestCase(75, 76, false, false)]
        [TestCase(75, 75, true, true)]
        [TestCase(75, 76, true, false)]
        // No release before the two streams says.
        [TestCase(null, 75, false, true)]
        [TestCase(null, 75, true, false)]
        public void ABuildThatCannotOpenTheDatabaseIsNotTaken(int? offered, int current, bool isOlderBuild, bool expected)
            => Assert.That(ReleaseStreams.CanOpenDatabase(offered, current, isOlderBuild), Is.EqualTo(expected));

        /// <summary>The release scripts and workflows read the version from this line of the source.</summary>
        [Test]
        public void TheReleaseScriptsFindTheDatabaseVersion()
        {
            var matches = Regex.Matches(File.ReadAllText(Path.Combine(root(), "typebeat.Game", "Database", "RealmAccess.cs")), @"^ *private const int schema_version = (\d+);", RegexOptions.Multiline);

            Assert.That(matches, Has.Count.EqualTo(1));
            Assert.That(int.Parse(matches[0].Groups[1].Value), Is.EqualTo(RealmAccess.SchemaVersion));
        }

        private static string root()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);

            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "typebeat.sln")))
                dir = dir.Parent;

            Assert.That(dir, Is.Not.Null, "could not locate the repository root");
            return dir!.FullName;
        }
    }
}

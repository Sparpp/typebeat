// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using NUnit.Framework;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Updates are downloaded and applied without asking, and the feed is all that says which build is
    /// the newest. With downgrades allowed, whoever controlled the feed could put every player back on
    /// an older build with known holes. Read from the source, as <see cref="WindowIconTest"/> reads
    /// typebeat.Desktop, which this suite does not reference.
    /// </summary>
    [TestFixture]
    public class UpdaterDowngradeTest
    {
        [Test]
        public void TheUpdaterTakesNoOlderBuildFromTheFeed()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);

            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "typebeat.sln")))
                dir = dir.Parent;

            Assert.That(dir, Is.Not.Null, "could not locate the repository root");

            string source = File.ReadAllText(Path.Combine(dir!.FullName, "typebeat.Desktop", "Updater", "VelopackUpdateManager.cs"));

            Assert.That(source, Does.Contain("AllowVersionDowngrade = false"));
            Assert.That(source, Does.Not.Contain("AllowVersionDowngrade = true"));
        }
    }
}

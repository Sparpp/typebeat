// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using NUnit.Framework;
using typebeat.Game.IPC;
using typebeat.Game.Utils;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The OS starts the game for a <c>typebeat://</c> link as <c>"exe" "%1"</c>, so a link with a quote
    /// in it arrives as several arguments. A second instance used to hand such a command line to the
    /// running game as files to import, a path on someone else's share among them.
    /// </summary>
    [TestFixture]
    public class SchemeLinkCommandLineTest
    {
        [Test]
        public void ALinkIsALinkWhateverFollowsIt()
        {
            Assert.Multiple(() =>
            {
                Assert.That(OsuSchemeLinkIPCChannel.IsLinkCommandLine(new[] { "typebeat://s/1" }), Is.True);
                // what `typebeat://s/1.x" "\\host\share\a.osz` becomes on the way through the shell
                Assert.That(OsuSchemeLinkIPCChannel.IsLinkCommandLine(new[] { "typebeat://s/1.x", @"\\host\share\a.osz" }), Is.True);
            });
        }

        [TestCase("typebeat:x.y")]
        [TestCase("typebeat:x/../../../Users/me/a.osz")]
        [TestCase("TYPEBEAT://s/1")]
        public void ALinkNeedsNoSlashesAfterTheScheme(string link)
        {
            Assert.That(OsuSchemeLinkIPCChannel.IsLinkCommandLine(new[] { link, @"\\host\share\a.osz" }), Is.True);
            Assert.That(GameRelaunch.AgainstLaunchDirectory(link, Path.GetTempPath()), Is.EqualTo(link), "a link is never made into a path");
        }

        [Test]
        public void FilesAreNotALink()
        {
            Assert.Multiple(() =>
            {
                Assert.That(OsuSchemeLinkIPCChannel.IsLinkCommandLine(new[] { @"C:\maps\a.osz", "typebeat://s/1" }), Is.False);
                Assert.That(OsuSchemeLinkIPCChannel.IsLinkCommandLine(Array.Empty<string>()), Is.False);
            });
        }
    }
}

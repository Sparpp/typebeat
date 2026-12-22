// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using NUnit.Framework;
using typebeat.Game.Online.API;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// <see cref="DeviceIdentifier"/>: the same device always gets the same id, the system's own id is never in
    /// it, and a placeholder shared by many devices gives none.
    /// </summary>
    [TestFixture]
    public class DeviceIdentifierTest
    {
        private const string system_id = "1b4e28ba-2fa1-11d2-883f-0016d3cca427";

        [Test]
        public void ASystemIdGivesOneStableId_HoweverItIsWritten_AndDoesNotShowInIt()
        {
            string id = DeviceIdentifier.Derive(system_id);

            Assert.Multiple(() =>
            {
                Assert.That(id, Does.Match("^[0-9a-f]{32}$"), "the form the website accepts");
                Assert.That(id, Is.Not.EqualTo(system_id.Replace("-", string.Empty)));
                Assert.That(DeviceIdentifier.Derive(system_id.ToUpperInvariant()), Is.EqualTo(id));
                Assert.That(DeviceIdentifier.Derive(system_id.Replace("-", string.Empty) + "\n"), Is.EqualTo(id));
                Assert.That(DeviceIdentifier.Derive("1b4e28ba-2fa1-11d2-883f-0016d3cca428"), Is.Not.EqualTo(id));
            });
        }

        [Test]
        public void AnAndroidPhonesShorterIdGivesOneToo()
        {
            string id = DeviceIdentifier.Derive("8f2b1c0d4e5a6978");

            Assert.Multiple(() =>
            {
                Assert.That(id, Does.Match("^[0-9a-f]{32}$"));
                Assert.That(DeviceIdentifier.Derive("8f2b1c0d4e5a6979"), Is.Not.EqualTo(id));
            });
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("\n")]
        [TestCase("uninitialized")]
        [TestCase("0000000000000000")]
        [TestCase("00000000-0000-0000-0000-000000000000")]
        public void AMissingOrPlaceholderSystemIdGivesNone(string? systemId)
            => Assert.That(DeviceIdentifier.Derive(systemId), Is.Empty);

        [Test]
        [Platform("Win")]
        public void ThisComputerHasOne()
            => Assert.That(DeviceIdentifier.Current, Does.Match("^[0-9a-f]{32}$"));
    }
}

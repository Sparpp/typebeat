// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using Assert = NUnit.Framework.Legacy.ClassicAssert;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class TypeBeatModLiterateTest
    {
        [Test]
        public void IsRankedWithLtAcronym()
        {
            var mod = new TypeBeatModLiterate();

            Assert.AreEqual("LT", mod.Acronym);
            Assert.IsTrue(mod.Ranked);
        }
    }
}

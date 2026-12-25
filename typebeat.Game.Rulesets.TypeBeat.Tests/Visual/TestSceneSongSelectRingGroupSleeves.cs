// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The same with the cards in a ring.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectRingGroupSleeves : TestSceneSongSelectGroupSleeves
    {
        protected override bool Ring => true;

        [Test]
        public void TestScrollingGoesPastOpenSleeves() => ScrollPastOpenSleeves();
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The pictures of the cards on their way out of a hand in a ring, which shows every card it holds.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectRingLeavingPictures : LeavingPicturesTestScene
    {
        protected override bool Ring => true;
    }
}

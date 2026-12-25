// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// <see cref="TestSceneSongSelectFavouriteButton"/> in the classic song select.
    /// </summary>
    [TestFixture]
    public partial class TestSceneClassicSongSelectFavouriteButton : TestSceneSongSelectFavouriteButton
    {
        protected override bool InClassic => true;
    }
}

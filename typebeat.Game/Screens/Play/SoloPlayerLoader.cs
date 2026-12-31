// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;

namespace typebeat.Game.Screens.Play
{
    /// <summary>
    /// The loader both solo song selects push. It goes straight into the playfield (<see cref="PlayerLoader.InstantStart"/>):
    /// no song details, settings panels or disclaimers, and the player is pushed the moment it has loaded.
    /// </summary>
    public partial class SoloPlayerLoader : PlayerLoader
    {
        protected override bool InstantStart => true;

        public SoloPlayerLoader(Func<Player> createPlayer)
            : base(createPlayer)
        {
        }
    }
}

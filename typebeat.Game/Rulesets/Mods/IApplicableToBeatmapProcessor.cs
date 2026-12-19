// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using typebeat.Game.Beatmaps;

namespace typebeat.Game.Rulesets.Mods
{
    /// <summary>
    /// Interface for a <see cref="Mod"/> that applies changes to an <see cref="IBeatmapProcessor"/>.
    /// </summary>
    public interface IApplicableToBeatmapProcessor : IApplicableMod
    {
        /// <summary>
        /// Applies this <see cref="Mod"/> to an <see cref="IBeatmapProcessor"/>.
        /// </summary>
        void ApplyToBeatmapProcessor(IBeatmapProcessor beatmapProcessor);
    }
}

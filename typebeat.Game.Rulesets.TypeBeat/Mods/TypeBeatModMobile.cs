// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using typebeat.Game.Rulesets.Mods;

namespace typebeat.Game.Rulesets.TypeBeat.Mods
{
    /// <summary>
    /// The synthetic "MB" (Mobile) SYSTEM MARK (backlog 513). A score carries it when it was played in
    /// the PHONE APP, which adds it to every play (<c>Ruleset.GetMobileMod</c>), or in the BROWSER with
    /// at least one of its keys arriving through a phone's on-screen keyboard (the /play page's
    /// soft-keyboard path), where the server writes it. No client ever offers it, and the desktop never
    /// sends it.
    ///
    /// <para>IT CHANGES NO NUMBER. It is priced at exactly 1.0x everywhere a mod is priced: this
    /// ruleset's <c>TypeBeatScoreMultiplierCalculator</c> leaves it unlisted (1.0 by construction),
    /// <c>PerformancePoints.ModMultiplier</c> treats it as neutral, and the server's score-side
    /// <c>ModMultiplier</c> and pp table carry the same 1.0. A play from the app ranks as a desktop one
    /// does, and a browser play is stored unranked whatever its mods, so the mark is a visible note on
    /// the row and nothing else.</para>
    ///
    /// <para>WHY IT MUST EXIST HERE AT ALL: everything a stored score flows through resolves its
    /// acronym against the ruleset's mod list, and an unlisted one becomes <c>UnknownMod</c> ("MB??",
    /// "Unknown mod (MB)"). Listing it as a <see cref="ModType.System"/> mod makes it resolve without
    /// making it selectable, exactly as <see cref="TypeBeatModClassic"/> does for "CL".</para>
    ///
    /// <para><see cref="Ranked"/> is TRUE, deliberately: the mark says how the keys were typed, not
    /// that the play broke a rule, so it must never be what refuses a play its place or its pp in the
    /// game's own logic (<c>Ruleset.ScoreEarnsPerformancePoints</c> reads every mod's flag). What keeps
    /// a browser play off the ranked board is the server's browser rule, which does not read mods.</para>
    /// </summary>
    public class TypeBeatModMobile : Mod
    {
        public override string Name => "Mobile";

        public override string Acronym => "MB";

        public override IconUsage? Icon => FontAwesome.Solid.MobileAlt;

        public override LocalisableString Description => "Play submitted on phone";

        public override ModType Type => ModType.System;

        public override bool UserPlayable => false;

        /// <summary>
        /// Ranked: the mark never unranks a play by itself. See the class note.
        /// </summary>
        public override bool Ranked => true;
    }
}

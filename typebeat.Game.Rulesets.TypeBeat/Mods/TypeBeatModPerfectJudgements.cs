// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Localisation;
using typebeat.Game.Rulesets.Mods;

namespace typebeat.Game.Rulesets.TypeBeat.Mods
{
    public class TypeBeatModPerfectJudgements : Mod, IApplicableMod
    {
        public const double MULTIPLIER = 1.00;
        public const double WINDOW_MS = 50;

        public override string Name => "Perfect Judgements";
        public override string Acronym => "PF";
        public override LocalisableString Description => "Now you can get 101% just like in maimai and CHUNITHM!";
        public override ModType Type => ModType.Conversion;
        public override bool Ranked => false;
        public override bool LocalOnly => true;
        public override bool ValidForMultiplayer => false;
        public override bool ValidForMultiplayerAsFreeMod => false;

#pragma warning disable CS0672
        public override double ScoreMultiplier => MULTIPLIER;
#pragma warning restore CS0672
    }
}

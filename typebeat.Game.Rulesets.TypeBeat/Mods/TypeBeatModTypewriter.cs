using System;
using osu.Framework.Localisation;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.Mods
{
    public class TypeBeatModTypewriter : Mod, IApplicableToTypingEngine
    {
        public const double MULTIPLIER = 1.04;

        public override string Name => "Typewriter";
        public override string Acronym => "TW";
        public override ModType Type => ModType.DifficultyIncrease;
        public override LocalisableString Description => "Let's go back to the good old days where you can't take back your mistakes!";
        public override bool Ranked => false;
#pragma warning disable CS0672
        public override double ScoreMultiplier => MULTIPLIER;
        public override bool ValidForMultiplayer => false;
        public override bool ValidForMultiplayerAsFreeMod => false;

#pragma warning restore CS0672
        public override Type[] IncompatibleMods => new[] { typeof(TypeBeatModGatekeeper), typeof(TypeBeatModFletcher),
            // No Fail is intentionally disabled to retain Typewriter's identity.
            typeof(TypeBeatModNoFail), typeof(TypeBeatModPuppeteer) };

        public void ApplyToEngine(TypingEngine engine)
        {
            engine.Typewriter = true;
            engine.FletcherEnabled = true;
            engine.StrictSpaces = engine.WrongInputOnWordGaps = engine.AllowWrongInput = true;
            engine.ManualNewlines = true;
            engine.SpaceSkipsWord = engine.NewlineOnTypedLetter = false;
        }
    }
}

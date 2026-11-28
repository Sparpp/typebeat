// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using osu.Framework.Graphics.Sprites;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Scoring;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The synthetic "MB" Mobile SYSTEM MARK (backlog 503): it must RESOLVE (so a stored browser
    /// play typed on a phone's on-screen keyboard renders "Mobile" rather than UnknownMod), it must
    /// NOT be selectable, it must never unrank a play by itself, and it must change no number
    /// (1.0x on the score side and the pp side).
    /// </summary>
    [TestFixture]
    public class TypeBeatModMobileTest
    {
        [Test]
        public void ResolvesToMobile()
        {
            var ruleset = new TypeBeatRuleset();

            // What every stored score flows through when its acronym is read.
            Mod? resolved = ruleset.CreateModFromAcronym("MB");

            Assert.That(resolved, Is.InstanceOf<TypeBeatModMobile>());

            var mod = (TypeBeatModMobile)resolved!;

            Assert.Multiple(() =>
            {
                Assert.That(mod.Acronym, Is.EqualTo("MB"));
                Assert.That(mod.Name, Is.EqualTo("Mobile"), "the server's ModInfo.Name(\"MB\") says the same");
                Assert.That(mod.Icon, Is.EqualTo(FontAwesome.Solid.MobileAlt));
                Assert.That(mod.Ranked, Is.True, "the mark never unranks a play by itself");
            });
        }

        [Test]
        public void TheAcronymIsTheRulesetsAlone()
        {
            // No other mod of the ruleset, System column included, answers to "MB".
            var all = new TypeBeatRuleset().CreateAllMods().ToList();

            Assert.That(all.Count(m => m.Acronym == "MB"), Is.EqualTo(1));
            Assert.That(all.Select(m => m.Acronym), Is.Unique);
        }

        [Test]
        public void IsASystemMark_NotPlayerSelectable()
        {
            var mod = new TypeBeatModMobile();

            Assert.Multiple(() =>
            {
                Assert.That(mod.Type, Is.EqualTo(ModType.System));
                Assert.That(mod.UserPlayable, Is.False);
            });

            var ruleset = new TypeBeatRuleset();

            var selectable =
                from type in new[] { ModType.DifficultyReduction, ModType.DifficultyIncrease, ModType.Conversion, ModType.Automation, ModType.Fun }
                from candidate in ruleset.GetModsFor(type)
                select candidate.Acronym;

            Assert.That(selectable, Does.Not.Contain("MB"), "MB must never appear in the mod picker");
            Assert.That(ruleset.GetModsFor(ModType.System).OfType<TypeBeatModMobile>().Count(), Is.EqualTo(1));
        }

        [Test]
        public void ChangesNoNumber()
        {
            var mod = new TypeBeatModMobile();
            var calculator = new TypeBeatScoreMultiplierCalculator(new ScoreMultiplierContext(new BeatmapDifficulty()));

            Assert.Multiple(() =>
            {
                Assert.That(calculator.CalculateFor(new Mod[] { mod }), Is.EqualTo(1.0));
                Assert.That(PerformancePoints.ModMultiplier(new Mod[] { mod }, 500), Is.EqualTo(1.0));

                // Stacked with priced mods it is a no-op on both sides: a stray factor hides inside a
                // single-mod check whenever the neutral answer happens to be right.
                var fletcher = new TypeBeatModFletcher();
                Assert.That(calculator.CalculateFor(new Mod[] { mod, fletcher }), Is.EqualTo(calculator.CalculateFor(new Mod[] { fletcher })));
                Assert.That(PerformancePoints.ModMultiplier(new Mod[] { mod, new TypeBeatModClassic() }, 500),
                    Is.EqualTo(PerformancePoints.ModMultiplier(new Mod[] { new TypeBeatModClassic() }, 500)));
            });
        }
    }
}

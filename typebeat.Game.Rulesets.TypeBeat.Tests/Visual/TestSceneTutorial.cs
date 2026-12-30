// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.Testing;
using typebeat.Game.Rulesets.TypeBeat.Tutorial;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The tutorial has the player play a line for each thing it teaches, over and over until they get it right.
    /// </summary>
    public partial class TestSceneTutorial : OsuManualInputManagerTestScene
    {
        private readonly TypeBeatRuleset ruleset = new TypeBeatRuleset();

        private TutorialRun run = null!;

        private TutorialTypist? typist;

        [SetUpSteps]
        public void SetUpSteps() => AddStep("get a player", () =>
        {
            typist?.Stop();
            typist = new TutorialTypist(InputManager, ruleset);
        });

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void TestTheGameShowsHowItIsDone(int section)
        {
            AddStep("let the game play", () => Child = run = new TutorialRun(ruleset, TutorialScript.Sections[section].Practice!, true));
            AddUntilStep("got it right", () => run.Passed, () => Is.True);
        }

        [TestCase(0, TutorialPlayer.GetsItRight, true)]
        [TestCase(1, TutorialPlayer.GetsItRight, true)]
        [TestCase(2, TutorialPlayer.GetsItRight, true)]
        [TestCase(3, TutorialPlayer.GetsItRight, true)]
        [TestCase(0, TutorialPlayer.TypesNothing, false)]
        [TestCase(0, TutorialPlayer.IsLate, false)]
        [TestCase(0, TutorialPlayer.LeavesATypo, false)]
        [TestCase(1, TutorialPlayer.LetsGoEarly, false)]
        [TestCase(2, TutorialPlayer.TypesNothing, false)]
        [TestCase(3, TutorialPlayer.TypesNothing, false)]
        public void TestThePlayerPlays(int section, TutorialPlayer player, bool right)
        {
            AddStep("let the player play", () => Child = run = new TutorialRun(ruleset, TutorialScript.Sections[section].Practice!, false));
            AddUntilStep("loaded", () => run.IsLoaded);
            AddStep("play", () => typist!.Type(run, player));
            AddUntilStep("over", () => run.Passed, () => Is.EqualTo(right));
        }

        protected override void Update()
        {
            base.Update();
            typist?.Update();
        }
    }
}

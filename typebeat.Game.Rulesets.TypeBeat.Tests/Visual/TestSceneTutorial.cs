// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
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
        private bool handedOver;

        private IEnumerable<bool> greyed => run.ChildrenOfType<TutorialGreyable>().Select(g => g.Greyed);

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
            AddAssert("grey", () => greyed, () => Is.All.True);
        }

        [Test]
        public void TestGreyUntilThePlayerGoesOnFromTheTypo()
        {
            bool greyBefore = false;

            AddStep("let the player play", () =>
            {
                Child = run = new TutorialRun(ruleset, TutorialScript.Sections[3].Practice!, false);
                run.HandedOver += () => handedOver = true;
                handedOver = false;
            });
            AddUntilStep("handed over", () =>
            {
                if (!handedOver && run.IsLoaded)
                    greyBefore = greyed.All(g => g);

                return handedOver;
            });
            AddAssert("was grey", () => greyBefore);
            AddAssert("not grey any more", () => greyed, () => Is.All.False);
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
            AddAssert("grey only where the game starts it", () => greyed, () => Is.All.EqualTo(run.Practice.Typo != null));
            AddStep("play", () => typist!.Type(run, player));
            AddUntilStep("over", () => run.Passed, () => Is.EqualTo(right));
        }

        [Test]
        public void TestEverythingSaidIsSpoken()
        {
            TutorialVoice voice = null!;

            AddStep("get the voice", () => Child = voice = new TutorialVoice());

            foreach (var caption in TutorialScript.Sections.SelectMany(s => s.Captions))
                AddUntilStep($"\"{caption.Text}\"", () => voice.LengthOf(caption), () => Is.GreaterThan(1000));
        }

        [Test]
        public void TestTheVoiceWaits()
        {
            TutorialVoice voice = null!;

            AddStep("get the voice", () => Child = voice = new TutorialVoice());
            AddUntilStep("loaded", () => voice.IsLoaded);

            AddStep("say something", () => voice.Say(TutorialScript.Sections[0].Captions[3]));
            AddUntilStep("speaks", () => voice.Speaking);
            AddStep("hold", () => voice.Held = true);
            AddUntilStep("doesn't speak", () => !voice.Speaking);
            AddStep("say something else", () => voice.Say(TutorialScript.Sections[0].Captions[2]));
            AddWaitStep("wait", 3);
            AddAssert("doesn't speak", () => !voice.Speaking);
            AddStep("let go", () => voice.Held = false);
            AddUntilStep("speaks", () => voice.Speaking);
        }

        protected override void Update()
        {
            base.Update();
            typist?.Update();
        }
    }
}

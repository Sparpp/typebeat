// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Configuration;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>The stage after a seek back shows nothing of what came later.</summary>
    public partial class TestSceneTypeBeatReplayControls
    {
        /// <summary>
        /// The caret is hidden once a line is typed and fades in on the next one. A seek back that cuts the fade short
        /// lands on a line being typed, where it is fully shown.
        /// </summary>
        [Test]
        public void TestCaretIsShownAfterSeekingBackWhileItFadesIn()
        {
            double time = 3500;

            AddStep("map", () => map = new[] { line("abcd", 0, 12000, 1000, 3000), line("next", 12000, 20000, 13000, 16000) });
            watch(() => replay(false, (1000, 'a'), (1500, 'b'), (2000, 'c'), (2500, 'd')));

            seekTo(time);
            AddUntilStep("the line is typed and the caret hidden", () => watched.Engine.IsLineComplete && !stage.PlayerCaretVisible);

            AddUntilStep("step on to where the next line has just been handed over", () =>
            {
                if (watched.Engine.ActiveLineIndex == 1)
                    return true;

                if (System.Math.Abs(watched.FrameStableClock.CurrentTime - time) < 1)
                    watcher.Seek(time += 45);

                return false;
            });
            AddAssert("the caret is not shown yet", () => stage.PlayerCaretVisible, () => Is.False);

            seekTo(1700);
            AddAssert("back on the first line", () => watched.Engine.ActiveLineIndex, () => Is.Zero);
            AddUntilStep("the caret is shown", () => stage.PlayerCaretVisible);
        }

        /// <summary>
        /// A wrong key's letter pops up and its cell shakes, and a right one's cell jumps. A seek back that cuts any of
        /// them short leaves nothing of it.
        /// </summary>
        [Test]
        public void TestKeyFeedbackIsGoneAfterSeekingBackDuringIt()
        {
            float rest = 0;

            AddStep("map", () => map = new[] { line("abcd", 0, 12000, 1000, 5000), line("next", 12000, 20000, 13000, 16000) });
            AddStep("no text pop in", () => rulesetConfig.SetValue(TypeBeatRulesetSetting.TextPopIn, false));
            watch(() => replay(false, (1000, 'a'), (2500, 'z')));

            seekTo(500);
            AddStep("note where the second letter is", () => rest = betweenLetters());
            seekTo(1030);
            AddUntilStep("the first letter jumps", () => stage.DisplayAt(0)!.CellVisualScale(0), () => Is.GreaterThan(1.01f));
            seekTo(500);
            AddUntilStep("it is back to size", () => stage.DisplayAt(0)!.CellVisualScale(0), () => Is.EqualTo(1f));

            seekTo(2524);
            AddUntilStep("the wrong letter is up", () => stage.WrongKeyLetters, () => Is.EqualTo(new[] { "z" }));
            AddAssert("the second letter is out of place", betweenLetters, () => Is.Not.EqualTo(rest).Within(0.5f));
            seekTo(1500);
            AddUntilStep("the wrong letter is gone", () => stage.WrongKeyLetters, () => Is.Empty);
            AddUntilStep("the second letter is in place", betweenLetters, () => Is.EqualTo(rest).Within(0.05f));

            AddStep("restore text pop in", () => rulesetConfig.GetBindable<bool>(TypeBeatRulesetSetting.TextPopIn).SetDefault());

            float betweenLetters() => stage.DisplayAt(0)!.CellScreenQuad(1).Centre.X - stage.DisplayAt(0)!.CellScreenQuad(3).Centre.X;
        }

        private TypeBeatRulesetConfigManager rulesetConfig => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;
    }
}

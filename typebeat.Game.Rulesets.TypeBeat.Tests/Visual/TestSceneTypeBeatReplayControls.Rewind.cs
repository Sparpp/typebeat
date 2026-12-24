// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;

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
    }
}

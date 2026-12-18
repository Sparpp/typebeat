// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Utils;
using typebeat.Game.Rulesets.TypeBeat.UI;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A moved window re-fades only the cells whose alpha changes, and the stage skips the whole pass
    /// while nothing the window depends on has moved. These pin that every cell still settles on
    /// exactly the window the current caret, cap and radius describe: after typing forward, after a
    /// backspace walks the caret back, and after the radius changes mid-line.
    /// </summary>
    public partial class TestSceneTypeBeatFlashlight
    {
        private const float soft_alpha = 0.35f;

        /// <summary>Line 0's alpha per cell for the live caret, as the stage computes it: one stream of
        /// both lines' countable chars, capped at line 0's last slot while it is still being typed.</summary>
        private float[] expectedActiveAlphas()
        {
            int countable0 = engine.Lines[0].Cells.Count(FlashlightWindow.IsCountable);
            int countable1 = engine.Lines[1].Cells.Count(FlashlightWindow.IsCountable);
            int slot = engine.Lines[0].Cells.Take(engine.CaretIndex).Count(FlashlightWindow.IsCountable);
            int maxRight = engine.IsLineComplete ? int.MaxValue : countable0 - 1;

            var windows = FlashlightWindow.ComputeStreamWindows(new[] { countable0, countable1 }, slot, drawableRuleset.FlashlightVisibleRadius, maxRight);
            return FlashlightWindow.ComputeWindowAlphas(engine.Lines[0].Cells, windows[0], soft_alpha);
        }

        private bool activeLineSettled()
        {
            float[] expected = expectedActiveAlphas();
            return Enumerable.Range(0, expected.Length).All(i => Precision.AlmostEquals(activeDisplay.CellAlpha(i), expected[i], 0.005f));
        }

        private void typeKeys(int count)
        {
            AddStep($"type {count}", () =>
            {
                for (int i = 0; i < count; i++)
                    InputManager.Key(Key.A);
            });
        }

        [Test]
        public void TestWindowSettlesExactlyThroughMovesBackspacesAndRadiusChanges()
        {
            AddUntilStep("initial window settled", activeLineSettled);

            for (int step = 0; step < 4; step++)
            {
                typeKeys(2);
                AddUntilStep($"settled after move {step}", activeLineSettled);
            }

            AddAssert("caret moved eight cells", () => engine.CaretIndex == 8);

            AddStep("backspace three", () =>
            {
                for (int i = 0; i < 3; i++)
                    InputManager.Key(Key.BackSpace);
            });
            AddAssert("caret walked back", () => engine.CaretIndex == 5);
            AddUntilStep("settled after the backspaces", activeLineSettled);
            AddUntilStep("a re-hidden char ahead is dark again", () => activeDisplay.CellAlpha(5 + drawableRuleset.FlashlightVisibleRadius + 2) < 0.005f);

            AddStep("narrow the radius to 2", () => drawableRuleset.FlashlightVisibleRadius = 2);
            AddUntilStep("settled on the narrower window", activeLineSettled);
            AddAssert("a char inside the old window is now dark", () => activeDisplay.CellAlpha(5 + 4) < 0.005f);

            AddStep("restore the radius", () => drawableRuleset.FlashlightVisibleRadius = radius);
            AddUntilStep("settled on the restored window", activeLineSettled);

            typeKeys(3);
            AddUntilStep("settled after moving on again", activeLineSettled);
        }
    }
}

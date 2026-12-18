// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The display re-lights its line into one reused buffer on every caret move
    /// (<see cref="FlashlightWindow.ComputeWindowAlphasInto"/>). It must give exactly what the
    /// allocating form gives, whatever the buffer held before and however long it is.
    /// </summary>
    [TestFixture]
    public class FlashlightWindowBufferTest
    {
        private const float soft = 0.35f;

        private static TypingLine line(string text)
        {
            var source = new LyricLine
            {
                RawText = text,
                StartTime = 0,
                EndTime = 10000,
                SingEndTime = 10000,
                Units = new[] { new TimedUnit { Text = text, StartTime = 0, EndTime = 10000 } },
            };

            return TypingLine.FromLyricLine(source);
        }

        [TestCase("abcdefghijklmnopqrst")]
        [TestCase("don't stop, believin' - hold on to that feelin'")]
        [TestCase("a b c d e f")]
        [TestCase("...!?")]
        public void TestBufferMatchesAllocatingFormForEveryWindow(string text)
        {
            var cells = line(text).Cells;
            float[] buffer = new float[cells.Count + 7];
            int countable = 0;

            foreach (var cell in cells)
            {
                if (FlashlightWindow.IsCountable(cell))
                    countable++;
            }

            for (int caret = 0; caret <= countable; caret++)
            {
                for (int radius = 1; radius <= 6; radius++)
                {
                    foreach (int maxRight in new[] { int.MaxValue, Math.Max(0, countable - 1), caret })
                    {
                        // The window over a two-line stream, this line first and a ten-char line after it,
                        // so both hard and soft edges and the forward cap are exercised.
                        var windows = FlashlightWindow.ComputeStreamWindows(new[] { countable, 10 }, caret, radius, maxRight);

                        float[] expected = FlashlightWindow.ComputeWindowAlphas(cells, windows[0], soft);

                        // A buffer left dirty by an earlier, different window.
                        Array.Fill(buffer, 0.77f);
                        FlashlightWindow.ComputeWindowAlphasInto(cells, windows[0], soft, buffer);

                        for (int i = 0; i < cells.Count; i++)
                            Assert.That(buffer[i], Is.EqualTo(expected[i]), $"cell {i}, caret {caret}, radius {radius}, cap {maxRight}");
                    }
                }
            }
        }

        [Test]
        public void TestHiddenWindowClearsTheBuffer()
        {
            var cells = line("hello there").Cells;
            float[] buffer = new float[cells.Count];
            Array.Fill(buffer, 1f);

            FlashlightWindow.ComputeWindowAlphasInto(cells, LineWindow.Hidden, soft, buffer);

            Assert.That(buffer, Is.All.EqualTo(0f));
        }

        [Test]
        public void TestShortBufferIsRejected()
        {
            var cells = line("hello").Cells;
            Assert.Throws<ArgumentException>(() => FlashlightWindow.ComputeWindowAlphasInto(cells, LineWindow.Hidden, soft, new float[cells.Count - 1]));
        }
    }
}

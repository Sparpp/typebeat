// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osuTK;
using typebeat.Game.Screens.Menu;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The intro's lyrics laid out round its keyboard (<see cref="IntroLockup"/>), with the bundled font: whatever the words,
    /// every letter lands on the stage, clear of the keyboard and of every other letter.
    /// </summary>
    [TestFixture]
    public class IntroLockupTest
    {
        private static readonly Vector2 stage = new Vector2(IntroLockup.STAGE_WIDTH, IntroLockup.STAGE_HEIGHT);

        private IntroLockupFont font = null!;
        private IReadOnlyList<Vector2> keyboard = null!;

        [OneTimeSetUp]
        public void SetUp()
        {
            font = IntroLockupFont.Load() ?? throw new InvalidOperationException("The intro's font is not bundled.");
            keyboard = IntroKeyboard.RestOutline(0.25f, stage);
        }

        private static readonly string[] lines =
        {
            "type to the beat",
            "every key you hit lands right on the drum",
            "louder than before",
            "right now",
            "beeeeeeat",
            "I",
            "an unbelievably loud night",
            "tap tap tap and never stop until the lights come up again",
            "don't stop, it's all we've got",
        };

        /// <summary>
        /// Every square of a one-unit grid that a letter's ink covers, by the middle of the square.
        /// </summary>
        private static IEnumerable<(int X, int Y)> ink(IntroLockup.Letter letter)
        {
            var glyph = letter.Glyph;

            for (int y = (int)Math.Floor(letter.Y0); y <= (int)Math.Floor(letter.Y1); y++)
            {
                float v = (y + 0.5f - letter.Y0) / (letter.Y1 - letter.Y0);

                if (v < 0 || v >= 1)
                    continue;

                for (int x = (int)Math.Floor(letter.X0); x <= (int)Math.Floor(letter.X1); x++)
                {
                    float u = (x + 0.5f - letter.X0) / (letter.X1 - letter.X0);

                    if (u >= 0 && u < 1 && glyph.Mask[(int)(v * glyph.MaskHeight) * glyph.MaskWidth + (int)(u * glyph.MaskWidth)])
                        yield return (x, y);
                }
            }
        }

        private bool insideKeyboard(float x, float y)
        {
            int sign = 0;

            for (int i = 0; i < keyboard.Count; i++)
            {
                var a = keyboard[i];
                var b = keyboard[(i + 1) % keyboard.Count];
                int turn = Math.Sign((b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X));

                if (turn == 0)
                    continue;

                if (sign == 0)
                    sign = turn;
                else if (turn != sign)
                    return false;
            }

            return true;
        }

        [TestCaseSource(nameof(lines))]
        public void EveryLetterIsOnTheStageClearOfTheKeyboardAndTheOthers(string line)
        {
            string[] words = line.Split(' ');
            var letters = IntroLockup.Layout(words, font.Glyph, keyboard, 7);
            var taken = new Dictionary<(int, int), int>();
            int overlaps = 0, onKeyboard = 0;

            for (int i = 0; i < letters.Count; i++)
            {
                foreach (var square in ink(letters[i]))
                {
                    if (!taken.TryAdd(square, i))
                        overlaps++;

                    if (insideKeyboard(square.X + 0.5f, square.Y + 0.5f))
                        onKeyboard++;
                }
            }

            Assert.Multiple(() =>
            {
                Assert.That(letters.Count, Is.EqualTo(words.Sum(w => w.Length)), "every character is placed");
                Assert.That(letters.Select(l => (l.Word, l.Character)).Distinct().Count(), Is.EqualTo(letters.Count), "each once");
                Assert.That(letters.All(l => l.X0 >= 0 && l.Y0 >= 0 && l.X1 <= stage.X && l.Y1 <= stage.Y && l.X1 > l.X0 && l.Y1 > l.Y0), "on the stage");
                Assert.That(overlaps, Is.Zero, "no two letters share ink");
                Assert.That(onKeyboard, Is.Zero, "no ink on the keyboard");
            });
        }

        [Test]
        public void AWordAloneRunsPastTheKeyboardOnBothSides()
        {
            var letters = IntroLockup.Layout(new[] { "beeeeeeat" }, font.Glyph, keyboard, 7);
            float left = keyboard.Min(p => p.X), right = keyboard.Max(p => p.X);

            Assert.Multiple(() =>
            {
                Assert.That(letters.Where(l => l.Character < 5).All(l => l.X1 < left), "the first half is left of the keyboard");
                Assert.That(letters.Where(l => l.Character >= 5).All(l => l.X0 > right), "the second half is right of it");
                Assert.That(letters.Select(l => l.Word).Distinct(), Is.EqualTo(new[] { 0 }), "and it is still one word");
            });
        }

        [Test]
        public void TheSameSeedGivesTheSameLayout()
        {
            string[] words = "every key you hit lands right on the drum".Split(' ');

            Assert.That(IntroLockup.Layout(words, font.Glyph, keyboard, 3), Is.EqualTo(IntroLockup.Layout(words, font.Glyph, keyboard, 3)));
        }

        [Test]
        public void NothingSungLeavesTheKeyboardAlone()
        {
            Assert.That(IntroLockup.Layout(Array.Empty<string>(), font.Glyph, keyboard, 1), Is.Empty);
        }
    }
}

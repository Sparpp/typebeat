// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Screens.Menu;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Which keycap lights up for a character the intro types.
    /// </summary>
    [TestFixture]
    public class IntroKeyPickerTest
    {
        private static readonly int[] none = Array.Empty<int>();

        private static string name(int key) => IntroKeyboard.Keys[key].Name;

        [TestCase("qwertasdfgzxcvbQB1!", "QWERTASDFGZXCVB")]
        [TestCase("yuiophjklnmPN9?,.'", "Y U I O P H J K L N M Comma Period")]
        public void ACharacterLightsAKeyOnItsHalf(string characters, string half)
        {
            string[] expected = half.Contains(' ') ? half.Split(' ') : half.Select(c => c.ToString()).ToArray();
            var picker = new IntroKeyPicker(new Random(1).Next);

            foreach (char character in characters)
                Assert.That(expected, Does.Contain(name(picker.Pick(character, none))), character.ToString());
        }

        [Test]
        public void ASpaceLightsTheSpaceBar()
        {
            Assert.That(name(new IntroKeyPicker(new Random(1).Next).Pick(' ', none)), Is.EqualTo("Space"));
        }

        [Test]
        public void AnAccentedLetterCountsAsItsPlainOne()
        {
            Assert.That(IntroKeyboard.Keys[new IntroKeyPicker(new Random(1).Next).Pick('é', none)].Position.X, Is.LessThan(0.2f));
        }

        [Test]
        public void NoKeyRepeatsBeforeItsHalfHasAllLit([Values(1, 2, 3)] int seed)
        {
            var picker = new IntroKeyPicker(new Random(seed).Next);

            Assert.That(Enumerable.Range(0, 15).Select(_ => picker.Pick('a', none)).Distinct().Count(), Is.EqualTo(15));
        }

        [Test]
        public void AKeyStillLitIsNeverPicked([Values(1, 2, 3)] int seed)
        {
            var picker = new IntroKeyPicker(new Random(seed).Next);
            var lit = new Queue<int>();

            for (int i = 0; i < 500; i++)
            {
                int key = picker.Pick(i % 3 == 0 ? 'p' : 'a', lit);

                Assert.That(lit, Does.Not.Contain(key));

                lit.Enqueue(key);
                if (lit.Count > 6)
                    lit.Dequeue();
            }
        }
    }
}

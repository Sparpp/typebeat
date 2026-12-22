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
    /// Which keycap of the intro's keyboard lights up next.
    /// </summary>
    [TestFixture]
    public class IntroKeyPickerTest
    {
        [Test]
        public void NoKeyRepeatsBeforeAllHaveLit([Values(1, 2, 3)] int seed)
        {
            var picker = new IntroKeyPicker(new Random(seed).Next);
            var others = Enumerable.Range(0, IntroKeyboard.KeyPositions.Count).Where(key => key != IntroKeyboard.SPACE_BAR).ToList();

            Assert.That(others.Select(_ => picker.Pick(Array.Empty<int>())), Is.EquivalentTo(others), "but for the space bar, which has to be asked for");
        }

        [Test]
        public void AKeyStillLitIsNeverPicked([Values(1, 2, 3)] int seed)
        {
            var picker = new IntroKeyPicker(new Random(seed).Next);
            var lit = new Queue<int>();

            for (int i = 0; i < 500; i++)
            {
                int key = picker.Pick(lit);

                Assert.That(lit, Does.Not.Contain(key));

                lit.Enqueue(key);
                if (lit.Count > 6)
                    lit.Dequeue();
            }
        }
    }
}

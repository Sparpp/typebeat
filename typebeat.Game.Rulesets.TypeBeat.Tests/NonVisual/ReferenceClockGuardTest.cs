// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using NUnit.Framework;
using typebeat.Game.Rulesets.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class ReferenceClockGuardTest
    {
        private const double frame = 1000 / 60.0;

        private ReferenceClockGuard guard = null!;
        private double now;

        [SetUp]
        public void SetUp()
        {
            guard = new ReferenceClockGuard();
            now = 5_000_000;
        }

        private bool isWrong(double time, double gameplayTime, double rate = 1) => guard.IsWrong(time, rate, gameplayTime, now);

        [TestCase(1)]
        [TestCase(1.5)]
        [TestCase(0.5)]
        public void TestGameplayFallingBehindIsNotTheClocksFault(double rate)
        {
            double time = 10000;
            double gameplay = time;

            // Every frame takes four times as long as the step gameplay makes in it.
            for (int i = 0; i < 200; i++)
            {
                Assert.That(isWrong(time, gameplay, rate), Is.False, $"{time - gameplay} ms behind");
                now += frame * 4;
                time += frame * 4 * rate;
                gameplay += frame * rate;
            }

            Assert.That(time - gameplay, Is.GreaterThan(2000));
        }

        [Test]
        public void TestOneLongFrameIsNotTheClocksFault()
        {
            Assert.That(isWrong(10000, 10000), Is.False);
            now += 3000;
            Assert.That(isWrong(13000, 10000 + frame), Is.False);
        }

        [TestCase(-11850)]
        [TestCase(11850)]
        public void TestAJumpIsWrongUntilTheClockComesBack(double jump)
        {
            double time = 60000;
            Assert.That(isWrong(time, time), Is.False);

            for (int i = 0; i < 300; i++)
            {
                now += frame;
                time += frame;
                Assert.That(isWrong(time + jump, 60000 + (jump > 0 ? frame : -frame)), Is.True);
            }

            Assert.That(isWrong(time, 60000 + frame), Is.False, "right again");
        }

        [Test]
        public void TestAudioStoppingWhileGameplayIsBehindIsNotAJump()
        {
            Assert.That(isWrong(10000, 9000), Is.False);
            now += 2000;
            Assert.That(isWrong(10050, 9000 + frame), Is.False);
            now += frame;
            Assert.That(isWrong(10050 + frame, 9000 + 2 * frame), Is.False);
        }

        [Test]
        public void TestAnyTimeIsRightAfterAPause()
        {
            Assert.That(isWrong(10000, 10000), Is.False);
            guard.Reset();
            now += 60000;
            // Further from both than the time passed: wrong to a guard which still remembers the time from before the pause.
            Assert.That(isWrong(80000, 10000), Is.False);
            now += frame;
            Assert.That(isWrong(80000 + frame, 10000 + frame), Is.False);
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The live WPM counter's steadying. The same readings and numbers as <c>SteadyWpm*</c> in typebeat-web's
    /// WebplayDisplayTest, which holds the browser's copy to them.
    /// </summary>
    [TestFixture]
    public class SteadyWpmReadoutTest
    {
        [Test]
        public void AFlickeringMeasurementShowsOneNumber()
        {
            var readout = new SteadyWpmReadout();
            var changes = new List<double>();
            string last = readout.Read(0, 0).ToString("0");

            // Presses entering and leaving the window at 120 WPM: the measurement flips every 50 ms.
            for (double t = 10; t <= 6000; t += 10)
            {
                string text = readout.Read((int)(t / 50) % 2 == 0 ? 120 : 122.4, t).ToString("0");

                if (text != last)
                    changes.Add(t);

                last = text;
            }

            Assert.That(last, Is.EqualTo("121"));
            Assert.That(changes[^1], Is.LessThanOrEqualTo(3000), "the number holds once it has caught up");

            for (int i = 1; i < changes.Count; i++)
                Assert.That(changes[i] - changes[i - 1], Is.GreaterThanOrEqualTo(SteadyWpmReadout.REFRESH_MS));
        }

        [TestCase(10)]
        [TestCase(2)]
        public void ItFollowsAChangeAndReachesZeroAtAnyFrameRate(double frameMs)
        {
            var readout = new SteadyWpmReadout();
            var shown = new Dictionary<double, double> { [0] = readout.Read(0, 0) };

            for (double t = frameMs; t <= 10000; t += frameMs)
                shown[t] = readout.Read(t <= 5000 ? 100 : 0, t);

            Assert.That(shown[240], Is.Zero, "held until the first refresh");
            Assert.That(shown[250], Is.EqualTo(43.8769).Within(1e-4));
            Assert.That(shown[500], Is.EqualTo(68.5020).Within(1e-4));
            Assert.That(shown[1000], Is.EqualTo(90.0787).Within(1e-4));
            Assert.That(shown[5000].ToString("0"), Is.EqualTo("100"));
            Assert.That(shown[8000].ToString("0"), Is.EqualTo("0"));
        }

        [Test]
        public void ARetryOrABackwardsSeekStartsFromTheNewNumber()
        {
            var readout = new SteadyWpmReadout();
            readout.Read(0, 0);
            readout.Read(100, 4000);

            Assert.That(readout.Read(37, 1000), Is.EqualTo(37));
        }
    }
}

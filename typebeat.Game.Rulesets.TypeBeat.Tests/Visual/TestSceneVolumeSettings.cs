// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Settings.Sections.Audio;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The master, hitsound, music and effect volume sliders ask for no tick while they are dragged. The part of the
    /// slider that plays the tick is a drawable of its own, made before the caller's options are known, so it has
    /// to be told about them.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneVolumeSettings : OsuTestScene
    {
        [Cached]
        private OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Purple);

        private VolumeSettings section = null!;

        [Test]
        public void TestSlidersThatAskForNoTickPlayNone()
        {
            AddStep("load the section", () => Child = new Container
            {
                Width = 500,
                AutoSizeAxes = Axes.Y,
                Child = section = new VolumeSettings(),
            });
            AddUntilStep("loaded", () => section.IsLoaded);

            AddAssert("only the inactive window's slider ticks", () => tickingSliders(),
                () => Is.EqualTo(new[] { "Master (window inactive)" }));
        }

        private IEnumerable<string> tickingSliders() =>
            section.ChildrenOfType<FormSliderBar<double>>()
                   .Where(bar => bar.ChildrenOfType<FormSliderBar<double>.InnerSlider>().Single().PlaySamplesOnAdjust)
                   .Select(bar => bar.Caption.ToString());
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.Bindables;
using osu.Framework.Input.Handlers;
using osu.Framework.Input.Handlers.Tablet;
using osu.Framework.Platform;
using osuTK;
using typebeat.Game.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// No drawing tablet is looked for: not at the start, not with a configuration that has the search on, and not after
    /// the input settings are reset.
    /// </summary>
    [TestFixture]
    public class UnusedTabletSupportTest
    {
        [Test]
        public void TestNothingIsSearchedAtTheStart([Values] bool savedAsOn)
        {
            var tablet = new TestTabletHandler();
            var other = new TestHandler();

            var support = new UnusedTabletSupport([other, tablet]);

            // The host reads the saved input settings into the handlers ahead of their start.
            if (savedAsOn)
                tablet.Enabled.Value = true;

            tablet.Initialize(null!);

            Assert.That(tablet.Searches, Is.Zero);
            Assert.That(other.Enabled.Value, Is.True);
            Assert.That(support, Is.Not.Null);
        }

        [Test]
        public void TestNothingIsSearchedAfterAReset()
        {
            var tablet = new TestTabletHandler();
            var support = new UnusedTabletSupport([tablet]);

            tablet.Initialize(null!);
            tablet.Enabled.Value = true;

            Assert.That(tablet.Enabled.Value, Is.False);
            Assert.That(tablet.Searches, Is.Zero);
            Assert.That(support, Is.Not.Null);
        }

        private class TestHandler : InputHandler
        {
            public override bool IsActive => true;
        }

        /// <summary>Starts the way the framework's handler does.</summary>
        private class TestTabletHandler : InputHandler, ITabletHandler
        {
            public int Searches { get; private set; }

            public override bool IsActive => true;

            public override bool Initialize(GameHost host)
            {
                Enabled.BindValueChanged(enabled =>
                {
                    if (enabled.NewValue)
                        Searches++;
                }, true);

                return true;
            }

            public Bindable<Vector2> AreaOffset { get; } = new Bindable<Vector2>();
            public Bindable<Vector2> AreaSize { get; } = new Bindable<Vector2>();
            public Bindable<Vector2> OutputAreaOffset { get; } = new Bindable<Vector2>();
            public Bindable<Vector2> OutputAreaSize { get; } = new Bindable<Vector2>();
            public Bindable<float> Rotation { get; } = new Bindable<float>();
            public BindableFloat PressureThreshold { get; } = new BindableFloat();
            public IBindable<TabletInfo?> Tablet { get; } = new Bindable<TabletInfo?>();
        }
    }
}

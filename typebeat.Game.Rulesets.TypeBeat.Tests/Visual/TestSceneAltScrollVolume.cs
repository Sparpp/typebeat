// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Testing;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;
using typebeat.Game.Input;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Volume;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Alt with the scroll wheel changes the volume wherever the pointer is, through the one handler the
    /// game adds over everything, where it used to work only on the screens and scroll areas that each
    /// passed it on. A control that uses the same gesture for something of its own (rebinding a key, zooming
    /// the editor timeline) opts out by being an <see cref="IBlockGlobalAltScrollVolume"/>.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneAltScrollVolume : OsuManualInputManagerTestScene
    {
        [Resolved]
        private AudioManager audio { get; set; } = null!;

        private Box plain = null!;
        private BlockingBox blocking = null!;

        private double volumeBefore;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("a plain area and one that keeps the gesture", () =>
            {
                var volumeOverlay = new VolumeOverlay();

                // The handler resolves the overlay it adjusts through, as it does from the game.
                Child = new DependencyProvidingContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    CachedDependencies = new (System.Type, object)[] { (typeof(VolumeOverlay), volumeOverlay) },
                    Children = new Drawable[]
                    {
                        plain = new Box
                        {
                            Size = new Vector2(200),
                            Colour = Color4.DarkSlateGray,
                        },
                        blocking = new BlockingBox
                        {
                            Position = new Vector2(250, 0),
                            Size = new Vector2(200),
                        },
                        volumeOverlay,
                        new ScrollAdjustsVolume(requireAltPressed: true),
                    },
                };
            });

            AddStep("volume at half", () => audio.Volume.Value = 0.5);
            AddStep("note the volume", () => volumeBefore = audio.Volume.Value);
        }

        [TearDownSteps]
        public void TearDownSteps()
        {
            AddStep("release alt", () => InputManager.ReleaseKey(Key.AltLeft));
            AddStep("restore the volume", () => audio.Volume.SetDefault());
        }

        [Test]
        public void TestAltScrollChangesTheVolume()
        {
            AddStep("hover the plain area", () => InputManager.MoveMouseTo(plain));
            AddStep("alt and scroll up", () =>
            {
                InputManager.PressKey(Key.AltLeft);
                InputManager.ScrollVerticalBy(1);
            });

            AddAssert("the volume went up", () => audio.Volume.Value, () => Is.GreaterThan(volumeBefore));
        }

        [Test]
        public void TestScrollWithoutAltDoesNot()
        {
            AddStep("hover the plain area", () => InputManager.MoveMouseTo(plain));
            AddStep("scroll up", () => InputManager.ScrollVerticalBy(1));

            AddAssert("the volume is where it was", () => audio.Volume.Value, () => Is.EqualTo(volumeBefore));
        }

        [Test]
        public void TestAControlThatKeepsTheGestureIsLeftAlone()
        {
            AddStep("hover the area that keeps it", () => InputManager.MoveMouseTo(blocking));
            AddStep("alt and scroll up", () =>
            {
                InputManager.PressKey(Key.AltLeft);
                InputManager.ScrollVerticalBy(1);
            });

            AddAssert("the volume is where it was", () => audio.Volume.Value, () => Is.EqualTo(volumeBefore));
        }

        private partial class BlockingBox : CompositeDrawable, IBlockGlobalAltScrollVolume
        {
            public BlockingBox()
            {
                InternalChild = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = Color4.DarkOliveGreen,
                };
            }

            // Hovered, so that the handler can find it under the pointer.
            protected override bool OnHover(osu.Framework.Input.Events.HoverEvent e) => true;
        }
    }
}

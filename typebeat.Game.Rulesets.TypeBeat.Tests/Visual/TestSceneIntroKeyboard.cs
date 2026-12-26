// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osuTK;
using osuTK.Graphics;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The intro rework's keyboard on the intro's black background, with sliders for its pose and its spin.
    /// </summary>
    [TestFixture]
    public partial class TestSceneIntroKeyboard : OsuTestScene
    {
        private IntroKeyboard? keyboard;

        [Test]
        public void TestKeyboard()
        {
            AddStep("show keyboard", () => Child = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Color4.Black,
                    },
                    keyboard = new IntroKeyboard(),
                }
            });
            AddUntilStep("keyboard loaded", () => keyboard?.IsLoaded == true);

            float start = 0;
            AddStep("spin in", () =>
            {
                keyboard!.SpinIn();
                start = keyboard.Spin;
            });
            AddAssert("from the front right", () => start, () => Is.EqualTo(IntroKeyboard.START_SPIN));
            AddUntilStep("settled in pose 2", () => keyboard?.Spin == IntroKeyboard.REST_SPIN && keyboard.Elevation == IntroKeyboard.REST_ELEVATION);
            AddStep("spin in, ten times slower", () => keyboard?.SpinIn(IntroKeyboard.SPIN_DURATION * 10));
            AddStep("copies across the flash grid", () =>
            {
                if (keyboard != null)
                    keyboard.Positions = new[] { new Vector2(0.1f, 0.2f), new Vector2(0.5f), new Vector2(0.9f, 0.8f) };
            });
            AddStep("back to one", () =>
            {
                if (keyboard != null)
                    keyboard.Positions = new[] { new Vector2(0.5f) };
            });
            AddToggleStep("outline", v =>
            {
                if (keyboard != null)
                    keyboard.Outlined = v;
            });

            AddSliderStep("spin", -180f, 360f, IntroKeyboard.REST_SPIN, v =>
            {
                if (keyboard != null)
                    keyboard.Spin = v;
            });
            AddSliderStep("tilt", -90f, 90f, IntroKeyboard.REST_TILT, v =>
            {
                if (keyboard != null)
                    keyboard.Tilt = v;
            });
            AddSliderStep("elevation", -60f, 90f, IntroKeyboard.REST_ELEVATION, v =>
            {
                if (keyboard != null)
                    keyboard.Elevation = v;
            });
            AddSliderStep("width", 0.05f, 1f, IntroKeyboard.START_WIDTH, v =>
            {
                if (keyboard != null)
                    keyboard.KeyboardWidth = v;
            });
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osuTK.Graphics;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The intro rework's keyboard on the intro's black background, with sliders for its pose.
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
            AddSliderStep("width", 0.1f, 1f, 0.55f, v =>
            {
                if (keyboard != null)
                    keyboard.KeyboardWidth = v;
            });
        }
    }
}

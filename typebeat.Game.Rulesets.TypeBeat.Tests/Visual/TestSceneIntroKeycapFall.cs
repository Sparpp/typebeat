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
    /// The intro rework's falling keycaps on the intro's black background: all of them, or a few lit up as the intro's flashes light them.
    /// </summary>
    [TestFixture]
    public partial class TestSceneIntroKeycapFall : OsuTestScene
    {
        private IntroKeycapFall? fall;

        [Test]
        public void TestFall()
        {
            AddStep("show the fall", () => Child = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = Color4.Black,
                    },
                    fall = new IntroKeycapFall(),
                }
            });
            AddUntilStep("fall loaded", () => fall?.IsLoaded == true);

            AddStep("fall for six seconds", () =>
            {
                if (fall == null)
                    return;

                fall.FallTime = 0;
                fall.TransformTo(nameof(IntroKeycapFall.FallTime), 6.0, 6000);
            });
            AddStep("light up the keycaps nearest three spots of the grid", () =>
            {
                if (fall == null)
                    return;

                int topLeft = fall.NearestKeycap(new Vector2(0.1f, 0.2f), fall.FallTime);
                int middle = fall.NearestKeycap(new Vector2(0.5f), fall.FallTime, new[] { topLeft });
                int bottomRight = fall.NearestKeycap(new Vector2(0.9f, 0.8f), fall.FallTime, new[] { topLeft, middle });

                fall.Shown = new[] { topLeft, middle, bottomRight };
            });
            AddStep("all of them", () =>
            {
                if (fall != null)
                    fall.Shown = null;
            });
            AddSliderStep("seconds", 0f, 6f, 0f, v =>
            {
                if (fall == null)
                    return;

                fall.ClearTransforms();
                fall.FallTime = v;
            });
        }
    }
}

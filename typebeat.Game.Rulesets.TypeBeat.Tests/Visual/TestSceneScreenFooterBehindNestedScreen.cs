// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Screens;
using typebeat.Game.Screens;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A screen in another screen's own stack (multiplayer's song select) has its background in that stack, so the footer's column
    /// sits behind it there: behind the whole outer screen it would also be behind that background, out of sight.
    /// </summary>
    public partial class TestSceneScreenFooterBehindNestedScreen : ScreenTestScene
    {
        [Test]
        public void TestColumnSitsBehindTheScreenInItsOwnStack()
        {
            NestingScreen outer = null!;
            BehindScreen inner = null!;

            AddStep("move the mouse away from the footer", () => InputManager.MoveMouseTo(InputManager.ScreenSpaceDrawQuad.Centre));
            AddStep("load a screen with its own stack", () => LoadScreen(outer = new NestingScreen()));
            AddUntilStep("loaded", () => outer.IsCurrentScreen());
            AddAssert("in front for a screen that does not ask", () => !ScreenFooter.ButtonsBehindScreen);

            AddStep("push a screen asking for the column behind it", () => outer.SubScreenStack.Push(inner = new BehindScreen()));
            AddUntilStep("behind it, in the inner stack", () => outer.InnerStack.UnderScreens.Children.SingleOrDefault()?.IsProxy == true
                                                                && ScreenFooter.ButtonsBehindScreen);
            AddAssert("not behind the outer screen", () => Stack.UnderScreens.Children.Count == 0);

            AddStep("exit it", () => inner.Exit());
            AddUntilStep("back in front", () => !ScreenFooter.ButtonsBehindScreen && outer.InnerStack.UnderScreens.Children.Count == 0);
        }

        private partial class NestingScreen : OsuScreen, IHasSubScreenStack
        {
            public readonly OsuScreenStack InnerStack = new OsuScreenStack { RelativeSizeAxes = Axes.Both };

            public ScreenStack SubScreenStack => InnerStack;

            public NestingScreen()
            {
                InternalChild = InnerStack;
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();
                InnerStack.Push(new PlainScreen());
            }
        }

        private partial class PlainScreen : OsuScreen
        {
        }

        private partial class BehindScreen : OsuScreen
        {
            public override bool ShowFooter => true;

            public override bool FooterBehindScreenWhileIn => true;
        }
    }
}

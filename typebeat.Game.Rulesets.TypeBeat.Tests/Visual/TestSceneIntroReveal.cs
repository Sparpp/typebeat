// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Overlays;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Tests.Visual;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The end of the intro: the keyboard stays and grows, its keycaps lighting up as lines come in, until the menu comes up under the white flash. For the
    /// classic menu the logo comes up with it, never on its own for a frame before the flash.
    /// </summary>
    public partial class TestSceneIntroReveal : OsuTestScene
    {
        [Resolved]
        private OsuGameBase game { get; set; } = null!;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        private OsuLogo? logo;
        private OsuScreenStack? stack;

        /// <summary>
        /// Whether the keyboard showed in the last frame before the logo did.
        /// </summary>
        private bool keyboardBeforeLogo;

        /// <summary>
        /// How wide the keyboard was in the last frame before the logo showed.
        /// </summary>
        private float widthBeforeLogo;

        /// <summary>
        /// How many lines had set out by the last frame before the logo showed.
        /// </summary>
        private int linesBeforeLogo;

        /// <summary>
        /// Every keycap that lit up before the logo showed.
        /// </summary>
        private readonly HashSet<int> keysLit = new HashSet<int>();

        /// <summary>
        /// For each frame from the one the logo first shows in: how strong the flash drawn over it is.
        /// </summary>
        private readonly List<float> flashOverLogo = new List<float>();

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            // What this frame draws is settled by now. Something added to the game during it is not alive, so not drawn, until
            // the next.
            if (logo == null)
                return;

            if (logo.Alpha == 0)
            {
                var keyboard = stack.ChildrenOfType<IntroKeyboard>().SingleOrDefault();

                keyboardBeforeLogo = keyboard?.IsPresent == true;
                widthBeforeLogo = keyboard?.KeyboardWidth ?? 0;
                linesBeforeLogo = keyboard?.Lines.Sent.Count ?? 0;
                keysLit.UnionWith(keyboard?.LitKeys ?? Array.Empty<int>());
                return;
            }

            flashOverLogo.Add(flash());
        }

        private float flash() => game.ChildrenOfType<Box>()
                                     .Where(b => b.GetType().Name == "GameWideFlash" && b.IsLoaded && b.IsAlive)
                                     .Select(b => b.Alpha)
                                     .DefaultIfEmpty(0)
                                     .Max();

        [Test]
        public void TestLogoIsLeftToTheMenu()
        {
            runIntro(false);

            AddUntilStep("the flash goes off", () => flash() > 0);
            AddAssert("no logo in the middle", () => flashOverLogo, () => Is.Empty);

            restoreGame();
        }

        [Test]
        public void TestLogoNeverShowsBeforeTheFlash()
        {
            runIntro(true);

            AddUntilStep("the logo comes up", () => flashOverLogo.Count, () => Is.GreaterThan(1));
            AddAssert("with the keyboard there until then", () => keyboardBeforeLogo);
            AddAssert("growing from the size it came in at", () => widthBeforeLogo, () => Is.GreaterThan(IntroKeyboard.START_WIDTH));
            AddAssert("and its keycaps lighting up all over it", () => keysLit.Count, () => Is.GreaterThan(30));
            AddAssert("and lines coming in all round it", () => linesBeforeLogo, () => Is.GreaterThan(75));
            AddAssert("under the flash at full strength from its first frame", () => flashOverLogo[0], () => Is.EqualTo(1).Within(0.01));

            restoreGame();
        }

        /// <summary>
        /// The intro is what the menu goes back to when the game closes. The logo of the menu is gone by then, while that of the classic menu goes to the middle.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TestLogoOnTheWayOut(bool classicMenu)
        {
            const float menu_y = 0.13f;

            runIntro(classicMenu);

            AddUntilStep("the flash goes off", () => flash() > 0);
            AddStep("open a menu", () => stack!.Push(new Menu(!classicMenu, menu_y)));
            AddUntilStep("logo in it", () => logo!.Y == menu_y && logo.Alpha == 1);
            AddStep("close it", () => stack!.CurrentScreen.Exit());

            if (classicMenu)
                AddUntilStep("logo in the middle", () => logo!.Y == 0.5f && logo.LogoElements.Alpha == 1);
            else
            {
                AddUntilStep("logo gone", () => logo!.Alpha == 0);
                AddUntilStep("closing", () => game.Alpha < 0.5f);
                AddAssert("logo not back", () => logo!.Y == menu_y && logo.Alpha == 0);
            }

            restoreGame();
        }

        private partial class Menu : OsuScreen
        {
            private readonly bool wordmark;
            private readonly float logoY;

            public Menu(bool wordmark, float logoY)
            {
                this.wordmark = wordmark;
                this.logoY = logoY;
            }

            protected override void LogoArriving(OsuLogo logo, bool resuming)
            {
                base.LogoArriving(logo, resuming);

                logo.Wordmark = wordmark;
                logo.Y = logoY;
                logo.FadeIn();
            }

            protected override void LogoExiting(OsuLogo logo)
            {
                base.LogoExiting(logo);

                if (wordmark)
                    logo.FadeOut(100);
            }
        }

        private void runIntro(bool classicMenu)
        {
            AddStep($"run the intro{(classicMenu ? " to the classic menu" : string.Empty)}", () =>
            {
                config.SetValue(OsuSetting.ClassicMainMenu, classicMenu);

                flashOverLogo.Clear();
                keysLit.Clear();

                logo = new OsuLogo
                {
                    Alpha = 0,
                    RelativePositionAxes = Axes.Both,
                    Position = new Vector2(0.5f),
                };
                var notifications = new NotificationOverlay();

                Child = new DependencyProvidingContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    CachedDependencies = new (Type, object)[]
                    {
                        (typeof(OsuLogo), logo),
                        (typeof(INotificationOverlay), notifications),
                    },
                    Children = new Drawable[]
                    {
                        stack = new OsuScreenStack { RelativeSizeAxes = Axes.Both },
                        logo,
                        notifications,
                    },
                };

                stack.Push(new IntroTriangles());
            });
        }

        private void restoreGame()
        {
            AddStep("restore the game", () =>
            {
                logo = null;
                config.SetValue(OsuSetting.ClassicMainMenu, false);
                game.FadeIn();
                Beatmap.Disabled = false;
            });
        }
    }
}

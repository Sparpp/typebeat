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
    /// The end of the intro: the keyboard stays and grows, its keycaps lighting up as lines come in, until the menu comes up under the white flash. The logo
    /// is left to the menu, never on its own for a frame before the flash.
    /// </summary>
    public partial class TestSceneIntroReveal : OsuTestScene
    {
        [Resolved]
        private OsuGameBase game { get; set; } = null!;

        private OsuLogo? logo;
        private OsuScreenStack? stack;

        /// <summary>
        /// Whether the logo showed in any frame.
        /// </summary>
        private bool logoShown;

        /// <summary>
        /// Whether the keyboard showed in the last frame before the flash.
        /// </summary>
        private bool keyboardBeforeFlash;

        /// <summary>
        /// How wide the keyboard was in the last frame before the flash.
        /// </summary>
        private float widthBeforeFlash;

        /// <summary>
        /// How many lines had set out by the last frame before the flash.
        /// </summary>
        private int linesBeforeFlash;

        /// <summary>
        /// Every keycap that lit up before the flash.
        /// </summary>
        private readonly HashSet<int> keysLit = new HashSet<int>();

        /// <summary>
        /// How strong the flash is in the first frame it is drawn in.
        /// </summary>
        private float? firstFlash;

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            // What this frame draws is settled by now. Something added to the game during it is not alive, so not drawn, until
            // the next.
            if (logo == null)
                return;

            logoShown |= logo.Alpha > 0;

            if (firstFlash != null)
                return;

            if (flash() > 0)
            {
                firstFlash = flash();
                return;
            }

            var keyboard = stack.ChildrenOfType<IntroKeyboard>().SingleOrDefault();

            keyboardBeforeFlash = keyboard?.IsPresent == true;
            widthBeforeFlash = keyboard?.KeyboardWidth ?? 0;
            linesBeforeFlash = keyboard?.Lines.Sent.Count ?? 0;
            keysLit.UnionWith(keyboard?.LitKeys ?? Array.Empty<int>());
        }

        private float flash() => game.ChildrenOfType<Box>()
                                     .Where(b => b.GetType().Name == "GameWideFlash" && b.IsLoaded && b.IsAlive)
                                     .Select(b => b.Alpha)
                                     .DefaultIfEmpty(0)
                                     .Max();

        [Test]
        public void TestLogoIsLeftToTheMenu()
        {
            runIntro();

            AddUntilStep("the flash goes off", () => firstFlash, () => Is.Not.Null);
            AddAssert("at full strength from its first frame", () => firstFlash!.Value, () => Is.EqualTo(1).Within(0.01));
            AddAssert("with the keyboard there until then", () => keyboardBeforeFlash);
            AddAssert("growing from the size it came in at", () => widthBeforeFlash, () => Is.GreaterThan(IntroKeyboard.START_WIDTH));
            AddAssert("and its keycaps lighting up all over it", () => keysLit.Count, () => Is.GreaterThan(30));
            AddAssert("and lines coming in all round it", () => linesBeforeFlash, () => Is.GreaterThan(75));
            AddAssert("no logo in the middle", () => !logoShown);

            restoreGame();
        }

        /// <summary>
        /// The intro is what the menu goes back to when the game closes. The logo of the menu is gone by then.
        /// </summary>
        [Test]
        public void TestLogoOnTheWayOut()
        {
            const float menu_y = 0.13f;

            runIntro();

            AddUntilStep("the flash goes off", () => flash() > 0);
            AddStep("open a menu", () => stack!.Push(new Menu(menu_y)));
            AddUntilStep("logo in it", () => logo!.Y == menu_y && logo.Alpha == 1);
            AddStep("close it", () => stack!.CurrentScreen.Exit());

            AddUntilStep("logo gone", () => logo!.Alpha == 0);
            AddUntilStep("closing", () => game.Alpha < 0.5f);
            AddAssert("logo not back", () => logo!.Y == menu_y && logo.Alpha == 0);

            restoreGame();
        }

        private partial class Menu : OsuScreen
        {
            private readonly float logoY;

            public Menu(float logoY)
            {
                this.logoY = logoY;
            }

            protected override void LogoArriving(OsuLogo logo, bool resuming)
            {
                base.LogoArriving(logo, resuming);

                logo.Wordmark = true;
                logo.Y = logoY;
                logo.FadeIn();
            }

            protected override void LogoExiting(OsuLogo logo)
            {
                base.LogoExiting(logo);
                logo.FadeOut(100);
            }
        }

        private void runIntro()
        {
            AddStep("run the intro", () =>
            {
                logoShown = false;
                firstFlash = null;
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
                game.FadeIn();
                Beatmap.Disabled = false;
            });
        }
    }
}

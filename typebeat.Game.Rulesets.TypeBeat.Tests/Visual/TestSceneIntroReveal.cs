// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Testing;
using typebeat.Game.Overlays;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Tests.Visual;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The end of the intro: the keyboard stays, its keycaps lighting up, while the logo's outline closes in round it, until the
    /// logo comes up where the outline landed, under the white flash and never on its own for a frame before it.
    /// </summary>
    public partial class TestSceneIntroReveal : OsuTestScene
    {
        [Resolved]
        private OsuGameBase game { get; set; } = null!;

        private OsuLogo? logo;
        private OsuScreenStack? stack;

        /// <summary>
        /// Whether the keyboard showed in the last frame before the logo did.
        /// </summary>
        private bool keyboardBeforeLogo;

        /// <summary>
        /// How many times the logo's size its outline was in the last frame before the logo did, or null if it did not show.
        /// </summary>
        private float? outlineBeforeLogo;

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
                keysLit.UnionWith(keyboard?.LitKeys ?? Array.Empty<int>());

                var outline = stack.ChildrenOfType<IntroLogoOutline>().SingleOrDefault();
                outlineBeforeLogo = outline?.IsPresent == true ? outline.Approach * outline.Collapse : null;
                return;
            }

            flashOverLogo.Add(game.ChildrenOfType<Box>()
                                  .Where(b => b.GetType().Name == "GameWideFlash" && b.IsLoaded && b.IsAlive)
                                  .Select(b => b.Alpha)
                                  .DefaultIfEmpty(0)
                                  .Max());
        }

        [Test]
        public void TestLogoNeverShowsBeforeTheFlash()
        {
            AddStep("run the intro", () =>
            {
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

            AddUntilStep("the logo comes up", () => flashOverLogo.Count, () => Is.GreaterThan(1));
            AddAssert("with the keyboard there until then", () => keyboardBeforeLogo);
            // It moves fast at the end, so how far in it gets by the last frame depends on when that frame falls.
            AddAssert("and the outline closing in round it", () => outlineBeforeLogo, () => Is.InRange(1f, 3f));
            AddAssert("to the logo's own size", () => logo!.LogoElements.DrawWidth * OsuLogo.SCALE_ADJUST.X / 2, () => Is.EqualTo(IntroLogoOutline.CIRCLE_RADIUS).Within(0.1));
            AddAssert("and its keycaps lighting up all over it", () => keysLit.Count, () => Is.GreaterThan(30));
            AddAssert("under the flash at full strength from its first frame", () => flashOverLogo[0], () => Is.EqualTo(1).Within(0.01));

            AddStep("restore the game", () =>
            {
                logo = null;
                game.FadeIn();
                Beatmap.Disabled = false;
            });
        }
    }
}

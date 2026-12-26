// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using osuTK.Input;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Users;
using typebeat.Game.Users.Drawables;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The account menu's own card opens the profile wherever it is clicked. Its country flag took the click for itself: the menu
    /// closed and nothing opened.
    /// </summary>
    [TestFixture]
    public partial class TestSceneUserRankPanelFlag : OsuManualInputManagerTestScene
    {
        [Test]
        public void TestAClickOnTheFlagOpensTheProfile()
        {
            UserProfileOverlay profile = null!;
            UserRankPanel panel = null!;
            int actions = 0;

            AddStep("show the card", () =>
            {
                actions = 0;
                profile = new UserProfileOverlay();

                Child = new DependencyProvidingContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    CachedDependencies = new (Type, object)[]
                    {
                        (typeof(UserProfileOverlay), profile),
                        (typeof(OverlayColourProvider), new OverlayColourProvider(OverlayColourScheme.Lime)),
                    },
                    Children = new Drawable[]
                    {
                        panel = new UserRankPanel(new APIUser { Id = 1234, Username = @"someone", CountryCode = CountryCode.KE })
                        {
                            Width = 300,
                            Action = () => actions++,
                        },
                        profile,
                    }
                };
            });
            AddUntilStep("loaded", () => panel.IsLoaded && flag()?.IsLoaded == true);

            // It covers the card until the player's statistics are there, which nothing fetches here.
            AddStep("the statistics arrived", () => panel.ChildrenOfType<LoadingLayer>().Single().Hide());
            AddUntilStep("card uncovered", () => !panel.ChildrenOfType<LoadingLayer>().Single().IsPresent);

            AddStep("click the flag", () =>
            {
                InputManager.MoveMouseTo(flag()!);
                InputManager.Click(MouseButton.Left);
            });

            AddUntilStep("profile shown", () => profile.State.Value, () => Is.EqualTo(Visibility.Visible));
            AddAssert("the card's own action ran once", () => actions, () => Is.EqualTo(1));

            UpdateableFlag? flag() => panel.ChildrenOfType<UpdateableFlag>().SingleOrDefault();
        }
    }
}

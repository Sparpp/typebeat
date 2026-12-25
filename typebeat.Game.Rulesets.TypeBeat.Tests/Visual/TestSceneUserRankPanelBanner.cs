// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Online;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Users;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The account menu's own card shows the banner the player uploaded. The answer to signing in does not have it.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneUserRankPanelBanner : OsuTestScene
    {
        [Test]
        public void TestOwnBanner()
        {
            UserRankPanel panel = null!;

            AddStep("show the card", () =>
            {
                ((DummyAPIAccess)API).HandleRequest = request =>
                {
                    if (request is not GetUserRequest user)
                        return false;

                    user.TriggerSuccess(new APIUser { Id = API.LocalUser.Value.Id, Cover = new APIUser.UserCover { Url = "banner" } });
                    return true;
                };

                var statistics = new LocalUserStatisticsProvider();

                Child = new DependencyProvidingContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    CachedDependencies = new (Type, object)[]
                    {
                        (typeof(LocalUserStatisticsProvider), statistics),
                        (typeof(OverlayColourProvider), new OverlayColourProvider(OverlayColourScheme.Lime)),
                    },
                    Children = new Drawable[] { statistics, panel = new UserRankPanel(API.LocalUser.Value) { Width = 300 } }
                };
            });
            AddUntilStep("the banner is there", () => panel.ChildrenOfType<CoverBackground>().Any(c => c.Model?.CoverUrl == "banner"));
            AddAssert("and nowhere else", () => API.LocalUser.Value.CoverUrl, () => Is.Null);
            AddStep("clean up", () => ((DummyAPIAccess)API).HandleRequest = null);
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Net;
using NUnit.Framework;
using osu.Framework.Testing;
using osu.Framework.Timing;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The friends, the blocked players and the favourited maps are asked for once at sign-in. One that could not be had then
    /// is asked for again a while later, instead of staying empty for as long as the game runs.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneLocalUserLists : OsuTestScene
    {
        private DummyAPIAccess dummy => (DummyAPIAccess)API;

        [Test]
        public void TestListsThatFailedAreAskedForAgain()
        {
            var clock = new ManualClock();
            var asked = new List<Type>();
            LocalUserState state = null!;

            AddStep("sign in while the connection stalls", () =>
            {
                dummy.HandleRequest = request =>
                {
                    asked.Add(request.GetType());

                    if (asked.Count <= 3)
                    {
                        request.Fail(new WebException("The request timed out"));
                        return true;
                    }

                    switch (request)
                    {
                        case GetFriendsRequest friends:
                            friends.TriggerSuccess(new List<APIRelation> { new APIRelation { TargetID = 11, RelationType = RelationType.Friend } });
                            return true;

                        case GetBlocksRequest blocks:
                            blocks.TriggerSuccess(new List<APIRelation> { new APIRelation { TargetID = 12, RelationType = RelationType.Block } });
                            return true;

                        case GetMyFavouriteBeatmapSetsRequest favourites:
                            favourites.TriggerSuccess(new GetMyFavouriteBeatmapSetsResponse { BeatmapSetIds = new[] { 13 } });
                            return true;

                        default:
                            return false;
                    }
                };

                Add(state = new LocalUserState(API) { Clock = new FramedClock(clock) });
                state.SetLocalUser(new APIMe { Id = 2, Username = "player" });
            });

            AddUntilStep("all three asked for", () => asked, () => Has.Count.EqualTo(3));
            AddWaitStep("let them fail", 3);
            AddAssert("not asked for again at once", () => asked, () => Has.Count.EqualTo(3));

            AddStep("a minute later", () => clock.CurrentTime += 61000);
            AddUntilStep("friends", () => state.Friends, () => Has.Count.EqualTo(1));
            AddUntilStep("blocked players", () => state.Blocks, () => Has.Count.EqualTo(1));
            AddUntilStep("favourites", () => state.FavouriteBeatmapSets, () => Is.EqualTo(new[] { 13 }));

            AddStep("another minute later", () => clock.CurrentTime += 61000);
            AddWaitStep("wait", 3);
            AddAssert("not asked for any more", () => asked, () => Has.Count.EqualTo(6));

            AddStep("clean up", () => dummy.HandleRequest = null);
        }
    }
}

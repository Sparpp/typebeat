// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Platform;
using osu.Framework.Testing;
using osu.Framework.Timing;
using typebeat.Game.Configuration;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Users.Drawables;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The friends, the blocked players and the favourited maps are asked for once at sign-in. One that could not be had then
    /// is asked for again a while later, instead of staying empty for as long as the game runs.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneLocalUserLists : OsuTestScene
    {
        [Resolved]
        private GameHost host { get; set; } = null!;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        private DummyAPIAccess dummy => (DummyAPIAccess)API;

        /// <summary>
        /// The friends-only switch for direct messages is the server's: signing in reads it without sending it back, a change is
        /// sent to the server once, and a change the server refuses goes back to what the server holds.
        /// </summary>
        [Test]
        public void TestTheFriendsOnlySwitchIsSyncedWithTheServer()
        {
            var sent = new List<bool>();
            bool refuse = false;
            LocalUserState state = null!;

            AddStep("sign in with the switch on", () =>
            {
                sent.Clear();
                config.SetValue(OsuSetting.DirectMessagesFromFollowedOnly, false);
                dummy.SetState(APIState.Online);

                dummy.HandleRequest = request =>
                {
                    if (request is not UpdateUserOptionsRequest options)
                        return false;

                    bool value = options.UserSettings!.PMFriendsOnly!.Value;
                    sent.Add(value);

                    if (refuse)
                        options.Fail(new WebException("refused"));
                    else
                        options.TriggerSuccess(new APIMe { Id = 2, Username = "player", PMFriendsOnly = value });

                    return true;
                };

                Add(state = new LocalUserState(API, config));
                state.SetLocalUser(new APIMe { Id = 2, Username = "player", PMFriendsOnly = true });
            });

            AddAssert("the switch is on", () => config.Get<bool>(OsuSetting.DirectMessagesFromFollowedOnly));
            AddWaitStep("give it time", 10);
            AddAssert("nothing was sent back", () => sent, () => Is.Empty);

            AddStep("turn it off", () => config.SetValue(OsuSetting.DirectMessagesFromFollowedOnly, false));
            AddUntilStep("sent once", () => sent, () => Is.EqualTo(new[] { false }));
            AddWaitStep("give it time", 10);
            AddAssert("only once", () => sent, () => Is.EqualTo(new[] { false }));

            AddStep("the server refuses the next change", () => refuse = true);
            AddStep("turn it on", () => config.SetValue(OsuSetting.DirectMessagesFromFollowedOnly, true));
            AddUntilStep("sent", () => sent, () => Is.EqualTo(new[] { false, true }));
            AddUntilStep("back to what the server holds", () => config.Get<bool>(OsuSetting.DirectMessagesFromFollowedOnly), () => Is.False);

            AddStep("clean up", () =>
            {
                Remove(state, true);
                dummy.HandleRequest = null;
                config.SetValue(OsuSetting.DirectMessagesFromFollowedOnly, false);
            });
        }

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

        /// <summary>What was changed on the website meanwhile is there when the player comes back to the game.</summary>
        [Test]
        public void TestComingBackToTheWindowAsksAgain()
        {
            var clock = new ManualClock();
            var asked = new List<Type>();
            LocalUserState state = null!;

            AddStep("sign in", () =>
            {
                dummy.SetState(APIState.Online);
                dummy.HandleRequest = request =>
                {
                    asked.Add(request.GetType());

                    switch (request)
                    {
                        case GetMeRequest me:
                            me.TriggerSuccess(new APIMe { Id = 2, Username = "player", AvatarUrl = "new" });
                            return true;

                        case GetFriendsRequest friends:
                            friends.TriggerSuccess(new List<APIRelation>());
                            return true;

                        case GetBlocksRequest blocks:
                            blocks.TriggerSuccess(new List<APIRelation>());
                            return true;

                        case GetMyFavouriteBeatmapSetsRequest favourites:
                            favourites.TriggerSuccess(new GetMyFavouriteBeatmapSetsResponse { BeatmapSetIds = new[] { 13 } });
                            return true;

                        default:
                            return false;
                    }
                };

                Add(state = new LocalUserState(API) { Clock = new FramedClock(clock) });
                state.SetLocalUser(new APIMe { Id = 2, Username = "player", AvatarUrl = "old" });
            });
            AddUntilStep("lists asked for", () => asked, () => Has.Count.EqualTo(3));

            leaveAndComeBack();
            AddWaitStep("wait", 3);
            AddAssert("not asked again at once", () => asked, () => Has.Count.EqualTo(3));

            AddStep("some minutes later", () =>
            {
                clock.CurrentTime += 200000;
                asked.Clear();
            });
            AddWaitStep("wait", 3);
            AddAssert("nothing asked without coming back", () => asked, () => Is.Empty);

            leaveAndComeBack();
            AddUntilStep("picture, follows and favourites asked for", () => asked,
                () => Is.EquivalentTo(new[] { typeof(GetMeRequest), typeof(GetFriendsRequest), typeof(GetMyFavouriteBeatmapSetsRequest) }));
            AddUntilStep("the new picture is known", () => state.AvatarUrl.Value, () => Is.EqualTo("new"));
            AddAssert("on the player too", () => state.User.Value.AvatarUrl, () => Is.EqualTo("new"));

            AddStep("some minutes later, signed out", () =>
            {
                clock.CurrentTime += 200000;
                asked.Clear();
                dummy.SetState(APIState.Offline);
            });
            leaveAndComeBack();
            AddWaitStep("wait", 3);
            AddAssert("nothing asked", () => asked, () => Is.Empty);

            AddStep("clean up", () =>
            {
                dummy.HandleRequest = null;
                dummy.SetState(APIState.Online);
            });

            void leaveAndComeBack()
            {
                AddStep("leave the window", () => ((Bindable<bool>)host.IsActive).Value = false);
                AddStep("come back", () => ((Bindable<bool>)host.IsActive).Value = true);
            }
        }

        [Test]
        public void TestOwnPictureOnScreenChanges()
        {
            UpdateableAvatar own = null!, other = null!;
            Drawable ownBefore = null!, otherBefore = null!;

            AddStep("add pictures", () => Children = new Drawable[]
            {
                own = new UpdateableAvatar(API.LocalUser.Value) { DelayedLoad = false },
                other = new UpdateableAvatar(new APIUser { Id = 55 }) { DelayedLoad = false },
            });
            AddUntilStep("loaded", () => own.ChildrenOfType<DrawableAvatar>().Any() && other.ChildrenOfType<DrawableAvatar>().Any());
            AddStep("the player's picture changes", () =>
            {
                ownBefore = own.ChildrenOfType<DrawableAvatar>().Single();
                otherBefore = other.ChildrenOfType<DrawableAvatar>().Single();
                dummy.LocalUserState.AvatarUrl.Value = "new";
            });
            AddUntilStep("loaded again", () => own.ChildrenOfType<DrawableAvatar>().Any() && !own.ChildrenOfType<DrawableAvatar>().Contains(ownBefore));
            AddAssert("with the new address", () => own.User!.AvatarUrl, () => Is.EqualTo("new"));
            AddAssert("the other one is as it was", () => other.ChildrenOfType<DrawableAvatar>().Single(), () => Is.SameAs(otherBefore));

            AddStep("clean up", () =>
            {
                dummy.LocalUserState.AvatarUrl.Value = null;
                API.LocalUser.Value.AvatarUrl = null;
            });
        }
    }
}

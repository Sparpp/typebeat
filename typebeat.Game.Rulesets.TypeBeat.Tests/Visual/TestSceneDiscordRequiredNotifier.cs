// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using Newtonsoft.Json;
using NUnit.Framework;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Localisation;
using typebeat.Game.Online;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The notification for a player who signs in to an account that has to link a Discord account: once per account,
    /// and not for any other account.
    /// </summary>
    public partial class TestSceneDiscordRequiredNotifier : OsuTestScene
    {
        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        private ReviewTestSetup.RecordingNotifications notifications = null!;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("signed out", () =>
            {
                dummyApi.SetState(APIState.Offline);
                notifications = new ReviewTestSetup.RecordingNotifications();
                Child = new DependencyProvidingContainer
                {
                    CachedDependencies = new (Type, object)[] { (typeof(INotificationOverlay), notifications) },
                    Child = new DiscordRequiredNotifier(),
                };
            });
        }

        [Test]
        public void TestOnlyAnAccountThatHasToLinkOneIsTold_OncePerAccount()
        {
            signIn(@"{""id"":2,""username"":""linked""}");
            AddAssert("nothing said", () => notifications.Texts, () => Is.Empty);

            signIn(@"{""id"":3,""username"":""unlinked"",""discord_required"":true}");
            AddAssert("told", () => notifications.Texts, () => Is.EqualTo(new[] { NotificationsStrings.DiscordRequired.ToString() }));

            signIn(@"{""id"":3,""username"":""unlinked"",""discord_required"":true}");
            AddAssert("not told again after reconnecting", () => notifications.Texts, () => Has.Exactly(1).Items);

            signIn(@"{""id"":4,""username"":""another"",""discord_required"":true}");
            AddAssert("another account is told", () => notifications.Texts, () => Has.Exactly(2).Items);
        }

        private void signIn(string me) => AddStep($"sign in as {me}", () =>
        {
            dummyApi.SetState(APIState.Connecting);
            dummyApi.LocalUser.Value = JsonConvert.DeserializeObject<APIMe>(me)!;
            dummyApi.SetState(APIState.Online);
        });
    }
}

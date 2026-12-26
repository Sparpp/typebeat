// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Extensions;
using osu.Framework.Testing;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    [HeadlessTest]
    public partial class TestSceneUserLookupCache : OsuTestScene
    {
        [Test]
        public void TestUsersOfAFailedRequestAreAskedForAgain()
        {
            UserLookupCache cache = null!;
            Task<APIUser?[]> lookup = null!;
            bool failing = true;
            int requests = 0;

            AddStep("a server that fails at first", () =>
            {
                ((DummyAPIAccess)API).HandleRequest = request =>
                {
                    if (request is not LookupUsersRequest users)
                        return false;

                    requests++;

                    if (failing)
                        users.Fail(new APIException("away", null));
                    else
                        users.TriggerSuccess(new GetUsersResponse { Users = new List<APIUser> { new APIUser { Id = 5 }, new APIUser { Id = 6 } } });

                    return true;
                };

                Child = cache = new UserLookupCache();
            });

            AddStep("look two users up", () => lookup = cache.GetUsersAsync(new[] { 5, 6 }));
            AddUntilStep("nobody found", () => lookup.IsCompleted && lookup.GetResultSafely().All(u => u == null));

            AddStep("the server is back", () =>
            {
                failing = false;
                requests = 0;
                lookup = cache.GetUsersAsync(new[] { 5, 6 });
            });
            AddUntilStep("both found", () => lookup.IsCompleted && lookup.GetResultSafely().Select(u => u?.Id).SequenceEqual(new int?[] { 5, 6 }));

            AddStep("look them up once more", () =>
            {
                requests = 0;
                lookup = cache.GetUsersAsync(new[] { 5, 6 });
            });
            AddUntilStep("answered from memory", () => lookup.IsCompleted && requests == 0);
        }
    }
}

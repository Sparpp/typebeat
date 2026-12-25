// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.IO.Stores;
using osu.Framework.Platform;
using osu.Framework.Testing;
using osuTK;
using typebeat.Game.Database;
using typebeat.Game.Graphics;
using typebeat.Game.Models;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Scoring;
using typebeat.Game.Tests.Visual;

using typebeat.Game.Users.Drawables;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A score read back from the local store only knows its player's id and name. The avatar of the signed-in player's own comes from
    /// the account.
    /// </summary>
    [TestFixture]
    public partial class TestSceneStoredScoreAvatar : OsuTestScene
    {
        private const string own_avatar = "https://avatars.example/own.png";

        private readonly RecordingStore store = new RecordingStore();

        private DummyAPIAccess dummyAPI => (DummyAPIAccess)API;

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
        {
            var dependencies = new DependencyContainer(base.CreateChildDependencies(parent));
            dependencies.Cache(new OnlineAssetCachingStore(dependencies.Get<GameHost>(), dependencies.Get<RealmAccess>(), store));
            return dependencies;
        }

        [SetUpSteps]
        public void SetUpSteps() => AddStep("sign in", () =>
        {
            store.Asked.Clear();
            dummyAPI.LocalUser.Value = new APIUser { Id = 1234, Username = "player", AvatarUrl = own_avatar };
        });

        [Test]
        public void OwnStoredScoreShowsTheAccountsAvatar()
        {
            show(1234);
            AddUntilStep("own avatar asked for", () => store.Asked.Any(url => url.Contains("avatars.example")));
        }

        [Test]
        public void StoredScoreOfAnotherPlayerDoesNot()
        {
            show(5678);
            AddAssert("nothing asked for", () => store.Asked, () => Is.Empty);
        }

        private void show(int user)
        {
            DrawableAvatar avatar = null!;

            AddStep("show the player of a stored score", () =>
            {
                var score = new ScoreInfo { RealmUser = new RealmUser { OnlineID = user, Username = "player" } };
                Clear();
                LoadComponentAsync(avatar = new DrawableAvatar(score.User) { Size = new Vector2(50) }, Add);
            });
            AddUntilStep("loaded", () => avatar.IsLoaded);
        }

        private class RecordingStore : IResourceStore<byte[]>
        {
            public readonly ConcurrentQueue<string> Asked = new ConcurrentQueue<string>();

            public byte[] Get(string name)
            {
                Asked.Enqueue(name);
                return null!;
            }

            public Task<byte[]> GetAsync(string name, CancellationToken cancellationToken = default) => Task.FromResult(Get(name));

            public Stream GetStream(string name)
            {
                Asked.Enqueue(name);
                return null!;
            }

            public IEnumerable<string> GetAvailableResources() => Enumerable.Empty<string>();

            public void Dispose()
            {
            }
        }
    }
}

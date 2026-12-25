// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Graphics.Rendering.Dummy;
using osu.Framework.Graphics.Textures;
using osu.Framework.IO.Stores;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using typebeat.Game.Graphics;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// A cover or an avatar that could not be loaded once is asked for again a little later, instead of staying missing until the game
    /// is restarted.
    /// </summary>
    public class OnlineTextureStoreTest
    {
        private const string cover = "https://typebeat.example/covers/1.jpg";

        private Uploads uploads = null!;
        private TimedStore store = null!;

        [SetUp]
        public void SetUp() => store = new TimedStore(uploads = new Uploads());

        [TearDown]
        public void TearDown() => store.Dispose();

        [Test]
        public void AFailedPictureComesBackAfterAWhile()
        {
            Assert.That(store.Get(cover), Is.Null);

            uploads.Working = true;
            store.Time += OnlineTextureStore.RETRY_DELAY;

            Assert.That(store.Get(cover), Is.Not.Null);
            Assert.That(uploads.Lookups, Is.EqualTo(2));
        }

        [Test]
        public void AMissingPictureIsNotRequestedOnEveryLookup()
        {
            for (int i = 0; i < 10; i++)
            {
                Assert.That(store.Get(cover), Is.Null);
                store.Time += OnlineTextureStore.RETRY_DELAY / 10;
            }

            Assert.That(uploads.Lookups, Is.EqualTo(1));

            for (int i = 0; i < 10; i++)
                Assert.That(store.Get(cover), Is.Null);

            Assert.That(uploads.Lookups, Is.EqualTo(2), "asked for once more after the delay");
        }

        [Test]
        public void ALoadedPictureIsKept()
        {
            uploads.Working = true;

            using (var first = store.Get(cover))
            {
                store.Time += OnlineTextureStore.RETRY_DELAY * 2;

                using (var second = store.Get(cover))
                    Assert.That(second, Is.Not.Null);
            }

            Assert.That(uploads.Lookups, Is.EqualTo(1));
        }

        [Test]
        public void AMissingResourceOfTheGameIsNotLookedUpAgain()
        {
            store.Get("Online/no-such-picture");
            store.Time += OnlineTextureStore.RETRY_DELAY * 2;
            store.Get("Online/no-such-picture");

            Assert.That(uploads.Lookups, Is.EqualTo(1));
        }

        private class TimedStore : OnlineTextureStore
        {
            public long Time = 1000;

            public TimedStore(IResourceStore<TextureUpload> store)
                : base(new DummyRenderer(), store)
            {
            }

            protected override long CurrentTime => Time;
        }

        private class Uploads : IResourceStore<TextureUpload>
        {
            public bool Working;
            public int Lookups;

            // The framework's stores answer a failed lookup with null, behind the interface's non-null signature.
            public TextureUpload Get(string name)
            {
                Lookups++;
                return Working ? new TextureUpload(new Image<Rgba32>(4, 4)) : null!;
            }

            public Task<TextureUpload> GetAsync(string name, CancellationToken cancellationToken = default) => Task.FromResult(Get(name));

            public Stream GetStream(string name) => null!;

            public IEnumerable<string> GetAvailableResources() => Enumerable.Empty<string>();

            public void Dispose()
            {
            }
        }
    }
}

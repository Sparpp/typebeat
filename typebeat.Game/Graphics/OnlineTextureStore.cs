// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Textures;
using osu.Framework.IO.Stores;

namespace typebeat.Game.Graphics
{
    /// <summary>
    /// A <see cref="LargeTextureStore"/> whose textures may come from the web. The base class remembers a texture it could not get for as
    /// long as the game runs, which is right for the game's own resources but leaves a cover or an avatar missing after one dropped
    /// connection. Here a web address is asked for again once <see cref="RETRY_DELAY"/> has passed. The delay keeps a picture that does not
    /// exist from being requested each time it is scrolled into view.
    /// </summary>
    public class OnlineTextureStore : LargeTextureStore
    {
        /// <summary>
        /// How long a web address that gave no texture is left alone, in milliseconds.
        /// </summary>
        public const long RETRY_DELAY = 30000;

        /// <summary>
        /// When each web address last gave no texture.
        /// </summary>
        private readonly Dictionary<string, long> failures = new Dictionary<string, long>();

        public OnlineTextureStore(IRenderer renderer, IResourceStore<TextureUpload>? store = null)
            : base(renderer, store)
        {
        }

        protected virtual long CurrentTime => Environment.TickCount64;

        protected override bool TryGetCached(string lookupKey, out Texture? texture)
        {
            if (base.TryGetCached(lookupKey, out texture))
                return true;

            lock (failures)
                return failures.TryGetValue(lookupKey, out long failedAt) && CurrentTime - failedAt < RETRY_DELAY;
        }

        protected override Texture? CacheAndReturnTexture(string lookupKey, Texture? texture)
        {
            if (texture == null && isWebAddress(lookupKey))
            {
                lock (failures)
                    failures[lookupKey] = CurrentTime;

                return null;
            }

            return base.CacheAndReturnTexture(lookupKey, texture);
        }

        private static bool isWebAddress(string lookupKey) =>
            lookupKey.StartsWith(@"https://", StringComparison.OrdinalIgnoreCase) || lookupKey.StartsWith(@"http://", StringComparison.OrdinalIgnoreCase);
    }
}

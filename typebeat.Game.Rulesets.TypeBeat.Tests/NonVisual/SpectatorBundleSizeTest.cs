// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Reflection;
using NUnit.Framework;
using typebeat.Game.Online.Spectator;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The most frames the spectator client puts in one bundle. <see cref="SpectatorClient.HandleFrame"/> adds
    /// one frame at a time and sends the pending ones once there are more than <c>max_pending_frames</c>, so a
    /// bundle holds at most that many plus one. typebeat-web keeps a live play's bundles for late watchers
    /// only while each holds no more than that (its SpectatorRegistry.MAX_BUNDLE_FRAMES): a bigger bundle is
    /// still relayed, but the server stops keeping the play's backlog, and anyone who starts watching later
    /// is no longer caught up from the song's start. So the two change together.
    /// </summary>
    [TestFixture]
    public class SpectatorBundleSizeTest
    {
        [Test]
        public void ABundleHoldsAtMostThirtyOneFrames()
        {
            var field = typeof(SpectatorClient).GetField("max_pending_frames", BindingFlags.NonPublic | BindingFlags.Static);

            Assert.That(field, Is.Not.Null, "SpectatorClient.max_pending_frames is gone: check what now bounds a bundle against the server's MAX_BUNDLE_FRAMES");
            Assert.That((int)field!.GetRawConstantValue()! + 1, Is.EqualTo(31),
                "a bundle's frame bound changed: typebeat-web's SpectatorRegistry.MAX_BUNDLE_FRAMES must follow it, or late watchers stop being caught up");
        }
    }
}

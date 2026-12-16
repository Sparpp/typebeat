// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using NUnit.Framework;
using osu.Framework.Platform;
using typebeat.Game.Configuration;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The hitsound volume took the keyboard hitsounds over from the effect volume. An install from before
    /// the split starts it from the effect volume it had, so the update changes nobody's loudness, and only
    /// once, so that a player who then sets the two apart keeps what they set.
    /// </summary>
    [TestFixture]
    public class HitsoundVolumeSeedTest
    {
        private string storagePath = null!;

        [SetUp]
        public void SetUp() => storagePath = Path.Combine(Path.GetTempPath(), $"typebeat-hitsound-volume-{Guid.NewGuid():N}");

        [TearDown]
        public void TearDown()
        {
            try
            {
                Directory.Delete(storagePath, true);
            }
            catch
            {
                // best effort: the config manager may still hold its file for a moment.
            }
        }

        [Test]
        public void TheHitsoundVolumeStartsFromTheEffectVolume()
        {
            using var config = new OsuConfigManager(new NativeStorage(storagePath));

            Assert.That(config.Get<double>(OsuSetting.HitsoundVolume), Is.EqualTo(0.6), "the default, before the copy");

            config.SeedHitsoundVolume(0.35);

            Assert.That(config.Get<double>(OsuSetting.HitsoundVolume), Is.EqualTo(0.35));
        }

        [Test]
        public void ItIsCopiedOnce()
        {
            using var config = new OsuConfigManager(new NativeStorage(storagePath));

            config.SeedHitsoundVolume(0.35);
            config.SetValue(OsuSetting.HitsoundVolume, 0.8);
            config.SeedHitsoundVolume(0.35);

            Assert.That(config.Get<double>(OsuSetting.HitsoundVolume), Is.EqualTo(0.8), "what the player set afterwards is kept");
        }

        [Test]
        public void ThatItWasCopiedOutlivesTheSession()
        {
            using (var first = new OsuConfigManager(new NativeStorage(storagePath)))
            {
                first.SeedHitsoundVolume(0.35);
                first.SetValue(OsuSetting.HitsoundVolume, 0.8);
                first.Save();
            }

            using var second = new OsuConfigManager(new NativeStorage(storagePath));

            second.SeedHitsoundVolume(0.1);

            Assert.That(second.Get<double>(OsuSetting.HitsoundVolume), Is.EqualTo(0.8));
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using Newtonsoft.Json;
using NUnit.Framework;
using typebeat.Game.Updater;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class MobileUpdateNotifierTest
    {
        // As build-android.yml writes it.
        private const string feed = """{"Assets":[{"PackageId":"typebeat","Version":"2026.1222.1","Type":"Full","FileName":"typebeat-android.apk"}]}""";

        [TestCase("2026.1222.0", "2026.1222.1")]
        [TestCase("2026.930.5", "2026.1222.1")]
        [TestCase("2026.1222.1", null)]
        [TestCase("2027.101.0", null)]
        [TestCase("local debug", null)]
        public void OnlyANewerVersionIsAnUpdate(string running, string? expected)
        {
            Assert.That(JsonConvert.DeserializeObject<MobileUpdateNotifier.Feed>(feed)!.NewerThan(running), Is.EqualTo(expected));
        }

        [TestCase("{}")]
        [TestCase("""{"Assets":[{"Version":"soon"}]}""")]
        public void AFeedWithNoVersionHasNoUpdate(string json)
        {
            Assert.That(JsonConvert.DeserializeObject<MobileUpdateNotifier.Feed>(json)!.NewerThan("2026.1222.0"), Is.Null);
        }
    }
}

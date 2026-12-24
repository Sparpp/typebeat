// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Skinning;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// A saved skin layout that still lists a rank display (removed with its sounds) keeps every other component.
    /// </summary>
    [TestFixture]
    public class RemovedSkinComponentsTest
    {
        private const string rank_display = "typebeat.Game.Screens.Play.HUD.DefaultRankDisplay, typebeat.Game, Version=2026.1224.0.0, Culture=neutral, PublicKeyToken=null";
        private const string legacy_rank_display = "typebeat.Game.Skinning.LegacyRankDisplay, typebeat.Game";

        private static string layout(params string[] types) =>
            "{\"Version\":1,\"DrawableInfo\":{\"global\":[" + string.Join(",", types.Select(t => $"{{\"Type\":\"{t}\",\"Position\":{{\"X\":1.0,\"Y\":2.0}}}}")) + "]}}";

        [Test]
        public void TestRankDisplaysDroppedOthersKept()
        {
            string accuracy = typeof(DefaultAccuracyCounter).AssemblyQualifiedName!;
            string combo = typeof(DefaultComboCounter).AssemblyQualifiedName!;

            string cleaned = RemovedSkinComponents.Drop(layout(accuracy, rank_display, combo, legacy_rank_display));

            Assert.That(cleaned, Does.Not.Contain("RankDisplay"));

            var info = JsonConvert.DeserializeObject<SkinLayoutInfo>(cleaned)!;
            Assert.That(info.DrawableInfo["global"].Select(d => d.Type), Is.EqualTo(new[] { typeof(DefaultAccuracyCounter), typeof(DefaultComboCounter) }));
        }

        [Test]
        public void TestLayoutWithoutThemIsUntouched()
        {
            string json = layout(typeof(DefaultAccuracyCounter).AssemblyQualifiedName!);
            Assert.That(RemovedSkinComponents.Drop(json), Is.SameAs(json));
        }

        [Test]
        public void TestUncleanedLayoutWouldFail()
        {
            Assert.That(() => JsonConvert.DeserializeObject<SkinLayoutInfo>(layout(typeof(DefaultAccuracyCounter).AssemblyQualifiedName!, rank_display)), Throws.Exception);
        }
    }
}

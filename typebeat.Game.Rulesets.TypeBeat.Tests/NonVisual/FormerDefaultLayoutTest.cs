// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Skinning;
using typebeat.Game.Skinning.Components;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// A layout saved from the default skin follows the default layout, except for what the player changed in it.
    /// </summary>
    [TestFixture]
    public class FormerDefaultLayoutTest
    {
        [Test]
        public void TestRemovedPartsGoUnlessChanged()
        {
            string updated = FormerDefaultLayout.Update(layout(
                component(typeof(ArgonWedgePiece), -50, 15, 380, 72),
                component(typeof(ArgonWedgePiece), -46, 20, 380, 72),
                component(typeof(BoxElement), 0, 30, 45, 3),
                component(typeof(ArgonWedgePiece), 120, 15, 380, 72),
                component(typeof(BoxElement), 0, 30, 200, 3)));

            Assert.That(read(updated), Is.EqualTo(new[] { (typeof(ArgonWedgePiece), 120f, 15f), (typeof(BoxElement), 0f, 30f) }));
        }

        [Test]
        public void TestScoreAndHealthSwapPlaces()
        {
            string updated = FormerDefaultLayout.Update(layout(component(typeof(ArgonScoreCounter), 250, 50), component(typeof(ArgonHealthDisplay), 50, 20, 300)));

            Assert.That(read(updated), Is.EqualTo(new[] { (typeof(ArgonScoreCounter), 250f, ArgonSkin.SCORE_Y), (typeof(ArgonHealthDisplay), 50f, ArgonSkin.HEALTH_Y) }));
            Assert.That(FormerDefaultLayout.Update(updated), Is.SameAs(updated));
        }

        [Test]
        public void TestNeitherMovesIfThePlayerMovedOne()
        {
            string movedHealth = layout(component(typeof(ArgonScoreCounter), 250, 50), component(typeof(ArgonHealthDisplay), 50, 400, 300));
            string movedScore = layout(component(typeof(ArgonScoreCounter), 600, 50), component(typeof(ArgonHealthDisplay), 50, 20, 300));

            Assert.That(FormerDefaultLayout.Update(movedHealth), Is.SameAs(movedHealth));
            Assert.That(FormerDefaultLayout.Update(movedScore), Is.SameAs(movedScore));
        }

        private static string layout(params string[] components) => $"{{\"Version\":1,\"DrawableInfo\":{{\"global\":[{string.Join(',', components)}]}}}}";

        private static string component(Type type, float x, float y, float? width = null, float? height = null) => JsonConvert.SerializeObject(new
        {
            Type = type.AssemblyQualifiedName,
            Position = new { x, y },
            Width = width,
            Height = height,
        });

        private static (Type, float, float)[] read(string json) =>
            JsonConvert.DeserializeObject<SkinLayoutInfo>(json)!.DrawableInfo["global"].Select(c => (c.Type, c.Position.X, c.Position.Y)).ToArray();
    }
}

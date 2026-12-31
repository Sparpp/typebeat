// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using osu.Framework.IO.Serialization;
using osuTK;
using typebeat.Game.Extensions;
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
                component(typeof(ArgonScoreCounter), 250, 50),
                component(typeof(ArgonWedgePiece), -50, 15, 380, 72),
                component(typeof(ArgonWedgePiece), -46, 20, 380, 72),
                component(typeof(BoxElement), 0, 30, 45, 3),
                component(typeof(ArgonScoreCounter), 600, 50),
                component(typeof(ArgonWedgePiece), 120, 15, 380, 72),
                component(typeof(BoxElement), 0, 30, 200, 3)));

            Assert.That(read(updated), Is.EqualTo(new[] { (typeof(ArgonScoreCounter), 600f, 50f), (typeof(ArgonWedgePiece), 120f, 15f), (typeof(BoxElement), 0f, 30f) }));
        }

        [Test]
        public void TestHealthAndLeaderboardFollow()
        {
            var savedHealth = new ArgonHealthDisplay { Position = new Vector2(50, 20), Width = 300, BarHeight = { Value = 30 } };

            string updated = FormerDefaultLayout.Update(layout(component(typeof(ArgonScoreCounter), 250, 50), JsonConvert.SerializeObject(savedHealth.CreateSerialisedInfo(), new Vector2Converter()))
                .Replace("\"global\":", $"\"typebeat\":[{component(typeof(DrawableGameplayLeaderboard), 36, 115)}],\"global\":"));

            Assert.That(JsonConvert.DeserializeObject<SkinLayoutInfo>(updated)!.DrawableInfo["typebeat"].Single().Position, Is.EqualTo(ArgonSkin.LEADERBOARD_POSITION));

            var health = (ArgonHealthDisplay)JsonConvert.DeserializeObject<SkinLayoutInfo>(updated)!.DrawableInfo["global"].Single().CreateInstance();
            Assert.That((health.Position, health.Width, health.BarHeight.Value), Is.EqualTo((ArgonSkin.HEALTH_POSITION, ArgonSkin.HEALTH_WIDTH, ArgonSkin.HEALTH_BAR_HEIGHT)));

            Assert.That(FormerDefaultLayout.Update(updated), Is.SameAs(updated));
        }

        [Test]
        public void TestHealthStaysIfThePlayerMovedItOrTheScore()
        {
            string movedHealth = layout(component(typeof(ArgonHealthDisplay), 50, 400, 300), component(typeof(DrawableGameplayLeaderboard), 36, 115));
            string movedScore = layout(component(typeof(ArgonScoreCounter), 260, 60), component(typeof(ArgonHealthDisplay), 50, 20, 300));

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

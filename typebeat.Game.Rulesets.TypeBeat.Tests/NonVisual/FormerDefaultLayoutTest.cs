// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using osu.Framework.Graphics;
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
                component(typeof(ArgonWedgePiece), -50, 15, 380, 72),
                component(typeof(ArgonWedgePiece), -46, 20, 380, 72),
                component(typeof(BoxElement), 0, 30, 45, 3),
                component(typeof(ArgonWedgePiece), 120, 15, 380, 72),
                component(typeof(BoxElement), 0, 30, 200, 3)));

            Assert.That(read(updated), Is.EqualTo(new[] { (typeof(ArgonWedgePiece), 120f, 15f), (typeof(BoxElement), 0f, 30f) }));
        }

        [Test]
        public void TestScoreHealthAndLeaderboardFollow()
        {
            var savedScore = new ArgonScoreCounter { Position = new Vector2(250, 50), Origin = Anchor.TopRight, ShowLabel = { Value = false } };

            string updated = FormerDefaultLayout.Update(layout(save(savedScore), oldHealth(50, 20))
                .Replace("\"global\":", $"\"typebeat\":[{component(typeof(DrawableGameplayLeaderboard), 36, 115)}],\"global\":"));

            var info = JsonConvert.DeserializeObject<SkinLayoutInfo>(updated)!.DrawableInfo;
            Assert.That(info["typebeat"].Single().Position, Is.EqualTo(ArgonSkin.LEADERBOARD_POSITION));

            var score = (ArgonScoreCounter)info["global"][0].CreateInstance();
            Assert.That((score.Position, score.Origin, score.ShowLabel.Value), Is.EqualTo((ArgonSkin.SCORE_POSITION, Anchor.TopLeft, true)));

            var health = (ArgonHealthDisplay)info["global"][1].CreateInstance();
            Assert.That((health.Position, health.Width, health.BarHeight.Value), Is.EqualTo((ArgonSkin.HEALTH_POSITION, ArgonSkin.HEALTH_WIDTH, ArgonHealthDisplay.DEFAULT_BAR_HEIGHT)));

            Assert.That(FormerDefaultLayout.Update(updated), Is.SameAs(updated));
        }

        [Test]
        public void TestNothingMovesIfThePlayerMovedTheScoreOrTheHealth()
        {
            string movedHealth = layout(component(typeof(ArgonScoreCounter), 250, 50), component(typeof(ArgonHealthDisplay), 50, 400, 300), component(typeof(DrawableGameplayLeaderboard), 36, 115));
            string movedScore = layout(component(typeof(ArgonScoreCounter), 600, 50), component(typeof(ArgonHealthDisplay), 50, 20, 300), component(typeof(DrawableGameplayLeaderboard), 36, 115));

            Assert.That(FormerDefaultLayout.Update(movedHealth), Is.SameAs(movedHealth));
            Assert.That(FormerDefaultLayout.Update(movedScore), Is.SameAs(movedScore));
        }

        [Test]
        public void TestMovedHealthIsAsThinAsTheDefault()
        {
            string updated = FormerDefaultLayout.Update(layout(oldHealth(60, 400)));

            var health = (ArgonHealthDisplay)JsonConvert.DeserializeObject<SkinLayoutInfo>(updated)!.DrawableInfo["global"].Single().CreateInstance();
            Assert.That((health.Position, health.Width, health.BarHeight.Value), Is.EqualTo((new Vector2(60, 400), 300f, ArgonHealthDisplay.DEFAULT_BAR_HEIGHT)));

            health.BarHeight.Value = ArgonHealthDisplay.MAX_BAR_HEIGHT;
            string thick = layout(save(health));
            Assert.That(FormerDefaultLayout.Update(thick), Is.SameAs(thick));
        }

        /// <summary>A health bar as it was saved before it became a line, with a height that is no longer possible.</summary>
        private static string oldHealth(float x, float y) =>
            save(new ArgonHealthDisplay { Position = new Vector2(x, y), Width = 300 }).Replace($"\"bar_height\":{ArgonHealthDisplay.DEFAULT_BAR_HEIGHT:0.0}", "\"bar_height\":30.0");

        private static string save(Drawable component) => JsonConvert.SerializeObject(component.CreateSerialisedInfo(), new Vector2Converter());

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

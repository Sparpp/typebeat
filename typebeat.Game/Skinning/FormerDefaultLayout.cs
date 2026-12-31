// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using osu.Framework.Graphics;
using osu.Framework.Utils;
using osuTK;
using typebeat.Game.Screens.Play.HUD;

namespace typebeat.Game.Skinning
{
    /// <summary>
    /// A layout saved from the default skin lists every component where the default layout had it at the time. This brings the
    /// ones that are still there to where the default layout has them now. What a player moved, resized or added stays as it is.
    /// </summary>
    public static class FormerDefaultLayout
    {
        private const string score_counter = @"typebeat.Game.Screens.Play.HUD.ArgonScoreCounter";
        private const string health_display = @"typebeat.Game.Screens.Play.HUD.ArgonHealthDisplay";
        private const string leaderboard = @"typebeat.Game.Screens.Play.HUD.DrawableGameplayLeaderboard";
        private const string wedge_piece = @"typebeat.Game.Screens.Play.HUD.ArgonWedgePiece";
        private const string box_element = @"typebeat.Game.Skinning.Components.BoxElement";

        /// <summary>
        /// Returns <paramref name="json"/> with its former default components updated, or unchanged if it has none.
        /// </summary>
        public static string Update(string json)
        {
            if (!json.Contains(score_counter, StringComparison.Ordinal) && !json.Contains(health_display, StringComparison.Ordinal) && !json.Contains(wedge_piece, StringComparison.Ordinal) && !json.Contains(box_element, StringComparison.Ordinal))
                return json;

            JToken root;

            try
            {
                root = JToken.Parse(json);
            }
            catch (JsonException)
            {
                return json;
            }

            var components = root.SelectTokens("$..Type")
                                 .Where(t => t.Type == JTokenType.String)
                                 .Select(t => t.Parent?.Parent)
                                 .OfType<JObject>()
                                 .ToList();

            bool changed = false;

            // The blue shape behind the score and the line to the left of the health bar, which are gone.
            foreach (var component in components.Where(c => isAt(c, wedge_piece, -50, 15) && isSized(c, 380, 72)
                                                            || isAt(c, wedge_piece, -46, 20) && isSized(c, 380, 72)
                                                            || isAt(c, box_element, 0, 30) && isSized(c, 45, 3)).ToList())
            {
                component.Remove();
                changed = true;
            }

            // The health bar was a curve of this height, and is now a line that is this thick.
            foreach (var health in components.Where(c => isType(c, health_display)))
            {
                if (health[@"Settings"] is not JObject settings || settings[@"bar_height"] is not JValue { Type: JTokenType.Float or JTokenType.Integer } height
                                                                || (float)height <= ArgonHealthDisplay.MAX_BAR_HEIGHT)
                    continue;

                settings[@"bar_height"] = ArgonHealthDisplay.DEFAULT_BAR_HEIGHT;
                changed = true;
            }

            // The score was below the health bar, without its label. Only both together, as either one alone would end up on top of the other.
            foreach (var target in components.GroupBy(c => c.Parent).Where(g => g.Key != null))
            {
                var score = target.FirstOrDefault(c => isAt(c, score_counter, 250, 50));
                var health = target.FirstOrDefault(c => isAt(c, health_display, 50, 20) && isValue(c[@"Width"], 300));

                if (score == null || health == null)
                    continue;

                moveTo(score, ArgonSkin.SCORE_POSITION);
                score[@"Origin"] = (int)Anchor.TopLeft;

                if (score[@"Settings"] is JObject settings)
                    settings[@"show_label"] = true;

                moveTo(health, ArgonSkin.HEALTH_POSITION);
                health[@"Width"] = ArgonSkin.HEALTH_WIDTH;

                // The leaderboard is under both, so it goes along. It is saved with the ruleset's components.
                foreach (var component in components.Where(c => isAt(c, leaderboard, 36, 115)))
                    moveTo(component, ArgonSkin.LEADERBOARD_POSITION);

                changed = true;
            }

            return changed ? root.ToString(Formatting.None) : json;
        }

        private static void moveTo(JObject component, Vector2 position)
        {
            component[@"Position"]![@"x"] = position.X;
            component[@"Position"]![@"y"] = position.Y;
        }

        private static bool isType(JObject component, string type) => ((string)component[@"Type"]!).Split(',')[0].Trim() == type;

        private static bool isAt(JObject component, string type, float x, float y)
            => isType(component, type)
               && component[@"Position"] is JObject position && isValue(position[@"x"], x) && isValue(position[@"y"], y)
               && (component[@"Scale"] is not JObject scale || isValue(scale[@"x"], 1) && isValue(scale[@"y"], 1));

        private static bool isSized(JObject component, float width, float height)
            => isValue(component[@"Width"], width) && isValue(component[@"Height"], height);

        private static bool isValue(JToken? token, float expected)
            => token?.Type is JTokenType.Float or JTokenType.Integer && Precision.AlmostEquals((float)token, expected, 0.01f);
    }
}

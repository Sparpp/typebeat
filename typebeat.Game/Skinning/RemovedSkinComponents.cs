// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace typebeat.Game.Skinning
{
    /// <summary>
    /// Skin components the game no longer has. A saved layout names each component by its type, and one type that no
    /// longer exists fails the whole layout, so entries of these types are dropped before the layout is read.
    /// </summary>
    public static class RemovedSkinComponents
    {
        private static readonly string[] removed_types =
        {
            // The live rank display and its rank up and down sounds, removed 2026-12-24.
            @"typebeat.Game.Screens.Play.HUD.DefaultRankDisplay",
            @"typebeat.Game.Skinning.LegacyRankDisplay",
        };

        /// <summary>
        /// Returns <paramref name="json"/> without the components of removed types, or unchanged if it has none.
        /// </summary>
        public static string Drop(string json)
        {
            if (!removed_types.Any(t => json.Contains(t, StringComparison.Ordinal)))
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

            var entries = root.SelectTokens("$..Type")
                              .Where(t => t.Type == JTokenType.String && isRemoved((string)t!))
                              .Select(t => t.Parent?.Parent)
                              .OfType<JObject>()
                              .ToList();

            foreach (var entry in entries)
                entry.Remove();

            return root.ToString(Formatting.None);
        }

        private static bool isRemoved(string typeName)
        {
            string name = typeName.Split(',')[0].Trim();
            return removed_types.Contains(name, StringComparer.Ordinal);
        }
    }
}

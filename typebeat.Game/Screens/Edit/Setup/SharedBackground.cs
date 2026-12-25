// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;

namespace typebeat.Game.Screens.Edit.Setup
{
    internal static class SharedBackground
    {
        /// <summary>
        /// The background most of the owner's own difficulties name, else the first named, else empty. Given ones count only if there are no others.
        /// </summary>
        public static string Of(IReadOnlyList<(string? File, bool Given)> difficulties)
        {
            var deciding = difficulties.Where(d => !d.Given).ToArray();

            if (deciding.Length == 0)
                deciding = difficulties.ToArray();

            string[] named = deciding.Select(d => d.File ?? string.Empty).Where(f => f.Length > 0).ToArray();
            var majority = named.GroupBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() * 2 > deciding.Length);

            return majority?.First() ?? named.FirstOrDefault() ?? string.Empty;
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.IO;

namespace typebeat.Game.Rulesets.TypeBeat.Beatmaps
{
    /// <summary>
    /// Where the Japanese dictionary is: the IpaDic folder of the LibNMeCab.IpaDicBin package, which on a computer
    /// is next to the game.
    /// </summary>
    public static class JapaneseDictionary
    {
        /// <summary>
        /// Set by the phone apps, whose files are packed. Called once, by the first map that needs the dictionary.
        /// </summary>
        public static Func<string>? Unpack { get; set; }

        private static readonly Lazy<string?> unpacked = new Lazy<string?>(() => Unpack?.Invoke());

        /// <summary>The folder <see cref="Unpack"/> gave, or null on a computer.</summary>
        internal static string? UnpackedDirectory => unpacked.Value;

        internal static string Directory => UnpackedDirectory ?? Path.Combine(AppContext.BaseDirectory, @"IpaDic");
    }
}

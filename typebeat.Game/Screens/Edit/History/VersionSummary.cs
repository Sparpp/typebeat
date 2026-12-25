// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Utils;

namespace typebeat.Game.Screens.Edit.History
{
    public static class VersionSummary
    {
        private static readonly string[] font_extensions = [@".ttf", @".otf", @".woff2"];

        /// <summary>
        /// What differs between two versions' file lists, such as: Hard, Easy added, audio. The names that only one version has
        /// are said as one difficulty where <paramref name="renamed"/> has them.
        /// </summary>
        public static IReadOnlyList<LocalisableString> Between(IReadOnlyList<APIMapReviewCopyFile> older, IReadOnlyList<APIMapReviewCopyFile> newer,
                                                               IReadOnlyList<(string From, string To)>? renamed = null)
        {
            renamed ??= [];

            var was = older.ToLookup(keyOf, f => f.Sha256);
            var now = newer.ToLookup(keyOf, f => f.Sha256);

            return was.Select(g => g.Key).Union(now.Select(g => g.Key))
                      .Where(key => !was[key].Order().SequenceEqual(now[key].Order()))
                      // only a difficulty is named as added or removed; any other kind just differs.
                      .Select(key => (key.kind, key.name, change: key.kind != Kind.Difficulty || (was.Contains(key) && now.Contains(key)) ? VersionSectionState.Changed
                          : now.Contains(key) ? VersionSectionState.Added : VersionSectionState.Removed))
                      // said under the old name.
                      .Where(c => c.change != VersionSectionState.Added || renamed.All(r => r.To != c.name))
                      .Select(c => (c.kind, c.name, c.change, to: c.change == VersionSectionState.Removed ? renamed.FirstOrDefault(r => r.From == c.name).To : null))
                      .OrderBy(c => c.kind).ThenBy(c => c.to != null ? VersionSectionState.Changed : c.change).ThenBy(c => c.name, StringComparer.OrdinalIgnoreCase)
                      .Select(c => c.to != null ? VersionHistoryStrings.Renamed(c.name, c.to) : describe(c.kind, c.name, c.change))
                      .ToList();
        }

        /// <summary>The charts whose difficulty name only the one version has. With some on both sides, one may be the other renamed.</summary>
        public static (IReadOnlyList<APIMapReviewCopyFile> Gone, IReadOnlyList<APIMapReviewCopyFile> Added) OnOneSide(IReadOnlyList<APIMapReviewCopyFile> older, IReadOnlyList<APIMapReviewCopyFile> newer)
        {
            return (without(older, newer), without(newer, older));

            static IReadOnlyList<APIMapReviewCopyFile> without(IReadOnlyList<APIMapReviewCopyFile> files, IReadOnlyList<APIMapReviewCopyFile> others)
            {
                var names = others.Select(keyOf).ToHashSet();
                return files.Where(f => ReviewCopySource.IsChart(f.Filename) && !names.Contains(keyOf(f))).ToList();
            }
        }

        private static LocalisableString describe(Kind kind, string name, VersionSectionState change)
        {
            switch (kind)
            {
                case Kind.Difficulty:
                    return change == VersionSectionState.Added ? VersionHistoryStrings.Added(name)
                        : change == VersionSectionState.Removed ? VersionHistoryStrings.Removed(name)
                        : name;

                case Kind.Audio:
                    return VersionHistoryStrings.Audio;

                case Kind.Background:
                    return VersionHistoryStrings.Background;

                case Kind.Video:
                    return VersionHistoryStrings.Video;

                case Kind.Font:
                    return VersionHistoryStrings.Font;

                case Kind.Vocals:
                    return VersionHistoryStrings.Vocals;

                default:
                    return VersionHistoryStrings.Other;
            }
        }

        private static (Kind kind, string name) keyOf(APIMapReviewCopyFile file)
        {
            string extension = Path.GetExtension(file.Filename).ToLowerInvariant();

            if (ReviewCopySource.IsChart(file.Filename))
                return (Kind.Difficulty, DifficultyName(file.Filename));

            Kind kind = VocalsStem.IsStemFileName(file.Filename) ? Kind.Vocals
                : SupportedExtensions.AUDIO_EXTENSIONS.Contains(extension) ? Kind.Audio
                : SupportedExtensions.IMAGE_EXTENSIONS.Contains(extension) ? Kind.Background
                : SupportedExtensions.VIDEO_EXTENSIONS.Contains(extension) ? Kind.Video
                : font_extensions.Contains(extension) ? Kind.Font
                : Kind.Other;

            return (kind, string.Empty);
        }

        /// <summary>The last bracket group of "... (creator) [name]", which may hold brackets of its own.</summary>
        internal static string DifficultyName(string filename)
        {
            string stem = Path.GetFileNameWithoutExtension(filename);

            if (stem.EndsWith(']'))
            {
                for (int i = stem.Length - 1, depth = 0; i >= 0; i--)
                {
                    if (stem[i] == ']')
                        depth++;
                    else if (stem[i] == '[' && --depth == 0)
                        return stem[(i + 1)..^1];
                }
            }

            return filename;
        }

        // in the order they are listed.
        private enum Kind
        {
            Difficulty,
            Audio,
            Background,
            Video,
            Font,
            Vocals,
            Other,
        }
    }
}

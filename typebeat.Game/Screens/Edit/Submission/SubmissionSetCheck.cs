// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Localisation;
using typebeat.Game.Screens.ImportLyrics;

namespace typebeat.Game.Screens.Edit.Submission
{
    /// <summary>
    /// What stops the submission of a set, for every difficulty of it and not only the open one. The editor checks it before it
    /// opens the submission screen, so the mapper is told before any set is created server-side; the server still checks its
    /// own rules.
    /// </summary>
    public static class SubmissionSetCheck
    {
        /// <summary>
        /// Null when the set can be submitted, otherwise the first reason it cannot, with the name of the difficulty it is about
        /// in front.
        /// </summary>
        /// <param name="open">The difficulty in the editor, in its live state: the others are read as they were saved.</param>
        /// <param name="set">The set being submitted.</param>
        /// <param name="load">Reads another difficulty of the set.</param>
        /// <param name="uploader">The name of the signed-in user.</param>
        public static LocalisableString? Check(IBeatmap open, BeatmapSetInfo set, Func<BeatmapInfo, IBeatmap> load, string uploader)
        {
            var others = set.Beatmaps.Where(b => !b.Equals(open.BeatmapInfo)).ToArray();

            if (refusalOf(open, open.BeatmapInfo) is LocalisableString refusal)
                return refusal;

            foreach (var other in others)
            {
                if (refusalOf(load(other), other) is LocalisableString otherRefusal)
                    return otherRefusal;
            }

            foreach (var other in others)
            {
                foreach ((string field, Func<BeatmapMetadata, string> read) in sharedFields(uploader))
                {
                    if (read(other.Metadata) != read(open.Metadata))
                        return about(other, $"{field} differs between difficulties; it must be identical across the whole set");
                }
            }

            string creator = creatorOf(open.Metadata, uploader);

            // The server takes no other creator, whatever the case of the letters.
            if (!string.Equals(creator, uploader, StringComparison.OrdinalIgnoreCase))
                return $"Beatmap creator \"{creator}\" does not match the uploader \"{uploader}\".";

            return null;
        }

        /// <summary>
        /// The same for the difficulties of somebody else's map that the player submits: those <paramref name="isOwn"/> says, and the
        /// open one while it says none. The song's metadata and the language are the owner's, and stay what they are online.
        /// </summary>
        public static LocalisableString? CheckOwn(IBeatmap open, BeatmapSetInfo set, Func<BeatmapInfo, IBeatmap> load, Func<BeatmapInfo, bool> isOwn)
        {
            var own = set.Beatmaps.Where(isOwn).ToArray();

            if (own.Length == 0)
                return refusalOf(open, open.BeatmapInfo, needsLanguage: false);

            foreach (var difficulty in own.OrderByDescending(b => b.Equals(open.BeatmapInfo)))
            {
                bool isOpen = difficulty.Equals(open.BeatmapInfo);

                if (refusalOf(isOpen ? open : load(difficulty), isOpen ? open.BeatmapInfo : difficulty, needsLanguage: false) is LocalisableString refusal)
                    return refusal;
            }

            return null;
        }

        private static LocalisableString? refusalOf(IBeatmap beatmap, BeatmapInfo info, bool needsLanguage = true)
        {
            if (!beatmap.HitObjects.Any())
                return about(info, BeatmapSubmissionStrings.EmptyBeatmapsCannotBeSubmitted);

            // The song language is mandatory (task 58): the website searches and displays it, and
            // the ONLY channel it reaches the server on is the [Metadata] Language: line (with the
            // Languages: list beside it for a map in several, backlog 472) inside the uploaded
            // package, so a map submitted without one would arrive unclassified and stay that way
            // until a heuristic backfill guessed at it. At least one is required; an unspecified
            // primary means the list is empty.
            if (needsLanguage && info.Metadata.Language == BeatmapLanguage.Unspecified)
                return about(info, BeatmapSubmissionStrings.LanguageMustBeSetBeforeSubmission);

            // The ruleset's own veto (type!beat: words its romaniser could not spell, backlog 330).
            if (info.Ruleset.CreateInstance().GetSubmissionRefusal(beatmap) is string refusal)
                return about(info, refusal);

            return null;
        }

        /// <summary>
        /// The song's own metadata, which the server wants to be one value for the whole set, and the language, which it takes from
        /// one difficulty for all of them.
        /// </summary>
        private static IEnumerable<(string Field, Func<BeatmapMetadata, string> Read)> sharedFields(string uploader) => new (string, Func<BeatmapMetadata, string>)[]
        {
            ("Title", m => m.Title.Trim()),
            ("Artist", m => m.Artist.Trim()),
            ("Source", m => m.Source.Trim()),
            ("Tags", m => m.Tags.Trim()),
            ("Creator", m => creatorOf(m, uploader)),
            ("Language", m => string.Join(',', m.Languages.Order())),
        };

        /// <summary>The creator the package will name: the export credits a map still under the lyric import's placeholder to the uploader.</summary>
        private static string creatorOf(BeatmapMetadata metadata, string uploader)
            => metadata.Author.Username == LyricImportExtensions.PLACEHOLDER_CREATOR ? uploader : metadata.Author.Username.Trim();

        private static LocalisableString about(BeatmapInfo difficulty, LocalisableString message)
            => string.IsNullOrWhiteSpace(difficulty.DifficultyName) ? message : LocalisableString.Interpolate($"{difficulty.DifficultyName}: {message}");
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using typebeat.Game.Beatmaps;
using typebeat.Game.IO;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Storyboards;
using Decoder = typebeat.Game.Beatmaps.Formats.Decoder;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion
{
    /// <summary>
    /// type!beat's <see cref="IReviewChangeConverter"/>: decodes each difficulty's two charts, converts the difficulty
    /// (<see cref="ReviewChangeConverter"/>), says what every difficulty has in common once for the whole set, fits the
    /// flags to the room (<see cref="ReviewChangeBudget"/>) and stamps each with its difficulty.
    /// </summary>
    /// <remarks>
    /// <para>A difficulty the reviewer has no copy of is left out. A note sentence that every live difficulty has (owner
    /// decision 2026-12-13: the metadata, the files, the timing, a whole-map move, anything in a note) goes into one note on
    /// the whole set instead, and a difficulty with nothing else left gets no note of its own. That needs two or more live
    /// difficulties, all of them compared: a missing one might not have the change. So a set of one difficulty has no set
    /// note.</para>
    /// <para>What the reviewer already has a flag for this round (<see cref="ReviewChangeInput.Said"/>) is left out before
    /// the flags are fitted to the room: a line or word flag that says the same as one of theirs, and a note sentence one of
    /// their notes on the same difficulty (or the whole set) already has.</para>
    /// </remarks>
    public sealed class TypeBeatReviewChangeConverter : IReviewChangeConverter
    {
        /// <summary>How a note's sentences are joined.</summary>
        private const string sentence_break = ". ";

        public TypeBeatReviewChangeConverter()
        {
            LyricBeatmapDecoder.Register();
        }

        public ReviewChangeResult Convert(ReviewChangeInput input, CancellationToken cancellationToken = default)
        {
            var difficulties = input.Difficulties;
            var found = new ReviewDifficultyChanges?[difficulties.Count];

            for (int i = 0; i < difficulties.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var difficulty = difficulties[i];

                if (difficulty.LocalText == null)
                    continue;

                if (string.Equals(difficulty.UploadedText, difficulty.LocalText, StringComparison.Ordinal))
                {
                    found[i] = new ReviewDifficultyChanges(Array.Empty<LyricLine>(), Array.Empty<ReviewChange>(), Array.Empty<string>(), 0);
                    continue;
                }

                found[i] = ReviewChangeConverter.Convert(decode<Beatmap>(difficulty.UploadedText), decode<Storyboard>(difficulty.UploadedText),
                    decode<Beatmap>(difficulty.LocalText), decode<Storyboard>(difficulty.LocalText));
            }

            cancellationToken.ThrowIfCancellationRequested();

            var said = input.Said ?? Array.Empty<APIMapReviewFlag>();
            int alreadySaid = 0;

            var setNotes = new List<string>();

            if (difficulties.Count >= 2 && found.All(f => f != null))
                setNotes.AddRange(found[0]!.Notes.Where(note => found.All(f => f!.Notes.Contains(note))));

            var changes = new List<ReviewChange>();

            changes.AddRange(notes(ReviewAnchors.CaptureSet, unsaid(setNotes, MapReviewWire.SCOPE_SET, null), -1));

            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] is not ReviewDifficultyChanges difficulty)
                    continue;

                changes.AddRange(notes(ReviewAnchors.CaptureDifficulty, unsaid(difficulty.Notes.Where(n => !setNotes.Contains(n)), MapReviewWire.SCOPE_DIFFICULTY, difficulties[i].OnlineId), i));

                foreach (var change in difficulty.Changes)
                {
                    change.Difficulty = i;
                    stamp(change.Flag, i);

                    if (said.Any(flag => ReviewChangeInput.SaysTheSame(change.Flag, flag)))
                        alreadySaid += change.Changes;
                    else
                        changes.Add(change);
                }
            }

            if (changes.Count == 0)
                return new ReviewChangeResult(Array.Empty<APIMapReviewFlag>(), found.Sum(f => f?.Grouped ?? 0), 0, 0, alreadySaid);

            var fitted = ReviewChangeBudget.Fit(changes, d => found[d]!.UploadLines, input.Room);
            var flags = new List<APIMapReviewFlag>(fitted.Kept.Count);

            foreach (var change in fitted.Kept)
            {
                change.Flag.Severity = MapReviewWire.SEVERITY_MUST_FIX;
                stamp(change.Flag, change.Difficulty);
                flags.Add(change.Flag);
            }

            return new ReviewChangeResult(flags, found.Sum(f => f?.Grouped ?? 0), fitted.Merged, fitted.Dropped, alreadySaid);

            void stamp(APIMapReviewFlag flag, int difficulty)
            {
                flag.BeatmapId = difficulty >= 0 ? difficulties[difficulty].OnlineId : null;
                flag.BeatmapMd5 = difficulty >= 0 ? difficulties[difficulty].Md5.ToLowerInvariant() : null;
            }

            // The sentences no note of the reviewer's on the same difficulty (or the whole set) already has.
            List<string> unsaid(IEnumerable<string> sentences, string scope, long? beatmapId)
            {
                var left = new List<string>();

                foreach (string sentence in sentences)
                {
                    if (said.Any(flag => flag.Scope == scope && flag.BeatmapId == beatmapId && flag.Text is string text && hasSentence(text, sentence)))
                        alreadySaid++;
                    else
                        left.Add(sentence);
                }

                return left;
            }
        }

        /// <summary>
        /// A note's sentences in as few flags as the server's length limit allows, so a long note is split between flags at
        /// sentence boundaries rather than cut. Each keeps its sentences, for a coarser note to list them again.
        /// </summary>
        private static IEnumerable<ReviewChange> notes(Func<APIMapReviewFlag> anchor, IReadOnlyList<string> sentences, int difficulty)
        {
            int from = 0;

            foreach (var (text, count) in ReviewChangeText.Pack(null, sentences, sentence_break, sentence_break))
            {
                if (count == 0)
                    continue;

                yield return new ReviewChange
                {
                    Flag = ReviewChangeText.Flag(anchor(), ReviewFlagKind.Other, text: text),
                    Level = ReviewChangeLevel.Note,
                    Difficulty = difficulty,
                    Changes = count,
                    Items = sentences.Skip(from).Take(count).ToArray(),
                };

                from += count;
            }
        }

        /// <summary>Whether <paramref name="sentence"/> is one of the sentences of a note's <paramref name="text"/>.</summary>
        private static bool hasSentence(string text, string sentence)
        {
            if (string.Equals(text, sentence, StringComparison.Ordinal))
                return true;

            return text.StartsWith(sentence + sentence_break, StringComparison.Ordinal)
                   || text.EndsWith(sentence_break + sentence, StringComparison.Ordinal)
                   || text.Contains(sentence_break + sentence + sentence_break, StringComparison.Ordinal);
        }

        private static T decode<T>(string text)
            where T : new()
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
            using var reader = new LineBufferedReader(stream);

            return Decoder.GetDecoder<T>(reader).Decode(reader);
        }
    }
}

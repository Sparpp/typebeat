// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Extensions;
using osu.Framework.Logging;
using typebeat.Game.Beatmaps;
using typebeat.Game.Extensions;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// "Same mistake in 7 more places": the uploads of every difficulty are searched for the mistake a flag was just placed on
    /// (<see cref="IReviewChangeConverter.FindRepeats"/>), and where there are more the player is asked whether to flag them too,
    /// after going through them and leaving some out if they like. Nothing else waits for the answer.
    /// </summary>
    /// <remarks>
    /// <para>The question belongs to the session, so it outlasts the difficulty switches that going through the places takes. It
    /// goes away once answered, when the flag it came from is changed, taken back or sent, when no place is left to ask about, and
    /// when placing ends. One about a newer flag takes its place.</para>
    /// <para>A mistake whose question was skipped is not asked about again until the review is sent, nor is a place that was
    /// left out.</para>
    /// </remarks>
    public partial class EditorReviewSession
    {
        /// <summary>The question being asked, or null.</summary>
        public ReviewRepeatQuestion? Repeats { get; private set; }

        /// <summary>Counts up whenever <see cref="Repeats"/>, or anything in it, changes.</summary>
        public int RepeatsRevision { get; private set; }

        private readonly HashSet<string> skippedMistakes = new HashSet<string>();
        private readonly List<APIMapReviewFlag> leftOutPlaces = new List<APIMapReviewFlag>();

        private CancellationTokenSource? repeatSearch;

        /// <summary>The place the editor is to show, until the screen of its difficulty has (<see cref="TakeRepeatToShow"/>).</summary>
        private APIMapReviewFlag? repeatToShow;

        /// <summary>Whether the editor is on its way to the difficulty of <see cref="repeatToShow"/>.</summary>
        private bool switchingToRepeat;

        /// <summary>
        /// Looks for the mistake the unsent flag with <paramref name="key"/> says in the rest of the mapset, and asks about it when
        /// it is there. The player hears nothing otherwise.
        /// </summary>
        public void LookForRepeats(long key)
        {
            if (disposed || host == null || List == null || mode.Value != ReviewSessionMode.Placing || returningToOwnCopy)
                return;

            if (drafts.Find(d => d.LocalId == key)?.Clone() is not APIMapReviewFlag flag || host.CreateReviewChangeConverter() is not IReviewChangeConverter converter)
                return;

            var uploads = new List<(APIMapReviewBeatmap Difficulty, ChartSource Chart)>(List.Beatmaps.Count);
            var copy = copyOf(host.ReviewBeatmap);

            foreach (var live in List.Beatmaps)
            {
                // Flags are only placed while the editor's own charts, or the review copy's, are the uploads.
                if (copy != null)
                {
                    if (copy.ForOnlineId(live.Id) is ReviewCopyDifficulty uploaded)
                        uploads.Add((live, ChartSource.FromCopy(uploaded)));
                }
                else if (difficultyWithId(host, live.Id)?.File?.File.GetStoragePath() is string path)
                    uploads.Add((live, ChartSource.FromStore(path)));
            }

            var said = (ownCurrentReview()?.Flags ?? Enumerable.Empty<APIMapReviewFlag>()).Concat(drafts).Concat(leftOutPlaces).ToArray();
            var files = storage.GetStorageForDirectory(@"files");

            repeatSearch?.Cancel();

            var search = repeatSearch = new CancellationTokenSource();
            var token = search.Token;

            Task.Run(() =>
            {
                var difficulties = new List<ReviewChangeDifficulty>(uploads.Count);

                foreach (var (difficulty, chart) in uploads)
                {
                    token.ThrowIfCancellationRequested();
                    difficulties.Add(new ReviewChangeDifficulty(difficulty.Id, difficulty.Checksum, chart.Read(files), null));
                }

                return converter.FindRepeats(flag, difficulties, said, token);
            }, token).ContinueWith(task => api.Schedule(() => onRepeatsFound(search, flag, task)), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        private void onRepeatsFound(CancellationTokenSource search, APIMapReviewFlag flag, Task<ReviewRepeats?> task)
        {
            if (task.IsFaulted)
                Logger.Error(task.Exception, @"Looking for the same mistake elsewhere in a mapset failed.");

            // A newer flag is being looked into, or the review it was for ended.
            if (disposed || repeatSearch != search)
                return;

            repeatSearch = null;

            if (!task.IsCompletedSuccessfully || task.GetResultSafely() is not ReviewRepeats found || skippedMistakes.Contains(found.Mistake))
                return;

            Repeats = new ReviewRepeatQuestion(flag, found);
            RepeatsRevision++;

            // The flag may have been changed or taken back meanwhile, or one of the places flagged.
            reconcileRepeats();
        }

        /// <summary>Goes to the next place, or to the one before with <paramref name="by"/> -1, from one end round to the other.</summary>
        public void StepRepeats(int by)
        {
            if (Repeats is not ReviewRepeatQuestion question)
                return;

            int count = question.Places.Count;
            int from = question.Position == 0 && by < 0 ? 0 : question.Position - 1;

            goToRepeat(question.Places[(from + by + count) % count]);
        }

        /// <summary>Goes to the first place on the difficulty with <paramref name="beatmapId"/>.</summary>
        public void GoToRepeatsOn(long beatmapId)
        {
            if (Repeats?.Places.FirstOrDefault(p => p.Flag.BeatmapId == beatmapId) is ReviewRepeatPlace place)
                goToRepeat(place);
        }

        private void goToRepeat(ReviewRepeatPlace place)
        {
            if (host == null || switchingToRepeat)
                return;

            // A difficulty that is compared with the open one is on show as it is.
            if (place.Flag.BeatmapId != CurrentBeatmapOnlineId && place.Flag.BeatmapId != host.ReviewComparedBeatmap?.OnlineID)
            {
                if (difficultyWithId(host, place.Flag.BeatmapId) is not BeatmapInfo difficulty)
                    return;

                switchingToRepeat = true;
                host.SwitchToFlags(difficulty, place.Flag.WordStartMs);
            }

            repeatToShow = place.Flag;
            Repeats!.GoTo(place);
            RepeatsRevision++;
        }

        /// <summary>
        /// The flag of the place the player went to, for the screen showing the difficulty with <paramref name="beatmapId"/> to show.
        /// Given once, and only when it is on that difficulty: the screen being switched away from still asks for a moment.
        /// </summary>
        public APIMapReviewFlag? TakeRepeatToShow(long beatmapId)
        {
            if (repeatToShow is not APIMapReviewFlag place || place.BeatmapId != beatmapId)
                return null;

            repeatToShow = null;
            return place;
        }

        /// <summary>Leaves <paramref name="place"/> out, or puts it back in.</summary>
        public void ToggleRepeat(ReviewRepeatPlace place)
        {
            if (Repeats?.Places.Contains(place) != true)
                return;

            place.LeftOut = !place.LeftOut;
            Repeats.GoTo(place);
            RepeatsRevision++;
        }

        /// <summary>Flags none of the places, and does not ask about this mistake again until the review is sent.</summary>
        public void SkipRepeats()
        {
            if (Repeats is not ReviewRepeatQuestion question)
                return;

            skippedMistakes.Add(question.Mistake);
            closeRepeats();
        }

        /// <summary>
        /// Flags every place that is not left out, as far as there is room. Undo takes them back a difficulty at a time, each on that
        /// difficulty, but those on a difficulty compared with the open one together with the open one's.
        /// </summary>
        public void FlagRepeats()
        {
            if (Repeats is not ReviewRepeatQuestion question || question.KeptCount == 0)
                return;

            var flags = question.Places.Where(p => !p.LeftOut).Select(p => p.Flag).ToArray();
            int room = DraftRoom;
            long? compared = host?.ReviewComparedBeatmap?.OnlineID;

            leftOutPlaces.AddRange(question.Places.Where(p => p.LeftOut).Select(p => p.Flag));
            closeRepeats();

            foreach (var difficulty in flags.Take(room).GroupBy(f => f.BeatmapId == compared ? CurrentBeatmapOnlineId : f.BeatmapId!.Value))
                recordDraftStep(difficulty.Select(keepDraft).ToArray(), difficulty.Key);

            saveDrafts();
            changed();

            if (flags.Length > room)
                postError(EditorReviewStrings.ReviewFull);
        }

        /// <summary>Brings the question in line with the unsent flags and whether the player is still placing them.</summary>
        private void reconcileRepeats()
        {
            if (Repeats is not ReviewRepeatQuestion question)
                return;

            if (mode.Value != ReviewSessionMode.Placing || returningToOwnCopy || !drafts.Any(d => d.LocalId == question.Source.LocalId && sameFlag(d, question.Source)))
            {
                closeRepeats();
                return;
            }

            // Flagged by hand while the question is open.
            if (question.Drop(p => drafts.Any(d => d.BeatmapId == p.Flag.BeatmapId && d.LineIndex == p.Flag.LineIndex && d.UnitIndex == p.Flag.UnitIndex && d.Kind == p.Flag.Kind)))
                RepeatsRevision++;

            if (question.Places.Count == 0)
                closeRepeats();
        }

        private void closeRepeats()
        {
            if (Repeats == null)
                return;

            Repeats = null;
            repeatToShow = null;
            RepeatsRevision++;
        }

        /// <summary>Lets go of a search under way and of the question, and forgets the answers to earlier ones.</summary>
        private void forgetRepeats()
        {
            repeatSearch?.Cancel();
            repeatSearch = null;

            skippedMistakes.Clear();
            leftOutPlaces.Clear();
            closeRepeats();
        }

        private static BeatmapInfo? difficultyWithId(IEditorReviewHost host, long? beatmapId)
            => host.ReviewBeatmapSet.Beatmaps.FirstOrDefault(b => b.OnlineID > 0 && b.OnlineID == beatmapId);
    }
}

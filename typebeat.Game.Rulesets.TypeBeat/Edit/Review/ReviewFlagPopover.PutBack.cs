// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Logging;
using osu.Framework.Platform;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.History;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>Put back: the flagged lines as they were in the version reviewed, which is loaded first.</summary>
    public partial class ReviewFlagPopover
    {
        public RoundedButton PutBackButton { get; private set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private Storage storage { get; set; } = null!;

        [Resolved]
        private EditorRulesetAction rulesetAction { get; set; } = null!;

        /// <summary>Set while the reviewed version is loading.</summary>
        private CancellationTokenSource? puttingBack;

        /// <summary>Unlike answering, this goes for a review of an earlier version too. It is an edit, so not while two difficulties are compared.</summary>
        private bool canPutBack(APIMapReviewFlag flag)
            => review.Session is EditorReviewSession session && session.IsOwner && session.Selected != null && !session.Locked.Value && flag.LineIndex != null
               && review.ComparedDifficulty == null;

        private void showPutBack(APIMapReviewFlag flag)
        {
            bool offered = canPutBack(flag);
            PutBackButton.Alpha = offered ? 1 : 0;

            if (offered)
            {
                PutBackButton.TooltipText = $"Puts {(flag.LineCount > 1 ? "these lines" : "this line")} back as in v{review.Session!.Selected!.VersionNo}. "
                                            + $"Other edits to {(flag.LineCount > 1 ? "them" : "it")} are dropped.";
            }
        }

        private void putBack()
        {
            if (puttingBack != null || review.Find(Target.Key) is not APIMapReviewFlag flag || !canPutBack(flag))
                return;

            int version = review.Session!.Selected!.VersionNo;
            int onlineId = editorBeatmap.BeatmapInfo.OnlineID;
            string difficultyName = editorBeatmap.BeatmapInfo.DifficultyName;
            var files = new VersionFiles(api, realm, storage, review.Session.List!.SetId);
            var mine = puttingBack = new CancellationTokenSource();

            showMessage($"Loading v{version}...", refused: false);

            Task.Run(async () =>
            {
                byte[]? chart = await files.FindChartAsync(version, onlineId, difficultyName, mine.Token).ConfigureAwait(false);
                return chart == null ? null : TypeBeatReviewChangeConverter.HitObjectsOf(Encoding.UTF8.GetString(chart));
            }, mine.Token).ContinueWith(task =>
            {
                // reading Exception marks it as observed.
                bool failed = task.Exception != null || task.IsCanceled;

                Schedule(() =>
                {
                    if (puttingBack != mine)
                        return;

                    puttingBack = null;

                    if (failed)
                    {
                        Logger.Log($@"Version {version} could not be read: {task.Exception}");
                        showMessage(VersionHistoryStrings.GoBackFailed(version).ToString());
                    }
                    else if (!canPutBack(flag) || rulesetAction.Armed.Value)
                        showMessage("This can't be put back right now, so nothing was changed");
                    else if (task.GetResultSafely() is not { } reviewed)
                        showMessage(VersionHistoryStrings.DifficultyMissing(version).ToString());
                    else
                    {
                        // The flag's own place only counts in the chart it was put on.
                        bool found = reviewed.ElementAtOrDefault(flag.LineIndex!.Value) is { } first && flag.LineText != null && ReviewAnchors.LineTextMatches(first.Line, flag.LineText);

                        sayPutBack(found ? TypeBeatEditorOperations.PutBackLines(editorBeatmap, reviewed, flag.LineIndex.Value, flag.LineCount ?? 1) : PutBackOutcome.NotFound,
                            flag.LineCount > 1, version);
                    }
                });
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }

        private void sayPutBack(PutBackOutcome outcome, bool several, int version) => showMessage(outcome switch
        {
            PutBackOutcome.Done => $"Put back as in v{version}",
            PutBackOutcome.Unchanged => $"{(several ? "These lines are" : "This line is")} already as in v{version}",
            PutBackOutcome.NotFound => $"Couldn't find {(several ? "these lines" : "this line")} in v{version}",
            _ => "Another line is in the way, so nothing was changed",
        }, refused: outcome is PutBackOutcome.NotFound or PutBackOutcome.NoRoom);

        private void cancelPutBack()
        {
            puttingBack?.Cancel();
            puttingBack = null;
        }
    }
}

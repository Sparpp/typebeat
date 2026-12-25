// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System;
using JetBrains.Annotations;
using osu.Framework.Allocation;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Threading;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Online.API;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Screens.Play;

namespace typebeat.Game.Screens.Edit
{
    /// <summary>
    /// Transition screen for the editor.
    /// Used to avoid backing out to main menu/song select when switching difficulties from within the editor.
    /// </summary>
    public partial class EditorLoader : ScreenWithBeatmapBackground
    {
        /// <summary>
        /// The stored state from the last editor opened.
        /// This will be read by the next editor instance to be opened to restore any relevant previous state.
        /// </summary>
        [CanBeNull]
        private EditorState state;

        public override float BackgroundParallaxAmount => 0.1f;

        public override bool AllowUserExit => false;

        public override bool HideOverlaysOnEnter => true;

        public override bool DisallowExternalBeatmapRulesetChanges => true;

        public override bool? AllowGlobalTrackControl => false;

        [Resolved]
        private BeatmapManager beatmapManager { get; set; }

        [Resolved]
        private IAPIProvider api { get; set; }

        [Resolved]
        private Storage storage { get; set; }

        [Resolved(canBeNull: true)]
        private INotificationOverlay notifications { get; set; }

        [Resolved(canBeNull: true)]
        private BeatmapModelDownloader beatmapDownloader { get; set; }

        [Resolved(canBeNull: true)]
        private IPerformFromScreenRunner performer { get; set; }

        [Resolved]
        private RealmAccess realm { get; set; }

        [Resolved]
        private RulesetStore rulesets { get; set; }

        [CanBeNull]
        private ScheduledDelegate scheduledDifficultySwitch;

        /// <summary>
        /// Map reviews for the set being edited. One per loader, so it survives every difficulty switch and
        /// reload (each editor attaches to it) and ends with the editing visit, after an upload or on leaving.
        /// </summary>
        public EditorReviewSession ReviewSession { get; private set; }

        private readonly long? reviewToShow;
        private readonly bool showAnsweredFlags;

        /// <param name="reviewToShow">The review of the map to open the editor on, or null for none.</param>
        /// <param name="showAnsweredFlags">Whether that review's answered flags are shown too.</param>
        public EditorLoader(long? reviewToShow = null, bool showAnsweredFlags = false)
        {
            this.reviewToShow = reviewToShow;
            this.showAnsweredFlags = showAnsweredFlags;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            ReviewSession = CreateReviewSession(api, storage, notifications, beatmapDownloader, performer, CreateReviewCopySource());

            if (reviewToShow is long reviewId)
                ReviewSession.ShowReview(reviewId, showAnsweredFlags);

            AddRangeInternal(new Drawable[]
            {
                new LoadingSpinner(true)
                {
                    State = { Value = Visibility.Visible },
                }
            });
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // will be restored via lease, see `DisallowExternalBeatmapRulesetChanges`.
            if (!(Beatmap.Value is DummyWorkingBeatmap))
                Ruleset.Value = Beatmap.Value.BeatmapInfo.Ruleset;
            Mods.Value = Array.Empty<Mod>();
        }

        protected virtual Editor CreateEditor() => new Editor(this);

        protected virtual EditorReviewSession CreateReviewSession(IAPIProvider api, Storage storage, INotificationOverlay notifications, BeatmapModelDownloader downloader,
                                                                  IPerformFromScreenRunner performer, IReviewCopySource copySource)
            => new EditorReviewSession(api, storage, notifications, downloader, performer, copySource, realm);

        /// <summary>
        /// Makes the uploaded map a reviewer reviews when their own copy differs from it (the review copy). The session owns it.
        /// </summary>
        protected virtual IReviewCopySource CreateReviewCopySource() => new ReviewCopySource(api, realm, storage, rulesets);

        protected override void LogoArriving(OsuLogo logo, bool resuming)
        {
            base.LogoArriving(logo, resuming);

            if (!resuming)
            {
                // the push cannot happen in OnEntering() or similar (even if scheduled), because the transition from main menu will look bad.
                // that is because this screen pushing the editor makes it no longer current, and OsuScreen checks if the screen is current
                // before enqueueing this screen's LogoArriving onto the logo animation sequence.
                pushEditor();
            }
        }

        public void ScheduleSwitchToNewDifficulty(BeatmapInfo referenceBeatmapInfo, RulesetInfo rulesetInfo, bool createCopy, EditorState editorState)
            => scheduleDifficultySwitch(() =>
            {
                try
                {
                    // fetch a fresh detached reference from database to avoid polluting model instances attached to cached working beatmaps.
                    var targetBeatmapSet = beatmapManager.QueryBeatmap(b => b.ID == referenceBeatmapInfo.ID).AsNonNull().BeatmapSet.AsNonNull();
                    var referenceWorkingBeatmap = beatmapManager.GetWorkingBeatmap(referenceBeatmapInfo);

                    return createCopy
                        ? beatmapManager.CopyExistingDifficulty(targetBeatmapSet, referenceWorkingBeatmap)
                        : beatmapManager.CreateNewDifficulty(targetBeatmapSet, referenceWorkingBeatmap, rulesetInfo);
                }
                catch (Exception ex)
                {
                    // if the beatmap creation fails (e.g. due to duplicated difficulty names),
                    // bring the user back to the previous beatmap as a best-effort.
                    Logger.Error(ex, ex.Message);
                    return Beatmap.Value;
                }
            }, editorState);

        public void ScheduleSwitchToExistingDifficulty(BeatmapInfo beatmapInfo, EditorState editorState)
            // from the database: the set the difficulty was picked from is the last editor's copy, which still has the changes discarded there.
            => scheduleDifficultySwitch(() => beatmapManager.GetWorkingBeatmap(beatmapInfo, true), editorState);

        private void scheduleDifficultySwitch(Func<WorkingBeatmap> nextBeatmap, EditorState editorState)
        {
            scheduledDifficultySwitch?.Cancel();
            ValidForResume = true;

            this.MakeCurrent();

            scheduledDifficultySwitch = Schedule(() =>
            {
                var workingBeatmap = nextBeatmap.Invoke();

                Ruleset.Value = workingBeatmap.BeatmapInfo.Ruleset;
                Beatmap.Value = workingBeatmap;

                state = editorState;

                // This screen is a weird exception to the rule that nothing after song select changes the global beatmap.
                // Because of this, we need to update the background stack's beatmap to match.
                // If we don't do this, the editor will see a discrepancy and create a new background, along with an unnecessary transition.
                ApplyToBackground(b => b.Beatmap = Beatmap.Value);

                pushEditor();
            });
        }

        private void pushEditor()
        {
            var editor = CreateEditor();

            this.Push(editor);

            if (state != null)
                editor.RestoreState(state);

            ValidForResume = false;
        }

        public void CancelPendingDifficultySwitch()
        {
            scheduledDifficultySwitch?.Cancel();
            ValidForResume = false;

            // A switch that was meant to come back up placing review flags is not happening.
            ReviewSession?.CancelPendingPlace();
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);
            ReviewSession?.Dispose();
        }
    }
}

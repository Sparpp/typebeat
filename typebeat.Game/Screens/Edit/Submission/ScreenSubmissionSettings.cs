// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Net;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using osuTK;

namespace typebeat.Game.Screens.Edit.Submission
{
    [LocalisableDescription(typeof(BeatmapSubmissionStrings), nameof(BeatmapSubmissionStrings.SubmissionSettings))]
    public partial class ScreenSubmissionSettings : WizardScreen
    {
        private readonly BindableBool loadInBrowserAfterSubmission = new BindableBool();

        public override LocalisableString? NextStepText => BeatmapSubmissionStrings.ConfirmSubmission;

        /// <summary>
        /// How long the mapper waits for the offered songs at most, in milliseconds.
        /// </summary>
        public double SongOfferTimeout { get; init; } = 10000;

        /// <summary>
        /// Whether the set's online state is known, or could not be had. Not to be confirmed before: with the defaults the set would move to WIP and lose its explicit flag.
        /// </summary>
        private readonly BindableBool prefillFinished = new BindableBool();

        /// <summary>How long to wait before each further lookup of the set's online state, in milliseconds.</summary>
        private static readonly double[] lookup_retry_delays = { 500, 1000, 2000 };

        private int lookupRetries;

        [Resolved]
        private BeatmapSubmissionSettings settings { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        private readonly IBindable<SongOfferState> songOffer = new Bindable<SongOfferState>();
        private readonly IBindable<APISong?> song = new Bindable<APISong?>();

        public ScreenSubmissionSettings()
        {
            HoldsNextStep.Value = true;
        }

        private Drawable[] ownersControls = null!;

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager configManager)
        {
            configManager.BindWith(OsuSetting.EditorSubmissionLoadInBrowserAfterSubmission, loadInBrowserAfterSubmission);

            ownersControls = new Drawable[]
            {
                new FormEnumDropdown<BeatmapSubmissionTarget>
                {
                    RelativeSizeAxes = Axes.X,
                    Caption = BeatmapSubmissionStrings.BeatmapSubmissionTargetCaption,
                    Current = settings.Target,
                },
                new FormCheckBox
                {
                    Caption = BeatmapSubmissionStrings.ExplicitContent,
                    Current = settings.ExplicitContent,
                },
            };

            // Unlike lazer there is no legacy-export disclaimer here: submission exports through
            // the native format encoder, so nothing is lost.
            Content.Add(new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Spacing = new Vector2(5),
                Children =
                [
                    new SongDropdown
                    {
                        OfferTimeout = SongOfferTimeout,
                    },
                    .. ownersControls,
                    new FormCheckBox
                    {
                        Caption = BeatmapSubmissionStrings.LoadInBrowserAfterSubmission,
                        Current = loadInBrowserAfterSubmission,
                    },
                ]
            });

            hideOwnersControls();

            if (settings.LatestOnlineStateRequest is GetBeatmapSetRequest request)
            {
                // both controls are prefilled from the set's online state, so they stay locked
                // until it arrives rather than letting a late response overwrite a user's choice.
                setPrefilledControlsDisabled(true);
                awaitOnlineState(request);
            }
            else
                prefillFinished.Value = true;
        }

        private void awaitOnlineState(GetBeatmapSetRequest request)
        {
            switch (request.CompletionState)
            {
                case APIRequestCompletionState.Completed:
                    applyOnlineState(request);
                    break;

                case APIRequestCompletionState.Failed:
                    onlineStateFailed(request, request.FailureException);
                    break;

                case APIRequestCompletionState.Waiting:
                    request.Success += _ => applyOnlineState(request);
                    request.Failure += e => onlineStateFailed(request, e);
                    break;
            }
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            songOffer.BindTo(settings.SongOffer);
            songOffer.BindValueChanged(_ => updateHold());

            song.BindTo(settings.Song);
            song.BindValueChanged(_ => updateHold());

            prefillFinished.BindValueChanged(_ => updateHold(), true);
        }

        private void updateHold() => HoldsNextStep.Value = !prefillFinished.Value || (songOffer.Value != SongOfferState.None && song.Value == null);

        private void onlineStateFailed(GetBeatmapSetRequest request, Exception? exception)
        {
            bool notFound = exception is APIException { StatusCode: HttpStatusCode.NotFound } or WebException { Message: nameof(HttpStatusCode.NotFound) };

            if (notFound || lookupRetries == lookup_retry_delays.Length)
            {
                // a failed lookup must not leave the controls locked for good.
                setPrefilledControlsDisabled(false);
                prefillFinished.Value = true;
                return;
            }

            Scheduler.AddDelayed(() =>
            {
                var retry = new GetBeatmapSetRequest(request.ID);
                settings.LatestOnlineStateRequest = retry;
                awaitOnlineState(retry);
                api.Queue(retry);
            }, lookup_retry_delays[lookupRetries++]);
        }

        private void hideOwnersControls()
        {
            if (!settings.IsOfAnother(api.LocalUser.Value.OnlineID))
                return;

            foreach (var control in ownersControls)
                control.Hide();

            settings.WithdrawSongOffer();
        }

        private void setPrefilledControlsDisabled(bool disabled)
        {
            settings.Target.Disabled = disabled;
            settings.ExplicitContent.Disabled = disabled;
        }

        private void applyOnlineState(GetBeatmapSetRequest request)
        {
            setPrefilledControlsDisabled(false);
            hideOwnersControls();

            settings.Target.Value = request.Response?.Status switch
            {
                // Preserve the creator's "not for ranking" choice across re-submissions.
                BeatmapOnlineStatus.Unranked => BeatmapSubmissionTarget.Unranked,
                >= BeatmapOnlineStatus.Pending => BeatmapSubmissionTarget.Pending,
                _ => BeatmapSubmissionTarget.WIP,
            };

            // Carry the existing explicit flag over a re-submission. Servers that do not report the
            // flag on a beatmapset simply leave this false, i.e. unchecked, as for a brand new set.
            settings.ExplicitContent.Value = request.Response?.HasExplicitContent == true;
            prefillFinished.Value = true;
        }
    }
}

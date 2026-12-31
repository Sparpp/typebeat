// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.FirstRunSetup;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Menu;

namespace typebeat.Game.Overlays
{
    [Cached]
    public partial class FirstRunSetupOverlay : WizardOverlay
    {
        [Resolved]
        private IPerformFromScreenRunner performer { get; set; } = null!;

        [Resolved]
        private INotificationOverlay notificationOverlay { get; set; } = null!;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        private readonly Bindable<bool> showFirstRunSetup = new Bindable<bool>();

        private GetRecommendedBeatmapSetsRequest? recommendedRequest;

        /// <summary>
        /// The community recommended sets <see cref="ScreenRecommendedMaps"/> offers: null while the server's list is
        /// on its way (the step is then shown loading), and empty for the rest of the run when the list cannot be
        /// loaded or comes back empty. An empty list takes the step out of the wizard (a player on it moves on by
        /// itself), with no error about it.
        /// </summary>
        public IBindable<IReadOnlyList<APIBeatmapSet>?> RecommendedBeatmapSets => recommendedBeatmapSets;

        private readonly Bindable<IReadOnlyList<APIBeatmapSet>?> recommendedBeatmapSets = new Bindable<IReadOnlyList<APIBeatmapSet>?>();

        public FirstRunSetupOverlay()
            : base(OverlayColourScheme.Purple)
        {
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            AddStep<ScreenWelcome>();
            AddStep<ScreenUIScale>();
            AddStep<ScreenGameplayPreset>();
            AddStep<ScreenRecommendedMaps>(() => recommendedBeatmapSets.Value?.Count != 0);
            AddStep<ScreenLocalAligner>(() => !RuntimeInfo.IsMobile);
            AddStep<ScreenTutorial>();

            Header.Title = FirstRunSetupOverlayStrings.FirstRunSetupTitle;
            Header.Description = FirstRunSetupOverlayStrings.FirstRunSetupDescription;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            config.BindWith(OsuSetting.ShowFirstRunSetup, showFirstRunSetup);

            if (showFirstRunSetup.Value) Show();
        }

        public override void Show()
        {
            // if we are valid for display, only do so after reaching the main menu.
            performer.PerformFromScreen(screen =>
            {
                // Hides the toolbar for us.
                if (screen is MainMenu menu)
                    menu.ReturnToOsuLogo();

                base.Show();
            }, new[] { typeof(MainMenu) });
        }

        protected override void PopIn()
        {
            // A fresh run asks for the list again; a resumed one keeps what it had.
            if (CurrentStepIndex == null)
                fetchRecommendedBeatmapSets();

            base.PopIn();
        }

        private void fetchRecommendedBeatmapSets()
        {
            cancelRecommendedRequest();
            recommendedBeatmapSets.Value = null;

            var request = recommendedRequest = new GetRecommendedBeatmapSetsRequest();

            request.Success += response => answer(request, response.BeatmapSets?.Where(s => s != null).ToArray());

            // A list that cannot be loaded is an empty one: the step is skipped, with no error about it.
            request.Failure += _ => answer(request, null);

            api.Queue(request);
        }

        private void answer(GetRecommendedBeatmapSetsRequest request, IReadOnlyList<APIBeatmapSet>? sets)
        {
            if (request != recommendedRequest)
                return;

            recommendedBeatmapSets.Value = sets ?? Array.Empty<APIBeatmapSet>();
            InvalidateSteps();
        }

        /// <summary>
        /// Cancels the request in flight after letting go of it, so its failure (a cancellation is one) is not taken
        /// for the answer.
        /// </summary>
        private void cancelRecommendedRequest()
        {
            var request = recommendedRequest;
            recommendedRequest = null;
            request?.Cancel();
        }

        protected override void PopOut()
        {
            base.PopOut();

            if (CurrentStepIndex != null)
            {
                notificationOverlay.Post(new SimpleNotification
                {
                    Text = FirstRunSetupOverlayStrings.ClickToResumeFirstRunSetupAtAnyPoint,
                    Icon = FontAwesome.Solid.Redo,
                    Activated = () =>
                    {
                        Show();
                        return true;
                    },
                });
            }
        }

        protected override void ShowNextStep()
        {
            base.ShowNextStep();

            if (CurrentStepIndex == null)
                showFirstRunSetup.Value = false;
        }

        /// <summary>
        /// Finishes the setup, whose last step this is for, and opens the tutorial.
        /// </summary>
        public void PlayTutorial()
        {
            ShowNextStep();

            performer.PerformFromScreen(screen =>
            {
                if (screen is MainMenu menu)
                    menu.OpenTutorial();
            }, new[] { typeof(MainMenu) });
        }

        protected override void Dispose(bool isDisposing)
        {
            cancelRecommendedRequest();
            base.Dispose(isDisposing);
        }
    }
}

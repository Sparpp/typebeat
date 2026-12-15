// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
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
        /// The community recommended sets <see cref="ScreenRecommendedMaps"/> offers. Empty until the server's list
        /// arrives, and for the whole run when it cannot be loaded or comes back empty, which keeps that step out of
        /// the wizard: the player never sees it, or any error about it.
        /// </summary>
        public IReadOnlyList<APIBeatmapSet> RecommendedBeatmapSets { get; private set; } = Array.Empty<APIBeatmapSet>();

        public FirstRunSetupOverlay()
            : base(OverlayColourScheme.Purple)
        {
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            AddStep<ScreenWelcome>();
            AddStep<ScreenUIScale>();
            AddStep<ScreenRecommendedMaps>(() => RecommendedBeatmapSets.Count > 0);
            AddStep<ScreenLocalAligner>();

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
            recommendedRequest?.Cancel();
            RecommendedBeatmapSets = Array.Empty<APIBeatmapSet>();

            var request = recommendedRequest = new GetRecommendedBeatmapSetsRequest();

            // No failure handler on purpose: a list that cannot be loaded stays empty, so the step is skipped.
            request.Success += response =>
            {
                if (request != recommendedRequest)
                    return;

                RecommendedBeatmapSets = response.BeatmapSets?.Where(s => s != null).ToArray() ?? Array.Empty<APIBeatmapSet>();
                InvalidateSteps();
            };

            api.Queue(request);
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

        protected override void Dispose(bool isDisposing)
        {
            recommendedRequest?.Cancel();
            base.Dispose(isDisposing);
        }
    }
}

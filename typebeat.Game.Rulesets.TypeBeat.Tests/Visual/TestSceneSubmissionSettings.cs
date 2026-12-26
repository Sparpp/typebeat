// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Linq;
using System.Net;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Edit.Submission;
using typebeat.Game.Screens.Footer;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Covers the submission wizard's settings step, specifically the explicit content choice: it sits
    /// with the other mapset-level choices, drives the shared <see cref="BeatmapSubmissionSettings"/>
    /// that the submission request is built from, and is prefilled from the set's online state when
    /// re-submitting instead of silently dropping back to unflagged.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSubmissionSettings : OsuTestScene
    {
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Aquamarine);

        [Cached]
        private readonly BeatmapSubmissionSettings settings = new BeatmapSubmissionSettings();

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("reset settings", () =>
            {
                settings.LatestOnlineStateRequest = null;
                settings.Target.Disabled = false;
                settings.ExplicitContent.Disabled = false;
                settings.Target.Value = BeatmapSubmissionTarget.WIP;
                settings.ExplicitContent.Value = false;
                Clear();
            });
        }

        [Test]
        public void TestExplicitToggleSitsWithTheOtherChoicesAndDrivesTheRequest()
        {
            loadSettingsScreen();

            AddAssert("explicit choice is first of the checkboxes", () => checkBoxCaptions().First(),
                () => Is.EqualTo(BeatmapSubmissionStrings.ExplicitContent.ToString()));

            AddAssert("checkbox starts unchecked", () => explicitCheckBox().Current.Value, () => Is.False);

            AddStep("check explicit", () => explicitCheckBox().Current.Value = true);
            AddAssert("settings flagged", () => settings.ExplicitContent.Value, () => Is.True);
            AddAssert("request flagged", () => PutBeatmapSetRequest.CreateNew(1, settings).ExplicitContent, () => Is.True);

            AddStep("uncheck explicit", () => explicitCheckBox().Current.Value = false);
            AddAssert("settings unflagged", () => settings.ExplicitContent.Value, () => Is.False);
            AddAssert("request unflagged", () => PutBeatmapSetRequest.CreateNew(1, settings).ExplicitContent, () => Is.False);
        }

        [Test]
        public void TestPrefilledFromOnlineState([Values(false, true)] bool onlineFlagSet)
        {
            AddStep("provide completed online state", () =>
            {
                var request = new GetBeatmapSetRequest(1234);
                request.AttachAPI(API);
                request.TriggerSuccess(new APIBeatmapSet { OnlineID = 1234, HasExplicitContent = onlineFlagSet });
                settings.LatestOnlineStateRequest = request;
            });

            loadSettingsScreen();

            AddAssert("checkbox matches online state", () => explicitCheckBox().Current.Value, () => Is.EqualTo(onlineFlagSet));
            AddAssert("checkbox is editable", () => explicitCheckBox().Current.Disabled, () => Is.False);
        }

        [Test]
        public void TestLockedWhileOnlineStateIsPending()
        {
            GetBeatmapSetRequest request = null!;

            AddStep("provide pending online state", () =>
            {
                request = new GetBeatmapSetRequest(1234);
                request.AttachAPI(API);
                settings.LatestOnlineStateRequest = request;
            });

            loadSettingsScreen();

            AddAssert("checkbox locked", () => explicitCheckBox().Current.Disabled, () => Is.True);

            AddStep("online state arrives", () => request.TriggerSuccess(new APIBeatmapSet { OnlineID = 1234, HasExplicitContent = true }));

            AddUntilStep("checkbox unlocked and flagged",
                () => !explicitCheckBox().Current.Disabled && explicitCheckBox().Current.Value);
        }

        [Test]
        public void TestUnlockedIfOnlineStateLookupFails()
        {
            GetBeatmapSetRequest request = null!;

            AddStep("provide pending online state", () =>
            {
                request = new GetBeatmapSetRequest(1234);
                request.AttachAPI(API);
                settings.LatestOnlineStateRequest = request;
            });

            loadSettingsScreen();

            AddAssert("checkbox locked", () => explicitCheckBox().Current.Disabled, () => Is.True);

            AddStep("lookup fails", () => request.Fail(new InvalidOperationException("no such set")));

            // a failed lookup must not leave the creator unable to make a choice at all.
            AddUntilStep("checkbox unlocked", () => !explicitCheckBox().Current.Disabled);
            AddAssert("checkbox unflagged", () => explicitCheckBox().Current.Value, () => Is.False);
        }

        /// <summary>A set the server does not know is not looked up again. With an error text in its answer the failure is an <see cref="APIException"/>.</summary>
        [Test]
        public void TestUnlockedAtOnceIfTheSetIsNotOnline([Values] bool withErrorText)
        {
            int lookups = 0;

            AddStep("count further lookups", () => ((DummyAPIAccess)API).HandleRequest = r =>
            {
                if (r is GetBeatmapSetRequest { ID: 1234 })
                    lookups++;
                return false;
            });

            AddStep("provide failed online state", () =>
            {
                var request = new GetBeatmapSetRequest(1234);
                request.AttachAPI(API);
                var failure = new WebException(nameof(HttpStatusCode.NotFound));
                request.Fail(withErrorText ? new APIException("not found", failure, HttpStatusCode.NotFound) : failure);
                settings.LatestOnlineStateRequest = request;
            });

            loadSettingsScreen();

            AddUntilStep("checkbox unlocked", () => !explicitCheckBox().Current.Disabled);
            AddAssert("without a further lookup", () => lookups, () => Is.Zero);
            AddStep("stop counting", () => ((DummyAPIAccess)API).HandleRequest = null);
        }

        /// <summary>One failed lookup must not send the set back to WIP and take its explicit flag.</summary>
        [Test]
        public void TestPrefilledIfALaterLookupSucceeds()
        {
            GetBeatmapSetRequest request = null!;
            int lookups = 0;

            AddStep("answer from the second further lookup on", () => ((DummyAPIAccess)API).HandleRequest = r =>
            {
                if (r is not GetBeatmapSetRequest { ID: 1234 } lookup || ++lookups < 2)
                    return false;

                lookup.TriggerSuccess(new APIBeatmapSet { OnlineID = 1234, Status = BeatmapOnlineStatus.Pending, HasExplicitContent = true });
                return true;
            });

            AddStep("provide failed online state", () =>
            {
                request = new GetBeatmapSetRequest(1234);
                request.AttachAPI(API);
                request.Fail(new InvalidOperationException("timed out"));
                settings.LatestOnlineStateRequest = request;
            });

            loadSettingsScreen();

            AddAssert("checkbox locked", () => explicitCheckBox().Current.Disabled, () => Is.True);
            AddUntilStep("checkbox unlocked and flagged", () => !explicitCheckBox().Current.Disabled && explicitCheckBox().Current.Value);
            AddAssert("target is the set's", () => settings.Target.Value, () => Is.EqualTo(BeatmapSubmissionTarget.Pending));
            AddStep("stop answering", () => ((DummyAPIAccess)API).HandleRequest = null);
        }

        /// <summary>Confirming with the defaults would move the set to WIP and take its explicit flag.</summary>
        [Test]
        public void TestCannotBeConfirmedBeforeTheOnlineStateArrives()
        {
            GetBeatmapSetRequest request = null!;
            ConfirmScene scene = null!;

            AddStep("show the wizard for a set online", () =>
            {
                request = new GetBeatmapSetRequest(1234);
                request.AttachAPI(API);
                settings.LatestOnlineStateRequest = request;

                Beatmap.Value = CreateWorkingBeatmap(new TypeBeatRuleset().RulesetInfo);
                Beatmap.Value.BeatmapSetInfo.OnlineID = 1234;

                Child = scene = new ConfirmScene();
            });
            AddUntilStep("settings shown", () => scene.Overlay.CurrentScreen is ScreenSubmissionSettings { IsLoaded: true } && scene.Overlay.DisplayedFooterContent?.IsLoaded == true);

            AddStep("confirm", () => scene.Overlay.NextButton!.TriggerClick());
            AddAssert("not confirmed", () => !scene.Overlay.Completed && scene.Overlay.State.Value == Visibility.Visible);

            AddStep("online state arrives", () => request.TriggerSuccess(new APIBeatmapSet { OnlineID = 1234, Status = BeatmapOnlineStatus.Pending, HasExplicitContent = true }));
            AddUntilStep("can be confirmed", () => scene.Overlay.NextButton!.Enabled.Value);
            AddStep("confirm", () => scene.Overlay.NextButton!.TriggerClick());
            AddAssert("confirmed", () => scene.Overlay.Completed);
            AddAssert("with the set's own settings", () => (settings.Target.Value, settings.ExplicitContent.Value), () => Is.EqualTo((BeatmapSubmissionTarget.Pending, true)));
        }

        private partial class ConfirmScene : Container
        {
            public readonly BeatmapSubmissionOverlay Overlay = new BeatmapSubmissionOverlay();

            [Cached]
            [Cached(typeof(IScreenFooter))]
            private readonly ScreenFooter footer = new ScreenFooter();

            public ConfirmScene()
            {
                RelativeSizeAxes = Axes.Both;
                Children = new Drawable[] { Overlay, footer };
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();
                Overlay.Show();
            }
        }

        private void loadSettingsScreen()
        {
            ScreenStack stack = null!;

            AddStep("load settings screen", () =>
            {
                Child = stack = new ScreenStack { RelativeSizeAxes = Axes.Both };
                stack.Push(new ScreenSubmissionSettings());
            });

            AddUntilStep("screen loaded", () => stack.CurrentScreen is ScreenSubmissionSettings screen && screen.IsLoaded);
        }

        private FormCheckBox explicitCheckBox()
            => this.ChildrenOfType<FormCheckBox>().Single(c => c.Caption.ToString() == BeatmapSubmissionStrings.ExplicitContent.ToString());

        private string[] checkBoxCaptions()
            => this.ChildrenOfType<FormCheckBox>().Select(c => c.Caption.ToString()).ToArray();
    }
}

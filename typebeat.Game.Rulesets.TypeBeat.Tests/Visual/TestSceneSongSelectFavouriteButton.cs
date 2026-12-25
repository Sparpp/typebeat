// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using Classic = typebeat.Game.Screens.Select.Legacy;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The heart in song select, pressed just before another map is selected: the first map is favourited all the same, and the heart is that
    /// of the second.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectFavouriteButton : OsuTestScene
    {
        /// <summary>
        /// Whether it is the heart of the classic song select.
        /// </summary>
        protected virtual bool InClassic => false;

        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Aquamarine);

        [Cached(typeof(INotificationOverlay))]
        private readonly RecordingNotifications notifications = new RecordingNotifications();

        private readonly List<PostBeatmapFavouriteRequest> requests = new List<PostBeatmapFavouriteRequest>();

        private OsuClickableContainer button = null!;
        private APIBeatmapSet first = null!;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("show the heart of an online map", () =>
            {
                requests.Clear();
                notifications.Posted.Clear();
                ((DummyAPIAccess)API).LocalUserState.FavouriteChanges.Clear();

                ((DummyAPIAccess)API).HandleRequest = request =>
                {
                    if (request is not PostBeatmapFavouriteRequest favourite)
                        return false;

                    requests.Add(favourite);
                    return true;
                };

                Child = button = InClassic ? new Classic.BeatmapTitleWedge.FavouriteButton() : new BeatmapTitleWedge.FavouriteButton();
                select(first = new APIBeatmapSet { OnlineID = 1, FavouriteCount = 5 });
            });
            AddAssert("its count is shown", text, () => Is.EqualTo("5"));
            AddStep("press it", () => button.TriggerClick());
            AddUntilStep("the request is out", () => requests.Count, () => Is.EqualTo(1));
        }

        [TearDownSteps]
        public void TearDownSteps() => AddStep("nothing to answer", () => ((DummyAPIAccess)API).HandleRequest = null);

        [Test]
        public void TestAnAnswerIsShown()
        {
            AddStep("the server answers", () => requests.Single().TriggerSuccess());
            AddUntilStep("one more", text, () => Is.EqualTo("6"));
            AddAssert("it can be pressed again", () => button.Enabled.Value);
        }

        [Test]
        public void TestAFailureIsShown()
        {
            AddStep("the server fails", () => requests.Single().Fail(new InvalidOperationException("no")));
            AddUntilStep("the count is back", () => button.Enabled.Value && text() == "5");
            AddAssert("with a notification", () => notifications.Posted.Count, () => Is.EqualTo(1));
        }

        [Test]
        public void TestAnotherMapIsSelectedBeforeTheAnswer()
        {
            // As song select does for a map that is not online.
            AddStep("select a local map", () => select(null));
            AddWaitStep("wait", 5);
            AddAssert("no count, nothing to press", () => text() == "-" && !button.Enabled.Value);
            AddAssert("no notification", () => notifications.Posted, () => Is.Empty);

            AddStep("the server answers", () => requests.Single().TriggerSuccess());
            AddUntilStep("the first map is favourited", () => ((DummyAPIAccess)API).LocalUserState.FavouriteChanges.GetValueOrDefault(first.OnlineID));
            AddWaitStep("wait", 5);
            AddAssert("still no count, nothing to press", () => text() == "-" && !button.Enabled.Value);
            AddStep("select the first map", () => select(first));
            AddAssert("one more", text, () => Is.EqualTo("6"));
        }

        [Test]
        public void TestTheMapIsSelectedAgainBeforeTheAnswer()
        {
            AddStep("select it again", () => select(first));
            AddAssert("its count is shown", text, () => Is.EqualTo("5"));
            AddStep("the server answers", () => requests.Single().TriggerSuccess());
            AddUntilStep("one more", text, () => Is.EqualTo("6"));
            AddAssert("no notification", () => notifications.Posted, () => Is.Empty);
        }

        private void select(APIBeatmapSet? set)
        {
            if (button is Classic.BeatmapTitleWedge.FavouriteButton classicButton)
                classicButton.SetBeatmapSet(set);
            else
                ((BeatmapTitleWedge.FavouriteButton)button).SetBeatmapSet(set);
        }

        private string text() => (button is Classic.BeatmapTitleWedge.FavouriteButton classicButton ? classicButton.Text : ((BeatmapTitleWedge.FavouriteButton)button).Text).ToString();

        private class RecordingNotifications : INotificationOverlay
        {
            public readonly List<Notification> Posted = new List<Notification>();

            public void Post(Notification notification) => Posted.Add(notification);

            public void Hide()
            {
            }

            public IBindable<int> UnreadCount { get; } = new Bindable<int>();

            public IEnumerable<Notification> AllNotifications => Posted;
        }
    }
}

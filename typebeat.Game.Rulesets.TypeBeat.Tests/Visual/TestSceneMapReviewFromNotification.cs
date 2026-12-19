// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.Linq;
using NUnit.Framework;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Review;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// What clicking the notification of a new review does, through the whole game (<see cref="OsuGame.PresentMapReview"/>): the
    /// mapper lands in the editor, on the difficulty that was flagged, with that review's flags showing. Clicked while that map is
    /// already being edited, the review shows in the editor that is open.
    /// </summary>
    public partial class TestSceneMapReviewFromNotification : OsuGameTestScene
    {
        private const int set_id = 7301;
        private const int flagged_id = 7312;
        private const double flag_time = 600;

        private APIMapReviewList list = null!;

        private Editor? editor => Game.ScreenStack.CurrentScreen as Editor;

        private EditorReviewSession session => ((EditorLoader)editor!.GetParentScreen()).ReviewSession;

        [Test]
        public void TestTheEditorOpensOnTheReview()
        {
            AddStep("a map of two difficulties, with a review flagging the second", () =>
            {
                addMap();
                list = ReviewTestSetup.OwnerList();
                list.SetId = set_id;
                list.Reviews = [review(801, flagged_id)];

                ((DummyAPIAccess)API).HandleRequest = request =>
                {
                    if (request is not GetMapReviewsRequest reviews)
                        return false;

                    reviews.TriggerSuccess(list);
                    return true;
                };
            });

            AddStep("a set that is not here", () => Game.PresentMapReview(set_id + 1, 801));
            AddAssert("nothing happens", () => editor, () => Is.Null);

            AddStep("click the notification", () => Game.PresentMapReview(set_id, 801));
            AddUntilStep("the editor is open", () => editor?.ReadyForUse == true);
            AddAssert("on the flagged difficulty", () => Game.Beatmap.Value.BeatmapInfo.OnlineID, () => Is.EqualTo(flagged_id));
            AddUntilStep("showing the review", () => session.Mode.Value == ReviewSessionMode.Viewing && session.Selected?.Id == 801);
            AddAssert("its flag is on show", () => session.VisibleFlags.Single().AnchorMs, () => Is.EqualTo(flag_time));
            AddUntilStep("the playhead is at it", () => clockTime(), () => Is.EqualTo(flag_time).Within(1));

            Editor opened = null!;

            AddStep("click one about a second review", () =>
            {
                opened = editor!;
                list.Reviews.Add(review(802, flagged_id));
                Game.PresentMapReview(set_id, 802);
            });
            AddUntilStep("it shows", () => session.Selected?.Id, () => Is.EqualTo(802));
            AddAssert("in the same editor", () => editor, () => Is.SameAs(opened));
        }

        private double clockTime() => editor!.ChildrenOfType<EditorClock>().Single().CurrentTime;

        private static APIMapReview review(long id, long beatmapId)
        {
            var flag = ReviewTestSetup.CreateFlag(id * 10, beatmapId);
            flag.AnchorMs = flag_time;
            return ReviewTestSetup.CreateReview(id, ReviewTestSetup.OTHER_REVIEWER_ID, flag);
        }

        private void addMap()
        {
            var ruleset = Game.Realm.Run(r => r.Find<RulesetInfo>(new TypeBeatRuleset().RulesetInfo.ShortName)!.Detach());
            var first = Game.BeatmapManager.CreateNew(ruleset, API.LocalUser.Value);
            Game.BeatmapManager.CreateNewDifficulty(first.BeatmapSetInfo, first, ruleset);

            Game.Realm.Write(r =>
            {
                var set = r.Find<BeatmapSetInfo>(first.BeatmapSetInfo.ID)!;
                set.OnlineID = set_id;

                for (int i = 0; i < set.Beatmaps.Count; i++)
                    set.Beatmaps[i].OnlineID = flagged_id - 1 + i;
            });
        }
    }
}

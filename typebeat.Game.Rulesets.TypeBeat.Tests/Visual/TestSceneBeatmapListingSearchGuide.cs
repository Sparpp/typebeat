// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.BeatmapListing;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The listing's search filter guide starts collapsed, as on the website, and its heading opens and closes it.
    /// </summary>
    [TestFixture]
    public partial class TestSceneBeatmapListingSearchGuide : OsuManualInputManagerTestScene
    {
        [Test]
        public void TestHeadingTogglesTheGuide()
        {
            AddStep("show the listing", () =>
            {
                var dummyApi = (DummyAPIAccess)API;
                dummyApi.SetState(APIState.Online);
                dummyApi.HandleRequest = request =>
                {
                    if (request is not SearchBeatmapSetsRequest search)
                        return false;

                    search.TriggerSuccess(new SearchBeatmapSetsResponse { BeatmapSets = Enumerable.Empty<APIBeatmapSet>(), Total = 0 });
                    return true;
                };

                Child = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = new BeatmapListingOverlay { State = { Value = Visibility.Visible } },
                };
            });

            AddUntilStep("collapsed at first", () => this.ChildrenOfType<BeatmapListingSearchGuide>().Any() && !rowsShown());

            click();
            AddUntilStep("rows shown", rowsShown);

            click();
            AddUntilStep("rows hidden", () => !rowsShown());
        }

        private void click() => AddStep("click the heading", () =>
        {
            InputManager.MoveMouseTo(guide.ChildrenOfType<OsuHoverContainer>().Single());
            InputManager.Click(osuTK.Input.MouseButton.Left);
        });

        private BeatmapListingSearchGuide guide => this.ChildrenOfType<BeatmapListingSearchGuide>().Single();

        private bool rowsShown()
        {
            for (Drawable? d = guide.ChildrenOfType<GridContainer>().Single(); d != null && d != guide; d = d.Parent)
            {
                if (!d.IsPresent)
                    return false;
            }

            return true;
        }
    }
}

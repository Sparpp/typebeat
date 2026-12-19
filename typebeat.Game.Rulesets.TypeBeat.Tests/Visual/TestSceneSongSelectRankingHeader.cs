// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online.Leaderboards;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Play.Leaderboards;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The top of song select's ranking panel, which runs up into the game's top bar: the heading sits on the bar
    /// and the leaderboard's controls start below it.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectRankingHeader : OsuTestScene
    {
        private const float bar_height = 42;

        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Aquamarine);

        [Cached]
        private readonly LeaderboardManager leaderboardManager = new LeaderboardManager();

        private BeatmapRankingArea area = null!;
        private Container host = null!;

        [BackgroundDependencyLoader]
        private void load()
        {
            Add(leaderboardManager);
            Add(host = new Container { RelativeSizeAxes = Axes.Both });
        }

        private float topOf(Drawable drawable) => area.ToLocalSpace(drawable.ScreenSpaceDrawQuad.TopLeft).Y;

        private void add(float barHeightAtStart)
        {
            // As in song select, where everything is drawn with straight edges.
            AddStep("add the panel", () => host.Child = new StraightEdgesContainer
            {
                Width = 426,
                Height = 400,
                Child = area = new BeatmapRankingArea
                {
                    RelativeSizeAxes = Axes.Both,
                    TopBarHeight = barHeightAtStart,
                    State = { Value = Visibility.Visible },
                },
            });
            AddUntilStep("loaded", () => area.IsLoaded && area.ChildrenOfType<ShearedDropdown<LeaderboardSortMode>>().Any());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestControlsStartBelowTheBar(bool barFromTheStart)
        {
            add(barFromTheStart ? bar_height : 0);

            if (!barFromTheStart)
                AddStep("the bar comes in", () => area.TopBarHeight = bar_height);

            AddWaitStep("a few frames", 3);
            AddAssert("every control starts below the bar", () => area.ChildrenOfType<ShearedDropdown<LeaderboardSortMode>>().Cast<Drawable>()
                                                                      .Concat(area.ChildrenOfType<ShearedDropdown<BeatmapLeaderboardScope>>())
                                                                      .Min(topOf), () => Is.GreaterThanOrEqualTo(bar_height));
            AddAssert("the scores start below the controls", () => topOf(area.ChildrenOfType<BeatmapLeaderboardWedge>().Single()),
                () => Is.GreaterThanOrEqualTo(area.ChildrenOfType<ShearedDropdown<LeaderboardSortMode>>().Max(d => area.ToLocalSpace(d.ScreenSpaceDrawQuad.BottomLeft).Y)));
        }

        [Test]
        public void TestWithoutABarTheControlsFollowTheHeading()
        {
            add(0);
            AddWaitStep("a few frames", 3);
            AddAssert("controls below the heading", () => topOf(area.ChildrenOfType<ShearedDropdown<LeaderboardSortMode>>().First()), () => Is.GreaterThan(0).And.LessThan(bar_height));
        }
    }
}

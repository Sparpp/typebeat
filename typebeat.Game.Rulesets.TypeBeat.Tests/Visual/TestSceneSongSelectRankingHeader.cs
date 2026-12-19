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
    /// The top of song select's ranking panel: the leaderboard's controls start under the heading, and move up when the heading
    /// is on the game's top bar instead.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectRankingHeader : OsuTestScene
    {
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

        private void add(bool headingShown)
        {
            // As in song select, where everything is drawn with straight edges.
            AddStep("add the panel", () => host.Child = new StraightEdgesContainer
            {
                Width = 426,
                Height = 400,
                Child = area = new BeatmapRankingArea
                {
                    RelativeSizeAxes = Axes.Both,
                    HeadingShown = headingShown,
                    State = { Value = Visibility.Visible },
                },
            });
            AddUntilStep("loaded", () => area.IsLoaded && area.ChildrenOfType<ShearedDropdown<LeaderboardSortMode>>().Any());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestControlsMakeRoomForTheHeading(bool shownFromTheStart)
        {
            add(shownFromTheStart);

            if (!shownFromTheStart)
            {
                AddWaitStep("a few frames", 3);
                AddAssert("no heading", () => heading.IsPresent, () => Is.False);
                AddAssert("controls at the top", () => controls().Min(topOf), () => Is.GreaterThanOrEqualTo(0).And.LessThan(10));
                AddStep("show the heading", () => area.HeadingShown = true);
            }

            AddWaitStep("a few frames", 3);
            AddAssert("heading shown", () => heading.IsPresent);
            AddAssert("every control starts below the heading", () => controls().Min(topOf), () => Is.GreaterThanOrEqualTo(bottomOf(heading)));
            AddAssert("the scores start below the controls", () => topOf(area.ChildrenOfType<BeatmapLeaderboardWedge>().Single()),
                () => Is.GreaterThanOrEqualTo(controls().Max(bottomOf)));
        }

        private Drawable heading => area.ChildrenOfType<SectionHeading>().Single().Parent!;

        private Drawable[] controls() => area.ChildrenOfType<ShearedDropdown<LeaderboardSortMode>>().Cast<Drawable>()
                                             .Concat(area.ChildrenOfType<ShearedDropdown<BeatmapLeaderboardScope>>()).ToArray();

        private float bottomOf(Drawable drawable) => area.ToLocalSpace(drawable.ScreenSpaceDrawQuad.BottomLeft).Y;
    }
}

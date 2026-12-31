// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Testing;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Online.Leaderboards;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Play.Leaderboards;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The top of song select's ranking panel: the heading with the line's controls beside it, and the scores, which move up when
    /// those are on the game's top bar instead.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectRankingHeader : OsuManualInputManagerTestScene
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
            AddUntilStep("loaded", () => area.IsLoaded && area.ChildrenOfType<BeatmapRankingArea.ScopeDropdown>().Any());
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestScoresMakeRoomForTheHeading(bool shownFromTheStart)
        {
            add(shownFromTheStart);

            if (!shownFromTheStart)
            {
                AddWaitStep("a few frames", 3);
                AddAssert("no heading", () => heading.IsPresent, () => Is.False);
                AddAssert("the scores start at the top", () => topOf(leaderboard), () => Is.EqualTo(0).Within(0.5f));
                AddStep("show the heading", () => area.HeadingShown = true);
            }

            AddWaitStep("a few frames", 3);
            AddAssert("heading shown", () => heading.IsPresent);
            AddAssert("every control is beside the heading", () => controls().All(c => topOf(c) < bottomOf(headingText) && bottomOf(c) > topOf(headingText)));
            AddAssert("the scores start below them", () => topOf(leaderboard), () => Is.GreaterThanOrEqualTo(controls().Append(headingText).Max(bottomOf)));
        }

        /// <summary>
        /// The panel is 426 wide at 16:9, 314 at 4:3 and on a phone, and narrower still with a large interface.
        /// </summary>
        [Test]
        public void TestTheHeadingIsNotDrawnOverTheScope([Values(426, 314, 258)] float width, [Values] BeatmapLeaderboardScope scope)
        {
            add(true);
            AddStep($"{width} wide", () => area.Parent!.Width = width);
            AddStep($"show {scope}", () => area.ChildrenOfType<BeatmapRankingArea.ScopeDropdown>().Single().Current.Value = scope);
            AddWaitStep("a few frames", 3);
            AddAssert("both can be read", () => !headingText.IsPresent || controls().Single().ScreenSpaceDrawQuad.TopRight.X <= headingText.ScreenSpaceDrawQuad.TopLeft.X);

            if (width == 426)
                AddAssert("the heading is there", () => headingText.IsPresent);
        }

        [Test]
        public void TestClickingTheScopeSwitchesIt()
        {
            BeatmapRankingArea.ScopeDropdown dropdown = null!;

            add(true);
            AddStep("get the dropdown", () => dropdown = area.ChildrenOfType<BeatmapRankingArea.ScopeDropdown>().Single());

            foreach (var scope in new[] { BeatmapLeaderboardScope.Friend, BeatmapLeaderboardScope.Global, BeatmapLeaderboardScope.Local })
            {
                AddStep("click the word", () =>
                {
                    InputManager.MoveMouseTo(header(dropdown));
                    InputManager.Click(MouseButton.Left);
                });
                AddUntilStep("every scope is listed", () => items(dropdown).Length, () => Is.EqualTo(Enum.GetValues<BeatmapLeaderboardScope>().Length));
                AddUntilStep("the list is open", () => items(dropdown).All(i => i.IsPresent && i.ScreenSpaceDrawQuad.Height > 1) && menuOf(dropdown).Alpha == 1 && menuOf(dropdown).LatestTransformEndTime <= menuOf(dropdown).Time.Current);
                AddStep($"click {scope}", () =>
                {
                    InputManager.MoveMouseTo(items(dropdown)[(int)scope]);
                    InputManager.Click(MouseButton.Left);
                });
                AddUntilStep($"the leaderboard shows {scope}", () => area.ChildrenOfType<BeatmapLeaderboardWedge>().Single().Scope.Value, () => Is.EqualTo(scope));
                AddAssert("the line says so", () => string.Join(' ', dropdown.Parent!.ChildrenOfType<OsuSpriteText>().Take(2).Select(t => t.Text.ToString())), () => Is.EqualTo($"Showing {scope.GetLocalisableDescription()}..."));
                AddUntilStep("the list is closed", () => menuOf(dropdown).State, () => Is.EqualTo(MenuState.Closed));
            }
        }

        [Test]
        public void TestClickingTheEyeHidesAndShowsTheLeaderboard()
        {
            add(true);
            AddUntilStep("leaderboard shown", () => leaderboard.IsPresent);
            AddAssert("open eye", () => eye.Icon.Equals(FontAwesome.Solid.Eye));

            AddStep("click the eye", clickEye);
            AddUntilStep("leaderboard hidden", () => leaderboard.IsPresent, () => Is.False);
            AddAssert("crossed out eye", () => eye.Icon.Equals(FontAwesome.Solid.EyeSlash));

            AddStep("select another map", () => Beatmap.Value = CreateWorkingBeatmap(new TypeBeatRuleset().RulesetInfo));
            AddWaitStep("a few frames", 5);
            AddAssert("still hidden", () => leaderboard.IsPresent, () => Is.False);

            AddStep("click the eye again", clickEye);
            AddUntilStep("leaderboard shown", () => leaderboard.IsPresent && leaderboard.Alpha == 1);
            AddAssert("open eye", () => eye.Icon.Equals(FontAwesome.Solid.Eye));
        }

        private BeatmapLeaderboardWedge leaderboard => area.ChildrenOfType<BeatmapLeaderboardWedge>().Single();

        private SpriteIcon eye => area.ChildrenOfType<BeatmapRankingArea.VisibilityButton>().Single().ChildrenOfType<SpriteIcon>().Single();

        private void clickEye()
        {
            InputManager.MoveMouseTo(eye);
            InputManager.Click(MouseButton.Left);
        }

        private static Menu menuOf(Drawable dropdown) => dropdown.ChildrenOfType<Menu>().First();

        private static Drawable[] items(Drawable dropdown) => dropdown.ChildrenOfType<Menu.DrawableMenuItem>().Cast<Drawable>().ToArray();

        private Drawable headingText => area.ChildrenOfType<SectionHeading>().Single();

        private Drawable heading => headingText.Parent!;

        private Drawable[] controls() => area.ChildrenOfType<BeatmapRankingArea.ScopeDropdown>().Select(d => (Drawable)header(d)).ToArray();

        private static BeatmapRankingArea.ScopeDropdown.TextHeader header(Drawable dropdown) => dropdown.ChildrenOfType<BeatmapRankingArea.ScopeDropdown.TextHeader>().Single();

        private float bottomOf(Drawable drawable) => area.ToLocalSpace(drawable.ScreenSpaceDrawQuad.BottomLeft).Y;
    }
}

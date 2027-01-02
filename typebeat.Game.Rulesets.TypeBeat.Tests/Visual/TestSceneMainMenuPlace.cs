// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Extensions.IEnumerableExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Input;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The logo and the lyrics of the main menu stay where they are as the toolbar and the buttons come and go.
    /// </summary>
    public partial class TestSceneMainMenuPlace : OsuGameTestScene
    {
        private ButtonSystem buttons => Game.ChildrenOfType<ButtonSystem>().Single();

        private readonly List<(RectangleF Logo, RectangleF Lyrics, RectangleF Sky)> places = new List<(RectangleF, RectangleF, RectangleF)>();

        private Drawable sky => Game.ChildrenOfType<MenuSky>().Single().ChildrenOfType<Sprite>().Single();

        private bool recording;

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            if (recording)
                places.Add((boundsOf(Game.ChildrenOfType<OsuLogo>().Single()), boundsOf(Game.ChildrenOfType<MenuLyrics>().Single()), boundsOf(sky)));
        }

        [TestCase(1, 1)]
        [TestCase(1.6f, 1)]
        [TestCase(0.8f, 1)]
        [TestCase(1, 0.5f)]
        public void TestStaysWhereItIs(float uiScale, float width)
        {
            AddStep("no idling", () => Game.ChildrenOfType<GameIdleTracker>().ToArray().ForEach(t => t.Expire()));
            AddStep("set the size", () =>
            {
                Game.LocalConfig.SetValue(OsuSetting.UIScale, uiScale);
                Game.LocalConfig.SetValue(OsuSetting.MenuParallaxScale, 0f);
                Game.Width = width;
            });

            AddStep("open the menu", () => buttons.State = ButtonSystemState.TopLevel);
            AddStep("show the toolbar", () => Game.Toolbar.Show());
            AddUntilStep("all there", () => Game.Toolbar.Y == 0 && buttons.ChildrenOfType<MainMenuTile>().Where(t => t.InRow).All(t => t.Y == 0 && t.Alpha == 1));
            AddWaitStep("settle", 20);
            AddAssert("logo clear of the toolbar", () => boundsOf(Game.ChildrenOfType<OsuLogo>().Single().ChildrenOfType<Sprite>().First(s => s.Width == 490)).Top - boundsOf(Game.Toolbar).Bottom,
                () => Is.GreaterThan(0));

            AddStep("put the buttons away", () =>
            {
                places.Clear();
                recording = true;
                buttons.State = ButtonSystemState.Initial;
            });
            AddUntilStep("toolbar away", () => Game.ScreenOffsetContainer.Padding.Top, () => Is.Zero);
            AddStep("bring them back", () => buttons.State = ButtonSystemState.TopLevel);
            AddUntilStep("toolbar there", () => Game.Toolbar.Y == 0);
            AddStep("stop", () => recording = false);

            AddAssert("nothing moved", () => places.Max(p => new[]
            {
                difference(p.Logo, places[0].Logo),
                difference(p.Lyrics, places[0].Lyrics),
                difference(p.Sky, places[0].Sky)
            }.Max()), () => Is.LessThan(0.1f));

            AddAssert("the sky is all over the screen", () => boundsOf(sky).Inflate(0.1f).Contains(Game.DrawRectangle));
        }

        [Test]
        public void TestTheSkyStaysBehindTheImporter()
        {
            var place = new RectangleF();

            AddStep("no idling", () => Game.ChildrenOfType<GameIdleTracker>().ToArray().ForEach(t => t.Expire()));
            AddStep("open the menu", () => buttons.State = ButtonSystemState.TopLevel);
            AddStep("away from the middle", () => InputManager.MoveMouseTo(Game.ScreenSpaceDrawQuad.TopLeft));
            AddWaitStep("settle", 20);

            AddStep("open the importer", () =>
            {
                place = boundsOf(sky);
                Game.ScreenStack.Push(new ImportLyricsScreen());
            });
            AddUntilStep("the menu is gone", () => Game.ScreenStack.CurrentScreen is ImportLyricsScreen { IsLoaded: true, Alpha: 1 } && !Game.ChildrenOfType<MainMenu>().Single().IsAlive);
            AddAssert("the sky is not", () => skyShown && difference(boundsOf(sky), place) < 0.1f);

            AddStep("back", () => Game.ScreenStack.Exit());
            AddUntilStep("in the menu", () => Game.ScreenStack.CurrentScreen is MainMenu);
            AddAssert("with its sky", () => skyShown);

            AddStep("open song select", () => Game.ScreenStack.Push(new SoloSongSelect()));
            AddUntilStep("the sky costs nothing behind a picture", () => !skyShown);
            AddStep("back", () => Game.ScreenStack.Exit());
            AddUntilStep("the sky is there again", () => Game.ScreenStack.CurrentScreen is MainMenu && skyShown && difference(boundsOf(sky), place) < 0.1f);
        }

        private bool skyShown => Game.ChildrenOfType<BackgroundScreenMenu>().Single() is { IsAlive: true, IsPresent: true, Alpha: 1 };

        private RectangleF boundsOf(Drawable drawable) => Game.ToLocalSpace(drawable.ScreenSpaceDrawQuad).AABBFloat;

        private static float difference(RectangleF a, RectangleF b) => Vector2.Distance(a.TopLeft, b.TopLeft) + Vector2.Distance(a.BottomRight, b.BottomRight);
    }
}

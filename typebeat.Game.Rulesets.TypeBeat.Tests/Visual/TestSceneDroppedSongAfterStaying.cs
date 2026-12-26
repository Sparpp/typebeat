// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Screens;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A song dropped on the game opens the import screen, which means leaving the current one first. Where the player is
    /// asked about that and stays, that drop is over, and the next one opens the import screen as if it were the first.
    /// </summary>
    public partial class TestSceneDroppedSongAfterStaying : OsuGameTestScene
    {
        private AskingScreen asking = null!;

        [Test]
        public void TheNextDropOpensTheImportScreen([Values] bool replacedByAnotherAction)
        {
            AddStep("push a screen that asks before it is left", () => Game.ScreenStack.Push(asking = new AskingScreen()));
            AddUntilStep("it is there", () => asking.IsCurrentScreen() && asking.IsLoaded);

            AddStep("drop a song", () => Game.Import("first.mp3"));
            AddUntilStep("the question is asked", () => asking.Dialogs.CurrentDialog != null);

            if (replacedByAnotherAction)
                AddStep("go somewhere else", () => Game.PerformFromScreen(_ => { }));

            AddStep("stay", () => asking.Dialogs.CurrentDialog!.PerformAction<PopupDialogCancelButton>());
            AddUntilStep("the way to the menu is given up", () => !Game.ChildrenOfType<PerformFromMenuRunner>().Any());
            AddAssert("still on the screen", () => asking.IsCurrentScreen());

            AddStep("leave the screen", () =>
            {
                asking.Asks = false;
                asking.Exit();
            });
            ConfirmAtMainMenu();

            AddStep("drop another song with its lyrics", () => Game.Import("second.mp3", "second.lrc"));
            AddUntilStep("the import screen opens with both", () => Game.ScreenStack.CurrentScreen is ImportLyricsScreen && shows("second.mp3") && shows("second.lrc"));
            AddAssert("only once", () => Game.ScreenStack.CurrentScreen.GetParentScreen() is not ImportLyricsScreen);
        }

        [Test]
        public void LyricsOfAnAbandonedDropDoNotComeBack()
        {
            AddStep("push a screen that asks before it is left", () => Game.ScreenStack.Push(asking = new AskingScreen()));
            AddUntilStep("it is there", () => asking.IsCurrentScreen() && asking.IsLoaded);

            AddStep("drop a song and its lyrics", () => Game.Import("first.mp3", "first.lrc"));
            AddUntilStep("the question is asked", () => asking.Dialogs.CurrentDialog != null);
            AddStep("stay", () => asking.Dialogs.CurrentDialog!.PerformAction<PopupDialogCancelButton>());
            AddUntilStep("the way to the menu is given up", () => !Game.ChildrenOfType<PerformFromMenuRunner>().Any());

            AddStep("ask no more", () => asking.Asks = false);
            AddStep("drop a song alone", () => Game.Import("second.mp3"));
            AddUntilStep("the import screen opens with it", () => Game.ScreenStack.CurrentScreen is ImportLyricsScreen && shows("second.mp3"));
            AddAssert("without the first one's lyrics", () => !shows("first.lrc"));
        }

        private bool shows(string text) => ((ImportLyricsScreen)Game.ScreenStack.CurrentScreen).ChildrenOfType<SpriteText>().Any(t => t.Text.ToString() == text);

        private partial class AskingScreen : OsuScreen
        {
            public bool Asks = true;

            [Resolved]
            public IDialogOverlay Dialogs { get; private set; } = null!;

            public override bool OnExiting(ScreenExitEvent e)
            {
                if (!Asks)
                    return base.OnExiting(e);

                Dialogs.Push(new ConfirmDialog("leave?", () => { }));
                return true;
            }
        }
    }
}

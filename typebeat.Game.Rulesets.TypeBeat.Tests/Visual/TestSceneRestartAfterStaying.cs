// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Screens;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A restart (for an update, a renderer, a tested beatdrop) goes through the screens like any exit. Where the player is asked and
    /// stays, the restart is off as well: the next exit, whenever it comes, only closes the game.
    /// </summary>
    public partial class TestSceneRestartAfterStaying : OsuGameTestScene
    {
        private static readonly PropertyInfo restart = typeof(OsuGameBase).GetProperty(nameof(OsuGameBase.RestartOnExitAction))!;

        private readonly Action first = () => { };
        private readonly Action second = () => { };

        private AskingScreen asking = null!;

        [Test]
        public void StayingCallsTheRestartOff()
        {
            askOnTheWayOut();

            AddStep("stay", () => asking.Dialogs.CurrentDialog!.PerformAction<PopupDialogCancelButton>());
            AddUntilStep("the way out is given up", () => !Game.ChildrenOfType<PerformFromMenuRunner>().Any());
            AddAssert("no restart is waiting", () => restart.GetValue(Game), () => Is.Null);
        }

        [Test]
        public void AnotherRestartKeepsItsOwn()
        {
            askOnTheWayOut();

            AddStep("restart for something else", () =>
            {
                Game.RestartOnExitAction = second;
                Game.AttemptExit();
            });
            AddUntilStep("only the new one is on its way", () => Game.ChildrenOfType<PerformFromMenuRunner>().Count(), () => Is.EqualTo(1));
            AddAssert("with its own restart", () => restart.GetValue(Game), () => Is.SameAs(second));

            AddStep("stay", () => asking.Dialogs.CurrentDialog!.PerformAction<PopupDialogCancelButton>());
            AddUntilStep("the way out is given up", () => !Game.ChildrenOfType<PerformFromMenuRunner>().Any());
            AddAssert("no restart is waiting", () => restart.GetValue(Game), () => Is.Null);
        }

        private void askOnTheWayOut()
        {
            AddStep("push a screen that asks before it is left", () => Game.ScreenStack.Push(asking = new AskingScreen()));
            AddUntilStep("it is there", () => asking.IsCurrentScreen() && asking.IsLoaded);

            AddStep("restart", () =>
            {
                Game.RestartOnExitAction = first;
                Game.AttemptExit();
            });
            AddUntilStep("the question is asked", () => asking.Dialogs.CurrentDialog != null);
            AddAssert("the restart is waiting", () => restart.GetValue(Game), () => Is.SameAs(first));
        }

        private partial class AskingScreen : OsuScreen
        {
            [Resolved]
            public IDialogOverlay Dialogs { get; private set; } = null!;

            public override bool OnExiting(ScreenExitEvent e)
            {
                Dialogs.Push(new ConfirmDialog("leave?", () => { }));
                return true;
            }
        }
    }
}

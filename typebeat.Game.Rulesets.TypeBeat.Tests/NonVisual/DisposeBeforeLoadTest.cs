using System;
using NUnit.Framework;
using osu.Framework.Graphics;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.OnlinePlay.Multiplayer.Match;
using typebeat.Game.Screens.Play;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// A screen that is left before it begins to load is disposed without anything injected into it. An error there also
    /// skips the rest of the clean-up of whatever holds it.
    /// </summary>
    public class DisposeBeforeLoadTest
    {
        private static readonly object[] drawables =
        {
            new TestCaseData((Func<Drawable>)(() => new Editor())).SetArgDisplayNames(nameof(Editor)),
            new TestCaseData((Func<Drawable>)(() => new LyricComposeScreen())).SetArgDisplayNames(nameof(LyricComposeScreen)),
            new TestCaseData((Func<Drawable>)(() => new LyricTimeline())).SetArgDisplayNames(nameof(LyricTimeline)),
            new TestCaseData((Func<Drawable>)(() => new ReplayFailIndicator(null!))).SetArgDisplayNames(nameof(ReplayFailIndicator)),
            new TestCaseData((Func<Drawable>)(() => new MultiplayerCountdownButton { Action = _ => { }, CancelAction = () => { } })).SetArgDisplayNames(nameof(MultiplayerCountdownButton)),
        };

        [TestCaseSource(nameof(drawables))]
        public void DisposesWithoutAnError(Func<Drawable> create)
        {
            var drawable = create();

            Assert.DoesNotThrow(() => drawable.Dispose());
        }
    }
}

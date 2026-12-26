// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Logging;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Online.API;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The notification of an error in a released build says that the error was reported only while errors are being sent.
    /// </summary>
    public partial class TestSceneErrorNotifications : OsuGameTestScene
    {
        [Test]
        public void TestNothingIsSaidToBeReported()
        {
            SimpleErrorNotification notification = null!;

            AddAssert("a released build", () => Game.IsDeployedBuild);
            AddStep("something fails", () => Logger.GetLogger(LoggingTarget.Runtime).Add("The import failed", LogLevel.Important, new InvalidOperationException("broken")));
            AddUntilStep("the player is told", () => (notification = Game.Notifications.ChildrenOfType<SimpleErrorNotification>().SingleOrDefault()!) != null);
            AddAssert("what failed and nothing else", () => notification.Text.ToString(), () => Is.EqualTo("The import failed"));
        }

        protected override TestOsuGame CreateTestGame() => new ReleasedGame(LocalStorage, API);

        private partial class ReleasedGame : TestOsuGame
        {
            public override Version AssemblyVersion => new Version(2026, 1);

            public ReleasedGame(Storage storage, IAPIProvider api)
                : base(storage, api)
            {
            }
        }
    }
}

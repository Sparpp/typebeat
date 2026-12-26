// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using Microsoft.AspNetCore.SignalR;
using NUnit.Framework;
using typebeat.Game.Localisation;
using typebeat.Game.Online.Multiplayer;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The player who sent an invite reads why the server refused it.
    /// </summary>
    [TestFixture]
    public class InviteRefusalTest
    {
        [Test]
        public void TestTheServersReasonIsShown()
            => Assert.That(OnlineMultiplayerClient.InviteFailureText(refusal("InvalidStateException: Player is not eligible to join this room")).ToString(),
                Is.EqualTo("Player is not eligible to join this room"));

        [Test]
        public void TestReasonsWithATextOfTheGame()
        {
            Assert.That(OnlineMultiplayerClient.InviteFailureText(refusal($"UserBlockedException: {UserBlockedException.MESSAGE}")), Is.EqualTo(OnlinePlayStrings.InviteFailedUserBlocked));
            Assert.That(OnlineMultiplayerClient.InviteFailureText(refusal($"UserBlocksPMsException: {UserBlocksPMsException.MESSAGE}")), Is.EqualTo(OnlinePlayStrings.InviteFailedUserOptOut));
        }

        /// <summary>
        /// As the hub client raises what a hub method threw.
        /// </summary>
        private static HubException refusal(string reason) => new HubException($"An unexpected error occurred invoking 'InvitePlayer' on the server. {reason}");
    }
}

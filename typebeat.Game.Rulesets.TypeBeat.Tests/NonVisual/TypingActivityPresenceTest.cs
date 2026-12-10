// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using MessagePack;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online;
using typebeat.Game.Users;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// What a player typing a map publishes as their presence activity, and what another client reads from it after the
    /// metadata hub's MessagePack round trip: the ruleset's own verb ("Typing lyrics", not osu's generic "Playing"), the
    /// map's title and difficulty, and the map id the presence links to. The verb travels in the payload, so a client
    /// reading it needs no ruleset of its own.
    /// </summary>
    [TestFixture]
    public class TypingActivityPresenceTest
    {
        private static BeatmapInfo map() => new BeatmapInfo
        {
            OnlineID = 4242,
            DifficultyName = "Verse",
            Metadata = new BeatmapMetadata
            {
                Artist = "Lyric Artist",
                Title = "Lyric Song",
                Author = { Username = "mapper" },
            },
        };

        [Test]
        public void TypingAMapAloneReadsAsTypingLyrics()
        {
            var activity = new UserActivity.InSoloGame(map(), new TypeBeatRuleset().RulesetInfo);

            Assert.Multiple(() =>
            {
                Assert.That(activity.GetStatus(), Is.EqualTo("Typing lyrics"));
                Assert.That(activity.GetDetails(), Is.EqualTo("Lyric Artist - Lyric Song (mapper) [Verse]"));
                Assert.That(activity.GetBeatmapID(), Is.EqualTo(4242));
                Assert.That(activity.RulesetID, Is.EqualTo(0));
            });
        }

        [Test]
        public void TypingAMapInARoomReadsAsTypingLyricsWithOthers()
        {
            var activity = new UserActivity.InMultiplayerGame(map(), new TypeBeatRuleset().RulesetInfo);

            Assert.That(activity.GetStatus(), Is.EqualTo("Typing lyrics with others"));
            Assert.That(activity.GetDetails(), Is.EqualTo("Lyric Artist - Lyric Song (mapper) [Verse]"));
        }

        [Test]
        public void TheActivitySurvivesTheHubRoundTrip()
        {
            var sent = new UserPresence
            {
                Status = UserStatus.Online,
                Activity = new UserActivity.InMultiplayerGame(map(), new TypeBeatRuleset().RulesetInfo),
            };

            byte[] bytes = MessagePackSerializer.Serialize(sent, SignalRUnionWorkaroundResolver.OPTIONS);
            var received = MessagePackSerializer.Deserialize<UserPresence>(bytes, SignalRUnionWorkaroundResolver.OPTIONS);

            Assert.Multiple(() =>
            {
                Assert.That(received.Status, Is.EqualTo(UserStatus.Online));
                Assert.That(received.Activity, Is.TypeOf<UserActivity.InMultiplayerGame>());
                Assert.That(received.Activity!.GetStatus(), Is.EqualTo("Typing lyrics with others"));
                Assert.That(received.Activity.GetDetails(), Is.EqualTo("Lyric Artist - Lyric Song (mapper) [Verse]"));
                Assert.That(received.Activity.GetBeatmapID(), Is.EqualTo(4242));
            });
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Drawables;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.OnlinePlay;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual.OnlinePlay
{
    /// <summary>
    /// A song in a room offers its download to a player who does not have the version the room plays. What the game looked up about the map
    /// earlier in the session does not decide it: the map may have been updated since.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneRoomDownloadButton : OsuTestScene
    {
        private const int set_id = 79_100;
        private const int beatmap_id = 79_101;

        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Plum);

        [Cached]
        private readonly BeatmapLookupCache beatmapLookupCache = new BeatmapLookupCache();

        [Cached]
        private readonly UserLookupCache userLookupCache = new UserLookupCache();

        [BackgroundDependencyLoader]
        private void load(GameHost host, AudioManager audio)
        {
            var beatmaps = new BeatmapManager(LocalStorage, Realm, API, audio, Resources, host, Beatmap.Default);

            Dependencies.Cache(Realm);
            Dependencies.Cache(beatmaps);
            Dependencies.Cache(new BeatmapModelDownloader(beatmaps, API));

            Add(beatmapLookupCache);
            Add(userLookupCache);
        }

        [TestCase("version 2", true)]
        [TestCase("version 1", false)]
        [TestCase("", false)]
        public void TestTheVersionOfTheRoomDecides(string roomPlays, bool offered)
        {
            DrawableRoomPlaylistItem item = null!;

            AddStep("the player has version 1, which was also the one looked up", () =>
            {
                Realm.Write(r =>
                {
                    r.RemoveAll<BeatmapSetInfo>();

                    var beatmap = new BeatmapInfo
                    {
                        Ruleset = r.All<RulesetInfo>().FirstOrDefault() ?? new TypeBeatRuleset().RulesetInfo,
                        OnlineID = beatmap_id,
                        MD5Hash = "version 1",
                    };

                    r.Add(beatmap.BeatmapSet = new BeatmapSetInfo(new[] { beatmap }) { OnlineID = set_id });
                });

                ((DummyAPIAccess)API).HandleRequest = request =>
                {
                    if (request is not GetBeatmapsRequest lookup)
                        return false;

                    lookup.TriggerSuccess(new GetBeatmapsResponse
                    {
                        Beatmaps = new System.Collections.Generic.List<APIBeatmap>
                        {
                            new APIBeatmap
                            {
                                OnlineID = beatmap_id, OnlineBeatmapSetID = set_id, Checksum = "version 1", DifficultyName = "Normal",
                                BeatmapSet = new APIBeatmapSet { OnlineID = set_id, Title = "Song", Artist = "Singer" },
                            },
                        },
                    });
                    return true;
                };
            });

            AddStep("show the song of the room", () => Add(item = new DrawableRoomPlaylistItem(
                new PlaylistItem(new APIBeatmap { OnlineID = beatmap_id, Checksum = roomPlays }), loadImmediately: true)));

            AddUntilStep("the song was looked up", () => item.ChildrenOfType<BeatmapDownloadButton>().Any(b => b.IsLoaded));
            AddWaitStep("let the button settle", 10);
            AddAssert(offered ? "the download is offered" : "no download is offered",
                () => item.ChildrenOfType<BeatmapDownloadButton>().Single().Alpha > 0, () => Is.EqualTo(offered));
            AddStep("remove it", () => Remove(item, true));
        }
    }
}

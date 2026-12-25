// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Graphics.Containers;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Overlays.Music;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// An update of a map puts the new copy in and takes the old one out at once. The music list keeps the order of the maps through it,
    /// since every later change is told to it by position.
    /// </summary>
    [HeadlessTest]
    public partial class TestScenePlaylistOrder : OsuTestScene
    {
        [BackgroundDependencyLoader]
        private void load(GameHost host, AudioManager audio)
            => Dependencies.Cache(new BeatmapManager(LocalStorage, Realm, API, audio, Resources, host, Beatmap.Default));

        [Test]
        public void AnUpdatedMapLeavesTheOthersInPlace()
        {
            AddStep("four maps", () => Realm.Write(r =>
            {
                r.RemoveAll<BeatmapSetInfo>();

                for (int id = 1; id <= 4; id++)
                    r.Add(new BeatmapSetInfo { OnlineID = id });
            }));

            PlaylistOverlay overlay = null!;

            AddStep("show the music list", () => Child = overlay = new PlaylistOverlay { State = { Value = Visibility.Visible } });
            AddUntilStep("all four listed", () => listed(overlay), () => Is.EqualTo(new[] { 1, 2, 3, 4 }));

            AddStep("the first one is updated", () => Realm.Write(r =>
            {
                r.All<BeatmapSetInfo>().First(s => s.OnlineID == 1).DeletePending = true;
                r.Add(new BeatmapSetInfo { OnlineID = 11 });
            }));
            AddUntilStep("the list follows the maps", () => listed(overlay), () => Is.EqualTo(new[] { 2, 3, 4, 11 }));

            AddStep("the last one goes", () => Realm.Write(r => r.All<BeatmapSetInfo>().First(s => s.OnlineID == 11).DeletePending = true));
            AddUntilStep("the right one left the list", () => listed(overlay), () => Is.EqualTo(new[] { 2, 3, 4 }));
        }

        private static IEnumerable<int> listed(PlaylistOverlay overlay)
            => overlay.ChildrenOfType<Playlist>().Single().RowData.Select(set => set.PerformRead(s => s.OnlineID)).ToArray();
    }
}

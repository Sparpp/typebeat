// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Testing;
using typebeat.Game.Collections;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;
using Classic = typebeat.Game.Screens.Select.Legacy;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Song select's collection dropdown keeps to the collection it filters by, which is in the list by its name.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSongSelectCollectionFilter : OsuTestScene
    {
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Aquamarine);

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        private ShearedDropdown<CollectionFilterMenuItem> dropdown = null!;

        private Guid filtered;

        [Test]
        public void TestRenamedCollectionStaysTheFilter([Values] bool classic, [Values("Aaa", "Ccc", "Zzz")] string name)
        {
            filterByCollection(classic);

            AddStep($"rename it to {name}", () => realm.Write(r => r.Find<BeatmapCollection>(filtered)!.Name = name));
            AddUntilStep("the list has the new name", () => dropdown.Items.Any(i => i.CollectionName.ToString() == name));
            AddUntilStep("it is still the filter", () => dropdown.Current.Value.Collection?.ID, () => Is.EqualTo(filtered));
            AddAssert("under its new name", () => dropdown.Current.Value.CollectionName.ToString(), () => Is.EqualTo(name));
            AddUntilStep("which the dropdown shows", () => dropdown.ChildrenOfType<ShearedDropdown<CollectionFilterMenuItem>.ShearedDropdownHeader>().Single()
                                                                  .ChildrenOfType<SpriteText>().Any(t => t.Text.ToString() == name));
            AddAssert("and it is stored", () => config.Get<string>(OsuSetting.SongSelectCollectionFilter), () => Is.EqualTo(filtered.ToString()));
        }

        [Test]
        public void TestDeletedCollectionIsNoLongerTheFilter([Values] bool classic)
        {
            filterByCollection(classic);

            AddStep("delete it", () => realm.Write(r => r.Remove(r.Find<BeatmapCollection>(filtered)!)));
            AddUntilStep("all beatmaps again", () => dropdown.Current.Value, () => Is.InstanceOf<AllBeatmapsCollectionFilterMenuItem>());
            AddWaitStep("wait", 3);
            AddAssert("still", () => dropdown.Current.Value, () => Is.InstanceOf<AllBeatmapsCollectionFilterMenuItem>());
            AddAssert("nothing is stored", () => config.Get<string>(OsuSetting.SongSelectCollectionFilter), () => Is.Empty);
        }

        private void filterByCollection(bool classic)
        {
            AddStep("two collections", () =>
            {
                config.SetValue(OsuSetting.SongSelectCollectionFilter, string.Empty);
                realm.Write(r =>
                {
                    r.RemoveAll<BeatmapCollection>();
                    filtered = r.Add(new BeatmapCollection("Bbb", new List<string>())).ID;
                    r.Add(new BeatmapCollection("Ddd", new List<string>()));
                });
                Child = dropdown = classic ? new Classic.CollectionDropdown { Width = 300 } : new CollectionDropdown { Width = 300 };
            });
            AddUntilStep("both are in the list", () => dropdown.Items.Count(i => i.Collection != null), () => Is.EqualTo(2));
            AddStep("filter by the first", () => dropdown.Current.Value = dropdown.Items.Single(i => i.Collection?.ID == filtered));
            AddUntilStep("it is stored", () => config.Get<string>(OsuSetting.SongSelectCollectionFilter), () => Is.EqualTo(filtered.ToString()));
        }
    }
}

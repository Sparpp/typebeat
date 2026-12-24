// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Import;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The game's own file browser lists a file whose extension is written in capitals like any other.
    /// </summary>
    public partial class TestSceneFileSelectorExtensions : ScreenTestScene
    {
        [Cached]
        private OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Purple);

        private string folder = null!;

        public override void SetUpSteps()
        {
            base.SetUpSteps();
            AddStep("make a folder", () => folder = Directory.CreateTempSubdirectory("file-selector-").FullName);
        }

        public override void TearDownSteps()
        {
            base.TearDownSteps();
            AddStep("remove the folder", () => Directory.Delete(folder, true));
        }

        [Test]
        public void TestCapitalsAreListed()
        {
            ListingFileSelector selector = null!;

            AddStep("open a folder of pictures", () =>
            {
                foreach (string name in new[] { "a.jpg", "IMG_1234.JPG", "notes.txt" })
                    File.WriteAllText(Path.Combine(folder, name), string.Empty);

                Child = selector = new ListingFileSelector(folder, new[] { ".jpg" }) { RelativeSizeAxes = Axes.Both };
            });
            AddUntilStep("both pictures are listed", () => selector.Listed, () => Is.EquivalentTo(new[] { "a.jpg", "IMG_1234.JPG" }));
        }

        [Test]
        public void TestImportAllSeesCapitals()
        {
            FileImportScreen screen = null!;

            AddStep("one map with its extension in capitals", () => File.WriteAllText(Path.Combine(folder, "MAP.TYPB"), string.Empty));
            AddStep("open the import screen", () => LoadScreen(screen = new FileImportScreen()));
            AddUntilStep("loaded", () => screen.IsLoaded && screen.IsCurrentScreen());
            AddStep("go to the folder", () => screen.ChildrenOfType<OsuFileSelector>().Single().CurrentPath.Value = new DirectoryInfo(folder));
            AddAssert("all can be imported", () => screen.ChildrenOfType<RoundedButton>()
                                                         .Single(b => b.Text.ToString().Equals(DebugSettingsStrings.ImportAllFilesFromDirectory.ToString(), StringComparison.Ordinal))
                                                         .Enabled.Value);
        }

        private partial class ListingFileSelector : OsuFileSelector
        {
            public ListingFileSelector(string path, string[] extensions)
                : base(path, extensions)
            {
            }

            public string[] Listed => this.ChildrenOfType<OsuDirectoryListingFile>().Select(f => f.ChildrenOfType<osu.Framework.Graphics.Sprites.SpriteText>().First().Text.ToString()).ToArray();
        }
    }
}

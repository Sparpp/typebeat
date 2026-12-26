// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.IO.Serialization;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.SkinEditor;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Screens.Play.HUD.ClicksPerSecond;
using typebeat.Game.Skinning;
using typebeat.Game.Skinning.Components;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Components which can show nothing in type!beat are not offered in the skin editor; layouts which hold them still load.
    /// </summary>
    public partial class TestSceneSkinComponentToolbox : OsuTestScene
    {
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Blue);

        [Test]
        public void TestComponentsWithNothingToShowAreNotOffered()
        {
            SkinComponentToolbox toolbox = null!;

            AddStep("show the list", () => Child = toolbox = new SkinComponentToolbox(null!, null));
            AddUntilStep("others are offered", () => offered<BoxElement>() && offered<BeatmapAttributeText>());

            AddAssert("no key counters", () => offered<KeyCounterDisplay>(), () => Is.False);
            AddAssert("no clicks per second", () => offered<ClicksPerSecondCounter>(), () => Is.False);

            bool offered<T>() where T : Drawable => toolbox.ChildrenOfType<T>().Any();
        }

        [Test]
        public void TestSavedLayoutsStillLoad()
        {
            AddAssert("all of them", () => new Drawable[] { new ArgonKeyCounterDisplay(), new DefaultKeyCounterDisplay(), new LegacyKeyCounterDisplay(), new ClicksPerSecondCounter() }.All(d =>
            {
                string saved = JsonConvert.SerializeObject(new[] { d.CreateSerialisedInfo() }, JsonSerializableExtensions.CreateGlobalSettings());
                return JsonConvert.DeserializeObject<SerialisedDrawableInfo[]>(saved, JsonSerializableExtensions.CreateGlobalSettings())!.Single().CreateInstance().GetType() == d.GetType();
            }));
        }

        [Test]
        public void TestUnusedDifficultySettingsAreNotOffered()
        {
            BeatmapAttributeText text = null!;
            OsuDropdown<BeatmapAttribute> dropdown = null!;

            AddStep("the settings of a saved text for one of them", () =>
            {
                text = new BeatmapAttributeText { Attribute = { Value = BeatmapAttribute.ApproachRate } };
                Child = text.CreateSettingsControls().OfType<BeatmapAttributeText.AttributeDropdown>().Single();
            });
            AddUntilStep("shown", () => (dropdown = this.ChildrenOfType<OsuDropdown<BeatmapAttribute>>().Single()).IsLoaded);

            AddAssert("four are not offered", () => dropdown.Items.Intersect([BeatmapAttribute.CircleSize, BeatmapAttribute.HPDrain, BeatmapAttribute.Accuracy, BeatmapAttribute.ApproachRate]), () => Is.Empty);
            AddAssert("the others are", () => dropdown.Items.Count(), () => Is.EqualTo(9));
            AddAssert("the saved one is kept", () => text.Attribute.Value, () => Is.EqualTo(BeatmapAttribute.ApproachRate));
        }
    }
}

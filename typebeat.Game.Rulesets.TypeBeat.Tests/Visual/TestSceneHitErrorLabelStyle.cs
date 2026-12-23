// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using Newtonsoft.Json;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.IO.Serialization;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Screens.Play.HUD.HitErrorMeters;
using typebeat.Game.Skinning;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Saved skin layouts name the hit error bar's label style by number, and most of them hold the retired icon style.
    /// </summary>
    public partial class TestSceneHitErrorLabelStyle : OsuTestScene
    {
        private const BarHitErrorMeter.LabelStyles retired_icons = (BarHitErrorMeter.LabelStyles)1;

        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Aquamarine);

        [Cached]
        private readonly ScoreProcessor scoreProcessor = new ScoreProcessor(new TypeBeatRuleset());

        [Test]
        public void TestSavedIconLabelsBecomeText()
        {
            BarHitErrorMeter meter = null!;

            AddStep("load a layout saved with icons", () =>
            {
                var saved = new BarHitErrorMeter();
                saved.LabelStyle.Value = retired_icons;

                string json = JsonConvert.SerializeObject(new[] { saved.CreateSerialisedInfo() }, JsonSerializableExtensions.CreateGlobalSettings());
                var info = JsonConvert.DeserializeObject<SerialisedDrawableInfo[]>(json, JsonSerializableExtensions.CreateGlobalSettings())!.Single();

                Assert.That(info.Settings["label_style"], Is.EqualTo(1));

                meter = (BarHitErrorMeter)info.CreateInstance();
                Assert.That(meter.LabelStyle.Value, Is.EqualTo(retired_icons));

                Child = meter;
            });

            AddUntilStep("meter loaded", () => meter.IsLoaded);
            AddAssert("labels are text", () => meter.LabelStyle.Value, () => Is.EqualTo(BarHitErrorMeter.LabelStyles.Text));

            AddStep("show its settings", () => Child = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                ChildrenEnumerable = meter.CreateSettingsControls(),
            });

            AddAssert("icons can't be picked", () => this.ChildrenOfType<OsuEnumDropdown<BarHitErrorMeter.LabelStyles>>().Single().Items,
                () => Is.EquivalentTo(new[] { BarHitErrorMeter.LabelStyles.None, BarHitErrorMeter.LabelStyles.Text }));
        }
    }
}

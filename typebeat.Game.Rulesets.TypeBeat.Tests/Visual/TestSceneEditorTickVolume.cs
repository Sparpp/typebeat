// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>The hitsound volume applies to the editor's tick, the effect volume does not.</summary>
    public partial class TestSceneEditorTickVolume : OsuTestScene
    {
        [Resolved]
        private AudioManager audio { get; set; } = null!;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        private EditorTick tick = null!;

        private double volume => tick.SampleStore!.AggregateVolume.Value;

        [TearDownSteps]
        public void TearDownSteps() => AddStep("restore the volumes", () =>
        {
            config.GetBindable<double>(OsuSetting.HitsoundVolume).SetDefault();
            audio.VolumeSample.SetDefault();
        });

        [Test]
        public void TestVolume()
        {
            double full = 0;

            AddStep("add a tick", () => Child = tick = new EditorTick());
            AddStep("both volumes full", () =>
            {
                config.SetValue(OsuSetting.HitsoundVolume, 1.0);
                audio.VolumeSample.Value = 1;
            });
            AddUntilStep("as loud as everything", () => volume, () => Is.EqualTo(audio.AggregateVolume.Value).Within(0.0001));
            AddAssert("which is heard", () => full = volume, () => Is.GreaterThan(0));

            AddStep("effect volume 0.25", () => audio.VolumeSample.Value = 0.25);
            AddUntilStep("effects are quieter", () => audio.Samples.AggregateVolume.Value, () => Is.EqualTo(full * 0.25).Within(0.0001));
            AddAssert("the tick is not", () => volume, () => Is.EqualTo(full).Within(0.0001));

            AddStep("hitsound volume 0.3", () => config.SetValue(OsuSetting.HitsoundVolume, 0.3));
            AddUntilStep("the tick is quieter", () => volume, () => Is.EqualTo(full * 0.3).Within(0.0001));

            AddStep("play it", () => tick.Play(0.6));
        }
    }
}

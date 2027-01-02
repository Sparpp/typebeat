// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Testing;
using typebeat.Game.Online.Leaderboards;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Scoring;
using typebeat.Game.Skinning;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public partial class TestSceneArcadeRankAccuracyBar : OsuTestScene
    {
        [Test]
        public void TestEditorPreview()
        {
            ArcadeRankAccuracyBar bar = null!;
            AddStep("show preview", () => Child = bar = new ArcadeRankAccuracyBar
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
            });
            AddUntilStep("eight rank markers and the prediction", () => bar.ChildrenOfType<DrawableRank>().Count() == 9);
            AddUntilStep("default PF width", () => bar.Width == 471);
            AddAssert("default rank lengths", () => new[]
            {
                bar.DLength.Value, bar.CLength.Value, bar.BLength.Value, bar.ALength.Value,
                bar.SLength.Value, bar.SSLength.Value, bar.SSSLength.Value,
            }.SequenceEqual(new[] { 100, 80, 64, 56, 50, 45, 40 }));
            AddUntilStep("golden AJ aura", () => bar.HasJusticeGlow);
            AddAssert("spectrum defaults on", () => bar.Spectrum.Value);
            AddStep("test shortest band", () => bar.DLength.Value = 40);
            AddUntilStep("minimum width applied", () => bar.Width == 411);
            AddStep("test longest band", () => bar.DLength.Value = 160);
            AddUntilStep("maximum width applied", () => bar.Width == 531);
            AddStep("set D to 80", () => bar.DLength.Value = 80);
            AddUntilStep("width follows D", () => bar.Width == 451);
            AddStep("layer ranks", () => bar.LayeredRanks.Value = true);
            AddAssert("overlay hidden", () => !bar.MinimumVisible);
            AddUntilStep("S prediction and both numbers", () => bar.PredictionVisible && bar.MaximumVisible && bar.MinimumNumberVisible
                && bar.DisplayedRank == ScoreRank.S
                && Enumerable.Range(0, 8).Where(bar.ShowsRank).SequenceEqual(new[] { 4, 5 }));
            AddUntilStep("layer ignores D length", () => bar.Width == 372 && bar.FilledWidth == 224);
            AddStep("shorten layered track", () => bar.LayeredLength.Value = 210);
            AddUntilStep("layer scales independently", () => bar.Width == 246 && bar.FilledWidth == 140);
            AddStep("grow only", () => bar.GrowOnly.Value = true);
            AddStep("change normal D again", () => bar.DLength.Value = 100);
            AddUntilStep("growth uses layered length", () => bar.Width == 246 && bar.FilledWidth == 164.5f);
            AddUntilStep("earned D advancing toward C", () => !bar.MinimumVisible && bar.LayersVisible
                && bar.PredictionVisible && bar.MinimumNumberVisible && bar.MaximumVisible && bar.DisplayedRank == ScoreRank.D
                && Enumerable.Range(0, 8).Where(bar.ShowsRank).SequenceEqual(new[] { 0, 1 }));
            AddAssert("FC has no golden aura", () => !bar.HasJusticeGlow);
            AddStep("use single colour", () => bar.Spectrum.Value = false);
            AddStep("set custom pivot", () => bar.Origin = Anchor.BottomRight);
            AddStep("restore skin settings", () => Child = bar = (ArcadeRankAccuracyBar)new SerialisedDrawableInfo(bar).CreateInstance());
            AddUntilStep("restored", () => bar.IsLoaded && bar.DLength.Value == 100 && bar.LayeredLength.Value == 210 && bar.Width == 246 && bar.LayeredRanks.Value && bar.GrowOnly.Value);
            AddAssert("single colour restored", () => !bar.Spectrum.Value);
            AddStep("restore spectrum", () => bar.Spectrum.Value = true);
            AddAssert("custom pivot restored", () => bar.Origin == Anchor.BottomRight);
            AddStep("turn off grow only", () => bar.GrowOnly.Value = false);
            AddUntilStep("attainable S and SS restored", () => bar.LayersVisible
                && Enumerable.Range(0, 8).Where(bar.ShowsRank).SequenceEqual(new[] { 4, 5 }));
            AddStep("return to whole scale", () => bar.LayeredRanks.Value = false);
            AddUntilStep("normal lengths restored", () => bar.Width == 471);
            AddStep("change inactive layered length", () => bar.LayeredLength.Value = 600);
            AddAssert("normal length stays fixed", () => bar.Width == 471);
            AddAssert("overlay preference retained", () => bar.MinimumVisible);
            AddStep("hide minimum", () => bar.ShowMinimum.Value = false);
            AddAssert("overlay off", () => !bar.MinimumVisible && bar.MinimumNumberVisible && bar.MaximumVisible && bar.PredictionVisible);
            AddStep("grow without layers", () => bar.GrowOnly.Value = true);
            AddUntilStep("earned D on whole scale", () => bar.DisplayedRank == ScoreRank.D && bar.MinimumNumberVisible && bar.MaximumVisible);
        }
    }
}

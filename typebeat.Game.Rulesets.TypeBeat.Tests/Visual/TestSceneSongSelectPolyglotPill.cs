// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.Allocation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Select;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The pill beside the status of the selected map, there only when Polyglot can be played on it.
    /// </summary>
    public partial class TestSceneSongSelectPolyglotPill : OsuTestScene
    {
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Aquamarine);

        private BeatmapTitleWedge.PolyglotPill pill = null!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        [Test]
        public void TestFollowsTheSelectedMap()
        {
            AddStep("select a map with original lyrics", () => select(withOriginals: true));
            AddStep("show the pill", () => Child = pill = new BeatmapTitleWedge.PolyglotPill());
            AddUntilStep("shown", () => pill.Alpha, () => Is.EqualTo(1));
            AddStep("select a map without", () => select(withOriginals: false));
            AddUntilStep("hidden", () => pill.Alpha, () => Is.Zero);
            AddStep("select one with them again", () => select(withOriginals: true));
            AddUntilStep("shown again", () => pill.Alpha, () => Is.EqualTo(1));
        }

        private void select(bool withOriginals)
        {
            var map = new TypeBeatBeatmap { BeatmapInfo = { Ruleset = Ruleset.Value } };
            var line = new LyricLine
            {
                RawText = "privet", StartTime = 0, EndTime = 2000, SingEndTime = 2000,
                Units = new[] { new TimedUnit { Text = "privet", StartTime = 0, EndTime = 2000, Original = withOriginals ? "привет" : null } },
            };
            map.HitObjects.Add(new TypeBeatHitObject { Line = line, StartTime = 0 });
            Beatmap.Value = CreateWorkingBeatmap(map);
        }
    }
}

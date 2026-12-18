// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Timing;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The shimmer pool a freestyle line measures is shared with later lines in the same face and
    /// size, and only with those: a second line at the same size takes the first one's pool without
    /// probing, and a line at another size measures its own. The sizes are deliberately odd so no
    /// other scene in the run can have measured them first.
    /// </summary>
    public partial class TestSceneTypeBeatFreestylePoolCache : OsuTestScene
    {
        private const string text = "ab&cd"; // cell 2 is the freestyle slot
        private const int slot = 2;

        private const float shared_size = 41.37f;
        private const float other_size = 63.11f;

        private FillFlowContainer flow = null!;

        private LyricLineDisplay add(float fontSize)
        {
            var beatmap = new LyricBeatmap
            {
                Metadata = new LyricBeatmapMetadata { Artist = "Pool", Title = "Cache", FolderPath = @"X:\nowhere", AudioFileName = "a.mp3" },
                Lines = new[]
                {
                    new LyricLine
                    {
                        RawText = text,
                        StartTime = 0,
                        EndTime = 600000,
                        SingEndTime = 300000,
                        Units = new[] { new TimedUnit { Text = text, StartTime = 0, EndTime = 300000 } },
                    },
                },
                Granularity = TimingGranularity.Word,
            };
            var engine = new TypingEngine(beatmap);
            var display = new LyricLineDisplay(engine.Lines[0], engine, fontSize);

            flow.Add(display);
            return display;
        }

        [Test]
        public void TestPoolSharedPerFaceAndSize()
        {
            LyricLineDisplay first = null!;
            LyricLineDisplay second = null!;
            LyricLineDisplay other = null!;

            AddStep("create the flow", () => Child = flow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.Both,
                Direction = FillDirection.Vertical,
                Clock = new FramedClock(new ManualClock()),
            });

            AddStep("first line", () => first = add(shared_size));
            AddUntilStep("first loaded", () => first.IsLoaded && first.ShimmerPool.Count > 0);
            AddAssert("first measured its own pool", () => first.MeasuredOwnShimmerPool);
            AddAssert("pool was width-grouped", () => first.ShimmerPool.Count > 1 && first.ShimmerPool.Count < FreestyleGlyphs.CANDIDATES.Length);

            AddStep("second line, same size", () => second = add(shared_size));
            AddUntilStep("second loaded", () => second.IsLoaded && second.ShimmerPool.Count > 0);
            AddAssert("second reused the measured pool", () => !second.MeasuredOwnShimmerPool);
            AddAssert("the pools are identical", () => second.ShimmerPool.SequenceEqual(first.ShimmerPool));
            AddAssert("its slot shows a pool glyph", () =>
            {
                string glyph = second.CellText(slot);
                return glyph.Length == 1 && second.ShimmerPool.Contains(glyph[0]);
            });
            AddAssert("the two lines are laid out alike", () => second.FullOnScreenWidth == first.FullOnScreenWidth);

            AddStep("third line, another size", () => other = add(other_size));
            AddUntilStep("third loaded", () => other.IsLoaded && other.ShimmerPool.Count > 0);
            AddAssert("a new size is measured, not reused", () => other.MeasuredOwnShimmerPool);
            AddAssert("its slot shows a glyph from its own pool", () =>
            {
                string glyph = other.CellText(slot);
                return glyph.Length == 1 && other.ShimmerPool.Contains(glyph[0]);
            });
        }
    }
}

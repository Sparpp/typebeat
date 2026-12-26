// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Framework.Testing;
using osuTK;
using typebeat.Game.Beatmaps;
using typebeat.Game.Models;
using typebeat.Game.Overlays;
using typebeat.Game.Tests.Beatmaps;
using typebeat.Game.Tests.Visual;
using Card = typebeat.Game.Screens.Select.PanelSetBackground;
using ClassicCard = typebeat.Game.Screens.Select.Legacy.PanelSetBackground;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>A difficulty that names no picture of its own is played with the one of another in the set, and its card shows that too.</summary>
    [HeadlessTest]
    public partial class TestScenePanelSetBackground : OsuTestScene
    {
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Aquamarine);

        [Resolved]
        private AudioManager audio { get; set; } = null!;

        [Resolved]
        private IRenderer renderer { get; set; } = null!;

        [Test]
        public void TestTheInheritedPictureIsOnTheCard([Values] bool classic)
        {
            Drawable card = null!;

            AddStep("show the card of a difficulty without a picture", () =>
            {
                var plain = new BeatmapInfo { Metadata = new BeatmapMetadata() };
                var pictured = new BeatmapInfo { Metadata = new BeatmapMetadata { BackgroundFile = "bg.png" } };
                var set = plain.BeatmapSet = pictured.BeatmapSet = new BeatmapSetInfo(new[] { plain, pictured });
                set.Files.Add(new RealmNamedFileUsage(new RealmFile { Hash = "picture" }, "bg.png"));

                var working = new PicturedBeatmap(plain, audio, renderer);
                card = classic ? new ClassicCard { Beatmap = working } : new Card { Beatmap = working };
                Child = new Container { Size = new Vector2(100), Child = card };
            });

            AddUntilStep("the picture is there", () => card.ChildrenOfType<Sprite>().Any(s => s is Card.PanelBeatmapBackground or ClassicCard.PanelBeatmapBackground && s.Texture != null));
        }

        private class PicturedBeatmap : TestWorkingBeatmap
        {
            private readonly IRenderer renderer;

            public PicturedBeatmap(BeatmapInfo info, AudioManager audio, IRenderer renderer)
                : base(new Beatmap { BeatmapInfo = info }, null, audio)
            {
                this.renderer = renderer;
            }

            public override Texture GetBackground() => renderer.WhitePixel;
            public override Texture GetPanelBackground() => renderer.WhitePixel;
        }
    }
}

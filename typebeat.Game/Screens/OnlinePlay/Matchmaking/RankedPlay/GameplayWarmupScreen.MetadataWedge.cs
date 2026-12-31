// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Localisation;
using osuTK;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.BeatmapSet;
using typebeat.Game.Resources.Localisation.Web;
using typebeat.Game.Screens.Select;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay
{
    public partial class GameplayWarmupScreen
    {
        private partial class MetadataWedge : CompositeDrawable
        {
            private readonly APIBeatmap beatmap;

            private BeatmapMetadataWedge.MetadataDisplay language = null!;
            private BeatmapMetadataWedge.MetadataDisplay tags = null!;

            public MetadataWedge(APIBeatmap beatmap)
            {
                this.beatmap = beatmap;

                RelativeSizeAxes = Axes.X;
                AutoSizeAxes = Axes.Y;
                Width = 0.9f;
            }

            [BackgroundDependencyLoader]
            private void load()
            {
                FillFlowContainer flow;

                InternalChild = flow = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(0f, 4f),
                    Shear = OsuGame.SHEAR,
                    Child = createWedge(new FillFlowContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Direction = FillDirection.Vertical,
                        Spacing = new Vector2(0f, 10f),
                        Children = new Drawable[]
                        {
                            language = new BeatmapMetadataWedge.MetadataDisplay(BeatmapsetsStrings.ShowInfoLanguage),
                            tags = new BeatmapMetadataWedge.MetadataDisplay(BeatmapsetsStrings.ShowInfoMapperTags),
                        },
                    }),
                };

                if (TypingStatsFormat.NormalisedCurve(beatmap.WpmCurve) == null
                    || beatmap.PeakWpm is not double peak || beatmap.TargetWpm is not double target || beatmap.AverageWpm is not double average)
                    return;

                flow.Add(createWedge(new BeatmapMetadataWedge.TypingPaceDisplay
                {
                    Data = new TypingPaceProfile
                    {
                        WpmCurve = beatmap.WpmCurve!.Select(v => (double)v).ToArray(),
                        PeakWpm = peak,
                        TargetWpm = target,
                        AverageWpm = average,
                    },
                }));
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                // Song select makes these links to a search, which would leave the match.
                language.Tags = beatmap.BeatmapSet!.SongLanguageList.Select(l => (l.GetLocalisableDescription(), (Action)(() => { }))).ToArray();
                tags.Tags = beatmap.Metadata.Tags.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => ((LocalisableString)t, (Action)(() => { }))).ToArray();
            }

            private static Drawable createWedge(Drawable content) => new ShearAligningWrapper(new Container
            {
                CornerRadius = 10,
                Masking = true,
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Children = new[]
                {
                    new WedgeBackground(),
                    new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Shear = -OsuGame.SHEAR,
                        Padding = new MarginPadding { Left = SongSelect.WEDGE_CONTENT_MARGIN, Right = 40f, Vertical = 16 },
                        Child = content,
                    },
                },
            });
        }
    }
}

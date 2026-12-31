// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Localisation;
using osuTK;
using typebeat.Game.Beatmaps;
using typebeat.Game.Extensions;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Resources.Localisation.Web;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay.Card
{
    public partial class RankedPlayCardContent
    {
        private partial class AttributeListing(APIBeatmap beatmap) : CompositeDrawable
        {
            [BackgroundDependencyLoader]
            private void load()
            {
                var rows = new List<Drawable>();

                if (beatmap.TargetWpm is double wpm)
                    rows.Add(new AttributeRow(RankedPlayStrings.TargetWpm, wpm.ToString("0")));

                rows.Add(new AttributeRow(RankedPlayStrings.Length, beatmap.HitLength.ToFormattedDuration()));

                if (beatmap.BeatmapSet?.SongLanguageList is { Count: > 0 } languages)
                    rows.Add(new AttributeRow(BeatmapsetsStrings.ShowInfoLanguage, languages.ToDisplayText()));

                InternalChild = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(6),
                    Padding = new MarginPadding { Horizontal = 7, Vertical = 9 },
                    ChildrenEnumerable = rows,
                };
            }
        }

        private partial class AttributeRow(LocalisableString label, LocalisableString value) : CompositeDrawable
        {
            private OsuSpriteText labelText = null!;
            private OsuSpriteText valueText = null!;

            [BackgroundDependencyLoader]
            private void load(CardColours colours)
            {
                RelativeSizeAxes = Axes.X;
                AutoSizeAxes = Axes.Y;

                InternalChildren =
                [
                    labelText = new OsuSpriteText
                    {
                        Text = label,
                        Font = OsuFont.GetFont(size: 11, weight: FontWeight.Medium),
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        UseFullGlyphHeight = false,
                    },
                    valueText = new TruncatingSpriteText
                    {
                        Text = value,
                        Font = OsuFont.GetFont(size: 11, weight: FontWeight.SemiBold),
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        UseFullGlyphHeight = false,
                        // Beside the label, a song's languages can be too long for the card.
                        MaxWidth = 55,
                        Colour = colours.OnBackground,
                    },
                ];
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                // Near the label and not at the right edge, which the next card in the hand covers.
                valueText.X = Math.Max(49, labelText.DrawWidth + 5);
            }
        }
    }
}

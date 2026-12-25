// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using typebeat.Game.Graphics;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit.History;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    public partial class LyricTimeline
    {
        internal partial class ReviewLayer
        {
            private const double suggestion_delay_ms = 400;

            private readonly Container<SuggestionPanel> suggestionPanels;

            // The hovered flag, the flags and lines it was hovered on, and when it was.
            private long hoveredKey;
            private int hoveredRevision;
            private double hoveredWindow;
            private double hoveredSince;
            private bool suggestionBuilt;

            private SuggestionAnimation? animation;
            private readonly Container<SuggestedMark> suggestedLines;

            /// <summary>Shows what the flag under the pointer suggests, once it was hovered for a moment: what it changes goes there and back on the strip itself, and what it only removes is covered.</summary>
            private void updateSuggestion(IReadOnlyList<TypeBeatHitObject> ordered)
            {
                long key = review?.HoveredMarker is { IsHovered: true } marker && dragTo == null && state.TapSession == null ? marker.Key : 0;

                // Zoomed out that far, the strip shows more than was drawn.
                if (key != hoveredKey || builtRevision != hoveredRevision || strip.windowLength > hoveredWindow * 2)
                {
                    if (key != hoveredKey || builtRevision != hoveredRevision)
                        hoveredSince = Time.Current;

                    hoveredKey = key;
                    hoveredRevision = builtRevision;
                    hoveredWindow = strip.windowLength;
                    suggestionBuilt = false;
                    suggestionPanels.Clear();
                    animation?.Clear();
                    animation = null;
                }

                if (key != 0 && !suggestionBuilt && Time.Current - hoveredSince >= suggestion_delay_ms)
                {
                    suggestionBuilt = true;

                    if (review!.Find(key) is APIMapReviewFlag flag && review.Index.TryGetAnchor(key, out var anchor)
                                                                   && ReviewSuggestion.LinesOf(flag, anchor, strip.editorBeatmap) is IReadOnlyList<LyricLine> suggested)
                    {
                        animation = new SuggestionAnimation(strip, suggestedLines, ordered, suggested);

                        if (animation.OnlyRemovesWords || animation.OnlyRemovesBacking)
                            showRemoved(ReviewSuggestion.PreviewOf(flag, anchor, strip.editorBeatmap)!.Items[0], ReviewFlagColours.For(ReviewFlags.KindOf(flag)));
                    }
                }

                for (int i = 0; i < suggestionPanels.Count; i++)
                    suggestionPanels[i].UpdateLayout(strip);

                animation?.Update(Time.Current - hoveredSince - suggestion_delay_ms);
            }

            private void showRemoved(VersionPreviewItem item, Colour4 colour)
            {
                var words = VersionPreviewComparison.Compare(item.Before, item.After).Changed;
                var lines = VersionPreviewComparison.ChangedLines(item.Before, item.After);

                foreach (bool backing in new[] { false, true })
                {
                    if (!(backing ? animation!.OnlyRemovesBacking : animation!.OnlyRemovesWords))
                        continue;

                    var spans = words.Where(w => w.Backing == backing).Select(w => (w.StartTime, w.EndTime));

                    if (!backing)
                        spans = spans.Concat(lines.Select(l => (l.StartTime, l.SungEndTime)));

                    var changed = spans.ToArray();

                    if (changed.Length > 0)
                        suggestionPanels.Add(new SuggestionPanel(item, words, lines, backing, changed.Min(s => s.Item1), changed.Max(s => s.Item2), colour));
                }
            }

            /// <summary>
            /// A stretch of one track that a flag removes words from, as it would be, over what is there now, framed in the flag's colour. What is
            /// removed leaves its place empty. As in <see cref="VersionPreviewPlayer"/>, changed words are framed in yellow, and lines
            /// that start or end elsewhere have a bar: along the top as they are, along the bottom as they would be.
            /// </summary>
            internal partial class SuggestionPanel : CompositeDrawable
            {
                private const float line_height = 4;

                private readonly VersionPreviewItem item;
                private readonly IReadOnlySet<VersionPreviewWord> words;
                private readonly IReadOnlySet<VersionPreviewLine> lines;
                private readonly bool backing;
                private readonly double start;
                private readonly double end;

                public SuggestionPanel(VersionPreviewItem item, IReadOnlySet<VersionPreviewWord> words, IReadOnlySet<VersionPreviewLine> lines, bool backing, double start, double end, Colour4 colour)
                {
                    this.item = item;
                    this.words = words;
                    this.lines = lines;
                    this.backing = backing;
                    this.start = start;
                    this.end = end;

                    Anchor = Origin = backing ? Anchor.TopLeft : Anchor.CentreLeft;
                    RelativeSizeAxes = Axes.Y;
                    Height = backing ? BACKING_LANE_HEIGHT : MAIN_TRACK_HEIGHT * 0.55f;
                    Masking = true;
                    CornerRadius = 4;
                    BorderThickness = 2;
                    BorderColour = colour;
                }

                [BackgroundDependencyLoader]
                private void load(OsuColour colours)
                {
                    InternalChildren = new Drawable[]
                    {
                        new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = TypeBeatStyle.Background,
                        },
                        new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            Padding = new MarginPadding { Vertical = line_height + 1 },
                            ChildrenEnumerable = item.After.SelectMany(l => l.Words).Where(w => w.Backing == backing && w.EndTime > start && w.StartTime < end)
                                                     .Select(w => new VersionPreviewPlayer.WordBlock(w with { Text = Typeability.ToPlain(LyricEscapes.Parse(w.Text)) }, words.Contains(w), false)
                                                     {
                                                         X = positionOf(w.StartTime),
                                                         Width = positionOf(w.EndTime) - positionOf(w.StartTime),
                                                     }),
                        },
                        createBars(item.Before, Anchor.TopLeft, TypeBeatStyle.UntypedChar),
                        createBars(item.After, Anchor.BottomLeft, colours.Yellow),
                    };
                }

                private Container createBars(IReadOnlyList<VersionPreviewLine> from, Anchor edge, Colour4 colour) => new Container
                {
                    Anchor = edge,
                    Origin = edge,
                    RelativeSizeAxes = Axes.X,
                    Height = line_height,
                    ChildrenEnumerable = from.Where(l => !backing && lines.Contains(l)).Select(l => new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        RelativePositionAxes = Axes.X,
                        X = positionOf(l.StartTime),
                        Width = positionOf(l.SungEndTime) - positionOf(l.StartTime),
                        Colour = colour,
                    }),
                };

                private float positionOf(double time) => (float)((time - start) / Math.Max(1, end - start));

                public void UpdateLayout(LyricTimeline strip)
                {
                    X = strip.PositionOf(start);
                    Width = strip.PositionOf(end) - X;
                }
            }
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Compare;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit.Review;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// THE STRIP IN A COMPARISON (View > Compare): the words of the open difficulty over those of the other one, along the same
    /// time axis, in place of everything the strip is edited with. Every word is grey but those that differ, which are lit in
    /// their difficulty's colour. Comparing the backing vocals puts those in the rows instead, the voices of a difficulty that
    /// overlap above one another.
    ///
    /// <para>Nothing here changes either map. A click seeks. While a review is being placed, a click on a word flags it on the
    /// difficulty it is of, and the flags of both stand on their words. The words the player is asked about (see
    /// <see cref="EditorReviewSession.Repeats"/>) are framed in both rows, and a click on one leaves it out.</para>
    /// </summary>
    public partial class LyricTimeline
    {
        [Resolved(CanBeNull = true)]
        private LyricCompareState? compare { get; set; }

        private readonly CompareRow openRow;
        private readonly CompareRow otherRow;
        private readonly CompareLayer compareLayer;

        // What the rows take the place of.
        private readonly Drawable[] editingLayers;

        private bool comparing;

        /// <summary>How much of the strip's bottom something is laid over. The rows stay clear of it.</summary>
        public float CoveredBelow;

        /// <summary>The words on the strip of one of two compared difficulties, with their blocks (test support).</summary>
        internal IReadOnlyList<(ComparedWord Word, Drawable Block)> ComparedWords(bool other)
            => comparing ? (other ? otherRow : openRow).Blocks.Select(block => (block.Word, (Drawable)block.Block)).ToArray() : Array.Empty<(ComparedWord, Drawable)>();

        /// <summary>The first showing pin of the flag with <paramref name="key"/> in a comparison, or null (test support).</summary>
        internal Drawable? ComparePinFor(long key) => compareLayer.PinFor(key);

        /// <summary>The frames in the window round words the player is asked about in a comparison (test support).</summary>
        internal IEnumerable<Drawable> CompareRepeatFrames => compareLayer.ShownFrames;

        /// <summary>Where a comparison shows a review flag's popover from (test support).</summary>
        internal ReviewPopoverAnchor ComparePopoverAnchor => compareLayer.PopoverAnchor;

        /// <summary>Lays out the comparison. False when there is none, and the strip is the open difficulty's to edit.</summary>
        private bool updateComparison()
        {
            var comparison = compare?.Current;

            if (comparing != (comparison != null))
            {
                comparing = comparison != null;

                foreach (var layer in editingLayers)
                    layer.Alpha = comparing ? 0 : 1;

                openRow.Alpha = otherRow.Alpha = compareLayer.Alpha = comparing ? 1 : 0;

                reviewLayer.PopoverAnchor.Close();
                compareLayer.PopoverAnchor.Close();

                // The blocks and handles that would report otherwise are gone.
                edgeHovered = edgeDragging = false;
            }

            openRow.Show(comparison?.Open);
            otherRow.Show(comparison?.Other);

            if (comparison == null)
                return false;

            int tracks = Math.Max(openRow.TrackCount, otherRow.TrackCount);
            float height = Math.Max(0.5f, 1 - CoveredBelow / Math.Max(1, DrawHeight));

            openRow.Height = otherRow.Height = otherRow.Y = height / 2;
            openRow.UpdateLayout(tracks);
            otherRow.UpdateLayout(tracks);
            compareLayer.UpdateLayout(comparison, height);
            return true;
        }

        /// <summary>The words of one of the difficulties, across a half of the strip.</summary>
        private partial class CompareRow : CompositeDrawable
        {
            /// <summary>How much of the row a word takes, which leaves the flags room to stand on it.</summary>
            public const float WORD_HEIGHT = 0.6f;

            // How much voices that overlap share.
            private const float tracks_height = 0.9f;

            private readonly LyricTimeline strip;
            private readonly Colour4 colour;
            private readonly Container<ComparedBlock> blockLayer;

            private ComparedSide? side;
            private ComparedBlock?[] mounted = Array.Empty<ComparedBlock?>();

            // The track of each word. All are on the first one but the backing vocals that overlap.
            private int[] tracks = Array.Empty<int>();

            public int TrackCount { get; private set; }

            /// <summary>The blocks of the words in and around the window.</summary>
            public IReadOnlyList<ComparedBlock> Blocks => blockLayer.Children;

            /// <summary>The top of its words, as a fraction of its height.</summary>
            public const float WORDS_TOP = (1 - WORD_HEIGHT) / 2;

            public CompareRow(LyricTimeline strip, bool other)
            {
                this.strip = strip;
                colour = other ? TypeBeatStyle.ComparedOther : TypeBeatStyle.ComparedOpen;

                RelativeSizeAxes = Axes.Both;
                RelativePositionAxes = Axes.Y;
                Alpha = 0;

                InternalChildren = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = colour, Alpha = 0.08f },
                    blockLayer = new Container<ComparedBlock> { RelativeSizeAxes = Axes.Both },
                };
            }

            /// <summary>Has it show the words of <paramref name="side"/>, or none.</summary>
            public void Show(ComparedSide? side)
            {
                if (side == this.side)
                    return;

                this.side = side;

                blockLayer.Clear();
                mounted = new ComparedBlock?[side?.Words.Count ?? 0];

                int[][]? onLine = side?.Lines.Select(line => BackingVocals.Tracks(line.BackingVocals)).ToArray();
                tracks = side?.Words.Select(word => word.Pieces.Count > 0 ? onLine![word.Line][word.Index] : 0).ToArray() ?? Array.Empty<int>();
                TrackCount = tracks.DefaultIfEmpty().Max() + 1;
            }

            /// <param name="trackCount">How many tracks there is room for, the same in both rows so that they line up.</param>
            public void UpdateLayout(int trackCount)
            {
                double start = strip.windowStart;
                double length = strip.windowLength;

                for (int i = 0; i < mounted.Length; i++)
                {
                    var word = side!.Words[i];

                    if (mounted[i] is ComparedBlock block)
                    {
                        // Further out than where they come in, so that small pans back and forth do not make them anew.
                        if (word.EndTime < start - length * 1.25 || word.StartTime > start + length * 2.25)
                        {
                            blockLayer.Remove(block, true);
                            mounted[i] = null;
                        }
                    }
                    else if (word.EndTime >= start - length * 0.5 && word.StartTime <= start + length * 1.5)
                    {
                        float height = Math.Min(WORD_HEIGHT, tracks_height / trackCount);

                        blockLayer.Add(mounted[i] = new ComparedBlock(strip, side.Lines[word.Line], word, colour, height)
                        {
                            // The first track is the lowest, as in the backing lane.
                            Y = ((trackCount - 1) / 2f - tracks[i]) * height,
                        });
                    }
                }

                foreach (var block in blockLayer)
                    block.UpdateLayout();
            }

            /// <summary>The block at <paramref name="screenSpacePos"/>, the front one where they overlap, or null.</summary>
            public ComparedBlock? BlockAt(Vector2 screenSpacePos) => Blocks.LastOrDefault(block => block.Block.ReceivePositionalInputAt(screenSpacePos));
        }

        /// <summary>
        /// A word of a compared difficulty, drawn as its <see cref="WordBlock"/> or <see cref="BackingBlock"/> is with its cuts, pauses
        /// and holds, and highlighted when it differs where those are when they are selected.
        /// </summary>
        private partial class ComparedBlock : CompositeDrawable
        {
            private readonly LyricTimeline strip;
            private readonly LyricLine line;
            private readonly Colour4 highlight;

            private readonly Box body;
            private readonly Container<TruncatingSpriteText> labels;
            private readonly List<SuggestedMark> cuts = new List<SuggestedMark>();
            private readonly List<SuggestedSpan> spans = new List<SuggestedSpan>();

            private readonly bool originalView;

            private IReadOnlyList<PausedWord.Run> runs = Array.Empty<PausedWord.Run>();
            private string? shownText;
            private string? shownFont;

            public ComparedWord Word { get; }

            /// <summary>The block itself: this drawable spans the row, for the marks to be placed along it.</summary>
            public Container Block { get; }

            private bool isBacking => Word.Pieces.Count > 0;

            public ComparedBlock(LyricTimeline strip, LyricLine line, ComparedWord word, Colour4 highlight, float height)
            {
                this.strip = strip;
                this.line = line;
                this.highlight = highlight;

                Word = word;
                originalView = strip.state.ShowOriginalLyrics.Value && word.Unit?.Original != null;

                RelativeSizeAxes = Axes.Both;
                RelativePositionAxes = Axes.Y;

                foreach (double cut in word.Unit?.SyllableBoundaries ?? word.Pieces.Skip(1).Select(piece => piece.StartTime))
                    cuts.Add(new SuggestedMark(cut, cut, dottedLine()) { Height = height, Width = 2 });

                if (word.Unit is TimedUnit unit)
                {
                    foreach (var pause in unit.Pauses)
                        spans.Add(new SuggestedSpan(pause, pause) { Height = height });

                    foreach (var hold in HeldWord.UsableHolds(unit))
                        spans.Add(new SuggestedSpan(hold, hold) { Height = height });
                }

                InternalChildren = new Drawable[]
                {
                    Block = new Container
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        RelativeSizeAxes = Axes.Y,
                        Height = height,
                        Masking = true,
                        CornerRadius = 4,
                        BorderThickness = isBacking ? 1.5f : 0,
                        Children = new Drawable[]
                        {
                            body = new Box { RelativeSizeAxes = Axes.Both },
                            labels = new Container<TruncatingSpriteText> { RelativeSizeAxes = Axes.Both },
                        },
                    },
                }.Concat(cuts).Concat(spans).ToArray();
            }

            public void UpdateLayout()
            {
                updateText();

                bool lit = strip.compare!.IsLit(Word);
                float left = strip.PositionOf(Word.StartTime);

                Block.X = left;
                Block.Width = Math.Max(4, strip.PositionOf(Word.EndTime) - left);
                Alpha = WordBlock.AlphaOf(lit);

                if (isBacking)
                {
                    body.Colour = lit ? highlight : TypeBeatStyle.TypedChar;
                    body.Alpha = lit ? BackingBlock.SELECTED_ALPHA : BackingBlock.PLAIN_ALPHA;
                    Block.BorderColour = lit ? highlight : TypeBeatStyle.TypedChar.Opacity(0.7f);
                }
                else
                    body.Colour = lit ? highlight : WordBlock.PLAIN;

                for (int i = 0; i < runs.Count; i++)
                {
                    WordBlock.PlaceLabel(labels[i], strip.PositionOf(runs[i].StartTime) - left, strip.PositionOf(runs[i].EndTime) - left);
                    labels[i].Colour = lit ? Colour4.White : TypeBeatStyle.TypedChar;
                }

                for (int i = 0; i < cuts.Count; i++)
                    cuts[i].UpdateLayout(strip, 1);

                for (int i = 0; i < spans.Count; i++)
                    spans[i].UpdateLayout(strip, 1, lit);
            }

            /// <summary>Its text changes only as its freestyle characters shimmer, or with the font.</summary>
            private void updateText()
            {
                string text = FreestyleGlyphs.Substitute(Word.Text, strip.freestylePool.For(strip.fontStore, strip.lyricFontFamily), FreestyleGlyphs.TickFor(strip.Time.Current));

                if (string.Equals(text, shownText, StringComparison.Ordinal) && string.Equals(strip.lyricFontFamily, shownFont, StringComparison.Ordinal))
                    return;

                shownText = text;
                shownFont = strip.lyricFontFamily;

                runs = Word.Unit != null ? strip.runsOf(Word.Unit, line, text, originalView)
                    : isBacking ? Word.Pieces.Select(piece => new PausedWord.Run(piece.Text, piece.StartTime, piece.EndTime)).ToArray()
                    : new[] { new PausedWord.Run(Typeability.ToPlain(Word.Text), Word.StartTime, Word.EndTime) };

                while (labels.Count < runs.Count)
                    labels.Add(new TruncatingSpriteText { Anchor = Anchor.CentreLeft, Origin = Anchor.Centre });

                for (int i = 0; i < labels.Count; i++)
                {
                    labels[i].Font = isBacking ? TypeBeatStyle.Lyric(13, shownFont) : strip.wordFont(originalView || Word.Unit == null);
                    labels[i].Text = i < runs.Count ? runs[i].Text : string.Empty;
                }
            }

            /// <summary>What of a typed word a press at <paramref name="screenSpacePos"/> is on, and its time: a subdivision, an edge, or all of it.</summary>
            public (ReviewFlagPart Part, int BoundaryIndex, double Time) PartAt(Vector2 screenSpacePos)
            {
                int cut = cuts.FindLastIndex(line => Math.Abs(ToLocalSpace(screenSpacePos).X - line.X) <= SyllableHandle.GRAB_WIDTH / 2);

                if (cut >= 0)
                    return (ReviewFlagPart.Boundary, cut, Word.Unit!.SyllableBoundaries[cut]);

                return WordBlock.GrabAt(Block.ToLocalSpace(screenSpacePos).X, Block.DrawWidth) switch
                {
                    WordBlock.Grab.ResizeStart => (ReviewFlagPart.Start, -1, Word.StartTime),
                    WordBlock.Grab.ResizeEnd => (ReviewFlagPart.End, -1, Word.EndTime),
                    _ => (ReviewFlagPart.Whole, -1, (Word.StartTime + Word.EndTime) / 2),
                };
            }
        }

        /// <summary>
        /// The flags of both difficulties and the frames of the words the player is asked about, over the words. It takes every press
        /// on the strip, so that none of the strip's own gestures changes the map or selects anything. The wheel still zooms, and a
        /// drag pans.
        /// </summary>
        private partial class CompareLayer : CompositeDrawable
        {
            private readonly LyricTimeline strip;

            [Resolved(canBeNull: true)]
            private LyricReviewState? review { get; set; }

            public readonly ReviewPopoverAnchor PopoverAnchor;

            // Over the rows, and as high as both of them.
            private readonly Container marks;

            private readonly Container<ReviewLayer.RepeatFrame> frameLayer;
            private readonly Container<FlagPin> pinLayer;
            private readonly List<(FlagPin Pin, double Time)> pins = new List<(FlagPin, double)>();

            // What the pins and the frames were last made from.
            private (LyricComparison Comparison, int OpenFlags, int OtherFlags)? pinned;
            private (LyricComparison Comparison, int Repeats)? framed;

            // The time an open popover hangs from.
            private double openedAt;

            public CompareLayer(LyricTimeline strip)
            {
                this.strip = strip;

                RelativeSizeAxes = Axes.Both;
                Alpha = 0;

                InternalChildren = new Drawable[]
                {
                    marks = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Children = new Drawable[]
                        {
                            frameLayer = new Container<ReviewLayer.RepeatFrame> { RelativeSizeAxes = Axes.Both },
                            pinLayer = new Container<FlagPin> { RelativeSizeAxes = Axes.Both },
                        },
                    },
                    // Over both rows, whichever the flag is in.
                    PopoverAnchor = new ReviewPopoverAnchor { AllowedSides = new[] { Anchor.TopCentre } },
                };
            }

            public Drawable? PinFor(long key) => pins.Select(pin => pin.Pin).FirstOrDefault(pin => pin.Key == key && pin.Alpha > 0);

            public IEnumerable<Drawable> ShownFrames => frameLayer.Where(frame => frame.Alpha > 0);

            /// <param name="comparison">The comparison in the rows.</param>
            /// <param name="height">How much of the strip's height the rows take.</param>
            public void UpdateLayout(LyricComparison comparison, float height)
            {
                marks.Height = height;

                var flags = (comparison, review?.Index.Revision ?? 0, review?.ComparedIndex.Revision ?? 0);

                if (pinned != flags)
                {
                    pinned = flags;
                    createPins(comparison);
                }

                if (framed != (comparison, review?.RepeatsRevision ?? 0))
                {
                    framed = (comparison, review?.RepeatsRevision ?? 0);
                    createFrames(comparison);
                }

                for (int i = 0; i < frameLayer.Count; i++)
                    frameLayer[i].UpdateLayout(strip);

                for (int i = 0; i < pins.Count; i++)
                {
                    var (pin, time) = pins[i];

                    pin.Alpha = time >= strip.windowStart && time <= strip.windowStart + strip.windowLength ? 1 : 0;
                    pin.X = strip.PositionOf(time);
                }

                // An open popover keeps to the word, and waits at the strip's edge once that is out of view.
                if (PopoverAnchor.IsOpen)
                    PopoverAnchor.Position = new Vector2(Math.Clamp(strip.PositionOf(openedAt), 0, DrawWidth), strip.popoverDrop(PopoverAnchor, CompareRow.WORDS_TOP * strip.openRow.DrawHeight));
            }

            private void createPins(LyricComparison comparison)
            {
                pins.Clear();
                pinLayer.Clear();

                // Backing vocals are not flagged on their own, so a flag would have no word to stand on.
                if (review == null || comparison.ComparesBackingVocals)
                    return;

                add(review.Index, comparison.Open, CompareRow.WORDS_TOP / 2);
                add(review.ComparedIndex, comparison.Other, 0.5f + CompareRow.WORDS_TOP / 2);

                void add(ReviewFlagIndex index, ComparedSide side, float y)
                {
                    int first = pins.Count;

                    foreach (var (flag, anchor) in index.TimelineEntries.Where(entry => entry.Anchor.IsPlaced))
                    {
                        if (ReviewFlags.ScopeOf(flag) == ReviewFlagScope.Lines)
                        {
                            for (int i = 0; i < anchor.LineCount; i++)
                                place(PinPlace.LineStart, anchor.LineIndex + i, -1, -1);
                        }
                        else
                            place(placeOf(flag, anchor), anchor.LineIndex, anchor.UnitIndex, anchor.BoundaryIndex);

                        void place(PinPlace on, int lineIndex, int unitIndex, int boundaryIndex)
                        {
                            var pin = new FlagPin(strip) { Y = y, Clicked = pinClicked };
                            pin.Set(flag, on, lineIndex, unitIndex, boundaryIndex);

                            if (side.Lines.ElementAtOrDefault(lineIndex) is not LyricLine line || pin.TimeOn(line) is not double time)
                                return;

                            // On top of those already on the same spot of the row.
                            pin.SetStack(pins.Skip(first).Count(other => other.Time == time));

                            pins.Add((pin, time));
                            pinLayer.Add(pin);
                        }
                    }
                }
            }

            private void createFrames(LyricComparison comparison)
            {
                frameLayer.Clear();

                if (review == null || comparison.ComparesBackingVocals)
                    return;

                // From the middle of both rows to the middle of one.
                add(review.Repeats, -0.25f);
                add(review.ComparedRepeats, 0.25f);

                void add(IReadOnlyList<ReviewRepeatPlace> places, float y)
                {
                    foreach (var place in places)
                    {
                        frameLayer.Add(new ReviewLayer.RepeatFrame(place, place == review.Session?.Repeats?.Current)
                        {
                            RelativePositionAxes = Axes.Y,
                            Y = y,
                            Height = CompareRow.WORD_HEIGHT / 2,
                        });
                    }
                }
            }

            private void pinClicked(ReviewFlagMarker marker) => open(ReviewFlagTarget.ForFlag(marker.Key), pins.Find(pin => pin.Pin == marker).Time);

            private void open(ReviewFlagTarget target, double at)
            {
                openedAt = at;
                PopoverAnchor.Open(target, new Vector2(strip.PositionOf(at), 0));
            }

            protected override bool OnMouseDown(MouseDownEvent e) => ownsPress(e);

            protected override bool OnClick(ClickEvent e)
            {
                if (!toggleRepeatAt(e.ScreenSpaceMouseDownPosition) && !flagWordAt(e.ScreenSpaceMouseDownPosition))
                    strip.SeekToScreenSpace(e.ScreenSpaceMousePosition);

                return true;
            }

            /// <summary>
            /// Leaves the word at <paramref name="screenSpacePos"/> out, or puts it back in, when the player is asked about it. False when
            /// they are not.
            /// </summary>
            private bool toggleRepeatAt(Vector2 screenSpacePos)
            {
                bool onOther = strip.otherRow.ReceivePositionalInputAt(screenSpacePos);

                if ((onOther ? strip.otherRow : strip.openRow).BlockAt(screenSpacePos) is not ComparedBlock block || strip.compare?.RepeatOn(block.Word, onOther) is not ReviewRepeatPlace place)
                    return false;

                review?.Session?.ToggleRepeat(place);
                return true;
            }

            /// <summary>
            /// While a review is being placed, opens the popover to flag the word at <paramref name="screenSpacePos"/> on the difficulty
            /// it is of. False when there is none to flag.
            /// </summary>
            private bool flagWordAt(Vector2 screenSpacePos)
            {
                if (review?.Session is not EditorReviewSession session || session.Mode.Value != ReviewSessionMode.Placing
                                                                       || strip.compare?.Current is not LyricComparison comparison || comparison.ComparesBackingVocals)
                    return false;

                bool onOther = strip.otherRow.ReceivePositionalInputAt(screenSpacePos);
                BeatmapInfo? difficulty = onOther ? strip.compare.Other : null;

                if ((onOther ? strip.otherRow : strip.openRow).BlockAt(screenSpacePos) is not ComparedBlock block || (difficulty != null && !session.CanFlag(difficulty)))
                    return false;

                var word = block.Word;
                var lines = (onOther ? comparison.Other : comparison.Open).Lines;
                var (part, boundaryIndex, at) = block.PartAt(screenSpacePos);

                // A line with nothing to type has no word to flag.
                var anchor = word.Index < 0 ? ReviewAnchors.CaptureLines(lines, word.Line, 1) : ReviewAnchors.CaptureWord(lines, word.Line, word.Index, part, boundaryIndex);

                open(ReviewFlagTarget.ForNew(anchor, difficulty: difficulty), at);
                return true;
            }

            protected override bool OnDoubleClick(DoubleClickEvent e)
            {
                // Two quick clicks leave a word out and put it back in.
                if (toggleRepeatAt(e.ScreenSpaceMouseDownPosition))
                    return true;

                // Whatever the first click opened is not what a double click asks for.
                if (PopoverAnchor.Target?.IsNew == true)
                    PopoverAnchor.Close();

                strip.SeekToScreenSpace(e.ScreenSpaceMousePosition);
                return true;
            }

            protected override bool OnDragStart(DragStartEvent e)
            {
                strip.beginPan();
                return true;
            }

            protected override void OnDrag(DragEvent e) => strip.panWith(e);
        }
    }
}

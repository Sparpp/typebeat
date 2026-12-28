// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Pooling;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input.Events;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Review;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Compare
{
    /// <summary>
    /// The lines of two compared difficulties, in place of the line list. Lines that differ are shown as the open difficulty has
    /// them and then as the other one does, each in its own colour with the words that differ lit. Lines that are the same are
    /// shown once, in grey. Words the player is asked about (see <see cref="EditorReviewSession.Repeats"/>) are marked, and a click on
    /// one leaves it out.
    /// </summary>
    [Cached]
    public partial class CompareLineList() : VirtualisedListContainer<CompareLineList.LineRow, CompareLineList.DrawableLine>(row_height, 30)
    {
        private const float row_height = 36;

        [Resolved]
        private LyricCompareState compare { get; set; } = null!;

        [Resolved]
        private EditorClock editorClock { get; set; } = null!;

        /// <summary>Called when the mark of a flag is clicked.</summary>
        public Action<ReviewFlagMarker>? FlagClicked;

        /// <summary>The font lyrics are shown in, or null for the default one.</summary>
        public string? LyricFontFamily;

        /// <summary>The lines the song is at, as an index into <see cref="LyricComparison.Lines"/>.</summary>
        public int CurrentLines { get; private set; } = -1;

        /// <summary>The rows on screen.</summary>
        private readonly List<DrawableLine> showing = new List<DrawableLine>();

        // The first row of each group of lines.
        private readonly List<int> firstRows = new List<int>();

        private int shownRevision = -1;
        private bool scrollToCurrent;

        protected override ScrollContainer<Drawable> CreateScrollContainer() => new OsuScrollContainer { ScrollbarOverlapsContent = false };

        /// <summary>The mark of the flag with <paramref name="key"/>, or null when its row is not on screen.</summary>
        public ReviewFlagMarker? MarkerFor(long key)
        {
            for (int i = 0; i < showing.Count; i++)
            {
                if (showing[i].Flags.MarkerFor(key) is ReviewFlagMarker marker)
                    return marker;
            }

            return null;
        }

        protected override void Update()
        {
            if (shownRevision != compare.Revision)
            {
                shownRevision = compare.Revision;
                showLines(compare.Current);
                CurrentLines = -1;
            }

            base.Update();

            int current = linesAt(editorClock.CurrentTime);

            if (current == CurrentLines)
                return;

            CurrentLines = current;
            scrollToCurrent = current >= 0;
        }

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            if (!scrollToCurrent)
                return;

            scrollToCurrent = false;

            // With the row before and the row after, where there are any.
            double top = (firstRows[CurrentLines] - 1) * row_height;
            double bottom = ((CurrentLines + 1 < firstRows.Count ? firstRows[CurrentLines + 1] : RowData.Count) + 1) * row_height;

            if (top < Scroll.Target)
                Scroll.ScrollTo(top);
            else if (bottom > Scroll.Target + Scroll.DrawHeight)
                Scroll.ScrollTo(Math.Min(top, bottom - Scroll.DrawHeight));
        }

        private void showLines(LyricComparison? comparison)
        {
            var rows = new List<LineRow>();

            firstRows.Clear();

            for (int i = 0; i < comparison?.Lines.Count; i++)
            {
                var lines = comparison.Lines[i];

                firstRows.Add(rows.Count);
                rows.AddRange(lines.Open.Select(line => new LineRow(comparison, i, false, line)));

                if (lines.Changed)
                    rows.AddRange(lines.Other.Select(line => new LineRow(comparison, i, true, line)));
            }

            RowData.Clear();
            RowData.AddRange(rows);
        }

        /// <summary>The last lines to have started at <paramref name="time"/>, or the first ones before that. -1 when there are none.</summary>
        private int linesAt(double time)
        {
            var lines = compare.Current?.Lines;

            if (lines == null || lines.Count == 0)
                return -1;

            int first = 0;
            int last = lines.Count - 1;

            while (first < last)
            {
                int middle = (first + last + 1) / 2;

                // A seek can end a little ahead of where it was to go.
                if (lines[middle].StartTime <= time + 1)
                    first = middle;
                else
                    last = middle - 1;
            }

            return first;
        }

        /// <summary>A line of one of the difficulties, which stands for both where they are the same.</summary>
        /// <param name="Comparison">The comparison it is of.</param>
        /// <param name="Group">Its lines, as an index into <see cref="LyricComparison.Lines"/>.</param>
        /// <param name="OnOther">Whether it is the other difficulty's rather than the open one's.</param>
        /// <param name="Line">Which of that difficulty's lines it is.</param>
        public sealed record LineRow(LyricComparison Comparison, int Group, bool OnOther, int Line)
        {
            public ComparedLines Lines => Comparison.Lines[Group];

            public ComparedSide Side => OnOther ? Comparison.Other : Comparison.Open;
        }

        public partial class DrawableLine : PoolableDrawable, IHasCurrentValue<LineRow>
        {
            private const float number_width = 40;

            private readonly BindableWithCurrent<LineRow> current = new BindableWithCurrent<LineRow>();

            public Bindable<LineRow> Current
            {
                get => current.Current;
                set => current.Current = value;
            }

            [Resolved]
            private CompareLineList list { get; set; } = null!;

            [Resolved]
            private LyricCompareState compare { get; set; } = null!;

            [Resolved]
            private LyricEditState state { get; set; } = null!;

            [Resolved]
            private EditorClock editorClock { get; set; } = null!;

            [Resolved(canBeNull: true)]
            private LyricReviewState? review { get; set; }

            private readonly BindableBool hideFreestyle = new BindableBool();

            private Box background = null!;
            private Box tint = null!;
            private Box stripe = null!;
            private OsuSpriteText number = null!;
            private FillFlowContainer<Run> text = null!;

            /// <summary>The marks of the flags on the line.</summary>
            public ReviewMarkerFlow Flags { get; private set; } = null!;

            /// <summary>Its text, a run of words at a time (test support).</summary>
            internal IEnumerable<Run> Runs => text;

            private readonly List<APIMapReviewFlag> flags = new List<APIMapReviewFlag>();
            private (int Open, int Other)? flagsAt;
            private int repeatsRevision;
            private string? fontFamily;

            private Colour4 litColour => Current.Value.OnOther ? TypeBeatStyle.ComparedOther : TypeBeatStyle.ComparedOpen;

            [BackgroundDependencyLoader]
            private void load()
            {
                RelativeSizeAxes = Axes.X;
                Height = row_height;
                Padding = new MarginPadding { Horizontal = 4, Bottom = 2 };

                InternalChild = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true,
                    CornerRadius = 4,
                    Children = new Drawable[]
                    {
                        // Solid, as the strip's lit blocks can be right behind the text.
                        background = new Box { RelativeSizeAxes = Axes.Both },
                        tint = new Box { RelativeSizeAxes = Axes.Both },
                        stripe = new Box { RelativeSizeAxes = Axes.Y, Width = 3 },
                        new GridContainer
                        {
                            RelativeSizeAxes = Axes.Both,
                            ColumnDimensions = new[]
                            {
                                new Dimension(GridSizeMode.Absolute, number_width),
                                new Dimension(),
                                new Dimension(GridSizeMode.AutoSize),
                            },
                            Content = new[]
                            {
                                new Drawable[]
                                {
                                    number = new OsuSpriteText
                                    {
                                        Anchor = Anchor.Centre,
                                        Origin = Anchor.Centre,
                                        Font = TypeBeatStyle.Mono(13),
                                    },
                                    new Container
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Padding = new MarginPadding { Right = 6 },
                                        Child = new FitToWidthContainer(text = new FillFlowContainer<Run>
                                        {
                                            Anchor = Anchor.CentreLeft,
                                            Origin = Anchor.CentreLeft,
                                            AutoSizeAxes = Axes.Both,
                                            Direction = FillDirection.Horizontal,
                                            Spacing = new Vector2(4, 0),
                                        }),
                                    },
                                    Flags = new ReviewMarkerFlow
                                    {
                                        Anchor = Anchor.CentreRight,
                                        Origin = Anchor.CentreRight,
                                        Margin = new MarginPadding { Horizontal = 4 },
                                        MarkerClicked = marker => list.FlagClicked?.Invoke(marker),
                                    },
                                },
                            },
                        },
                    },
                };
            }

            protected override void LoadComplete()
            {
                base.LoadComplete();

                hideFreestyle.BindTo(compare.HideFreestyle);
                hideFreestyle.BindValueChanged(_ => showLine());
                Current.BindValueChanged(_ => showLine(), true);
            }

            protected override void PrepareForUse()
            {
                base.PrepareForUse();
                list.showing.Add(this);
            }

            protected override void FreeAfterUse()
            {
                base.FreeAfterUse();
                list.showing.Remove(this);
            }

            protected override void Update()
            {
                base.Update();

                if (fontFamily != list.LyricFontFamily)
                {
                    fontFamily = list.LyricFontFamily;

                    foreach (var run in text)
                        run.Font = TypeBeatStyle.Lyric(15, fontFamily);
                }

                if (review != null && repeatsRevision != review.RepeatsRevision)
                    showLine();

                background.Colour = list.CurrentLines == Current.Value.Group ? TypeBeatStyle.PanelBackground.Lighten(0.5f) : TypeBeatStyle.Background;

                updateFlags();
            }

            private void showLine()
            {
                var row = Current.Value;
                var comparison = row.Comparison;

                // The two rows of a pair look the same, though a word that only one has lights up in just that one.
                bool lit = row.Lines.Open.SelectMany(comparison.Open.WordsOf).Concat(row.Lines.Other.SelectMany(comparison.Other.WordsOf)).Any(compare.IsLit);

                number.Text = (row.Line + 1).ToString();
                number.Colour = row.Lines.Changed ? litColour : TypeBeatStyle.UntypedChar;
                stripe.Colour = tint.Colour = litColour;
                number.Alpha = row.Lines.Changed && !lit ? 0.5f : 1;
                stripe.Alpha = !row.Lines.Changed ? 0 : lit ? 1 : 0.35f;
                tint.Alpha = lit ? 0.1f : 0;

                text.Clear();

                foreach (var (words, wordsLit, places) in runsOf(row))
                {
                    text.Add(new Run(words, wordsLit, places, review?.Session?.Repeats?.Current)
                    {
                        Font = TypeBeatStyle.Lyric(15, fontFamily),
                        TextColour = places.Any(place => !place.LeftOut) ? Colour4.White : wordsLit ? litColour : TypeBeatStyle.UntypedChar.Lighten(0.4f),
                    });
                }

                repeatsRevision = review?.RepeatsRevision ?? 0;
                flagsAt = null;
            }

            /// <summary>The words of a line, those that look alike together, and each that the player is asked about on its own.</summary>
            private IEnumerable<(string Text, bool Lit, ReviewRepeatPlace[] Places)> runsOf(LineRow row)
            {
                var words = row.Side.WordsOf(row.Line);
                var places = placesOf(row);

                for (int i = 0; i < words.Count;)
                {
                    bool lit = compare.IsLit(words[i]);
                    int count = 1;

                    while (places[i].Length == 0 && i + count < words.Count && places[i + count].Length == 0 && compare.IsLit(words[i + count]) == lit)
                        count++;

                    yield return (string.Join(' ', words.Skip(i).Take(count).Select(word => textOf(word, lit))), lit, places[i]);

                    i += count;
                }
            }

            /// <summary>For each word of the line, the places it is that the player is asked about: none for most.</summary>
            private ReviewRepeatPlace[][] placesOf(LineRow row)
            {
                // The one row stands for both difficulties, though they can break the same words up differently.
                var twins = row.Lines.Changed ? Array.Empty<ComparedWord>() : row.Lines.Other.SelectMany(row.Comparison.Other.WordsOf).ToArray();
                int before = row.Lines.Open.TakeWhile(line => line != row.Line).Sum(line => row.Comparison.Open.WordsOf(line).Count);

                return row.Side.WordsOf(row.Line).Select((word, i) =>
                {
                    var place = compare.RepeatOn(word, row.OnOther);
                    var twin = before + i < twins.Length ? compare.RepeatOn(twins[before + i], true) : null;

                    return new[] { place, twin }.OfType<ReviewRepeatPlace>().ToArray();
                }).ToArray();
            }

            /// <summary>A word as it is read or, to show what differs, with its subdivisions and holds marked.</summary>
            private string textOf(ComparedWord word, bool marked)
            {
                if (state.ShowOriginalLyrics.Value && word.Unit?.Original is string original)
                    return Typeability.ToPlain(original);

                if (marked && word.Pieces.Count > 0)
                    return string.Join(Typeability.SPLIT_MARKER, word.Pieces.Select(piece => piece.Text));

                if (!marked || word.Unit is not TimedUnit unit)
                    return Typeability.ToPlain(word.Text);

                var cuts = PausedWord.Cuts(unit, unit.StartTime, unit.EndTime);
                string pieces = cuts.Count == 0 ? unit.Text : string.Join(Typeability.SPLIT_MARKER, SyllableSegments.SegmentTexts(unit.Text, cuts));

                return LyricEscapes.Escape(HoldTickMarkers.HasHolds(unit) ? HoldTickMarkers.WithMarks(pieces, unit) : pieces);
            }

            private void updateFlags()
            {
                if (review == null || flagsAt == (review.Index.Revision, review.ComparedIndex.Revision))
                    return;

                flagsAt = (review.Index.Revision, review.ComparedIndex.Revision);
                flags.Clear();

                var row = Current.Value;

                addFlags(row.OnOther ? review.ComparedIndex : review.Index, row.Line);

                // The one row has the flags of both. The difficulties can break the same words up differently.
                if (!row.Lines.Changed)
                {
                    for (int i = 0; i < row.Lines.Other.Count; i++)
                    {
                        if (row.Lines.Open[Math.Min(i, row.Lines.Open.Count - 1)] == row.Line)
                            addFlags(review.ComparedIndex, row.Lines.Other[i]);
                    }
                }

                Flags.Set(flags);

                // The marks keep keys and looks only; the flags themselves are not kept past this revision.
                flags.Clear();
            }

            private void addFlags(ReviewFlagIndex index, int line)
            {
                foreach (var entry in index.OnLine(line))
                    flags.Add(entry.Flag);
            }

            protected override bool OnClick(ClickEvent e)
            {
                if (text.FirstOrDefault(run => run.Places.Count > 0 && run.IsAcross(e.ScreenSpaceMouseDownPosition)) is Run asked)
                {
                    // On both difficulties alike, where the row stands for both.
                    bool leaveOut = asked.Places.Any(place => !place.LeftOut);

                    foreach (var place in asked.Places.Where(place => place.LeftOut != leaveOut).ToArray())
                        review?.Session?.ToggleRepeat(place);

                    return true;
                }

                double start = Current.Value.Side.Lines[Current.Value.Line].StartTime;

                editorClock.SeekSmoothlyTo(start);
                state.RequestViewSnap(start);
                return true;
            }

            /// <summary>Words of a line that look alike, or one that the player is asked about, which is marked.</summary>
            internal partial class Run : CompositeDrawable
            {
                private readonly OsuSpriteText label;

                public string Text => label.Text.ToString();

                public bool Lit { get; }

                /// <summary>The places the player is asked about that the word is, on either difficulty.</summary>
                public IReadOnlyList<ReviewRepeatPlace> Places { get; }

                public FontUsage Font
                {
                    set => label.Font = value;
                }

                public Colour4 TextColour
                {
                    set => label.Colour = value;
                }

                public Run(string text, bool lit, IReadOnlyList<ReviewRepeatPlace> places, ReviewRepeatPlace? current)
                {
                    Lit = lit;
                    Places = places;

                    AutoSizeAxes = Axes.Both;

                    if (places.Count > 0)
                        AddInternal(new ReviewRepeatMark(places.All(place => place.LeftOut), places.Any(place => place == current)) { RelativeSizeAxes = Axes.Both });

                    AddInternal(label = new OsuSpriteText { Text = text });
                }

                /// <summary>Whether <paramref name="screenSpacePos"/> is over the words, or above or below them.</summary>
                public bool IsAcross(Vector2 screenSpacePos)
                {
                    float x = ToLocalSpace(screenSpacePos).X;
                    return x >= 0 && x <= DrawWidth;
                }
            }
        }
    }
}

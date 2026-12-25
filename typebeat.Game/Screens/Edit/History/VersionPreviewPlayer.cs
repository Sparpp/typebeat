// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osuTK;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Screens.Edit.History
{
    /// <summary>Plays the part of the song a change is in, with its lyrics as they were before or after it.</summary>
    public partial class VersionPreviewPlayer : OverlayContainer
    {
        public const float HEIGHT = 230;

        private const float side_width = 110;
        private const float header_height = 30;
        private const float spacing = 8;
        private const float line_height = 4;

        /// <summary>How much of the height of the lanes one of them takes. The joins go between them.</summary>
        private const float lane_share = 0.39f;

        /// <summary>The most of the song shown at once. A longer change scrolls along with the playhead.</summary>
        private const double window_ms = 12000;

        // as the compose screen ticks.
        private const string tick_sample = @"UI/metronome-tick";
        private const double word_volume = 0.6;
        private const double mark_volume = 0.35;
        private const double max_frame_ms = 250;

        [Resolved]
        private EditorClock clock { get; set; } = null!;

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        [Resolved]
        private OsuColour colours { get; set; } = null!;

        private IBindable<bool> seekingOrStopped = null!;
        private Sample? tick;

        private readonly BindableBool after = new BindableBool(true);

        private RoundedButton playButton = null!;
        private Drawable navigation = null!;
        private IconButton previous = null!;
        private IconButton next = null!;
        private OsuSpriteText count = null!;
        private TruncatingSpriteText difficulty = null!;
        private Container header = null!;
        private TruncatingSpriteText change = null!;
        private TruncatingSpriteText place = null!;
        private OsuSpriteText note = null!;
        private Container body = null!;
        private Container strip = null!;
        private Container content = null!;
        private Box playhead = null!;
        private JoinLayer joins = null!;

        // the older version's and the newer one's.
        private readonly RoundedButton[] sides = new RoundedButton[2];
        private readonly Container<WordBlock>[] lanes = new Container<WordBlock>[2];
        private readonly Container[] lines = new Container[2];
        private readonly double[][] wordTimes = [[], []];
        private readonly double[][] markTimes = [[], []];

        private VersionPreview? preview;
        private int index;
        private (double Start, double End) range;

        /// <summary>The item compared last, whose lines other changes of its difficulty share.</summary>
        private VersionPreviewItem? compared;

        private IReadOnlySet<VersionPreviewWord> changed = null!;
        private IReadOnlyList<(VersionPreviewWord Before, VersionPreviewWord After)> moved = null!;
        private IReadOnlySet<VersionPreviewLine> changedLines = null!;

        /// <summary>Whether what plays was started here.</summary>
        private bool started;

        private bool looping;

        /// <summary>Whether the song was moved or paused since the last frame.</summary>
        private bool sought;

        private bool showsPause;
        private double lastTime;

        [BackgroundDependencyLoader]
        private void load(AudioManager audio)
        {
            tick = audio.Samples.Get(tick_sample);

            Children = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = colourProvider.Background4,
                },
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Horizontal = 12, Vertical = spacing },
                    Children = new Drawable[]
                    {
                        new GridContainer
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = header_height,
                            ColumnDimensions = new[]
                            {
                                new Dimension(GridSizeMode.Absolute, side_width + spacing),
                                new Dimension(GridSizeMode.AutoSize),
                                new Dimension(GridSizeMode.AutoSize),
                                new Dimension(),
                                new Dimension(GridSizeMode.AutoSize),
                            },
                            Content = new[]
                            {
                                new Drawable[]
                                {
                                    playButton = new RoundedButton
                                    {
                                        Size = new Vector2(side_width, header_height),
                                        Text = VersionPreviewStrings.Play,
                                        Action = togglePlay,
                                    },
                                    navigation = new FillFlowContainer
                                    {
                                        AutoSizeAxes = Axes.Both,
                                        Direction = FillDirection.Horizontal,
                                        Children = new Drawable[]
                                        {
                                            previous = new IconButton
                                            {
                                                Icon = FontAwesome.Solid.ChevronLeft,
                                                IconScale = new Vector2(0.7f),
                                                TooltipText = VersionPreviewStrings.PreviousChange,
                                                Action = () => showItem(index - 1),
                                            },
                                            // of a fixed width, so that the buttons stay put.
                                            new Container
                                            {
                                                Size = new Vector2(70, header_height),
                                                Child = count = new OsuSpriteText
                                                {
                                                    Anchor = Anchor.Centre,
                                                    Origin = Anchor.Centre,
                                                    Font = OsuFont.GetFont(size: 14, weight: FontWeight.Bold),
                                                },
                                            },
                                            next = new IconButton
                                            {
                                                Icon = FontAwesome.Solid.ChevronRight,
                                                IconScale = new Vector2(0.7f),
                                                TooltipText = VersionPreviewStrings.NextChange,
                                                Action = () => showItem(index + 1),
                                            },
                                        },
                                    },
                                    difficulty = new TruncatingSpriteText
                                    {
                                        Anchor = Anchor.CentreLeft,
                                        Origin = Anchor.CentreLeft,
                                        Margin = new MarginPadding { Horizontal = spacing },
                                        MaxWidth = 180,
                                        Font = OsuFont.GetFont(size: 14, weight: FontWeight.Bold),
                                    },
                                    header = new Container
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Children = new Drawable[]
                                        {
                                            change = new TruncatingSpriteText
                                            {
                                                Anchor = Anchor.CentreLeft,
                                                Origin = Anchor.CentreLeft,
                                                Font = OsuFont.GetFont(size: 14),
                                                Colour = colourProvider.Content1,
                                            },
                                            place = new TruncatingSpriteText
                                            {
                                                Anchor = Anchor.CentreLeft,
                                                Origin = Anchor.CentreLeft,
                                                Font = OsuFont.GetFont(size: 14),
                                                Colour = colourProvider.Content2,
                                            },
                                        },
                                    },
                                    new IconButton
                                    {
                                        Icon = FontAwesome.Solid.Times,
                                        IconScale = new Vector2(0.7f),
                                        Action = Hide,
                                    },
                                },
                            },
                        },
                        body = new Container
                        {
                            RelativeSizeAxes = Axes.Both,
                            Children = new Drawable[]
                            {
                                sides[0] = createSide(false),
                                sides[1] = createSide(true),
                                new Container
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Padding = new MarginPadding { Left = side_width + spacing },
                                    Child = strip = new Container
                                    {
                                        RelativeSizeAxes = Axes.Both,
                                        Masking = true,
                                        CornerRadius = 5,
                                        Children = new Drawable[]
                                        {
                                            createLaneBackground(Anchor.TopLeft),
                                            createLaneBackground(Anchor.BottomLeft),
                                            content = new Container
                                            {
                                                RelativeSizeAxes = Axes.Both,
                                                Children = new Drawable[]
                                                {
                                                    lanes[0] = createLane(Anchor.TopLeft),
                                                    lanes[1] = createLane(Anchor.BottomLeft),
                                                    lines[0] = createLines(Anchor.TopLeft),
                                                    lines[1] = createLines(Anchor.BottomLeft),
                                                    joins = new JoinLayer
                                                    {
                                                        Anchor = Anchor.CentreLeft,
                                                        Origin = Anchor.CentreLeft,
                                                        RelativeSizeAxes = Axes.Both,
                                                        Height = 1 - 2 * lane_share,
                                                    },
                                                    playhead = new Box
                                                    {
                                                        RelativeSizeAxes = Axes.Y,
                                                        RelativePositionAxes = Axes.X,
                                                        Origin = Anchor.TopCentre,
                                                        Width = 2,
                                                        Colour = colourProvider.Content1,
                                                    },
                                                },
                                            },
                                        },
                                    },
                                },
                            },
                        },
                        note = new OsuSpriteText
                        {
                            Anchor = Anchor.BottomLeft,
                            Origin = Anchor.BottomLeft,
                            Font = OsuFont.GetFont(size: 12),
                            Colour = colours.Yellow,
                        },
                    },
                },
            };
        }

        private RoundedButton createSide(bool isAfter) => new RoundedButton
        {
            Anchor = isAfter ? Anchor.BottomLeft : Anchor.TopLeft,
            Origin = isAfter ? Anchor.BottomLeft : Anchor.TopLeft,
            RelativeSizeAxes = Axes.Y,
            Size = new Vector2(side_width, lane_share),
            Action = () => after.Value = isAfter,
        };

        private Drawable createLaneBackground(Anchor anchor) => new Box
        {
            Anchor = anchor,
            Origin = anchor,
            RelativeSizeAxes = Axes.Both,
            Height = lane_share,
            Colour = colourProvider.Background5,
        };

        private static Container<WordBlock> createLane(Anchor anchor) => new Container<WordBlock>
        {
            Anchor = anchor,
            Origin = anchor,
            RelativeSizeAxes = Axes.Both,
            Height = lane_share,
            Padding = new MarginPadding { Top = anchor == Anchor.TopLeft ? line_height + 1 : 0, Bottom = anchor == Anchor.BottomLeft ? line_height + 1 : 0 },
        };

        /// <summary>A bar for each line, along the outer edge of its lane.</summary>
        private static Container createLines(Anchor anchor) => new Container
        {
            Anchor = anchor,
            Origin = anchor,
            RelativeSizeAxes = Axes.X,
            Height = line_height,
        };

        protected override void LoadComplete()
        {
            base.LoadComplete();

            seekingOrStopped = clock.SeekingOrStopped.GetBoundCopy();
            seekingOrStopped.BindValueChanged(e => sought |= e.NewValue);

            after.BindValueChanged(_ =>
            {
                for (int i = 0; i < 2; i++)
                {
                    bool chosen = i == chosenLane;
                    sides[i].BackgroundColour = chosen ? colourProvider.Colour3 : colourProvider.Background3;
                    lanes[i].FadeTo(chosen ? 1 : 0.4f, 100, Easing.OutQuint);
                    lines[i].FadeTo(chosen ? 1 : 0.4f, 100, Easing.OutQuint);
                }
            }, true);
        }

        private int chosenLane => after.Value ? 1 : 0;

        /// <summary>Opens on the first change, paused, or takes the place of what is open.</summary>
        public void Show(VersionPreview preview)
        {
            this.preview = preview;

            sides[0].Text = preview.OlderVersion is int older ? VersionPreviewStrings.Before(older) : VersionPreviewStrings.BeforeSuggestion;
            sides[1].Text = preview.NewerVersion is int newer ? VersionPreviewStrings.After(newer) : VersionPreviewStrings.AfterSuggestion;
            navigation.Alpha = preview.OlderVersion == null ? 0 : 1;

            clock.EndHeld();
            clock.Stop();
            showItem(0);
            Show();
        }

        private void showItem(int shown)
        {
            index = shown;

            var item = preview!.Items[index];

            count.Text = $"{index + 1} / {preview.Items.Count}";
            previous.Enabled.Value = index > 0;
            next.Enabled.Value = index < preview.Items.Count - 1;
            difficulty.Text = item.Difficulty;
            change.Text = item.Change.Text;
            place.Text = item.Change.Place;

            range = VersionPreviewComparison.RangeOf(item);

            if (item.Before != compared?.Before || item.After != compared.After)
            {
                (changed, moved) = VersionPreviewComparison.Compare(item.Before, item.After);
                changedLines = VersionPreviewComparison.ChangedLines(item.Before, item.After);
            }

            compared = item;

            var words = new[] { wordsOf(item.Before), wordsOf(item.After) };
            bool backing = words.Any(lane => lane.Any(w => w.Backing && isShown(w)));

            for (int i = 0; i < 2; i++)
            {
                lanes[i].ChildrenEnumerable = words[i].Where(isShown).Select(w => new WordBlock(w, changed.Contains(w), backing)
                {
                    X = positionOf(w.StartTime),
                    Width = positionOf(w.EndTime) - positionOf(w.StartTime),
                });

                lines[i].ChildrenEnumerable = (i == 0 ? item.Before : item.After).Where(isLineShown).Select(l => new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    RelativePositionAxes = Axes.X,
                    X = positionOf(l.StartTime),
                    Width = positionOf(l.SungEndTime) - positionOf(l.StartTime),
                    Colour = changedLines.Contains(l) ? colours.Yellow : colourProvider.Content2,
                });

                wordTimes[i] = words[i].Where(w => !w.Backing).Select(w => w.StartTime).ToArray();
                markTimes[i] = words[i].SelectMany(w => w.Marks).ToArray();
            }

            joins.ChildrenEnumerable = moved.Where(m => isShown(m.Before) && isShown(m.After))
                                            .OrderBy(m => m.Before.StartTime)
                                            .Select(m => new Join(positionOf(m.Before.StartTime), positionOf(m.After.StartTime), m.After.StartTime - m.Before.StartTime));

            bool same = !words.Any(lane => lane.Any(w => isShown(w) && changed.Contains(w))) && !changedLines.Any(isLineShown);

            note.Text = preview.OtherAudio ? VersionPreviewStrings.OtherAudio : VersionPreviewStrings.SameWords;
            note.Alpha = preview.OtherAudio || same ? 1 : 0;
            body.Padding = new MarginPadding { Top = header_height + spacing, Bottom = note.Alpha > 0 ? 18 : 0 };

            content.Width = (float)Math.Max(1, (range.End - range.Start) / window_ms);

            if (clock.IsRunning)
                play(true);
            else
                seekToStart();
        }

        private static VersionPreviewWord[] wordsOf(IReadOnlyList<VersionPreviewLine> lines) => lines.SelectMany(l => l.Words).ToArray();

        private bool isShown(VersionPreviewWord word) => word.EndTime > range.Start && word.StartTime < range.End;

        private bool isLineShown(VersionPreviewLine line) => line.SungEndTime > range.Start && line.StartTime < range.End;

        private float positionOf(double time) => (float)((time - range.Start) / (range.End - range.Start));

        private double loopEnd => Math.Min(range.End, clock.TrackLength);

        // with some room before it, as the clock need not start exactly where it was put.
        private bool isInRange(double time) => time > range.Start - max_frame_ms && time < loopEnd;

        private void togglePlay()
        {
            if (clock.IsRunning)
                clock.Stop();
            else
                play(!isInRange(clock.CurrentTime));
        }

        private void play(bool fromStart)
        {
            started = true;
            looping = range.Start < loopEnd;

            // first, as starting a song that has ended goes back to its beginning.
            clock.Start();

            if (fromStart)
                seekToStart();
        }

        private void seekToStart()
        {
            clock.Seek(range.Start);
            lastTime = clock.CurrentTime;
            sought = false;
        }

        protected override void Update()
        {
            base.Update();

            // not while it fades out, as the song may play for something else by then.
            if (preview == null || State.Value == Visibility.Hidden)
                return;

            double now = clock.CurrentTime;

            if (showsPause != clock.IsRunning)
            {
                showsPause = clock.IsRunning;
                playButton.Text = showsPause ? VersionPreviewStrings.Pause : VersionPreviewStrings.Play;

                // whoever started it.
                looping |= showsPause && isInRange(now);
            }

            showTime(now);

            if (sought)
                looping &= isInRange(now);
            else if (clock.IsRunning && now > lastTime && now - lastTime <= max_frame_ms)
            {
                tickBetween(wordTimes[chosenLane], lastTime, now, word_volume);
                tickBetween(markTimes[chosenLane], lastTime, now, mark_volume);
            }

            sought = false;
            lastTime = now;

            if (looping && now >= loopEnd)
            {
                // the song may have ended there, which stops the clock.
                clock.Start();
                seekToStart();
            }
            else if (!clock.IsRunning)
                started = looping = false;
        }

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            // the place gets the room that what happened leaves.
            change.MaxWidth = header.DrawWidth;
            place.X = change.DrawWidth + spacing;
            place.MaxWidth = Math.Max(0, header.DrawWidth - place.X);
            place.Alpha = place.MaxWidth > 30 ? 1 : 0;
        }

        private void showTime(double now)
        {
            float position = positionOf(now);

            playhead.X = position;
            playhead.Alpha = position >= 0 && position <= 1 ? 1 : 0;

            float hidden = content.DrawWidth - strip.DrawWidth;
            content.X = -Math.Clamp(position * content.DrawWidth - strip.DrawWidth / 2, 0, Math.Max(0, hidden));

            for (int i = 0; i < 2; i++)
            {
                var blocks = lanes[i].Children;

                for (int j = 0; j < blocks.Count; j++)
                    blocks[j].SungUntil(i == chosenLane ? now : double.NegativeInfinity);
            }
        }

        private void tickBetween(double[] times, double from, double to, double volume)
        {
            foreach (double time in times)
            {
                if (time <= from || time > to || tick?.GetChannel() is not SampleChannel channel)
                    continue;

                channel.Volume.Value = volume;
                channel.Play();
            }
        }

        protected override void PopIn() => this.FadeIn(200, Easing.OutQuint);

        protected override void PopOut()
        {
            if (started)
                clock.Stop();

            started = looping = false;
            this.FadeOut(200, Easing.OutQuint);
        }

        public partial class WordBlock : CompositeDrawable
        {
            public VersionPreviewWord Word => word;
            public bool Changed => changed;

            private readonly VersionPreviewWord word;
            private readonly bool changed;

            /// <summary>Whether the lanes have backing vocals too, which go under the words as they are sung over them.</summary>
            private readonly bool besideBacking;

            private Box sung = null!;

            public WordBlock(VersionPreviewWord word, bool changed, bool besideBacking)
            {
                this.word = word;
                this.changed = changed;
                this.besideBacking = besideBacking;

                RelativePositionAxes = Axes.X;
                RelativeSizeAxes = Axes.Both;
            }

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider, OsuColour colours)
            {
                Anchor = Origin = word.Backing ? Anchor.BottomLeft : Anchor.TopLeft;
                Height = !besideBacking ? 1 : word.Backing ? 0.36f : 0.62f;
                Masking = true;
                CornerRadius = 4;
                BorderThickness = 2;
                // an unchanged word's sets it apart from the one it touches.
                BorderColour = changed ? colours.Yellow : colourProvider.Background5;

                InternalChildren = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = word.Backing ? colourProvider.Background3 : colourProvider.Background1,
                    },
                    sung = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Width = 0,
                        Colour = colourProvider.Colour3,
                        Alpha = 0.7f,
                    },
                    // a hold as on the word strip, a pause as a gap.
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        ChildrenEnumerable = word.Spans.Select(span => new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            RelativePositionAxes = Axes.X,
                            X = progressAt(span.StartTime),
                            Width = progressAt(span.EndTime) - progressAt(span.StartTime),
                            Colour = span.Hold ? colours.PurpleDark : colourProvider.Background5,
                            Alpha = 0.8f,
                        }),
                    },
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        ChildrenEnumerable = word.Marks.Select(mark => new Box
                        {
                            RelativeSizeAxes = Axes.Y,
                            RelativePositionAxes = Axes.X,
                            Origin = Anchor.TopCentre,
                            X = progressAt(mark),
                            Width = 1,
                            Colour = colourProvider.Content1,
                            Alpha = 0.4f,
                        }),
                    },
                    // cut off at the edge, as an ellipsis would take the room of a short word's letters.
                    new OsuSpriteText
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        X = 3,
                        Text = word.Text,
                        Font = OsuFont.GetFont(size: word.Backing ? 12 : 14, weight: FontWeight.SemiBold),
                    },
                };
            }

            public void SungUntil(double time) => sung.Width = progressAt(time);

            private float progressAt(double time) => (float)Math.Clamp((time - word.StartTime) / Math.Max(1, word.EndTime - word.StartTime), 0, 1);
        }

        private partial class JoinLayer : Container<Join>
        {
            protected override void UpdateAfterChildren()
            {
                base.UpdateAfterChildren();

                float taken = float.NegativeInfinity;

                for (int i = 0; i < Count; i++)
                    taken = this[i].Place(DrawSize, taken);
            }
        }

        /// <summary>From where a word started to where it starts now, with how far that is.</summary>
        private partial class Join : CompositeDrawable
        {
            private readonly float from;
            private readonly float to;

            private readonly double delta;

            private Box line = null!;
            private Container label = null!;

            public Join(float from, float to, double delta)
            {
                this.from = from;
                this.to = to;
                this.delta = delta;

                RelativeSizeAxes = Axes.Both;
            }

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider, OsuColour colours)
            {
                InternalChildren = new Drawable[]
                {
                    line = new Box
                    {
                        Origin = Anchor.CentreLeft,
                        Height = 2,
                        EdgeSmoothness = new Vector2(1),
                        Colour = colours.Yellow,
                    },
                    label = new Container
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.Centre,
                        AutoSizeAxes = Axes.Both,
                        Children = new Drawable[]
                        {
                            new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = colourProvider.Background4,
                            },
                            new OsuSpriteText
                            {
                                Margin = new MarginPadding { Horizontal = 4 },
                                Text = VersionPreviewStrings.MovedBy(delta),
                                Font = OsuFont.GetFont(size: 13, weight: FontWeight.Bold),
                                Colour = colours.Yellow,
                            },
                        },
                    },
                };
            }

            /// <summary>Lays it out in a layer of <paramref name="size"/>, with its text only if that starts after <paramref name="taken"/>. Returns where the last text ends.</summary>
            public float Place(Vector2 size, float taken)
            {
                var start = new Vector2(from * size.X, 0);
                var way = new Vector2(to * size.X, size.Y) - start;

                line.Position = start;
                line.Width = way.Length;
                line.Rotation = MathHelper.RadiansToDegrees(MathF.Atan2(way.Y, way.X));

                label.X = start.X + way.X / 2;

                bool fits = label.X - label.DrawWidth / 2 > taken;
                label.Alpha = fits ? 1 : 0;

                return fits ? label.X + label.DrawWidth / 2 : taken;
            }
        }
    }
}

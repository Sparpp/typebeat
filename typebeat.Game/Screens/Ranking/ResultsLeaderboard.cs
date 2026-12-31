// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Input.Events;
using osu.Framework.Threading;
using osu.Framework.Utils;
using typebeat.Game.Audio;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Cursor;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Overlays;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Select;
using osuTK;
using osuTK.Graphics;
using osuTK.Input;

namespace typebeat.Game.Screens.Ranking
{
    /// <summary>
    /// Song select's leaderboard on the results screen. A click on a row drops that score's <see cref="ScorePanel"/> down under it.
    /// </summary>
    public partial class ResultsLeaderboard : CompositeDrawable
    {
        /// <summary>
        /// How many scores are listed from the top. One from further down comes after a gap.
        /// </summary>
        public const int MAX_ROWS = 50;

        /// <summary>
        /// The width a panel is laid out in, before it is enlarged.
        /// </summary>
        private const float panel_width = 460;

        /// <summary>
        /// How much of the screen's width a panel is enlarged to. The rows are as wide as in song select.
        /// </summary>
        private const float panel_screen_portion = 0.7f;

        /// <summary>
        /// The most of the height a panel takes up, so that its row fits above it, also in the box of the user's best score.
        /// </summary>
        private const float max_panel_height_portion = 2 / 3f;

        private const float edge_padding = 15;

        private const float row_height = BeatmapLeaderboardScore.HEIGHT;
        private const float row_pitch = row_height + BeatmapLeaderboardWedge.SPACING_BETWEEN_SCORES;

        /// <summary>
        /// The length over which scores fade out towards the bottom of the list, where the rest of them are cut off.
        /// </summary>
        private const float bottom_fade_length = row_height / 2;

        private const double reveal_duration = 500;
        private const Easing reveal_easing = Easing.OutQuint;

        /// <summary>
        /// The time between two of the sounds of a scroll, so that they stay apart where rows fly by.
        /// </summary>
        private const double scroll_sound_interval = 30;

        /// <summary>
        /// The score the screen is about, or the one whose panel is open.
        /// </summary>
        public readonly Bindable<ScoreInfo?> SelectedScore = new Bindable<ScoreInfo?>();

        /// <summary>
        /// Shows the replay of a score, from its row's context menu.
        /// </summary>
        public Action<ScoreInfo>? ShowReplay;

        /// <summary>
        /// The local user's best score and how many scores there are, for its title where it comes after the gap.
        /// </summary>
        public (ScoreInfo Score, int TotalScores)? PersonalBest { get; set; }

        /// <summary>
        /// Whether scores are on show and settled, and the user can scroll them.
        /// </summary>
        public bool IsSettled => presented && !introPending && motion == null && entries.Count > 0;

        public bool IsScrolledToStart => IsSettled && scroll.ScrollableExtent > 0 && scroll.Current <= 100;

        public bool IsScrolledToEnd => IsSettled && scroll.ScrollableExtent > 0 && scroll.IsScrolledToEnd(100);

        public bool IsEmpty => scores.Count == 0;

        /// <summary>
        /// The scores, from the best one down.
        /// </summary>
        public IReadOnlyList<ScoreInfo> Scores => scores;

        /// <summary>
        /// The panel under the row that is open.
        /// </summary>
        public ScorePanel? OpenPanel => open?.Panel;

        private List<ScoreInfo> scores = new List<ScoreInfo>();
        private List<Entry> entries = new List<Entry>();

        private Entry? open;
        private ScoreInfo? focus;

        /// <summary>
        /// A score whose panel plays its whole animation the first time it opens.
        /// </summary>
        private ScoreInfo? flairScore;

        /// <summary>
        /// The play the user has just made. Theirs without an account too.
        /// </summary>
        private ScoreInfo? ownScore;

        private bool presented;
        private bool introPending;
        private ScheduledDelegate? introDelegate;

        private MotionBlurContainer blur = null!;
        private ResultsScrollContainer scroll = null!;
        private EntryContainer content = null!;
        private LoadingSpinner loading = null!;

        private Sample?[] appearSamples = Array.Empty<Sample?>();
        private Sample? hoverSample;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        // The colours of song select, where these rows are from.
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Blue);

        private readonly CancellationTokenSource loadCancellation = new CancellationTokenSource();

        [BackgroundDependencyLoader]
        private void load(AudioManager audio)
        {
            InternalChildren = new Drawable[]
            {
                new OsuContextMenuContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    Child = blur = new MotionBlurContainer
                    {
                        RelativeSizeAxes = Axes.Both,
                        Child = scroll = new ResultsScrollContainer
                        {
                            RelativeSizeAxes = Axes.Both,
                            ScrollbarVisible = false,
                            UserScrolled = stopMotion,
                            Child = content = new EntryContainer
                            {
                                Anchor = Anchor.TopCentre,
                                Origin = Anchor.TopCentre,
                                EntriesUpdated = placeEntries,
                            },
                        },
                    },
                },
                loading = new LoadingSpinner(true)
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                },
            };

            // A riffle of five cards, after versions of it that are cut to one, two, three and four cards.
            appearSamples = new[]
            {
                audio.Samples.Get(@"SongSelect/leaderboard-score-1"),
                audio.Samples.Get(@"SongSelect/leaderboard-score-2"),
                audio.Samples.Get(@"SongSelect/leaderboard-score-3"),
                audio.Samples.Get(@"SongSelect/leaderboard-score-4"),
                audio.Samples.Get(@"SongSelect/leaderboard-score"),
            };

            hoverSample = audio.Samples.Get($@"UI/{HoverSampleSet.Default.GetResourceName()}-hover");
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // Not for the moment a local board takes.
            Scheduler.AddDelayed(() =>
            {
                if (!presented)
                    loading.Show();
            }, 250);
        }

        /// <summary>
        /// Adds scores, each to where it ranks. They only show after <see cref="Present"/>.
        /// </summary>
        public void AddScores(IEnumerable<ScoreInfo> newScores)
        {
            scores = scores.Concat(newScores.Where(s => !scores.Contains(s))).OrderByTotalScore().ToList();

            if (presented)
                addEntries(null);
        }

        /// <summary>
        /// Shows the scores, one row after the other.
        /// </summary>
        /// <param name="score">The score the screen is about.</param>
        /// <param name="scrollToScore">Whether the user has just made the score, so that the list starts at the top, scrolls down to it and opens it. Otherwise, it starts there.</param>
        /// <param name="withFlair">Whether the score's panel plays its whole animation the first time it opens.</param>
        public void Present(ScoreInfo? score, bool scrollToScore, bool withFlair)
        {
            if (presented)
                return;

            presented = true;
            introPending = true;
            focus = score;
            flairScore = withFlair ? score : null;
            ownScore = scrollToScore ? score : null;
            loading.Hide();

            addEntries(() => playIntro(scrollToScore));
        }

        private void addEntries(Action? onLoaded)
        {
            var missing = scores.Where(s => entries.All(e => e.Score != s)).Select(createEntry).ToArray();

            LoadComponentsAsync(missing, loaded =>
            {
                // What is at the top of the view stays there when something comes in above it.
                float before = (float)scroll.Current;
                var anchor = onLoaded == null ? entries.FirstOrDefault(e => topOf(e, true) + e.FinalHeight > before) : null;
                float anchorBefore = anchor == null ? 0 : topOf(anchor, true);

                entries = entries.Concat(loaded).OrderBy(e => scores.IndexOf(e.Score)).ToList();
                content.AddRange(loaded);

                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];

                    // Only one from further down has others between it and the one before.
                    entry.HasGap = i >= MAX_ROWS && (entry.Score.Position == null || entry.Score.Position != entries[i - 1].Score.Position + 1);
                    entry.ShowRank();
                }

                if (onLoaded != null)
                    onLoaded();
                else
                {
                    foreach (var e in loaded)
                        e.FadeInFromZero(300, Easing.OutQuint);

                    if (anchor != null)
                    {
                        float moved = topOf(anchor, true) - anchorBefore;

                        if (motion != null)
                            motion = motion with { From = motion.From + moved, To = motion.To + moved };
                        else if (moved != 0)
                            scroll.InstantScrollTarget = before + moved;
                    }
                }
            }, loadCancellation.Token);
        }

        private Entry createEntry(ScoreInfo score)
        {
            BeatmapLeaderboardScore.HighlightType? highlight = null;

            if (score == ownScore || (score.UserID > 1 && score.UserID == api.LocalUser.Value.OnlineID))
                highlight = BeatmapLeaderboardScore.HighlightType.Own;
            else if (api.LocalUserState.Friends.Any(r => r.TargetID == score.UserID))
                highlight = BeatmapLeaderboardScore.HighlightType.Friend;

            bool boxed = PersonalBest?.Score == score && scores.IndexOf(score) >= MAX_ROWS;

            return new Entry(score, highlight, boxed ? PersonalBest?.TotalScores : null, boxed)
            {
                Clicked = toggle,
                ShowReplay = ShowReplay,
            };
        }

        #region Intro

        private void playIntro(bool scrollToScore)
        {
            updateLayout();

            var target = entries.FirstOrDefault(e => e.Score == focus);
            double start = 0;

            if (target != null && !scrollToScore)
                scroll.InstantScrollTarget = start = scrollTargetOf(target);

            double delay = 200;
            int visible = 0;

            foreach (var e in entries)
            {
                float top = topOf(e, true);
                bool inView = top + e.FinalHeight > start && top < start + viewHeight;

                e.FadeOut()
                 .MoveToX(-20)
                 .Delay(inView ? delay + 30 * visible++ : delay)
                 .FadeIn(300, Easing.OutQuint)
                 .MoveToX(0, 300, Easing.OutQuint);
            }

            if (visible > 0)
            {
                // Once for the whole list, as its first row appears, with a card for each score up to five.
                var appearSample = appearSamples[Math.Min(visible, appearSamples.Length) - 1];
                Scheduler.AddDelayed(() => appearSample?.Play(), delay);
            }

            const double pause = 150;

            introDelegate = Scheduler.AddDelayed(() =>
            {
                introPending = false;
                introDelegate = null;

                if (target != null && scrollToScore)
                    scrollToAndOpen(target);
            }, delay + 30 * visible + 300 + pause);
        }

        /// <summary>
        /// Drops down the panel of the target once the scroll has got to it, but not if the user does something else before that.
        /// </summary>
        private void scrollToAndOpen(Entry target)
        {
            float to = scrollTargetOf(target);
            float distance = to - (float)scroll.Current;

            // Already at the middle or above it.
            if (distance <= 1)
            {
                openEntry(target);
                return;
            }

            bool inView = topOf(target, true) + target.FinalHeight <= scroll.Current + viewHeight;

            if (inView)
                move(to, 800 + distance * 1.5, Easing.InOutCubic, sounds: true, completed: () => openEntry(target));
            else
                move(to, Math.Min(1900, 900 + distance * 0.45), Easing.InOutCubic, sounds: true, blurred: true, completed: () => openEntry(target));
        }

        #endregion

        #region Opening and closing

        private void toggle(Entry entry)
        {
            if (open == entry)
                close();
            else
                openEntry(entry);
        }

        /// <summary>
        /// Drops down the panel of a score.
        /// </summary>
        public void Open(ScoreInfo score)
        {
            var entry = entries.FirstOrDefault(e => e.Score == score);

            if (entry != null && open != entry)
                openEntry(entry);
        }

        /// <summary>
        /// Drops down the panel of a score, or takes it back up.
        /// </summary>
        public void Toggle(ScoreInfo score)
        {
            var entry = entries.FirstOrDefault(e => e.Score == score);

            if (entry != null)
                toggle(entry);
        }

        private void openEntry(Entry entry)
        {
            open?.HidePanel();
            open = entry;

            entry.ShowPanel(entry.Score == flairScore);
            SelectedScore.Value = entry.Score;

            move(scrollTargetOfPanel(entry), reveal_duration, reveal_easing);
        }

        private void close()
        {
            if (open == null)
                return;

            var closed = open;
            float onScreen = topOf(closed, false) - (float)scroll.Current;

            closed.HidePanel();
            open = null;
            SelectedScore.Value = focus ?? closed.Score;

            move(clampToContent(topOf(closed, true) - onScreen), reveal_duration, reveal_easing);
        }

        protected override bool OnKeyDown(KeyDownEvent e)
        {
            if (open != null && (e.Key == Key.Left || e.Key == Key.Right))
            {
                var next = entries.ElementAtOrDefault(entries.IndexOf(open) + (e.Key == Key.Left ? -1 : 1));

                if (next != null)
                    openEntry(next);

                return true;
            }

            return base.OnKeyDown(e);
        }

        #endregion

        #region Layout

        private float viewHeight => scroll.DrawHeight;

        /// <summary>
        /// Where the list starts. Further down while a panel is open that would not get to the middle otherwise, as the first ones'.
        /// </summary>
        /// <param name="final">Whether for when nothing is opening or closing any more.</param>
        private float listTop(bool final)
        {
            float y = edge_padding;
            float room = 0;

            foreach (var e in entries)
            {
                float shown = final ? e.FinalPanelShown : e.PanelShown;

                if (shown > 0)
                    room += shown * Math.Max(0, viewHeight / 2 - (y + e.PanelMiddle));

                // As if closed, which all others are in the end when one is open.
                y += e.GapHeight + e.HeadHeight + BeatmapLeaderboardWedge.SPACING_BETWEEN_SCORES;
            }

            return edge_padding + room;
        }

        /// <summary>
        /// Where an entry starts in the list.
        /// </summary>
        /// <param name="entry">The entry.</param>
        /// <param name="final">Whether for when nothing is opening or closing any more.</param>
        private float topOf(Entry entry, bool final)
        {
            float y = listTop(final);

            foreach (var e in entries)
            {
                if (e == entry)
                    break;

                y += (final ? e.FinalHeight : e.CurrentHeight) + BeatmapLeaderboardWedge.SPACING_BETWEEN_SCORES;
            }

            return y;
        }

        private float contentHeight(bool final)
        {
            if (entries.Count == 0)
                return 0;

            var last = entries[^1];
            float height = topOf(last, final) + (final ? last.FinalHeight : last.CurrentHeight) + edge_padding;

            // Room under the list for the user's score to get to the middle.
            // Nothing after a gap needs it: that is the end of the list.
            if (entries.FirstOrDefault(e => e.Score == focus) is { HasGap: false } focused)
                height = Math.Max(height, topOf(focused, final) + focused.HeadHeight / 2 + viewHeight / 2);

            // And for the open panel, wherever it is.
            if (open != null)
                height = Math.Max(height, scrollTargetOfPanel(open) + viewHeight);

            return height;
        }

        /// <summary>
        /// Where to scroll for an entry's row to be in the middle, as far as the list goes.
        /// </summary>
        private float scrollTargetOf(Entry entry) => clampToContent(topOf(entry, true) + entry.GapHeight + entry.HeadHeight / 2 - viewHeight / 2);

        /// <summary>
        /// Where to scroll for an entry's open panel to be in the middle, with its row in view above it.
        /// </summary>
        private float scrollTargetOfPanel(Entry entry)
        {
            float top = topOf(entry, true);

            return Math.Max(0, Math.Min(top + entry.PanelMiddle - viewHeight / 2, top + entry.GapHeight - BeatmapLeaderboardWedge.SPACING_BETWEEN_SCORES));
        }

        private float clampToContent(float target) => Math.Clamp(target, 0, Math.Max(0, contentHeight(true) - viewHeight));

        private void updateLayout()
        {
            float panelScale = Math.Max(1, Math.Min(DrawWidth * panel_screen_portion / panel_width, DrawHeight * max_panel_height_portion / ScorePanel.HEIGHT));
            float rowWidth = SongSelect.LeaderboardWidthFor(DrawWidth);

            foreach (var e in entries)
            {
                e.PanelScale = panelScale;
                e.RowWidth = rowWidth;
            }

            content.Width = Math.Min(panel_width * panelScale, DrawWidth - edge_padding * 2);
            content.Height = Math.Max(contentHeight(true), contentHeight(false));

            // An entry gets to the top on its own, wherever it is in the list.
            if (motion != null)
                content.Height = Math.Max(content.Height, Math.Max(motion.From, motion.To) + viewHeight);

            placeEntries();
        }

        private void placeEntries()
        {
            float y = listTop(false);

            foreach (var e in entries)
            {
                e.Y = y;
                y += e.CurrentHeight + BeatmapLeaderboardWedge.SPACING_BETWEEN_SCORES;
            }
        }

        private void updateBottomFade()
        {
            if (entries.Count == 0)
                return;

            float viewBottom = (float)scroll.Current + viewHeight;
            float fadeTop = viewBottom - bottom_fade_length;
            float lastBottom = entries[^1].Y + entries[^1].CurrentHeight;

            // Nothing fades when the last score is all in view, and it comes in gradually as that leaves it.
            float strength = Math.Clamp((lastBottom - viewBottom) / bottom_fade_length, 0, 1);

            foreach (var e in entries)
            {
                float top = e.Y + e.GapHeight;
                float bottom = top + e.HeadHeight;

                e.HeadColour = strength > 0 && bottom >= fadeTop && top <= viewBottom
                    ? ColourInfo.GradientVertical(Color4.White.Opacity(opacityAt(top)), Color4.White.Opacity(opacityAt(bottom)))
                    : Color4.White;
            }

            // Goes below zero past the bottom of the list, so that a score cut off there reaches zero right at it.
            float opacityAt(float y) => Math.Min(1 - strength * (y - fadeTop) / bottom_fade_length, 1);
        }

        #endregion

        #region Scrolling

        private record Motion(double Start, double Duration, float From, float To, Easing Easing, bool Sounds, bool Blurred, Action? Completed);

        private Motion? motion;
        private float lastPosition;
        private int lastRow;
        private double lastSoundTime;

        private void move(float to, double duration, Easing easing, bool sounds = false, bool blurred = false, Action? completed = null)
        {
            stopMotion();

            motion = new Motion(Time.Current, duration, (float)scroll.Current, to, easing, sounds, blurred, completed);
            lastPosition = motion.From;
            lastRow = rowInMiddle(motion.From);

            // Rows going by under the mouse are not hovered.
            content.BlockHover = sounds;
        }

        private void stopMotion()
        {
            introDelegate?.Cancel();
            introDelegate = null;
            introPending = false;

            motion = null;
            blur.Strength = 0;
            content.BlockHover = false;
        }

        private int rowInMiddle(float position) => Math.Min((int)((position + viewHeight / 2 - edge_padding) / row_pitch), Math.Min(entries.Count, MAX_ROWS) - 1);

        private void updateMotion()
        {
            if (motion == null)
                return;

            double progress = Math.Clamp((Time.Current - motion.Start) / motion.Duration, 0, 1);
            float position = (float)Interpolation.ValueAt(progress, motion.From, motion.To, 0, 1, motion.Easing);

            scroll.ScrollTo(position, false);

            if (motion.Blurred && Time.Elapsed > 0)
                // The way of a sixtieth of a second, whatever the frame rate.
                blur.Strength = Math.Abs(position - lastPosition) / (float)Time.Elapsed * (1000f / 60);

            if (motion.Sounds)
            {
                int row = rowInMiddle(position);

                if (row != lastRow && Time.Current - lastSoundTime >= scroll_sound_interval)
                {
                    SamplePlaybackHelper.PlayWithRandomPitch(hoverSample, 0.02);
                    lastRow = row;
                    lastSoundTime = Time.Current;
                }
            }

            lastPosition = position;

            if (progress >= 1)
            {
                var completed = motion.Completed;
                stopMotion();
                completed?.Invoke();
            }
        }

        #endregion

        protected override void Update()
        {
            base.Update();

            updateMotion();
            updateLayout();
        }

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();
            updateBottomFade();
        }

        protected override void Dispose(bool isDisposing)
        {
            loadCancellation.Cancel();
            base.Dispose(isDisposing);
        }

        private partial class EntryContainer : Container<Entry>
        {
            public bool BlockHover;

            /// <summary>
            /// Called once the entries have their heights for this frame, so that those below a panel move along with it.
            /// </summary>
            public Action? EntriesUpdated;

            public override bool PropagatePositionalInputSubTree => !BlockHover && base.PropagatePositionalInputSubTree;

            protected override void UpdateAfterChildren()
            {
                base.UpdateAfterChildren();
                EntriesUpdated?.Invoke();
            }
        }

        /// <summary>
        /// Blurs what is in it up and down, as a camera does with something that moves.
        /// </summary>
        private partial class MotionBlurContainer : BufferedContainer
        {
            /// <summary>
            /// How far things move in a sixtieth of a second.
            /// </summary>
            public float Strength
            {
                set => BlurSigma = new Vector2(0, Math.Min(max_sigma, value * 0.3f) * DrawInfo.Matrix.ExtractScale().Y);
            }

            private const float max_sigma = 18;
        }

        private partial class ResultsScrollContainer : OsuScrollContainer
        {
            public Action? UserScrolled;

            /// <summary>
            /// Where to be next frame, once what was added to the content has a size.
            /// </summary>
            public double? InstantScrollTarget;

            protected override bool OnScroll(ScrollEvent e)
                => !e.ControlPressed && !e.AltPressed && !e.ShiftPressed && !e.SuperPressed && base.OnScroll(e);

            protected override void OnUserScroll(double value, bool animated = true, double? distanceDecay = null)
            {
                UserScrolled?.Invoke();
                base.OnUserScroll(value, animated, distanceDecay);
            }

            protected override void UpdateAfterChildren()
            {
                if (InstantScrollTarget != null)
                {
                    ScrollTo(InstantScrollTarget.Value, false);
                    InstantScrollTarget = null;
                }

                base.UpdateAfterChildren();
            }
        }

        /// <summary>
        /// A row, with what drops down under it and what comes before it.
        /// </summary>
        private partial class Entry : CompositeDrawable
        {
            private const float gap_height = 116;

            /// <summary>
            /// Room for the text and the score under it, with 5 to spare above and below, as in song select.
            /// </summary>
            private const float box_height = 80;

            private const float panel_top = BeatmapLeaderboardWedge.SPACING_BETWEEN_SCORES;

            public readonly ScoreInfo Score;

            public Action<Entry>? Clicked;
            public Action<ScoreInfo>? ShowReplay;

            public ScorePanel? Panel { get; private set; }

            /// <summary>
            /// Whether there are other scores between this and the one before, which the list leaves out.
            /// </summary>
            public bool HasGap
            {
                get => dots.Alpha > 0;
                set => dots.Alpha = value ? 1 : 0;
            }

            public float GapHeight => HasGap ? gap_height : 0;

            public float HeadHeight => boxed ? box_height : row_height;

            /// <summary>
            /// The height of the panel with the space around it.
            /// </summary>
            public float PanelHeight => panel_top + ScorePanel.HEIGHT * PanelScale;

            /// <summary>
            /// How much larger than it is laid out the panel is shown.
            /// </summary>
            public float PanelScale
            {
                get => dropdown.Scale.X;
                set
                {
                    dropdown.Scale = new Vector2(value);
                    dropdown.Width = 1 / value;
                }
            }

            public float RowWidth
            {
                set => head.Width = value;
            }

            /// <summary>
            /// Where the middle of the panel is when it is open.
            /// </summary>
            public float PanelMiddle => GapHeight + HeadHeight + panel_top + ScorePanel.HEIGHT * PanelScale / 2;

            /// <summary>
            /// How much of the panel has dropped down, from 0 to 1.
            /// </summary>
            public float PanelShown => dropdown.Height / ScorePanel.HEIGHT;

            /// <summary>
            /// The same for when it is not opening or closing any more.
            /// </summary>
            public float FinalPanelShown => panelShown ? 1 : 0;

            public float CurrentHeight => GapHeight + HeadHeight + PanelShown * PanelHeight;

            public float FinalHeight => GapHeight + HeadHeight + FinalPanelShown * PanelHeight;

            public ColourInfo HeadColour
            {
                set => head.Colour = value;
            }

            private readonly BeatmapLeaderboardScore.HighlightType? highlight;
            private readonly int? totalScores;
            private readonly bool boxed;

            private readonly Container head;
            private readonly Container rowContainer;
            private BeatmapLeaderboardScore row = null!;
            private readonly OsuSpriteText? title;
            private readonly Container dropdown;
            private readonly Container dots;

            private bool panelShown;
            private bool rowCreated;
            private int? shownRank;

            public Entry(ScoreInfo score, BeatmapLeaderboardScore.HighlightType? highlight, int? totalScores, bool boxed)
            {
                Score = score;

                this.highlight = highlight;
                this.totalScores = totalScores;
                this.boxed = boxed;

                RelativeSizeAxes = Axes.X;

                InternalChildren = new Drawable[]
                {
                    dots = new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = gap_height,
                        Alpha = 0,
                        ChildrenEnumerable = Enumerable.Range(-1, 3).Select(i => new Circle
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            Size = new Vector2(6),
                            Y = i * 30,
                        }),
                    },
                    dropdown = new Container { RelativeSizeAxes = Axes.X, Masking = true },
                    head = new Container
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Height = HeadHeight,
                    },
                };

                rowContainer = new Container { RelativeSizeAxes = Axes.X, Height = row_height };

                if (!boxed)
                {
                    head.Child = rowContainer;
                    return;
                }

                head.Masking = true;
                head.CornerRadius = 10;
                rowContainer.Margin = new MarginPadding { Top = 20 };

                head.Children = new Drawable[]
                {
                    new BoxBackground { RelativeSizeAxes = Axes.Both },
                    new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Padding = new MarginPadding { Vertical = 5, Horizontal = 10 },
                        Children = new Drawable[]
                        {
                            title = new OsuSpriteText { Font = OsuFont.Style.Caption1.With(weight: FontWeight.SemiBold) },
                            rowContainer,
                        },
                    },
                };
            }

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                if (title != null)
                    title.Colour = colourProvider.Content2;

                ShowRank();
            }

            /// <summary>
            /// Brings the row up to date with the position of the score, which may only be known after others were loaded.
            /// </summary>
            public void ShowRank()
            {
                if (rowCreated && shownRank == Score.Position)
                    return;

                rowCreated = true;
                shownRank = Score.Position;

                rowContainer.Child = row = new BeatmapLeaderboardScore(Score, sheared: false)
                {
                    Rank = Score.Position,
                    Highlight = highlight,
                    Action = () => Clicked?.Invoke(this),
                    ShowReplay = ShowReplay,
                    // There is nothing here to use the mods of a score for.
                    IsValidMod = _ => false,
                };

                updateTooltip();

                if (title != null)
                {
                    title.Text = totalScores != null && Score.Position != null
                        ? BeatmapLeaderboardWedgeStrings.PersonalBestWithPosition(Score.Position.Value, totalScores.Value)
                        : BeatmapLeaderboardWedgeStrings.PersonalBest;
                }
            }

            public void ShowPanel(bool withFlair)
            {
                panelShown = true;
                updateTooltip();

                if (Panel == null)
                {
                    dropdown.Add(Panel = new ScorePanel(Score, withFlair));
                }
                else
                    Panel.PlayFocusSample();

                resize(ScorePanel.HEIGHT);
            }

            public void HidePanel()
            {
                panelShown = false;
                updateTooltip();
                resize(0);
            }

            /// <summary>
            /// It would be over the panel, which has all of it.
            /// </summary>
            private void updateTooltip() => row.ShowTooltip = !panelShown;

            private void resize(float height)
            {
                dropdown.FadeIn();
                dropdown.ResizeHeightTo(height, reveal_duration, reveal_easing).Then().FadeTo(panelShown ? 1 : 0);
            }

            protected override void Update()
            {
                base.Update();

                head.Y = dots.Alpha > 0 ? gap_height : 0;
                dropdown.Y = head.Y + head.Height + panel_top;
                Height = CurrentHeight;
            }

            /// <summary>
            /// Lets the right clicks through to the menu container around the list, which the background would take.
            /// </summary>
            private partial class BoxBackground : Container
            {
                public override bool PropagatePositionalInputSubTree => false;

                public BoxBackground()
                {
                    Child = new WedgeBackground();
                }
            }
        }
    }
}

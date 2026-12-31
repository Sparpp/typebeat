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
using osu.Framework.Graphics.Primitives;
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
    /// Song select's leaderboard on the results screen. A click on a row shows that score's <see cref="ScoreDetails"/> instead of the list.
    /// </summary>
    public partial class ResultsLeaderboard : CompositeDrawable
    {
        /// <summary>
        /// How many scores are listed from the top. One from further down comes after a gap.
        /// </summary>
        public const int MAX_ROWS = 50;

        private const float edge_padding = 15;

        private const float row_height = BeatmapLeaderboardScore.HEIGHT;
        private const float row_pitch = row_height + BeatmapLeaderboardWedge.SPACING_BETWEEN_SCORES;

        /// <summary>
        /// The length over which scores fade out towards the bottom of the list, where the rest of them are cut off.
        /// </summary>
        private const float bottom_fade_length = row_height / 2;

        /// <summary>
        /// The time between two of the sounds of a scroll, so that they stay apart where rows fly by.
        /// </summary>
        private const double scroll_sound_interval = 30;

        /// <summary>
        /// The score the screen is about, or the one whose details are shown.
        /// </summary>
        public readonly Bindable<ScoreInfo?> SelectedScore = new Bindable<ScoreInfo?>();

        /// <summary>
        /// Shows the replay of a score, from its row's context menu.
        /// </summary>
        public Action<ScoreInfo>? ShowReplay;

        /// <summary>
        /// Called when the details of the user's play start to build up in the middle of the screen, with the place on the screen they are going to come out of.
        /// </summary>
        public Action<Vector2>? DetailsBuildingUp;

        /// <summary>
        /// Called when the list comes back after a score's details.
        /// </summary>
        public Action? DetailsDismissed;

        /// <summary>
        /// The local user's best score and how many scores there are, for its title where it comes after the gap.
        /// </summary>
        public (ScoreInfo Score, int TotalScores)? PersonalBest { get; set; }

        /// <summary>
        /// Whether scores are on show and settled, and the user can scroll them.
        /// </summary>
        public bool IsSettled => presented && !introPending && motion == null && entries.Count > 0 && !detailsShown;

        /// <summary>
        /// Whether everything that happens on its own after <see cref="Present"/> is over.
        /// </summary>
        public bool IsAtRest => presented && !introPending && motion == null && (!detailsShown || ShownDetails?.IsAtRest == true);

        public bool IsScrolledToStart => IsSettled && scroll.ScrollableExtent > 0 && scroll.Current <= 100;

        public bool IsScrolledToEnd => IsSettled && scroll.ScrollableExtent > 0 && scroll.IsScrolledToEnd(100);

        public bool IsEmpty => scores.Count == 0;

        /// <summary>
        /// The scores, from the best one down.
        /// </summary>
        public IReadOnlyList<ScoreInfo> Scores => scores;

        /// <summary>
        /// The details that are shown instead of the list.
        /// </summary>
        public ScoreDetails? ShownDetails => detailsShown ? detailed?.Details : null;

        private List<ScoreInfo> scores = new List<ScoreInfo>();
        private List<Entry> entries = new List<Entry>();

        private ScoreInfo? focus;

        /// <summary>
        /// The play the user has just made. Theirs without an account too.
        /// </summary>
        private ScoreInfo? ownScore;

        private bool presented;
        private bool introPending;
        private bool entriesLoading;
        private ScheduledDelegate? introDelegate;

        private MotionBlurContainer blur = null!;
        private ResultsScrollContainer scroll = null!;
        private EntryContainer content = null!;
        private Container<ScoreDetails> detailsContainer = null!;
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
                            UserScrolled = () =>
                            {
                                stopMotion();
                                dismissDetails();
                            },
                            Child = content = new EntryContainer
                            {
                                Anchor = Anchor.TopCentre,
                                Origin = Anchor.TopCentre,
                            },
                        },
                    },
                },
                detailsContainer = new Container<ScoreDetails> { RelativeSizeAxes = Axes.Both },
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
        /// <param name="scrollToScore">Whether the user has just made the score, so that the list starts at the top and scrolls down to it. Otherwise, it starts there.</param>
        /// <param name="showDetails">Whether the score's details take the place of the list once that has got to it.</param>
        public void Present(ScoreInfo? score, bool scrollToScore, bool showDetails)
        {
            if (presented)
                return;

            presented = true;
            introPending = true;
            focus = score;
            ownScore = scrollToScore ? score : null;
            loading.Hide();

            addEntries(() => playIntro(scrollToScore, showDetails));
        }

        /// <summary>
        /// Shows the details of a score right away, with no need for the other scores to be there yet. The list is behind them, for when the user goes back to it.
        /// </summary>
        public void PresentDetails(ScoreInfo score)
        {
            if (presented)
                return;

            presented = true;
            introPending = true;
            focus = score;
            loading.Hide();

            addEntries(() => showDetails(entries.Single(e => e.Score == score), false, false));
        }

        private void addEntries(Action? onLoaded)
        {
            // Those that come in meanwhile get their turn after that.
            if (entriesLoading)
                return;

            entriesLoading = true;

            // A score that has been on its own so far may turn out to be the user's best from further down, which has a box around it.
            var outdated = detailed?.IsBoxed == false && isBoxed(detailed.Score) ? detailed : null;
            var missing = scores.Where(s => s == outdated?.Score || entries.All(e => e.Score != s)).Select(createEntry).ToArray();

            LoadComponentsAsync(missing, loaded =>
            {
                entriesLoading = false;

                if (outdated != null)
                    replaceEntry(outdated, loaded.Single(e => e.Score == outdated.Score));

                // What is at the top of the view stays there when something comes in above it.
                float before = (float)scroll.Current;
                var anchor = onLoaded == null ? entries.FirstOrDefault(e => topOf(e) + e.TotalHeight > before) : null;
                float anchorBefore = anchor == null ? 0 : topOf(anchor);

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

                    if (detailsShown)
                        // Nothing of the list shows, and the score is in the middle when it comes back.
                        scroll.InstantScrollTarget = scrollTargetOf(detailed!);
                    else if (anchor != null)
                    {
                        float moved = topOf(anchor) - anchorBefore;

                        if (motion != null)
                            motion = motion with { From = motion.From + moved, To = motion.To + moved };
                        else if (moved != 0)
                            scroll.InstantScrollTarget = before + moved;
                    }
                }

                if (scores.Any(s => entries.All(e => e.Score != s)))
                    addEntries(null);
            }, loadCancellation.Token);
        }

        private void replaceEntry(Entry entry, Entry replacement)
        {
            replacement.Details = entry.Details;

            if (detailed == entry)
                detailed = replacement;

            if (returnedTo == entry)
                returnedTo = replacement;

            entries.Remove(entry);
            content.Remove(entry, true);
        }

        private bool isBoxed(ScoreInfo score) => PersonalBest?.Score == score && scores.IndexOf(score) >= MAX_ROWS;

        private Entry createEntry(ScoreInfo score)
        {
            BeatmapLeaderboardScore.HighlightType? highlight = null;

            if (score == ownScore || (score.UserID > 1 && score.UserID == api.LocalUser.Value.OnlineID))
                highlight = BeatmapLeaderboardScore.HighlightType.Own;
            else if (api.LocalUserState.Friends.Any(r => r.TargetID == score.UserID))
                highlight = BeatmapLeaderboardScore.HighlightType.Friend;

            bool boxed = isBoxed(score);

            return new Entry(score, highlight, boxed ? PersonalBest?.TotalScores : null, boxed)
            {
                Clicked = e => showDetails(e, false, true),
                ShowReplay = ShowReplay,
            };
        }

        #region Intro

        private void playIntro(bool scrollToScore, bool showDetailsOfScore)
        {
            updateLayout();

            var target = entries.FirstOrDefault(e => e.Score == focus);
            double start = 0;

            if (target != null && !scrollToScore)
                scroll.InstantScrollTarget = start = scrollTargetOf(target);

            // All of it is there by the time it shows.
            if (target != null && showDetailsOfScore)
                loadDetails(target);

            double delay = 200;
            int visible = 0;

            foreach (var e in entries)
            {
                float top = topOf(e);
                bool inView = top + e.TotalHeight > start && top < start + viewHeight;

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

                if (target == null)
                    return;

                // Not if the user does something else before the scroll has got to it.
                Action? landed = showDetailsOfScore ? () => showDetails(target, true, true) : null;

                if (scrollToScore)
                    scrollTo(target, landed);
                else
                    landed?.Invoke();
            }, delay + 30 * visible + 300 + pause);
        }

        private void scrollTo(Entry target, Action? landed)
        {
            float to = scrollTargetOf(target);
            float distance = to - (float)scroll.Current;

            // Already at the middle or above it.
            if (distance <= 1)
            {
                landed?.Invoke();
                return;
            }

            bool inView = topOf(target) + target.TotalHeight <= scroll.Current + viewHeight;

            if (inView)
                move(to, 800 + distance * 1.5, false, landed);
            else
                move(to, Math.Min(1900, 900 + distance * 0.45), true, landed);
        }

        #endregion

        #region Details

        // The score whose details are shown, or were the last to be.
        private Entry? detailed;
        private bool detailsShown;

        // Since when they are waited for, and whether they build up. Null once they appear.
        private (double Since, bool BuildUp, bool FromRow)? detailsPending;

        // How much there is to see of the other scores, and how far they are past the edges of the view, which they come back from.
        private readonly BindableFloat othersShown = new BindableFloat(1);
        private readonly BindableFloat othersAway = new BindableFloat();

        // The score they come back around.
        private Entry? returnedTo;

        /// <summary>
        /// Shows the details of a score instead of the list, or the list again.
        /// </summary>
        public void ToggleDetails(ScoreInfo score)
        {
            if (detailsShown)
                dismissDetails();
            else
                ShowDetails(score);
        }

        /// <summary>
        /// Shows the details of a score instead of the list.
        /// </summary>
        public void ShowDetails(ScoreInfo score)
        {
            if (entries.FirstOrDefault(e => e.Score == score) is Entry entry)
                showDetails(entry, false, true);
        }

        /// <param name="entry">The entry of the score.</param>
        /// <param name="buildUp">Whether they take a moment to come out. Otherwise, they are there right away.</param>
        /// <param name="fromRow">Whether the picture comes out of its row, if that shows.</param>
        private void showDetails(Entry entry, bool buildUp, bool fromRow)
        {
            if (detailsShown && detailed == entry)
                return;

            stopMotion();

            // From the details of one score straight to those of another, the list does not show.
            fromRow &= !detailsShown;

            detailed = entry;
            detailsShown = true;
            detailsPending = (Time.Current, buildUp, fromRow);
            SelectedScore.Value = entry.Score;

            // The rows are still there, for the list to be scrolled.
            content.BlockHover = true;

            float top = topOf(entry) + entry.GapHeight - (float)scroll.Current;

            // For the score to be there when the list comes back.
            if (!fromRow || top < 0 || top + entry.HeadHeight > viewHeight)
            {
                scroll.InstantScrollTarget = scrollTargetOf(entry);
                this.TransformBindableTo(othersShown, 0);
            }

            loadDetails(entry);
        }

        private void loadDetails(Entry entry)
        {
            if (entry.Details == null)
            {
                var details = entry.Details = new ScoreDetails(entry.Score, () => entries.First(e => e.Score == entry.Score).PictureScreenSpaceQuad) { Dismissed = dismissDetails };
                details.BuildingUp = () => DetailsBuildingUp?.Invoke(details.ScreenSpaceMiddle);

                LoadComponentAsync(details, detailsContainer.Add, loadCancellation.Token);
            }
        }

        private void updatePendingDetails()
        {
            if (detailsPending is not var (since, buildUp, fromRow) || detailed?.Details is not ScoreDetails details)
                return;

            // The picture is mostly there at once, as the row has it too.
            if (!details.IsLoaded || (!details.HasPicture && Time.Current - since < 100))
                return;

            detailsPending = null;
            vanishOtherDetails();
            details.Appear(buildUp, fromRow);
            this.TransformBindableTo(othersShown, 0, buildUp ? 250 : 120);
        }

        /// <summary>
        /// Hides the details of any other score, which stay until there is something to take their place.
        /// </summary>
        private void vanishOtherDetails()
        {
            foreach (var details in detailsContainer)
            {
                if (details != detailed?.Details)
                    details.Vanish();
            }
        }

        /// <summary>
        /// Puts the shown details back into their row. The rows above it come back from the top of the view, and those below from the bottom.
        /// </summary>
        private void dismissDetails()
        {
            if (!detailsShown)
                return;

            detailsShown = false;
            detailsPending = null;
            detailed?.Details?.Return();
            vanishOtherDetails();
            SelectedScore.Value = focus ?? SelectedScore.Value;
            content.BlockHover = false;

            // Not if they have not gone yet.
            if (othersShown.Value > 0.01f)
                this.TransformBindableTo(othersShown, 1, 150, Easing.OutQuint);
            else
            {
                returnedTo = detailed;
                this.TransformBindableTo(othersShown, 1);
                this.TransformBindableTo(othersAway, 1).TransformBindableTo(othersAway, 0, 500, Easing.OutQuint);
            }

            DetailsDismissed?.Invoke();
        }

        protected override bool OnKeyDown(KeyDownEvent e)
        {
            if (detailsShown && detailed != null && (e.Key == Key.Left || e.Key == Key.Right))
            {
                var next = entries.ElementAtOrDefault(entries.IndexOf(detailed) + (e.Key == Key.Left ? -1 : 1));

                if (next != null)
                    showDetails(next, false, true);

                return true;
            }

            return base.OnKeyDown(e);
        }

        #endregion

        #region Layout

        private float viewHeight => scroll.DrawHeight;

        /// <summary>
        /// Where an entry starts in the list.
        /// </summary>
        private float topOf(Entry entry) => edge_padding + entries.TakeWhile(e => e != entry).Sum(e => e.TotalHeight + BeatmapLeaderboardWedge.SPACING_BETWEEN_SCORES);

        private float contentHeight()
        {
            if (entries.Count == 0)
                return 0;

            float height = topOf(entries[^1]) + entries[^1].TotalHeight + edge_padding;

            // Room under the list for the user's score to get to the middle.
            // Nothing after a gap needs it: that is the end of the list.
            if (entries.FirstOrDefault(e => e.Score == focus) is { HasGap: false } focused)
                height = Math.Max(height, topOf(focused) + focused.HeadHeight / 2 + viewHeight / 2);

            return height;
        }

        /// <summary>
        /// Where to scroll for an entry's row to be in the middle, as far as the list goes.
        /// </summary>
        private float scrollTargetOf(Entry entry)
            => Math.Clamp(topOf(entry) + entry.GapHeight + entry.HeadHeight / 2 - viewHeight / 2, 0, Math.Max(0, contentHeight() - viewHeight));

        private void updateLayout()
        {
            content.Width = SongSelect.LeaderboardWidthFor(DrawWidth);
            content.Height = contentHeight();

            float above = 0, below = 0;

            // Just out of the view, from the row that they come back around.
            if (returnedTo != null)
            {
                float top = topOf(returnedTo) + returnedTo.GapHeight - (float)scroll.Current;

                above = -othersAway.Value * Math.Max(0, top);
                below = othersAway.Value * Math.Max(0, viewHeight - top - returnedTo.HeadHeight);
            }

            float y = edge_padding;
            bool isAbove = returnedTo != null;

            foreach (var e in entries)
            {
                bool isInPlace = e == returnedTo;

                if (isInPlace)
                    isAbove = false;

                e.Y = y + (isInPlace ? 0 : isAbove ? above : below);
                e.GapOffset = isInPlace ? above : 0;
                e.RowAlpha = e == detailed && detailsPending?.FromRow != false ? 1 : othersShown.Value;
                e.SurroundingsAlpha = othersShown.Value;

                y += e.TotalHeight + BeatmapLeaderboardWedge.SPACING_BETWEEN_SCORES;
            }
        }

        private void updateBottomFade()
        {
            if (entries.Count == 0)
                return;

            float viewBottom = (float)scroll.Current + viewHeight;
            float fadeTop = viewBottom - bottom_fade_length;
            float lastBottom = entries[^1].Y + entries[^1].TotalHeight;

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

        private record Motion(double Start, double Duration, float From, float To, bool Blurred, Action? Completed);

        private Motion? motion;
        private float lastPosition;
        private int lastRow;
        private double lastSoundTime;

        private void move(float to, double duration, bool blurred, Action? completed)
        {
            stopMotion();

            motion = new Motion(Time.Current, duration, (float)scroll.Current, to, blurred, completed);
            lastPosition = motion.From;
            lastRow = rowInMiddle(motion.From);

            // Rows going by under the mouse are not hovered.
            content.BlockHover = true;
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
            float position = (float)Interpolation.ValueAt(progress, motion.From, motion.To, 0, 1, Easing.InOutCubic);

            scroll.ScrollTo(position, false);

            if (motion.Blurred && Time.Elapsed > 0)
                // The way of a sixtieth of a second, whatever the frame rate.
                blur.Strength = Math.Abs(position - lastPosition) / (float)Time.Elapsed * (1000f / 60);

            int row = rowInMiddle(position);

            if (row != lastRow && Time.Current - lastSoundTime >= scroll_sound_interval)
            {
                SamplePlaybackHelper.PlayWithRandomPitch(hoverSample, 0.02);
                lastRow = row;
                lastSoundTime = Time.Current;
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
            updatePendingDetails();
            updateLayout();
        }

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();
            updateBottomFade();

            foreach (var e in entries)
                e.FollowPicture();
        }

        protected override void Dispose(bool isDisposing)
        {
            loadCancellation.Cancel();
            base.Dispose(isDisposing);
        }

        private partial class EntryContainer : Container<Entry>
        {
            public bool BlockHover;

            public override bool PropagatePositionalInputSubTree => !BlockHover && base.PropagatePositionalInputSubTree;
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
        /// A row, with what comes before it.
        /// </summary>
        private partial class Entry : CompositeDrawable
        {
            private const float gap_height = 116;

            /// <summary>
            /// Room for the text and the score under it, with 5 to spare above and below, as in song select.
            /// </summary>
            private const float box_height = 80;

            public readonly ScoreInfo Score;

            public Action<Entry>? Clicked;
            public Action<ScoreInfo>? ShowReplay;

            /// <summary>
            /// The details of the score, once they have been asked for.
            /// </summary>
            public ScoreDetails? Details;

            /// <summary>
            /// Whether there are other scores between this and the one before, which the list leaves out.
            /// </summary>
            public bool HasGap;

            public float GapHeight => HasGap ? gap_height : 0;

            public bool IsBoxed => box != null;

            public float HeadHeight => box == null ? row_height : box_height;

            public float TotalHeight => GapHeight + HeadHeight;

            public ColourInfo HeadColour
            {
                set => head.Colour = value;
            }

            public float RowAlpha
            {
                set => rowArea.Alpha = value;
            }

            /// <summary>
            /// How much there is to see of what is around the row.
            /// </summary>
            public float SurroundingsAlpha { get; set; }

            /// <summary>
            /// How far what stands for the scores that are left out is from its place.
            /// </summary>
            public float GapOffset
            {
                set => dots.Y = value;
            }

            /// <summary>
            /// Where the player's picture is on the screen, or would be if it was not on its way.
            /// </summary>
            public Quad PictureScreenSpaceQuad
            {
                get
                {
                    // A new row has no size yet, and the one before it had the picture in the same place.
                    if (row.Picture?.DrawWidth > 0)
                        pictureArea = new RectangleF(row.Picture.ToSpaceOfOtherDrawable(Vector2.Zero, row), row.Picture.DrawSize);

                    return rowArea.ToScreenSpace(pictureArea);
                }
            }

            private RectangleF pictureArea = new RectangleF(0, 0, row_height, row_height);

            private readonly BeatmapLeaderboardScore.HighlightType? highlight;
            private readonly int? totalScores;

            private readonly Container dots;
            private readonly Container head;
            private readonly Container? box;
            private readonly OsuSpriteText? title;

            // The place of the row, what there is to see of it, and all of it.
            private readonly Container rowArea;
            private readonly Container rowMask;
            private readonly Container rowContainer;
            private BeatmapLeaderboardScore row = null!;

            private bool rowCreated;
            private int? shownRank;

            public Entry(ScoreInfo score, BeatmapLeaderboardScore.HighlightType? highlight, int? totalScores, bool boxed)
            {
                Score = score;

                this.highlight = highlight;
                this.totalScores = totalScores;

                RelativeSizeAxes = Axes.X;

                InternalChildren = new Drawable[]
                {
                    dots = new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = gap_height,
                        ChildrenEnumerable = Enumerable.Range(-1, 3).Select(i => new Circle
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            Size = new Vector2(6),
                            Y = i * 30,
                        }),
                    },
                    head = new Container { RelativeSizeAxes = Axes.X },
                };

                if (boxed)
                {
                    head.Add(box = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = 10,
                        Children = new Drawable[]
                        {
                            new BoxBackground { RelativeSizeAxes = Axes.Both },
                            title = new OsuSpriteText
                            {
                                Position = new Vector2(10, 5),
                                Font = OsuFont.Style.Caption1.With(weight: FontWeight.SemiBold),
                            },
                        },
                    });
                }

                head.Add(new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Height = row_height,
                    Y = boxed ? 25 : 0,
                    Padding = new MarginPadding { Horizontal = boxed ? 10 : 0 },
                    Child = rowArea = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Child = rowMask = new Container
                        {
                            Height = row_height,
                            CornerRadius = 10,
                            // For the picture's place in it.
                            AlwaysPresent = true,
                            Child = rowContainer = new Container { Height = row_height },
                        },
                    },
                });

                head.Height = HeadHeight;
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

                if (title != null)
                {
                    title.Text = totalScores != null && Score.Position != null
                        ? BeatmapLeaderboardWedgeStrings.PersonalBestWithPosition(Score.Position.Value, totalScores.Value)
                        : BeatmapLeaderboardWedgeStrings.PersonalBest;
                }
            }

            /// <summary>
            /// Takes the row away from its right end as the player's picture leaves it for the details, and goes up or down along with that.
            /// </summary>
            public void FollowPicture()
            {
                float closed = Details?.PictureProgress ?? 0;

                dots.Alpha = HasGap ? SurroundingsAlpha : 0;

                if (box != null)
                    box.Alpha = SurroundingsAlpha * (1 - closed);

                rowMask.Masking = closed > 0;
                rowMask.Y = closed > 0 ? rowArea.ToLocalSpace(Details!.PictureScreenSpaceCentre).Y - row_height / 2 : 0;
                rowMask.Width = rowArea.DrawWidth * (1 - closed);
                // The smooth edge of a mask shows even where there is nothing in it.
                rowMask.Alpha = closed < 1 ? 1 : 0;
                rowContainer.Width = rowArea.DrawWidth;

                if (row.Picture != null)
                {
                    // Its place in the row stays free.
                    row.Picture.AlwaysPresent = true;
                    row.Picture.Alpha = closed > 0 ? 0 : 1;
                }
            }

            protected override void Update()
            {
                base.Update();

                head.Y = GapHeight;
                Height = TotalHeight;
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

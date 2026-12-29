// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Input.Events;
using osu.Framework.Localisation;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Select;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// The review tray dropped from the editor's top bar. Everyone sees the same list: the reviews of this version and
    /// of earlier ones, the player's own among them marked as theirs, and for the owner the reviews they hid (with
    /// ways to hide and unhide on the rows). Picking a row shows that review's flags and goes to the first of them.
    /// Anyone but the owner also gets a small block above the list for writing their own review (start, continue,
    /// submit, stop, delete). Below the list, whether flags the owner has answered are shown too (they are left out
    /// by default, so what shows is what is still open).
    /// </summary>
    /// <remarks>
    /// The tray only reads the session and asks it to act; the session posts every outcome itself.
    /// </remarks>
    public partial class ReviewTrayPopover : OsuPopover
    {
        private const float tray_width = 380;
        private const float max_height = 520;
        private const float button_height = 30;

        [Resolved]
        private EditorReviewSession session { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private Editor? editor { get; set; }

        [Resolved]
        private IDialogOverlay? dialogOverlay { get; set; }

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        [Resolved]
        private OsuColour colours { get; set; } = null!;

        private OsuScrollContainer scroll = null!;
        private FillFlowContainer content = null!;

        /// <summary>
        /// Whether flags the owner has answered are shown, kept out of the rebuilt list so it is not remade by its own
        /// change.
        /// </summary>
        internal OsuCheckbox ShowAnsweredToggle { get; private set; } = null!;

        private readonly List<LocalisableString> messages = new List<LocalisableString>();

        private int shownRevision = -1;
        private bool shownBusy;
        private APIState shownApiState;

        /// <summary>
        /// Unsent flags the session dropped while this tray was showing, said once.
        /// </summary>
        private int discardedDrafts;

        private bool earlierExpanded;
        private bool hiddenExpanded;

        /// <summary>
        /// The headings and lines of text the tray shows now, in order, for tests.
        /// </summary>
        internal IReadOnlyList<LocalisableString> Messages => messages;

        /// <summary>
        /// Whether the tray shows the session as it is now, for tests.
        /// </summary>
        internal bool UpToDate => !needsRebuild;

        public ReviewTrayPopover()
            : base(false)
        {
            Content.Padding = new MarginPadding(12);
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            Child = new FillFlowContainer
            {
                Width = tray_width,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 10),
                Children = new Drawable[]
                {
                    scroll = new OsuScrollContainer
                    {
                        RelativeSizeAxes = Axes.X,
                        ScrollbarOverlapsContent = false,
                        Child = content = new FillFlowContainer
                        {
                            RelativeSizeAxes = Axes.X,
                            AutoSizeAxes = Axes.Y,
                            Direction = FillDirection.Vertical,
                            Spacing = new Vector2(0, 6),
                        },
                    },
                    ShowAnsweredToggle = new OsuCheckbox
                    {
                        LabelText = EditorReviewStrings.ShowAnsweredFlags,
                        Current = { BindTarget = session.ShowAnswered },
                        Alpha = 0,
                    },
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            ScheduleAfterChildren(() => GetContainingFocusManager()?.ChangeFocus(this));
        }

        protected override void PopIn()
        {
            discardedDrafts = 0;
            shownRevision = -1;
            base.PopIn();
        }

        protected override void Update()
        {
            base.Update();

            if (needsRebuild)
                rebuild();

            scroll.Height = Math.Min(content.DrawHeight, max_height);
        }

        /// <summary>
        /// The name a review goes by: its author's.
        /// </summary>
        public static LocalisableString AuthorName(APIMapReview? review)
        {
            string? name = review?.User?.Username;
            return string.IsNullOrEmpty(name) ? EditorReviewStrings.UnknownPlayer : name;
        }

        private bool needsRebuild => session.Revision != shownRevision || session.IsBusy.Value != shownBusy || api.State.Value != shownApiState;

        private long localUserId => api.LocalUser.Value.OnlineID;

        private bool signedIn => api.State.Value != APIState.Offline && localUserId > APIUser.SYSTEM_USER_ID;

        private void rebuild()
        {
            shownRevision = session.Revision;
            shownBusy = session.IsBusy.Value;
            shownApiState = api.State.Value;

            // Read only while showing, so a count is never spent on a tray that is fading away.
            if (State.Value == Visibility.Visible)
                discardedDrafts += session.DiscardedDraftCount;

            content.Clear();
            messages.Clear();

            // Answered flags can only be in a review, so there is nothing to bring back before there is one.
            ShowAnsweredToggle.Alpha = session.List?.Reviews.Count > 0 ? 1 : 0;

            if (!signedIn)
                addText(EditorReviewStrings.SignInToSeeReviews);

            switch (session.FetchState.Value)
            {
                case ReviewFetchState.Loading:
                    addText(EditorReviewStrings.LoadingReviews);
                    break;

                case ReviewFetchState.Failed:
                    addText(session.FailureMessage ?? EditorReviewStrings.ReviewsUnavailable.ToString());
                    break;
            }

            var list = session.List;

            if (list == null)
                return;

            bool isOwner = session.IsOwner;

            if (session.WorksOnMap && !list.Reviewable)
                addText(EditorReviewStrings.NotReviewable);

            // The owner and collaborators cannot review their own map, so only everyone else gets the block for writing one.
            // Their review itself is listed below like anyone else's.
            if (!session.WorksOnMap)
                addOwnReview(list, list.Reviews.Find(r => r.UserId == localUserId && r.Current));

            var current = list.Reviews.Where(r => r.Current && !r.Hidden).ToList();
            var earlier = list.Reviews.Where(r => !r.Current && !r.Hidden).OrderByDescending(r => r.VersionNo).ToList();
            var hidden = isOwner ? list.Reviews.Where(r => r.Hidden).ToList() : new List<APIMapReview>();

            if (current.Count > 0)
            {
                addHeader(EditorReviewStrings.ThisVersion);

                foreach (var review in current)
                    addRow(review, ReviewTraySection.ThisVersion);
            }

            if (earlier.Count > 0)
            {
                content.Add(new SectionToggle(EditorReviewStrings.EarlierVersions(earlier.Count), earlierExpanded, () =>
                {
                    earlierExpanded = !earlierExpanded;
                    shownRevision = -1;
                }));

                if (earlierExpanded)
                {
                    foreach (var review in earlier)
                        addRow(review, ReviewTraySection.EarlierVersions);
                }
            }

            if (hidden.Count > 0)
            {
                content.Add(new SectionToggle(EditorReviewStrings.HiddenReviews(hidden.Count), hiddenExpanded, () =>
                {
                    hiddenExpanded = !hiddenExpanded;
                    shownRevision = -1;
                }));

                if (hiddenExpanded)
                {
                    foreach (var review in hidden)
                        addRow(review, ReviewTraySection.Hidden);
                }
            }

            if (current.Count == 0 && earlier.Count == 0 && hidden.Count == 0)
                addText(EditorReviewStrings.NoReviewsYet);
        }

        #region Your review

        /// <summary>
        /// The block for writing the player's own review (<paramref name="own"/>, their review of this version once
        /// they have sent one): what they can do with it now, and what is stopping them. What the review holds is on its
        /// row in the list below, so the block only adds what no row shows (the flags not yet sent). When their copy differs
        /// from the upload it says so, and the review happens on the uploaded map while their copy is left as it is; their
        /// changes can also be converted into flags.
        /// </summary>
        private void addOwnReview(APIMapReviewList list, APIMapReview? own)
        {
            addHeader(EditorReviewStrings.YourReview);

            bool busy = session.IsBusy.Value;

            if (session.Mode.Value == ReviewSessionMode.Placing)
            {
                if (session.OnReviewCopy || session.ReturningToOwnCopy)
                    addText(EditorReviewStrings.ReviewingUploadedMap(session.ReviewCopyVersion));

                addUnsentCount();
                addButton(EditorReviewStrings.SubmitReview, session.Submit, enabled: !busy && session.UnsentCount > 0);
                addButton(EditorReviewStrings.StopReviewing, session.StopPlacing, enabled: !session.ReturningToOwnCopy);
                addDeleteOwn(own, busy);
            }
            else if (!list.Reviewable)
            {
                addText(EditorReviewStrings.NotReviewable);

                if (session.UnsentCount > 0)
                {
                    addText(EditorReviewStrings.UnsentKept);
                    addUnsentCount();
                }
            }
            else if (session.FetchState.Value == ReviewFetchState.Loading)
            {
                // The refresh every opening starts: the loading line above already says why nothing can start yet.
                addUnsentCount();
            }
            else if (session.PlacingBlocker is string blocker)
            {
                addText(blocker);
                addUnsentCount();
            }
            else
            {
                var local = session.LocalCopyResult;
                bool started = own != null || session.UnsentCount > 0;

                switch (local.State)
                {
                    case ReviewLocalCopy.UnsavedChanges:
                    case ReviewLocalCopy.Changed:
                        addText(EditorReviewStrings.LocalCopyDiffers);
                        addChangesBase(local);
                        addUnsentCount();
                        addStart(started, viaCopy: local.State == ReviewLocalCopy.Changed);
                        addConvert(olderBase: local.Base == ReviewChangesBase.Older);
                        addButton(EditorReviewStrings.DiscardChanges, () => discardLocalChanges(local.State), enabled: !copyInProgress && !session.IsConverting, dangerous: true);
                        break;

                    case ReviewLocalCopy.Outdated:
                        // Unsaved edits on an older version can still be converted, warned that they started there.
                        bool unsaved = session.HasUnsavedEdits;

                        addText(EditorReviewStrings.OlderVersion);

                        if (unsaved)
                            addSubline(local.OlderVersion is int from ? EditorReviewStrings.ChangesFromOlderVersion(from) : EditorReviewStrings.ChangesFromOlderVersionUnnumbered);

                        addUnsentCount();
                        addStart(started, viaCopy: true);

                        if (unsaved)
                            addConvert(olderBase: true);

                        addButton(EditorReviewStrings.UpdateMyCopy, updateMyCopy, enabled: !copyInProgress && !session.IsConverting);
                        break;

                    default:
                        if (started)
                            addUnsentCount();

                        addStart(started, viaCopy: false);
                        break;
                }

                addDeleteOwn(own, busy);
            }

            if (discardedDrafts > 0)
                addText(EditorReviewStrings.DiscardedDrafts(discardedDrafts));
        }

        /// <summary>
        /// Whether the review copy is being made, so starting another way would race it.
        /// </summary>
        private bool copyInProgress => session.CopyState.Value.Phase is ReviewCopyPhase.Fetching or ReviewCopyPhase.Building;

        /// <summary>
        /// Start (or continue) the review. When it happens on the review copy (<paramref name="viaCopy"/>): while the uploaded
        /// map is being fetched for it, how far that has got and a way to stop; when that failed, why and a way to try again.
        /// </summary>
        private void addStart(bool started, bool viaCopy)
        {
            var copy = session.CopyState.Value;

            switch (viaCopy ? copy.Phase : ReviewCopyPhase.Idle)
            {
                case ReviewCopyPhase.Fetching:
                case ReviewCopyPhase.Building:
                    addText(session.CopyProgressPercent is int percent ? EditorReviewStrings.FetchingUploadedMapProgress(percent) : EditorReviewStrings.FetchingUploadedMap);
                    addButton(EditorReviewStrings.CancelFetch, session.CancelReviewCopy);
                    return;

                case ReviewCopyPhase.Failed:
                    addText(copy.Message ?? ReviewCopyStrings.FetchFailed.ToString());
                    addButton(EditorReviewStrings.TryAgain, startReview, enabled: !session.IsConverting);
                    return;
            }

            addButton(started ? EditorReviewStrings.ContinueReview : EditorReviewStrings.StartReview, startReview, enabled: !session.IsConverting);
        }

        /// <summary>
        /// "Convert local changes to review", between starting a review and discarding the changes: the player's changes become
        /// unsent flags on the upload. When they started from an older version it asks first, since the mapper's changes since
        /// would be flagged too, the other way round. Not while a write is in flight: a submission's answer is what moves the
        /// flags it sends into the sent review, so a conversion waits for it.
        /// </summary>
        private void addConvert(bool olderBase)
        {
            bool converting = session.IsConverting;
            bool busy = session.IsBusy.Value;

            // While the uploaded map is fetched for it, the line about fetching says so.
            if (converting && !copyInProgress)
                addText(EditorReviewStrings.ConvertingLocalChanges);

            addButton(EditorReviewStrings.ConvertLocalChanges, () => convertLocalChanges(olderBase), enabled: !converting && !copyInProgress && !busy);
        }

        private void convertLocalChanges(bool olderBase)
        {
            if (!olderBase)
            {
                session.ConvertLocalChanges();
                return;
            }

            dialogOverlay?.Push(new ConvertOlderChangesDialog(() => session.ConvertLocalChanges()));
        }

        /// <summary>
        /// Where saved edits started from, when that is worth knowing: an older upload, or one the game cannot tell.
        /// </summary>
        private void addChangesBase(ReviewLocalCopyResult local)
        {
            switch (local.Base)
            {
                case ReviewChangesBase.Older:
                    addSubline(local.BaseVersion is int version ? EditorReviewStrings.ChangesFromOlderVersion(version) : EditorReviewStrings.ChangesFromOlderVersionUnnumbered);
                    break;
            }
        }

        /// <summary>
        /// "Update my copy" replaces the reviewer's copy, and with it their unsaved edits and those held for it while they
        /// reviewed, so when there are any it asks first, naming the difficulties they are on. Saving them would not keep them.
        /// Saved changes, such as a difficulty of their own beside the uploaded ones, are asked about as song select's update
        /// button does.
        /// </summary>
        private void updateMyCopy()
        {
            if (session.OwnBeatmapSet?.HasLocalEdits == true)
            {
                dialogOverlay?.Push(new UpdateLocalConfirmationDialog(() => session.UpdateMapAndExit(confirmed: true)));
                return;
            }

            var unsaved = session.DifficultiesWithUnsavedEdits();

            if (unsaved.Count == 0)
            {
                session.UpdateMapAndExit();
                return;
            }

            dialogOverlay?.Push(new UpdateMyCopyDialog(unsaved, () => session.UpdateMapAndExit(confirmed: true)));
        }

        private void discardLocalChanges(ReviewLocalCopy state)
        {
            // Unsaved edits are asked about by the editor's own dialog; saved ones are asked about here, since the copy is replaced.
            if (state != ReviewLocalCopy.Changed)
            {
                session.DiscardLocalChanges();
                return;
            }

            dialogOverlay?.Push(new DiscardLocalChangesDialog(session.DiscardLocalChanges));
        }

        /// <summary>
        /// How many of the player's flags are not sent yet, said only when some are. Unsent flags are on no row.
        /// </summary>
        private void addUnsentCount()
        {
            if (session.UnsentCount > 0)
                addText(EditorReviewStrings.UnsentCount(session.UnsentCount));
        }

        /// <summary>
        /// The author may delete their review only while the owner has answered none of it.
        /// </summary>
        private void addDeleteOwn(APIMapReview? own, bool busy)
        {
            if (own == null || session.Summarise(own).Resolved > 0)
                return;

            long reviewId = own.Id;

            addButton(EditorReviewStrings.DeleteMyReview, () => confirmDelete(reviewId, EditorReviewStrings.DeleteOwnReviewConfirm), enabled: !busy, dangerous: true);
        }

        private void startReview()
        {
            switch (session.StartReview())
            {
                case ReviewStartOutcome.Placing:
                    switchToCompose();
                    this.HidePopover();
                    break;

                // The editor is going; a new one comes up placing.
                case ReviewStartOutcome.Switching:
                    this.HidePopover();
                    break;

                // Stays open, showing how fetching the uploaded map goes; the editor switches once it is ready.
                case ReviewStartOutcome.Fetching:
                case ReviewStartOutcome.Refused:
                    break;
            }
        }

        #endregion

        #region Rows

        private void addRow(APIMapReview review, ReviewTraySection section)
        {
            var summary = session.Summarise(review);
            bool busy = session.IsBusy.Value;

            bool shown = isShown(review);

            var row = new ReviewTrayRow(review, section, summary, shown, review.UserId == localUserId, () => toggleSelection(review));

            // The review being placed on has its flags showing for as long as the player places.
            if (!shown)
                row.AddButton(EditorReviewStrings.ShowFlags, () => toggleSelection(review), true, width: ReviewTrayRow.FLAGS_BUTTON_WIDTH);
            else if (session.Mode.Value != ReviewSessionMode.Placing)
                row.AddButton(EditorReviewStrings.HideFlags, () => toggleSelection(review), true, colourProvider.Background3, ReviewTrayRow.FLAGS_BUTTON_WIDTH);

            if (session.IsOwner && section == ReviewTraySection.Hidden)
            {
                long reviewId = review.Id;

                row.AddButton(EditorReviewStrings.UnhideReview, () => session.SetHidden(reviewId, false), !busy, colourProvider.Background3);
            }

            if (session.CanModerate && review.UserId != localUserId)
            {
                long reviewId = review.Id;
                var name = AuthorName(review);

                row.AddButton(EditorReviewStrings.DeleteReview, () => confirmDelete(reviewId, EditorReviewStrings.DeleteOthersReviewConfirm(name.ToString())), !busy,
                    colours.DangerousButtonColour);
            }

            if (session.IsOwner && section != ReviewTraySection.Hidden)
            {
                long reviewId = review.Id;

                row.AddHideButton(() => session.SetHidden(reviewId, true), !busy);
            }

            content.Add(row);
        }

        /// <summary>
        /// Whether the review's flags are the ones shown: the one being viewed, or while placing the player's own review
        /// of this version (the session shows it while they place).
        /// </summary>
        private bool isShown(APIMapReview review) => session.Mode.Value != ReviewSessionMode.None && session.Selected?.Id == review.Id;

        private void toggleSelection(APIMapReview review)
        {
            if (isShown(review))
            {
                // Picking the review being placed on keeps the player placing; there is nothing else to show.
                if (session.Mode.Value == ReviewSessionMode.Placing)
                    this.HidePopover();
                else
                    session.Deselect();

                return;
            }

            select(review);
        }

        private void select(APIMapReview review)
        {
            session.Select(review.Id, toFirstFlag: true);

            // Picked on the review copy: the editor goes back to the player's own copy and shows it there.
            if (session.ReturningToOwnCopy)
            {
                this.HidePopover();
                return;
            }

            if (session.Mode.Value != ReviewSessionMode.Viewing)
                return;

            // The tray stays open, so the next review is one click away.
            switchToCompose();
        }

        #endregion

        private void switchToCompose()
        {
            if (editor != null)
                editor.Mode.Value = EditorScreenMode.Compose;
        }

        private void confirmDelete(long reviewId, LocalisableString question)
        {
            dialogOverlay?.Push(new DeleteReviewDialog(question, () => session.Delete(reviewId)));
        }

        private void addHeader(LocalisableString text)
        {
            messages.Add(text);

            content.Add(new OsuSpriteText
            {
                Text = text,
                Font = OsuFont.GetFont(size: 14, weight: FontWeight.Bold),
                Colour = colourProvider.Content2,
                Margin = new MarginPadding { Top = content.Count > 0 ? 6 : 0 },
            });
        }

        private void addText(LocalisableString text)
        {
            messages.Add(text);

            content.Add(new OsuTextFlowContainer(s => s.Font = OsuFont.GetFont(size: 14))
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Text = text,
            });
        }

        /// <summary>
        /// A quieter line under the one before it.
        /// </summary>
        private void addSubline(LocalisableString text)
        {
            messages.Add(text);

            content.Add(new OsuTextFlowContainer(s =>
            {
                s.Font = OsuFont.GetFont(size: 12);
                s.Colour = colourProvider.Content2;
            })
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Margin = new MarginPadding { Top = -4 },
                Text = text,
            });
        }

        private void addButton(LocalisableString text, Action action, bool enabled = true, bool dangerous = false)
        {
            var button = new RoundedButton
            {
                RelativeSizeAxes = Axes.X,
                Height = button_height,
                Text = text,
                Action = action,
                Enabled = { Value = enabled },
            };

            if (dangerous)
                button.BackgroundColour = colours.DangerousButtonColour;

            content.Add(button);
        }

        /// <summary>
        /// A collapsed or expanded section heading, such as "Earlier versions".
        /// </summary>
        internal partial class SectionToggle : OsuClickableContainer
        {
            internal readonly LocalisableString Title;

            private readonly bool expanded;

            public SectionToggle(LocalisableString title, bool expanded, Action toggle)
            {
                Title = title;
                this.expanded = expanded;

                RelativeSizeAxes = Axes.X;
                AutoSizeAxes = Axes.Y;
                Margin = new MarginPadding { Top = 6 };
                Action = toggle;
            }

            [BackgroundDependencyLoader]
            private void load(OverlayColourProvider colourProvider)
            {
                Child = new FillFlowContainer
                {
                    AutoSizeAxes = Axes.Both,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(6, 0),
                    Colour = colourProvider.Content2,
                    Children = new Drawable[]
                    {
                        new SpriteIcon
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Size = new Vector2(10),
                            Icon = expanded ? FontAwesome.Solid.ChevronDown : FontAwesome.Solid.ChevronRight,
                        },
                        new OsuSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Text = Title,
                            Font = OsuFont.GetFont(size: 14, weight: FontWeight.Bold),
                        },
                    }
                };
            }
        }
    }

    /// <summary>
    /// Where in the tray a review is listed.
    /// </summary>
    public enum ReviewTraySection
    {
        ThisVersion,
        EarlierVersions,
        Hidden,
    }

    /// <summary>
    /// One review in the tray: who wrote it (marked when it is the player's own), of which version, and how far it has
    /// been answered. Clicking it shows its flags (or stops showing them, when it is the one shown), and so does the button
    /// that says so; the owner's and a moderator's actions sit after that.
    /// </summary>
    public partial class ReviewTrayRow : OsuClickableContainer
    {
        public const float FLAGS_BUTTON_WIDTH = 92;

        private const float action_button_width = 64;
        private const float hide_button_width = 24;
        private const float button_spacing = 4;
        private const float hover_duration = 200;

        internal readonly APIMapReview Review;
        internal readonly ReviewTraySection Section;

        /// <summary>
        /// The name the row goes by: its author's, marked when that is the local player.
        /// </summary>
        internal readonly LocalisableString Author;

        /// <summary>
        /// Whether the row's review is the one shown.
        /// </summary>
        internal readonly bool Selected;

        private readonly ReviewSummary summary;

        private readonly FillFlowContainer buttons;

        private Box background = null!;

        [Resolved]
        private OverlayColourProvider colourProvider { get; set; } = null!;

        public ReviewTrayRow(APIMapReview review, ReviewTraySection section, ReviewSummary summary, bool selected, bool mine, Action toggle)
        {
            Review = review;
            Section = section;
            Selected = selected;
            this.summary = summary;

            var name = ReviewTrayPopover.AuthorName(review);
            Author = mine ? EditorReviewStrings.OwnReviewAuthor(name.ToString()) : name;

            RelativeSizeAxes = Axes.X;
            Height = 44;
            Masking = true;
            CornerRadius = 5;
            Action = toggle;

            buttons = new FillFlowContainer
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(button_spacing, 0),
                Margin = new MarginPadding { Right = 6 },
            };
        }

        /// <summary>
        /// The buttons with text at the row's end.
        /// </summary>
        internal IEnumerable<RoundedButton> Buttons => buttons.Children.OfType<RoundedButton>();

        /// <summary>
        /// The cross that hides the review, if there is one.
        /// </summary>
        internal IconButton? HideButton { get; private set; }

        public void AddButton(LocalisableString text, Action action, bool enabled, Color4? colour = null, float width = action_button_width)
        {
            var button = new RoundedButton
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Width = width,
                Height = 26,
                Text = text,
                Action = action,
                Enabled = { Value = enabled },
            };

            if (colour != null)
                button.BackgroundColour = colour.Value;

            buttons.Add(button);
        }

        /// <summary>
        /// A small cross for hiding the review, quieter than the buttons so it is not taken for the way to its flags.
        /// </summary>
        public void AddHideButton(Action action, bool enabled)
        {
            buttons.Add(HideButton = new IconButton
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Size = new Vector2(hide_button_width),
                Icon = FontAwesome.Solid.Times,
                IconScale = new Vector2(0.6f),
                TooltipText = EditorReviewStrings.HideReview,
                Action = action,
                Enabled = { Value = enabled },
            });
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            if (Selected)
            {
                BorderThickness = 2;
                BorderColour = colourProvider.Highlight1;
            }

            if (HideButton != null)
            {
                HideButton.IconColour = colourProvider.Foreground1;
                HideButton.IconHoverColour = colourProvider.Content1;
            }

            var details = new List<LocalisableString>
            {
                EditorReviewStrings.VersionNumber(Review.VersionNo),
                EditorReviewStrings.FlagCount(summary.Flags),
            };

            var detailText = new OsuTextFlowContainer(s =>
            {
                s.Font = OsuFont.GetFont(size: 12);
                s.Colour = colourProvider.Content2;
            })
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
            };

            for (int i = 0; i < details.Count; i++)
            {
                if (i > 0)
                    detailText.AddText(@", ");

                detailText.AddText(details[i]);
            }

            Children = new Drawable[]
            {
                background = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = backgroundColour,
                },
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Horizontal = 8, Right = 8 + buttons.Sum(b => b.Width + button_spacing) },
                    Child = new FillFlowContainer
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        RelativeSizeAxes = Axes.X,
                        AutoSizeAxes = Axes.Y,
                        Direction = FillDirection.Vertical,
                        Children = new Drawable[]
                        {
                            new TruncatingSpriteText
                            {
                                Text = Author,
                                Font = OsuFont.GetFont(size: 14, weight: FontWeight.SemiBold),
                                Colour = Selected ? colourProvider.Highlight1 : colourProvider.Content1,
                                RelativeSizeAxes = Axes.X,
                            },
                            detailText,
                        }
                    }
                },
                buttons,
            };
        }

        private Color4 backgroundColour => Selected ? colourProvider.Background2 : colourProvider.Background5;

        protected override bool OnHover(HoverEvent e)
        {
            background.FadeColour(Selected ? colourProvider.Background1 : colourProvider.Background3, hover_duration, Easing.OutQuint);
            return base.OnHover(e);
        }

        protected override void OnHoverLost(HoverLostEvent e)
        {
            background.FadeColour(backgroundColour, hover_duration, Easing.OutQuint);
            base.OnHoverLost(e);
        }
    }
}

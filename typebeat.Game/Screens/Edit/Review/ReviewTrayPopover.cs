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
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// The review tray dropped from the editor's top bar. Everyone sees the same list: the reviews of this version and
    /// of earlier ones, the player's own among them marked as theirs, and for the owner the reviews they hid (with
    /// Hide and Unhide on the rows). Picking a row shows that review's flags. Anyone but the owner also gets a small
    /// block above the list for writing their own review (start, continue, submit, stop, delete). Below the list,
    /// whether flags the owner has answered are shown too (they are left out by default, so what shows is what is
    /// still open).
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

            if (isOwner && !list.Reviewable)
                addText(EditorReviewStrings.NotReviewable);

            // The owner cannot review their own map, so only everyone else gets the block for writing one. Their review
            // itself is listed below like anyone else's.
            if (!isOwner)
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
        /// row in the list below, so the block only adds what no row shows (the flags not yet sent).
        /// </summary>
        private void addOwnReview(APIMapReviewList list, APIMapReview? own)
        {
            addHeader(EditorReviewStrings.YourReview);

            bool busy = session.IsBusy.Value;

            if (session.Mode.Value == ReviewSessionMode.Placing)
            {
                addUnsentCount();
                addButton(EditorReviewStrings.SubmitReview, session.Submit, enabled: !busy && session.UnsentCount > 0);
                addButton(EditorReviewStrings.StopReviewing, session.StopPlacing);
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

                switch (session.PlacingRemedy)
                {
                    case ReviewPlacingRemedy.UpdateMap:
                        addButton(EditorReviewStrings.UpdateMap, session.UpdateMapAndExit);
                        addText(EditorReviewStrings.UpdateMapReplacesChanges);
                        break;

                    case ReviewPlacingRemedy.DiscardChanges:
                        addButton(EditorReviewStrings.DiscardChangesAndReview, session.DiscardChangesAndPlace);
                        break;
                }

                addUnsentCount();
            }
            else if (own == null && session.UnsentCount == 0)
                addButton(EditorReviewStrings.StartReview, startPlacing);
            else
            {
                addUnsentCount();
                addButton(EditorReviewStrings.ContinueReview, startPlacing);
                addDeleteOwn(own, busy);
            }

            if (discardedDrafts > 0)
                addText(EditorReviewStrings.DiscardedDrafts(discardedDrafts));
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

        private void startPlacing()
        {
            if (!session.StartPlacing())
                return;

            switchToCompose();
            this.HidePopover();
        }

        #endregion

        #region Rows

        private void addRow(APIMapReview review, ReviewTraySection section)
        {
            var summary = session.Summarise(review);
            bool busy = session.IsBusy.Value;

            var row = new ReviewTrayRow(review, section, summary, isShown(review), review.UserId == localUserId, () => toggleSelection(review));

            if (session.IsOwner)
            {
                long reviewId = review.Id;
                bool hide = section != ReviewTraySection.Hidden;

                row.AddButton(hide ? EditorReviewStrings.HideReview : EditorReviewStrings.UnhideReview, () => session.SetHidden(reviewId, hide), !busy);
            }

            if (session.CanModerate && review.UserId != localUserId)
            {
                long reviewId = review.Id;
                var name = AuthorName(review);

                row.AddButton(EditorReviewStrings.DeleteReview, () => confirmDelete(reviewId, EditorReviewStrings.DeleteOthersReviewConfirm(name.ToString())), !busy,
                    colours.DangerousButtonColour);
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
            session.Select(review.Id);

            if (session.Mode.Value != ReviewSessionMode.Viewing)
                return;

            switchToCompose();
            this.HidePopover();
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
    /// been answered. Clicking it shows its flags (or stops showing them, when it is the one shown); the owner's and a
    /// moderator's actions sit at its end.
    /// </summary>
    public partial class ReviewTrayRow : OsuClickableContainer
    {
        private const float row_button_width = 64;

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
                Spacing = new Vector2(4, 0),
                Margin = new MarginPadding { Right = 6 },
            };
        }

        /// <summary>
        /// The buttons at the row's end.
        /// </summary>
        internal IEnumerable<RoundedButton> Buttons => buttons.Children.OfType<RoundedButton>();

        public void AddButton(LocalisableString text, Action action, bool enabled, Color4? colour = null)
        {
            var button = new RoundedButton
            {
                Width = row_button_width,
                Height = 26,
                Text = text,
                Action = action,
                Enabled = { Value = enabled },
            };

            if (colour != null)
                button.BackgroundColour = colour.Value;

            buttons.Add(button);
        }

        [BackgroundDependencyLoader]
        private void load(OverlayColourProvider colourProvider)
        {
            var details = new List<LocalisableString>
            {
                EditorReviewStrings.VersionNumber(Review.VersionNo),
                EditorReviewStrings.FlagCount(summary.Flags),
                EditorReviewStrings.FlagsHere(summary.OnThisDifficulty),
                EditorReviewStrings.ResolvedCount(summary.Resolved),
            };

            if (summary.AddedLater > 0)
                details.Add(EditorReviewStrings.AddedLaterCount(summary.AddedLater));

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
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = Selected ? colourProvider.Background2 : colourProvider.Background5,
                },
                new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Horizontal = 8, Right = 8 + buttons.Count * (row_button_width + 4) },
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
    }
}

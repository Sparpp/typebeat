// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Review;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// The strip across the top of the lyric area while a review is being placed or viewed.
    /// <list type="bullet">
    /// <item>Placing: Flag selected lines (the selected run holding the active line, or the active line) and Flag whole
    /// difficulty. Submitting and stopping are in the review tray, which also says how many flags there are.</item>
    /// <item>Viewing: whose review, its version, how many flags are answered, and whether it is read-only; Close.</item>
    /// </list>
    /// Its marker strip holds the flags that have no place in the lines, and only those: whole-set flags, then
    /// whole-difficulty flags, then flags whose word or line can't be found any more, by the time they were placed at.
    /// </summary>
    public partial class ReviewBanner : CompositeDrawable
    {
        public const float HEIGHT = 36;

        [Resolved]
        private LyricReviewState review { get; set; } = null!;

        [Resolved]
        private LyricEditState state { get; set; } = null!;

        [Resolved]
        private EditorBeatmap editorBeatmap { get; set; } = null!;

        private readonly OsuSpriteText summary;
        private readonly FillFlowContainer placingButtons;
        private readonly FillFlowContainer viewingButtons;

        /// <summary>The flags with no place in the lines, in the strip's order (test support).</summary>
        public ReviewMarkerFlow Strip { get; }

        /// <summary>Where this banner shows its flag popover from (test support).</summary>
        public ReviewPopoverAnchor PopoverAnchor { get; }

        public RoundedButton FlagLinesButton { get; }
        public RoundedButton FlagDifficultyButton { get; }
        public RoundedButton CloseButton { get; }

        /// <summary>What the banner says about the review (test support).</summary>
        public string SummaryText => summary.Text.ToString();

        private readonly List<APIMapReviewFlag> stripFlags = new List<APIMapReviewFlag>();

        private int shownRevision = -1;
        private ReviewSessionMode shownMode;
        private int stripRevision = -1;

        public ReviewBanner()
        {
            RelativeSizeAxes = Axes.X;
            Height = 0;
            Alpha = 0;
            Masking = true;

            // Kept present while hidden so it can notice a review starting; it then takes no room and no input.
            AlwaysPresent = true;

            InternalChildren = new Drawable[]
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = TypeBeatStyle.PanelBackground,
                },
                new Box
                {
                    RelativeSizeAxes = Axes.Y,
                    Width = 3,
                    Colour = TypeBeatStyle.Caret,
                },
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.Y,
                    AutoSizeAxes = Axes.X,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(6, 0),
                    Padding = new MarginPadding { Left = 12, Vertical = 4 },
                    Children = new Drawable[]
                    {
                        summary = new OsuSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Font = TypeBeatStyle.Mono(13),
                            Colour = TypeBeatStyle.TypedChar,
                            Margin = new MarginPadding { Right = 8 },
                        },
                        placingButtons = new FillFlowContainer
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            AutoSizeAxes = Axes.Both,
                            Direction = FillDirection.Horizontal,
                            Spacing = new Vector2(6, 0),
                            Children = new Drawable[]
                            {
                                FlagLinesButton = button("Flag selected lines", 150, flagSelectedLines),
                                FlagDifficultyButton = button("Flag whole difficulty", 160, flagDifficulty),
                            },
                        },
                        viewingButtons = new FillFlowContainer
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            AutoSizeAxes = Axes.Both,
                            Direction = FillDirection.Horizontal,
                            Children = new Drawable[]
                            {
                                CloseButton = button("Close", 70, () => review.Session?.Deselect()),
                            },
                        },
                    },
                },
                Strip = new ReviewMarkerFlow
                {
                    Anchor = Anchor.CentreRight,
                    Origin = Anchor.CentreRight,
                    Margin = new MarginPadding { Right = 10 },
                },
                PopoverAnchor = new ReviewPopoverAnchor(),
            };

            Strip.MarkerClicked = marker => PopoverAnchor.Open(ReviewFlagTarget.ForFlag(marker.Key), marker);
        }

        protected override void Update()
        {
            base.Update();

            var session = review.Session;
            var mode = session?.Mode.Value ?? ReviewSessionMode.None;

            bool shown = mode != ReviewSessionMode.None;

            Alpha = shown ? 1 : 0;
            Height = shown ? HEIGHT : 0;

            if (session == null || mode == ReviewSessionMode.None)
                return;

            if (session.Revision != shownRevision || mode != shownMode)
            {
                shownRevision = session.Revision;
                shownMode = mode;

                summary.Text = describe(session, mode);
                placingButtons.Alpha = mode == ReviewSessionMode.Placing ? 1 : 0;
                viewingButtons.Alpha = mode == ReviewSessionMode.Viewing ? 1 : 0;
            }

            if (review.Index.Revision != stripRevision)
            {
                stripRevision = review.Index.Revision;
                rebuildStrip();
            }
        }

        private static string describe(EditorReviewSession session, ReviewSessionMode mode)
        {
            var selected = session.Selected;

            if (mode == ReviewSessionMode.Placing)
                return "Reviewing";

            if (selected == null)
                return string.Empty;

            var counts = session.Summarise(selected);
            string who = selected.User?.Username is string name && name.Length > 0 ? $"{name}'s review" : "A review";
            string access = !selected.Current ? ", earlier version, read-only" : session.CanResolve ? string.Empty : ", read-only";

            return $"{who}, v{selected.VersionNo}, {counts.Resolved} of {counts.Flags} resolved{access}";
        }

        /// <summary>
        /// Whole-set flags, then whole-difficulty flags, then the detached ones by the time they were placed at. The
        /// index already lists the first two groups ahead of the detached ones, in the order given.
        /// </summary>
        private void rebuildStrip()
        {
            stripFlags.Clear();

            var unplaced = review.Index.UnanchoredAndDetached;

            for (int i = 0; i < unplaced.Count; i++)
            {
                if (ReviewFlags.ScopeOf(unplaced[i].Flag) == ReviewFlagScope.Set)
                    stripFlags.Add(unplaced[i].Flag);
            }

            for (int i = 0; i < unplaced.Count; i++)
            {
                if (unplaced[i].Anchor.State == ReviewAnchorState.Unanchored && ReviewFlags.ScopeOf(unplaced[i].Flag) != ReviewFlagScope.Set)
                    stripFlags.Add(unplaced[i].Flag);
            }

            int detachedFrom = stripFlags.Count;

            for (int i = 0; i < unplaced.Count; i++)
            {
                if (unplaced[i].Anchor.State != ReviewAnchorState.Detached)
                    continue;

                // Insertion keeps flags placed at the same time in the order given.
                var flag = unplaced[i].Flag;
                double time = flag.AnchorMs ?? double.MaxValue;
                int at = stripFlags.Count;

                while (at > detachedFrom && (stripFlags[at - 1].AnchorMs ?? double.MaxValue) > time)
                    at--;

                stripFlags.Insert(at, flag);
            }

            Strip.Set(stripFlags);

            // The strip keeps keys and looks only; the flags themselves are not kept past this revision.
            stripFlags.Clear();
        }

        private void flagSelectedLines()
        {
            var ordered = EditorLineSnapshot.For(editorBeatmap).Lines;

            if (state.ActiveLine.Value is not TypeBeatHitObject active)
                return;

            int index = indexOf(ordered, active);

            if (index < 0)
                return;

            int first = index;
            int last = index;

            if (isSelected(active))
            {
                while (first > 0 && isSelected(ordered[first - 1]))
                    first--;

                while (last < ordered.Count - 1 && isSelected(ordered[last + 1]))
                    last++;
            }

            var lines = new List<LyricLine>(ordered.Count);

            for (int i = 0; i < ordered.Count; i++)
                lines.Add(ordered[i].Line);

            PopoverAnchor.Open(ReviewFlagTarget.ForNew(ReviewAnchors.CaptureLines(lines, first, last - first + 1)), FlagLinesButton);
        }

        private void flagDifficulty() => PopoverAnchor.Open(ReviewFlagTarget.ForNew(ReviewAnchors.CaptureDifficulty()), FlagDifficultyButton);

        private bool isSelected(TypeBeatHitObject line) =>
            state.MultiSelectedLines.Count > 0 ? state.MultiSelectedLines.Contains(line) : state.SelectedLine.Value == line;

        private static int indexOf(IReadOnlyList<TypeBeatHitObject> lines, TypeBeatHitObject line)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i] == line)
                    return i;
            }

            return -1;
        }

        private static RoundedButton button(string text, float width, System.Action action) => new RoundedButton
        {
            Anchor = Anchor.CentreLeft,
            Origin = Anchor.CentreLeft,
            Text = text,
            Width = width,
            Height = 28,
            Action = action,
        };
    }
}

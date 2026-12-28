// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Input;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.History;
using typebeat.Game.Screens.Edit.Review;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// One flag, in the shape the player can act on it:
    /// <list type="bullet">
    /// <item>something just picked: what is flagged, the kinds, must fix or suggestion, the one detail the kind takes
    /// there, and Add, Cancel and Paste (shown while the editor's clipboard holds a copied flag). A field of the setup or
    /// timing screen is only ever flagged with a note, so its kind is fixed and the kinds are not offered;</item>
    /// <item>an unsent flag: the same, with Save, Remove and Copy;</item>
    /// <item>the player's own sent flag, while it may still be changed (theirs, in a review of the current version, not yet
    /// answered: <see cref="LyricReviewState.CanWithdraw"/>): the same again, with Save, Withdraw and Copy. Its place
    /// never changes, so only the kinds its place takes are offered and the whole set switch is not;</item>
    /// <item>the owner, while they may answer the review: its description, Fixed, Won't fix with a reason, and Reopen
    /// once answered. On lines or a word also Put back, in a review of any version;</item>
    /// <item>anyone else, and the player's own flag once it can no longer be changed: the description and Copy.</item>
    /// </list>
    /// It holds a <see cref="ReviewFlagTarget"/>, never the mark it was opened from, and closes itself when its flag
    /// stops being shown (withdrawn, removed, sent, or the review closed), or for a new flag when placing stops.
    ///
    /// <para>
    /// Copy puts the flag's kind, severity and detail on the editor's clipboard (<see cref="ReviewFlagClipboard"/>), as
    /// the editor's copy key does while the popover is open (never for those who work on the map, who review nothing to paste it into,
    /// see <see cref="LyricReviewState.CanCopyFlag"/>); the editor's paste key pastes it into a new flag as Paste
    /// does (<see cref="PasteFlag"/>). A focused text box keeps both keys for its text. Enter in the detail box saves as Save
    /// (or Add) does.
    /// </para>
    ///
    /// <para>
    /// What was typed for a new flag is kept when the popover closes without adding it, for when the same spot is flagged
    /// again (<see cref="LyricReviewState.KeepTyped"/>). Cancel gives it up.
    /// </para>
    /// </summary>
    public partial class ReviewFlagPopover : OsuPopover, IKeyBindingHandler<PlatformAction>
    {
        private const float width = 320;

        /// <summary>
        /// The popover's full height, its body and arrow, wherever it opens: what a host fitting it somewhere measures. The
        /// popover itself is no help there, as its parts hang off it.
        /// </summary>
        public float FullHeight => Body.Parent?.DrawHeight ?? 0;

        /// <summary>Where the popover's body and arrow are on screen (test support).</summary>
        internal RectangleF ScreenBounds => (Body.Parent ?? Body).ScreenSpaceDrawQuad.AABBFloat;

        public ReviewFlagTarget Target { get; }

        /// <summary>The kind being picked (new and unsent flags).</summary>
        public readonly Bindable<ReviewFlagKind> Kind = new Bindable<ReviewFlagKind>();

        /// <summary>Must fix or suggestion (new and unsent flags). Must fix by default.</summary>
        public readonly Bindable<ReviewFlagSeverity> Severity = new Bindable<ReviewFlagSeverity>(ReviewFlagSeverity.MustFix);

        /// <summary>For a whole-difficulty flag, whether it covers every difficulty of the set instead.</summary>
        public readonly BindableBool WholeSet = new BindableBool();

        /// <summary>The detail input the kind takes on what is flagged, if any.</summary>
        public ReviewDetailInput DetailInput { get; private set; }

        /// <summary>Why the last action was refused, for the player; empty when it was not.</summary>
        public string MessageText { get; private set; } = string.Empty;

        /// <summary>
        /// Whether this popover edits a flag (a new or unsent one, or the player's own sent one while it may still be
        /// changed) rather than showing a sent one.
        /// </summary>
        public bool IsEditor { get; private set; }

        /// <summary>
        /// Whether this popover edits one of the player's own sent flags in place: Save sends the change and Withdraw
        /// takes Remove's slot.
        /// </summary>
        public bool EditsSentFlag { get; private set; }

        /// <summary>Whether the editor's clipboard holds a copied flag, which Paste puts on a new flag.</summary>
        public bool CanPaste => Target.IsNew && copiedFlag != null;

        public OsuTextBox DetailBox { get; private set; } = null!;
        public OsuTextBox ReasonBox { get; private set; } = null!;

        public RoundedButton CommitButton { get; private set; } = null!;
        public RoundedButton RemoveButton { get; private set; } = null!;
        public RoundedButton CancelButton { get; private set; } = null!;
        public RoundedButton WithdrawButton { get; private set; } = null!;
        public RoundedButton FixedButton { get; private set; } = null!;
        public RoundedButton WontFixButton { get; private set; } = null!;
        public RoundedButton ReopenButton { get; private set; } = null!;
        public RoundedButton CopyButton { get; private set; } = null!;
        public RoundedButton PasteButton { get; private set; } = null!;
        public RoundedButton PreviewButton { get; private set; } = null!;

        /// <summary>The button that picks <paramref name="kind"/> (new and unsent flags).</summary>
        public ChoiceButton KindButton(ReviewFlagKind kind) => kindButtons[kind];

        [Resolved]
        private LyricReviewState review { get; set; } = null!;

        [Resolved]
        private EditorBeatmap editorBeatmap { get; set; } = null!;

        [Resolved(canBeNull: true)]
        private VersionPreviewPlayer? versionPreview { get; set; }

        private VersionPreview? suggestion;
        private int suggestionRevision = -1;

        /// <summary>The editor's clipboard, which copied flags share with the lyric editor's payloads.</summary>
        [Resolved(canBeNull: true)]
        private EditorClipboard? clipboard { get; set; }

        private readonly Bindable<string> clipboardContent = new Bindable<string>();

        /// <summary>The flag the editor's clipboard holds, or null when it holds anything else.</summary>
        private ReviewFlagClipboard.FlagPayload? copiedFlag;

        private readonly Dictionary<ReviewFlagKind, ChoiceButton> kindButtons = new Dictionary<ReviewFlagKind, ChoiceButton>();

        // Handed to the session while this popover is open for writing, so a click on the editor's timestamp
        // fills the detail box (see takeTimestamp). One instance, so the popover only ever clears its own.
        private readonly Func<double, bool> timestampTarget;
        private readonly Dictionary<ReviewDetailInput, string> detailTexts = new Dictionary<ReviewDetailInput, string>();

        /// <summary>The <see cref="detailTexts"/> a new flag on this spot starts with, before anything is typed.</summary>
        private Dictionary<ReviewDetailInput, string> startingTexts = new Dictionary<ReviewDetailInput, string>();

        /// <summary>Whether what was typed is done with: the flag was added, or given up with Cancel.</summary>
        private bool typedIsSettled;

        public ChoiceButton MustFixButton { get; private set; } = null!;
        public ChoiceButton SuggestionButton { get; private set; } = null!;
        private OsuTextFlowContainer description = null!;
        private OsuTextFlowContainer details = null!;
        private OsuTextFlowContainer outdated = null!;
        private OsuTextFlowContainer message = null!;
        private Colour4 refusalColour;

        /// <summary>For a new or unsent flag: where it goes, as captured (its scope, anchor and snapshot).</summary>
        private APIMapReviewFlag? anchor;

        private bool hasDraggedTime;

        /// <summary>For a word, its split as it is now, which the split box is prefilled with.</summary>
        private string? currentSplitText;
        private bool detailShown;
        private int seenRevision = -1;

        /// <summary>The unsent flag this popover was opened on, as it was then; null for any other.</summary>
        private APIMapReviewFlag? openedDraft;

        /// <summary>
        /// What the session was doing when a change to the player's sent flag last failed to save, or null. For as long as it
        /// does that, the popover stays open with what was typed, even once the flag can't be changed any more.
        /// </summary>
        private ReviewSessionMode? saveFailedWhile;

        /// <summary>Whether the player's sent flag this popover edits can't be changed any more.</summary>
        private bool sentFlagSettled;

        private static readonly ReviewFlagKind[] kinds =
        {
            ReviewFlagKind.Early, ReviewFlagKind.Late, ReviewFlagKind.Subdivisions, ReviewFlagKind.Other,
        };

        public ReviewFlagPopover(ReviewFlagTarget target)
        {
            Target = target;
            AutoSizeAxes = Axes.Both;
            timestampTarget = takeTimestamp;
        }

        [BackgroundDependencyLoader]
        private void load(OsuColour colours)
        {
            var shown = Target.IsNew ? null : review.Find(Target.Key);

            anchor = Target.Anchor;
            // a collaborator can only withdraw what they flagged before the map was theirs too.
            EditsSentFlag = shown != null && !shown.IsDraft && review.CanWithdraw(shown) && review.Session?.IsCollaborator != true;

            if (shown?.IsDraft == true || EditsSentFlag)
                anchor = anchorOf(shown!);

            if (shown?.IsDraft == true)
                openedDraft = shown;

            IsEditor = anchor != null;
            refusalColour = colours.RedLight;

            message = new OsuTextFlowContainer(s => s.Font = OsuFont.GetFont(size: 14))
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Alpha = 0,
            };

            outdated = new OsuTextFlowContainer(s => s.Font = OsuFont.GetFont(size: 12))
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Colour = colours.Yellow,
                Text = EditorReviewStrings.FlagOutdated,
                Alpha = shown?.Outdated == true ? 1 : 0,
            };

            Child = new FillFlowContainer
            {
                Direction = FillDirection.Vertical,
                AutoSizeAxes = Axes.Y,
                Width = width,
                Spacing = new Vector2(8),
                Children = createDifficultyName(shown).Concat(IsEditor ? createEditor(shown) : createViewer()).ToArray(),
            };

            if (IsEditor)
            {
                Kind.BindValueChanged(_ => updateEditor());
                Severity.BindValueChanged(_ => updateEditor());
                WholeSet.BindValueChanged(_ => updateEditor());
                updateEditor();

                // The box commits on Enter alone (never on losing focus), and the key stops at the box.
                DetailBox.OnCommit += (_, _) => saveOnEnter();
            }

            // A refusal is about what was entered when it was given, so it goes as soon as that changes.
            (IsEditor ? DetailBox : ReasonBox).Current.BindValueChanged(_ => hideMessage());
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            if (clipboard == null)
                return;

            clipboardContent.BindTo(clipboard.Content);
            clipboardContent.BindValueChanged(content =>
            {
                copiedFlag = ReviewFlagClipboard.TryParse(content.NewValue);

                if (Target.IsNew)
                    PasteButton.Alpha = copiedFlag != null ? 1 : 0;
            }, true);
        }

        /// <summary>
        /// Whether the flag is on the difficulty the open one is compared with.
        /// </summary>
        private bool onComparedDifficulty => Target.IsNew ? Target.Difficulty != null : review.ComparedIndex.TryGetAnchor(Target.Key, out _);

        /// <summary>
        /// Which of two compared difficulties the flag is on, in that one's colour.
        /// </summary>
        private IEnumerable<Drawable> createDifficultyName(APIMapReviewFlag? shown)
        {
            if (review.ComparedDifficulty == null || (Target.Anchor ?? shown) is not APIMapReviewFlag flag || MapReviewWire.NamesNoDifficulty(flag.Scope))
                yield break;

            bool compared = onComparedDifficulty;

            yield return new TruncatingSpriteText
            {
                RelativeSizeAxes = Axes.X,
                Text = EditorComparison.NameOf(compared ? review.ComparedDifficulty : editorBeatmap.BeatmapInfo),
                Font = OsuFont.GetFont(size: 13, weight: FontWeight.SemiBold),
                Colour = compared ? TypeBeatStyle.ComparedOther : TypeBeatStyle.ComparedOpen,
            };
        }

        #region Editing a new, unsent or own sent flag

        /// <param name="draft">The flag being changed (an unsent one, or the player's own sent one), or null for a new flag.</param>
        private Drawable[] createEditor(APIMapReviewFlag? draft)
        {
            var place = anchor!;
            var scope = ReviewFlags.ScopeOf(place);

            if (draft != null)
            {
                Kind.Value = ReviewFlags.KindOf(draft);
                Severity.Value = ReviewFlags.SeverityOf(draft) == ReviewFlagSeverity.Suggestion ? ReviewFlagSeverity.Suggestion : ReviewFlagSeverity.MustFix;
                // A time kept on a boundary came from where it was dragged to, so a split there can still say it. So did the
                // box a subdivision flag's comment was typed in, whether or not the comment has a time in it.
                hasDraggedTime = ReviewFlags.PartOf(draft) == ReviewFlagPart.Boundary
                                 && (draft.TargetMs != null || (Kind.Value == ReviewFlagKind.Subdivisions && draft.Text != null));

                if (draft.TargetMs is double time)
                    detailTexts[ReviewDetailInput.Time] = ReviewFlagText.FormatTime(time);

                // A count and a split share the subdivision box.
                if (draft.TargetCount is int count)
                    detailTexts[ReviewDetailInput.Split] = count.ToString(CultureInfo.InvariantCulture);

                if (draft.TargetSplit != null)
                    detailTexts[ReviewDetailInput.Split] = LyricEscapes.Escape(draft.TargetSplit);

                if (draft.Text != null)
                {
                    detailTexts[ReviewDetailInput.Text] = draft.Text;

                    // A timing flag's text is the comment typed in its time box.
                    if (draft.TargetCount == null && draft.TargetSplit == null)
                        detailTexts[ReviewDetailInput.Time] = draft.Text;
                }
            }
            else
            {
                Kind.Value = Target.SuggestedKind;
                hasDraggedTime = Target.DraggedTime != null;

                if (Target.DraggedTime is double dragged)
                    detailTexts[ReviewDetailInput.Time] = ReviewFlagText.FormatTime(dragged);

                if (Target.Note != null)
                    detailTexts[ReviewFlagDetail.InputFor(Target.SuggestedKind, scope, ReviewFlags.PartOf(place), hasDraggedTime)] = Target.Note;
            }

            WholeSet.Value = scope == ReviewFlagScope.Set;

            // A setting takes only a note (ReviewFlagDetail.Refusal says so too).
            bool setting = scope == ReviewFlagScope.Setting;

            if (setting)
                Kind.Value = ReviewFlagKind.Other;

            if (scope == ReviewFlagScope.Word)
            {
                currentSplitText = LyricEscapes.Escape(currentSplit(place, draft?.Key ?? 0));
                detailTexts.TryAdd(ReviewDetailInput.Split, currentSplitText);
            }

            if (draft == null)
            {
                startingTexts = new Dictionary<ReviewDetailInput, string>(detailTexts);
                fillInTyped(place);
            }

            var kindFlow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Full,
                Spacing = new Vector2(4),
                Alpha = setting ? 0 : 1,
            };

            foreach (var kind in kinds)
            {
                var button = new ChoiceButton(kindLabel(kind), ReviewFlagColours.For(kind)) { Width = (width - 8) / 3 };
                button.Action = () => Kind.Value = kind;
                kindButtons[kind] = button;
                kindFlow.Add(button);

                // A sent flag stays where it is, so a kind its place does not take is not offered.
                if (EditsSentFlag && ReviewFlagDetail.Refusal(placed(kind)) != null)
                    button.Alpha = 0;
            }

            var children = new Drawable[]
            {
                new OsuTextFlowContainer(s => s.Font = OsuFont.GetFont(size: 15, weight: FontWeight.SemiBold))
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Text = draft != null ? "Flag on " + ReviewFlagText.Place(draft) : "Flag " + ReviewFlagText.Place(place),
                },
                outdated,
                kindFlow,
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(4),
                    Children = new Drawable[]
                    {
                        MustFixButton = new ChoiceButton("must fix", TypeBeatStyle.UntypedChar)
                        {
                            Width = (width - 4) / 2,
                            Action = () => Severity.Value = ReviewFlagSeverity.MustFix,
                        },
                        SuggestionButton = new ChoiceButton("suggestion", TypeBeatStyle.UntypedChar)
                        {
                            Width = (width - 4) / 2,
                            Action = () => Severity.Value = ReviewFlagSeverity.Suggestion,
                        },
                    },
                },
                new Container
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    // A sent flag names its difficulty or none for good, so it can't be moved onto the whole set or off it.
                    Alpha = (scope == ReviewFlagScope.Difficulty || scope == ReviewFlagScope.Set) && !EditsSentFlag ? 1 : 0,
                    Child = new FillFlowContainer
                    {
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(8, 0),
                        Children = new Drawable[]
                        {
                            new SwitchButton { Current = WholeSet },
                            new OsuSpriteText
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                Text = "every difficulty",
                                Font = OsuFont.GetFont(size: 14),
                            },
                        },
                    },
                },
                DetailBox = new OsuTextBox
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 30,
                    FontSize = 15,
                    CommitOnFocusLost = false,
                },
                message,
                new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Horizontal,
                    Spacing = new Vector2(4),
                    Children = editorButtons(draft != null),
                },
            };

            return children;
        }

        /// <summary>
        /// Add, Cancel and Paste for a new flag; Save, Remove and Copy for an unsent one; Save, Withdraw and Copy for the
        /// player's own sent one.
        /// </summary>
        private Drawable[] editorButtons(bool existing)
        {
            if (!existing)
            {
                // Shown once the clipboard is read (LoadComplete), and only while it holds a copied flag.
                PasteButton = actionButton("Paste", PasteFlag);
                PasteButton.Alpha = 0;

                return new Drawable[]
                {
                    CommitButton = actionButton("Add", commitEdit),
                    CancelButton = actionButton("Cancel", cancelEdit),
                    PasteButton,
                };
            }

            return new Drawable[]
            {
                CommitButton = actionButton("Save", commitEdit),
                EditsSentFlag
                    ? WithdrawButton = actionButton("Withdraw", withdrawEdited)
                    : RemoveButton = actionButton("Remove", removeDraft),
                CopyButton = actionButton("Copy", CopyFlag),
            };
        }

        private void updateEditor()
        {
            var place = anchor!;
            var kind = Kind.Value;

            hideMessage();

            foreach (var (k, button) in kindButtons)
                button.Selected = k == kind;

            MustFixButton.Selected = Severity.Value == ReviewFlagSeverity.MustFix;
            SuggestionButton.Selected = Severity.Value == ReviewFlagSeverity.Suggestion;

            var input = ReviewFlagDetail.InputFor(kind, scopeFor(place), partFor(place, kind), hasDraggedTime);

            DetailBox.PlaceholderText = placeholderFor(input);

            if (input == DetailInput && detailShown)
                return;

            // What was typed for one kind of detail comes back when a kind taking the same detail is picked again.
            if (detailShown && DetailInput != ReviewDetailInput.None)
                detailTexts[DetailInput] = DetailBox.Text;

            detailShown = true;
            DetailInput = input;
            DetailBox.Text = detailTexts.GetValueOrDefault(input, string.Empty);
            DetailBox.Alpha = input == ReviewDetailInput.None ? 0 : 1;
        }

        /// <summary>
        /// The flag as the player has set it up, or null with <paramref name="refusal"/> saying why it can't be kept.
        /// </summary>
        public APIMapReviewFlag? BuildFlag(out string? refusal)
        {
            var flag = placed(Kind.Value);

            string typed = (DetailInput == ReviewDetailInput.None ? string.Empty : DetailBox.Text).Trim();

            if (typed.Length > 0)
            {
                switch (DetailInput)
                {
                    case ReviewDetailInput.Time:
                        // A time on its own is the time; anything else is a comment, and a time written in it is
                        // where the ghost line goes.
                        if (ReviewFlagText.TryParseTime(typed, out double time))
                            flag.TargetMs = time;
                        else
                        {
                            flag.Text = typed;

                            if (ReviewFlagText.FindTime(typed, out double found))
                                flag.TargetMs = found;
                        }

                        break;

                    case ReviewDetailInput.Split:
                        // The box starts out holding the word's split as it is, which says nothing about how it should be,
                        // even where the word is a number. Any other number is how many pieces; anything else is how it
                        // should split.
                        if (typed == currentSplitText)
                            break;

                        if (int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out int count))
                            flag.TargetCount = count;
                        else
                            flag.TargetSplit = LyricEscapes.Parse(typed);
                        break;

                    case ReviewDetailInput.Text:
                        flag.Text = typed;
                        break;
                }
            }

            refusal = ReviewFlagDetail.Refusal(flag);
            return refusal == null ? flag : null;
        }

        /// <summary>
        /// A flag of <paramref name="kind"/> on what is flagged, with the severity picked and no detail: the place,
        /// snapshot and part it would go on.
        /// </summary>
        private APIMapReviewFlag placed(ReviewFlagKind kind)
        {
            var place = anchor!;
            var scope = scopeFor(place);
            var part = partFor(place, kind);

            var flag = new APIMapReviewFlag
            {
                Kind = kind == ReviewFlagKind.Unknown ? string.Empty : ReviewFlags.ToWire(kind),
                Severity = ReviewFlags.ToWire(Severity.Value),
                Scope = ReviewFlags.ToWire(scope),
                LineIndex = place.LineIndex,
                LineCount = place.LineCount,
                UnitIndex = place.UnitIndex,
                Part = scope == ReviewFlagScope.Word ? ReviewFlags.ToWire(part) : null,
                BoundaryIndex = part == ReviewFlagPart.Boundary ? place.BoundaryIndex : null,
                LineText = place.LineText,
                WordText = place.WordText,
                AnchorMs = place.AnchorMs,
                WordStartMs = place.WordStartMs,
                WordEndMs = place.WordEndMs,
                SettingScreen = place.SettingScreen,
                SettingKey = place.SettingKey,
                SettingLabel = place.SettingLabel,
            };

            // A word flag moved off its edge onto the whole word is anchored where the word starts.
            if (scope == ReviewFlagScope.Word && part != ReviewFlags.PartOf(place) && part == ReviewFlagPart.Whole)
                flag.AnchorMs = place.WordStartMs;

            // What was picked is kept, so an unsent flag whose kind changes back goes back onto it.
            if (scope == ReviewFlagScope.Word)
            {
                flag.PickedPart = place.Part;
                flag.PickedBoundaryIndex = place.BoundaryIndex;
                flag.PickedAnchorMs = place.AnchorMs;
            }

            return flag;
        }

        private void commitEdit()
        {
            var session = review.Session;

            if (session == null)
                return;

            if (BuildFlag(out string? refusal) is not APIMapReviewFlag flag)
            {
                showMessage(refusal!);
                return;
            }

            if (EditsSentFlag)
            {
                // Nothing changed is nothing to send.
                if (review.Find(Target.Key) is APIMapReviewFlag sent && saysTheSame(sent, flag))
                    this.HidePopover();
                else
                    session.EditSent(Target.Key, flag, saved => editFinished(flag, saved));

                return;
            }

            if (Target.IsNew)
            {
                if (session.DraftRoom <= 0)
                {
                    showMessage(EditorReviewStrings.ReviewFull.ToString());
                    return;
                }

                long key = session.AddDraft(flag, Target.Difficulty);

                if (key == 0)
                {
                    showMessage("Start a review to place flags.");
                    return;
                }

                session.LookForRepeats(key);
            }
            else
            {
                bool same = review.Find(Target.Key) is APIMapReviewFlag before && saysTheSame(before, flag);

                session.UpdateDraft(Target.Key, flag);

                if (!same)
                    session.LookForRepeats(Target.Key);
            }

            typedIsSettled = true;
            this.HidePopover();
        }

        private void cancelEdit()
        {
            typedIsSettled = true;
            this.HidePopover();
        }

        /// <summary>Fills in what was typed for a flag on this spot before, when its popover was closed without adding it.</summary>
        private void fillInTyped(APIMapReviewFlag place)
        {
            if (review.TypedFor(place, Target.Difficulty) is not LyricReviewState.TypedFlag typed)
                return;

            bool draggedAgain = Target.DraggedTime != null;

            foreach (var (input, text) in typed.Texts)
            {
                // The edge was dragged anew, which says the time better than one typed before that.
                if (!draggedAgain || input != ReviewDetailInput.Time || !ReviewFlagText.TryParseTime(text, out _))
                    detailTexts[input] = text;
            }

            if (!draggedAgain || (typed.Kind != ReviewFlagKind.Early && typed.Kind != ReviewFlagKind.Late))
                Kind.Value = typed.Kind;

            Severity.Value = typed.Severity;
            WholeSet.Value = typed.WholeSet;
            hasDraggedTime |= typed.Dragged;
        }

        private void keepTyped()
        {
            if (!Target.IsNew)
                return;

            if (DetailInput != ReviewDetailInput.None)
                detailTexts[DetailInput] = DetailBox.Text;

            var typed = detailTexts.Where(t => !string.IsNullOrWhiteSpace(t.Value) && t.Value != startingTexts.GetValueOrDefault(t.Key)).ToDictionary(t => t.Key, t => t.Value);

            review.KeepTyped(anchor!, typedIsSettled || typed.Count == 0 ? null : new LyricReviewState.TypedFlag(Kind.Value, Severity.Value, WholeSet.Value, hasDraggedTime, typed),
                Target.Difficulty);
        }

        private void withdrawEdited()
        {
            // What was typed is given up with the flag: nothing keeps the popover open once that is gone.
            saveFailedWhile = null;
            review.Session?.Withdraw(Target.Key);
        }

        /// <summary>
        /// The answer to a change of the player's sent flag: the popover closes once it is saved, unless more was entered
        /// meanwhile, and otherwise keeps what was entered, to save again or copy.
        /// </summary>
        private void editFinished(APIMapReviewFlag change, bool saved)
        {
            saveFailedWhile = saved ? null : review.Session?.Mode.Value;

            if (saved && BuildFlag(out _) is APIMapReviewFlag now && saysTheSame(now, change))
                close();
        }

        /// <summary>
        /// Enter in the detail box: what clicking Save (Add, for a new flag) does, with what was typed. Nothing while that button
        /// is off, as a click would do nothing then.
        /// </summary>
        private void saveOnEnter()
        {
            if (State.Value != Visibility.Visible || !CommitButton.Enabled.Value)
                return;

            CommitButton.TriggerClick();
        }

        private void removeDraft()
        {
            review.Session?.RemoveDraft(Target.Key);
            this.HidePopover();
        }

        /// <summary>
        /// Puts the flag on the editor's clipboard: as it is set up here when this popover edits one (refused with the
        /// reason when it could not be kept as it is), or as it was sent.
        /// </summary>
        public void CopyFlag()
        {
            if (clipboard == null)
                return;

            APIMapReviewFlag? flag;

            if (IsEditor)
            {
                flag = BuildFlag(out string? refusal);

                if (flag == null)
                {
                    showMessage(refusal!);
                    return;
                }
            }
            else
                flag = review.Find(Target.Key);

            if (flag != null)
                clipboard.Content.Value = ReviewFlagClipboard.Serialize(flag);
        }

        /// <summary>
        /// Puts the copied flag on what is being flagged (a new flag only), carrying everything that fits here: its kind
        /// (a kind not offered here falls back to the kind this spot starts on), must fix or suggestion, and its detail
        /// where this spot takes that detail (a split only onto a word it is a split of), a time it should be at keeping its
        /// distance from the flagged spot as Paste flags does (<see cref="ReviewFlagClipboard.TargetAt"/>). When everything carried fits,
        /// the flag is added as Add would; otherwise what fits is filled in and the popover stays open to be finished.
        /// </summary>
        public void PasteFlag()
        {
            if (!CanPaste)
                return;

            var place = anchor!;
            var copied = copiedFlag!.ToFlag();
            copied.TargetMs = copiedFlag.TargetMsAt(place.AnchorMs);
            var copiedKind = ReviewFlags.KindOf(copied);
            var copiedSeverity = ReviewFlags.SeverityOf(copied);

            // A setting is only ever flagged with a note; any other spot offers every kind.
            var kind = ReviewFlags.ScopeOf(place) == ReviewFlagScope.Setting ? ReviewFlagKind.Other : copiedKind;

            if (kind == ReviewFlagKind.Unknown)
                kind = Target.SuggestedKind;

            Kind.Value = kind;

            if (copiedSeverity == ReviewFlagSeverity.MustFix || copiedSeverity == ReviewFlagSeverity.Suggestion)
                Severity.Value = copiedSeverity;

            bool hasDetail = copied.TargetMs != null || copied.TargetCount != null || copied.TargetSplit != null || copied.Text != null;

            // The kind's own detail input is showing now; what does not fit it is left as the spot started.
            if (detailTextFor(copied, place) is string detail)
            {
                DetailBox.Text = detail;
                detailTexts[DetailInput] = detail;
            }

            bool carried = kind == copiedKind && Severity.Value == copiedSeverity;

            if (carried && BuildFlag(out _) is APIMapReviewFlag built && (!hasDetail || saysTheSame(copied, built)))
                commitEdit();
        }

        /// <summary>
        /// What the detail box takes of <paramref name="copied"/>'s detail for the input showing, or null when its detail
        /// does not go in that input here.
        /// </summary>
        private string? detailTextFor(APIMapReviewFlag copied, APIMapReviewFlag place)
        {
            switch (DetailInput)
            {
                case ReviewDetailInput.Time:
                    // A timing flag's comment is typed in its time box, and a time written in it comes back out.
                    if (copied.Text != null && copied.TargetCount == null && copied.TargetSplit == null && ReviewFlags.KindOf(copied) != ReviewFlagKind.Other)
                        return copied.Text;

                    return copied.TargetMs is double time ? ReviewFlagText.FormatTime(time) : null;

                case ReviewDetailInput.Split:
                    if (copied.TargetSplit != null)
                        return place.WordText != null && ReviewFlagDetail.IsSplitOf(copied.TargetSplit, place.WordText) ? LyricEscapes.Escape(copied.TargetSplit) : null;

                    return copied.TargetCount?.ToString(CultureInfo.InvariantCulture);

                case ReviewDetailInput.Text:
                    return ReviewFlags.KindOf(copied) == ReviewFlagKind.Other ? copied.Text : null;

                default:
                    return null;
            }
        }

        /// <summary>
        /// Whether two flags say the same thing about what they flag: kind, severity and detail. A time is compared to the
        /// millisecond, the precision the detail box shows it with.
        /// </summary>
        private static bool saysTheSame(APIMapReviewFlag a, APIMapReviewFlag b)
            => a.Kind == b.Kind && a.Severity == b.Severity && a.TargetCount == b.TargetCount && a.TargetSplit == b.TargetSplit && a.Text == b.Text
               && (a.TargetMs is double x ? b.TargetMs is double y && Math.Abs(x - y) < 1 : b.TargetMs == null);

        private ReviewFlagScope scopeFor(APIMapReviewFlag place)
        {
            var scope = ReviewFlags.ScopeOf(place);

            if (scope == ReviewFlagScope.Difficulty || scope == ReviewFlagScope.Set)
                return WholeSet.Value ? ReviewFlagScope.Set : ReviewFlagScope.Difficulty;

            return scope;
        }

        /// <summary>
        /// The part of the word a flag of <paramref name="kind"/> goes on: subdivisions, lyrics and other take the whole
        /// word whichever edge was picked, and a split takes a subdivision or else the whole word. A sent flag stays on
        /// the part it was sent on.
        /// </summary>
        private ReviewFlagPart partFor(APIMapReviewFlag place, ReviewFlagKind kind)
        {
            var part = ReviewFlags.PartOf(place);

            if (ReviewFlags.ScopeOf(place) != ReviewFlagScope.Word)
                return ReviewFlagPart.Unknown;

            if (EditsSentFlag)
                return part;

            switch (kind)
            {
                case ReviewFlagKind.Other:
                    return ReviewFlagPart.Whole;

                case ReviewFlagKind.Subdivisions:
                    return part == ReviewFlagPart.Boundary ? part : ReviewFlagPart.Whole;

                default:
                    return part;
            }
        }

        /// <summary>
        /// The word's split as it is now (its letters with <c>|</c> at each cut, the ones the editor shows whether they were
        /// authored or follow from how many pieces it has), found where the flag points today; the snapshotted word when it
        /// can't be found.
        /// </summary>
        private string currentSplit(APIMapReviewFlag place, long key)
        {
            string word = place.WordText ?? string.Empty;
            var index = onComparedDifficulty ? review.ComparedIndex : review.Index;

            int lineIndex = place.LineIndex ?? -1;
            int unitIndex = place.UnitIndex ?? -1;

            if (key != 0 && index.TryGetAnchor(key, out var resolved) && resolved.IsPlaced && resolved.UnitIndex >= 0)
            {
                lineIndex = resolved.LineIndex;
                unitIndex = resolved.UnitIndex;
            }

            if (lineIndex < 0 || unitIndex < 0)
                return word;

            var line = onComparedDifficulty ? review.ComparedLines.ElementAtOrDefault(lineIndex) : EditorLineSnapshot.For(editorBeatmap).Lines.ElementAtOrDefault(lineIndex)?.Line;

            if (line == null || unitIndex >= line.Units.Count)
                return word;

            var unit = line.Units[unitIndex];

            if (unit.Text != word)
                return word;

            return string.Join(MapReviewWire.SPLIT_CUT, SyllableSegments.SegmentTexts(word, SyllableSegments.SplitsFor(unit)));
        }

        /// <summary>
        /// An unsent flag's place as it was picked, or a sent flag's place, with nothing of what was said about it.
        /// </summary>
        private static APIMapReviewFlag anchorOf(APIMapReviewFlag flag) => new APIMapReviewFlag
        {
            Scope = flag.Scope,
            LineIndex = flag.LineIndex,
            LineCount = flag.LineCount,
            UnitIndex = flag.UnitIndex,
            Part = flag.PickedPart ?? flag.Part,
            BoundaryIndex = flag.PickedPart != null ? flag.PickedBoundaryIndex : flag.BoundaryIndex,
            LineText = flag.LineText,
            WordText = flag.WordText,
            AnchorMs = flag.PickedPart != null ? flag.PickedAnchorMs : flag.AnchorMs,
            WordStartMs = flag.WordStartMs,
            WordEndMs = flag.WordEndMs,
            SettingScreen = flag.SettingScreen,
            SettingKey = flag.SettingKey,
            SettingLabel = flag.SettingLabel,
        };

        private static string kindLabel(ReviewFlagKind kind)
        {
            switch (kind)
            {
                case ReviewFlagKind.Early: return "too early";
                case ReviewFlagKind.Late: return "too late";
                case ReviewFlagKind.Subdivisions: return "subdivisions";
                default: return "other";
            }
        }

        private static string placeholderFor(ReviewDetailInput input)
        {
            switch (input)
            {
                case ReviewDetailInput.Time: return "should be at, like 00:37:485 (optional)";
                case ReviewDetailInput.Split: return "how it should split, like wa|nna, or how many syllables (optional)";
                case ReviewDetailInput.Text: return "what is wrong (optional)";
                default: return string.Empty;
            }
        }

        #endregion

        #region Showing a sent flag

        private Drawable[] createViewer()
        {
            ReasonBox = new OsuTextBox
            {
                RelativeSizeAxes = Axes.X,
                Height = 30,
                FontSize = 15,
                PlaceholderText = "why it won't be fixed",
                CommitOnFocusLost = false,
            };

            return new Drawable[]
            {
                description = new OsuTextFlowContainer(s => s.Font = OsuFont.GetFont(size: 15))
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                },
                // The kind, severity and place, which the short text above leaves to the flag's look.
                details = new OsuTextFlowContainer(s => s.Font = OsuFont.GetFont(size: 12))
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Colour = Colour4.White.Opacity(0.55f),
                },
                outdated,
                PreviewButton = wideButton("Preview", preview),
                WithdrawButton = wideButton("Withdraw", () => review.Session?.Withdraw(Target.Key)),
                FixedButton = wideButton("Fixed", () => resolve(MapReviewWire.STATUS_FIXED, null)),
                ReasonBox,
                WontFixButton = wideButton("Won't fix", resolveWontFix),
                ReopenButton = wideButton("Reopen", () => resolve(MapReviewWire.STATUS_OPEN, null)),
                PutBackButton = wideButton("Put back", putBack),
                CopyButton = wideButton("Copy", CopyFlag),
                message,
            };
        }

        private void refreshViewer(APIMapReviewFlag flag)
        {
            var session = review.Session!;
            var status = ReviewFlags.StatusOf(flag);

            bool own = review.CanWithdraw(flag);
            bool answering = session.CanResolve && !own;
            bool resolved = status == ReviewFlagStatus.Fixed || status == ReviewFlagStatus.WontFix;

            description.Text = ReviewFlagText.Describe(flag);
            details.Text = ReviewFlagText.Details(flag);
            outdated.Alpha = flag.Outdated ? 1 : 0;
            WithdrawButton.Alpha = own ? 1 : 0;
            FixedButton.Alpha = ReasonBox.Alpha = WontFixButton.Alpha = answering && !resolved ? 1 : 0;
            ReopenButton.Alpha = answering && resolved ? 1 : 0;
            CopyButton.Alpha = review.CanCopyFlag ? 1 : 0;
            showPutBack(flag);
        }

        /// <summary>Offers a preview while the flag suggests something, worked out again when the flags or the map change.</summary>
        private void refreshPreview()
        {
            review.Refresh();

            if (review.Index.Revision == suggestionRevision)
                return;

            suggestionRevision = review.Index.Revision;
            suggestion = review.ComparedDifficulty == null && review.Find(Target.Key) is APIMapReviewFlag flag && review.Index.TryGetAnchor(Target.Key, out var place)
                ? ReviewSuggestion.PreviewOf(flag, place, editorBeatmap)
                : null;
            PreviewButton.Alpha = suggestion != null && versionPreview != null ? 1 : 0;
        }

        private void preview()
        {
            this.HidePopover();
            versionPreview!.Show(suggestion!);
        }

        private void resolveWontFix()
        {
            string note = ReasonBox.Text.Trim();

            if (ReviewFlagDetail.ResolutionNoteRefusal(note) is string refusal)
            {
                showMessage(refusal);
                return;
            }

            resolve(MapReviewWire.STATUS_WONT_FIX, note);
        }

        private void resolve(string status, string? note)
        {
            hideMessage();
            review.Session?.Resolve(Target.Key, status, note);
        }

        #endregion

        protected override void Update()
        {
            base.Update();

            var session = review.Session;

            if (session == null)
            {
                close();
                return;
            }

            if (Target.IsNew)
            {
                if (session.Mode.Value != ReviewSessionMode.Placing)
                    close();
            }
            else if (session.Revision != seenRevision)
            {
                seenRevision = session.Revision;

                var flag = review.Find(Target.Key);

                // Answered, gone, or no longer of the current version: it can't be changed any more.
                sentFlagSettled = EditsSentFlag && (flag == null || !review.CanWithdraw(flag));

                if (sentFlagSettled ? saveFailedWhile != session.Mode.Value : flag == null)
                {
                    close();
                    return;
                }

                // The unsent flag was changed under it (an undo or redo): what it holds is no longer what the flag says, and
                // saving would put that back. Every change replaces the flag, so a different instance is a changed flag.
                if (openedDraft != null && !ReferenceEquals(flag, openedDraft))
                {
                    close();
                    return;
                }

                if (!IsEditor)
                    refreshViewer(flag!);
            }

            if (!IsEditor)
            {
                // An answered flag may be hidden at once, which would end the loading for Put back.
                bool idle = !session.IsBusy.Value && puttingBack == null;

                PutBackButton.Enabled.Value = puttingBack == null && !rulesetAction.Armed.Value;
                WithdrawButton.Enabled.Value = idle;
                FixedButton.Enabled.Value = idle;
                WontFixButton.Enabled.Value = idle;
                ReopenButton.Enabled.Value = idle;

                refreshPreview();
                // It would stop the song under a tap timing pass.
                PreviewButton.Enabled.Value = !rulesetAction.Armed.Value;
            }
            else if (EditsSentFlag)
            {
                bool idle = !session.IsBusy.Value && !sentFlagSettled;

                CommitButton.Enabled.Value = idle;
                WithdrawButton.Enabled.Value = idle;
            }
        }

        public override bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            // The editor's paste key, while a flag is on the clipboard: pasted onto a new flag rather than into the map.
            if (e.Action == GlobalAction.EditorPaste && !e.Repeat && State.Value == Visibility.Visible && CanPaste && !textBoxFocused)
            {
                PasteFlag();
                return true;
            }

            return base.OnPressed(e);
        }

        public bool OnPressed(KeyBindingPressEvent<PlatformAction> e)
        {
            // The editor's copy key copies the flag open here, ahead of the lyric copy. For the map's owner it stays the
            // lyric copy.
            if (e.Action != PlatformAction.Copy || e.Repeat || State.Value != Visibility.Visible || textBoxFocused || !review.CanCopyFlag)
                return false;

            CopyFlag();
            return true;
        }

        public void OnReleased(KeyBindingReleaseEvent<PlatformAction> e)
        {
        }

        /// <summary>A text box keeps the copy and paste keys for its text.</summary>
        private bool textBoxFocused => GetContainingInputManager()?.FocusedDrawable is TextBox;

        private void close()
        {
            if (State.Value == Visibility.Visible)
                this.HidePopover();
        }

        private bool wasOpen;

        protected override void PopIn()
        {
            base.PopIn();
            wasOpen = true;

            if (IsEditor && review.Session is EditorReviewSession session)
                session.TimestampTarget = timestampTarget;
        }

        protected override void PopOut()
        {
            base.PopOut();
            releaseTimestamp();

            // Also runs once before it first opens.
            if (wasOpen)
                keepTyped();

            cancelPutBack();
        }

        protected override void Dispose(bool isDisposing)
        {
            releaseTimestamp();
            cancelPutBack();
            base.Dispose(isDisposing);
        }

        private void releaseTimestamp()
        {
            if (review?.Session is EditorReviewSession session && session.TimestampTarget == timestampTarget)
                session.TimestampTarget = null;
        }

        /// <summary>
        /// The editor's timestamp was clicked: puts the clock's time in the detail box, when the box takes a time
        /// or a comment. A box that is empty, or holds only a time, takes the new time in its place; a comment
        /// gets it added at its end, so "should start at" and a click reads "should start at 00:21:751".
        /// </summary>
        /// <returns>Whether the time was taken; false leaves the click to the timestamp's own seek box.</returns>
        private bool takeTimestamp(double time)
        {
            if (State.Value != Visibility.Visible || (DetailInput != ReviewDetailInput.Time && DetailInput != ReviewDetailInput.Text))
                return false;

            string stamp = ReviewFlagText.FormatTime(time);
            string typed = DetailBox.Text;

            DetailBox.Text = string.IsNullOrWhiteSpace(typed) || ReviewFlagText.TryParseTime(typed, out _)
                ? stamp
                : typed.TrimEnd() + " " + stamp;

            // Back to the box, caret at the end, so the reviewer can go on typing.
            Schedule(() => GetContainingFocusManager()?.ChangeFocus(DetailBox));
            return true;
        }

        private void showMessage(string text, bool refused = true)
        {
            MessageText = text;
            message.Colour = refused ? refusalColour : Colour4.White;
            message.Text = text;
            message.Alpha = 1;
        }

        private void hideMessage()
        {
            MessageText = string.Empty;
            message.Alpha = 0;
        }

        private static RoundedButton actionButton(string text, System.Action action) => new RoundedButton
        {
            Text = text,
            Action = action,
            Width = (width - 8) / 3,
            Height = 30,
        };

        private static RoundedButton wideButton(string text, System.Action action) => new RoundedButton
        {
            Text = text,
            Action = action,
            RelativeSizeAxes = Axes.X,
            Height = 30,
        };

        /// <summary>
        /// One of a set of choices: a block in the choice's colour, full while picked and faint otherwise.
        /// </summary>
        public partial class ChoiceButton : OsuClickableContainer
        {
            private readonly Box background;
            private readonly OsuSpriteText label;

            public ChoiceButton(string text, Colour4 colour)
            {
                Height = 28;
                Masking = true;
                CornerRadius = 5;

                // Dark lettering on the pale kinds, light on the rest.
                float luminance = 0.299f * colour.R + 0.587f * colour.G + 0.114f * colour.B;

                Children = new Drawable[]
                {
                    background = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = colour,
                    },
                    label = new OsuSpriteText
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Text = text,
                        Font = OsuFont.GetFont(size: 14, weight: FontWeight.SemiBold),
                        Colour = luminance > 0.55f ? TypeBeatStyle.Background : Colour4.White,
                    },
                };

                Selected = false;
            }

            public bool Selected
            {
                set
                {
                    background.Alpha = value ? 1 : 0.25f;
                    label.Alpha = value ? 1 : 0.7f;
                }
            }
        }
    }
}

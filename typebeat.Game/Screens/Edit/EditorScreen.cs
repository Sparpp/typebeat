// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Localisation;
using osu.Framework.Screens;
using typebeat.Game.Localisation;

namespace typebeat.Game.Screens.Edit
{
    /// <summary>
    /// TODO: eventually make this inherit Screen and add a local screen stack inside the Editor.
    /// </summary>
    public abstract partial class EditorScreen : VisibilityContainer
    {
        [Resolved]
        protected EditorBeatmap EditorBeatmap { get; private set; } = null!;

        protected override Container<Drawable> Content => content;
        private readonly Container content;

        public readonly EditorScreenMode Type;

        public virtual Rulesets.Mods.Mod[] TestGameplayMods => System.Array.Empty<Rulesets.Mods.Mod>();

        protected EditorScreen(EditorScreenMode type)
        {
            Type = type;

            Anchor = Anchor.Centre;
            Origin = Anchor.Centre;
            RelativeSizeAxes = Axes.Both;

            InternalChild = content = new PopoverContainer { RelativeSizeAxes = Axes.Both };
        }

        protected override void PopIn() => this.FadeIn();

        protected override void PopOut() => this.FadeOut();

        public virtual void OnExiting(ScreenExitEvent e)
        {
        }

        /// <summary>
        /// Puts text still being typed on this screen into the map, for a save the mapper asked for. The box it is typed in keeps its focus.
        /// </summary>
        public virtual void CommitPendingText()
        {
        }

        /// <summary>
        /// Whether the cursor is in a text box of this screen that belongs to a part of the map. What is typed next goes to the part the
        /// box was made for, so it is lost if that part is replaced meanwhile, also when nothing has been typed yet.
        /// </summary>
        public virtual bool IsTyping => false;

        #region Clipboard operations

        public BindableBool CanCopy { get; } = new BindableBool();

        /// <summary>
        /// Performs a "copy to clipboard" operation appropriate for the given screen.
        /// </summary>
        /// <remarks>
        /// Implementors are responsible for checking <see cref="CanCopy"/> themselves.
        /// </remarks>
        public virtual void Copy()
        {
        }

        public BindableBool CanPaste { get; } = new BindableBool();

        /// <summary>
        /// Performs a "paste from clipboard" operation appropriate for the given screen.
        /// </summary>
        /// <remarks>
        /// Implementors are responsible for checking <see cref="CanPaste"/> themselves.
        /// </remarks>
        public virtual void Paste()
        {
        }

        /// <summary>
        /// Performs a "clone" operation appropriate for the given screen: what <see cref="Copy"/> takes, put down again.
        /// </summary>
        public virtual void Clone()
        {
            Copy();
            Paste();
        }

        /// <summary>
        /// The Edit menu's label for <see cref="Paste"/> while this screen is current. A screen whose
        /// default paste does something more specific than "paste" names it here, by what is on the clipboard if need be.
        /// </summary>
        public Bindable<LocalisableString> PasteLabel { get; } = new Bindable<LocalisableString>(CommonStrings.Paste);

        /// <summary>
        /// Whether <see cref="PasteTimings"/> applies. Stays false on every screen that has no
        /// timing-only paste, which keeps the Edit menu's item disabled there.
        /// </summary>
        public BindableBool CanPasteTimings { get; } = new BindableBool();

        /// <summary>
        /// A paste that transfers TIMING only (<see cref="Input.Bindings.GlobalAction.EditorPasteTimings"/>, Ctrl+Shift+V by default), for a screen whose default paste also
        /// carries content: the lyric editor, where <see cref="Paste"/> puts a copied line down as is.
        /// </summary>
        /// <remarks>
        /// Implementors are responsible for checking <see cref="CanPasteTimings"/> themselves.
        /// </remarks>
        public virtual void PasteTimings()
        {
        }

        #endregion

        #region Clipboard operations while a review is placed

        /// <summary>
        /// Whether the Edit menu's Copy and Paste run <see cref="ReviewCopy"/> and <see cref="ReviewPaste"/> while the editor
        /// is locked for placing a review. Off (every screen but one that copies what is placed), they stay as they are:
        /// <see cref="Copy"/>, and a Paste refused like every change to the map.
        /// </summary>
        public virtual bool HasReviewClipboard => false;

        public BindableBool CanReviewCopy { get; } = new BindableBool();

        /// <summary>
        /// Copies what is selected of the review being placed.
        /// </summary>
        /// <remarks>
        /// Implementors are responsible for checking <see cref="CanReviewCopy"/> themselves.
        /// </remarks>
        public virtual void ReviewCopy()
        {
        }

        /// <summary>
        /// The Edit menu's label for <see cref="ReviewCopy"/>.
        /// </summary>
        public virtual LocalisableString ReviewCopyLabel => CommonStrings.Copy;

        public BindableBool CanReviewPaste { get; } = new BindableBool();

        /// <summary>
        /// Pastes into the review being placed.
        /// </summary>
        /// <remarks>
        /// Implementors are responsible for checking <see cref="CanReviewPaste"/> themselves.
        /// </remarks>
        public virtual void ReviewPaste()
        {
        }

        /// <summary>
        /// The Edit menu's label for <see cref="ReviewPaste"/>.
        /// </summary>
        public virtual LocalisableString ReviewPasteLabel => PasteLabel.Value;

        #endregion
    }
}

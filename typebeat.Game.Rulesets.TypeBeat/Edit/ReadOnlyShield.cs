// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// Wraps editing controls that must do nothing while the map is read-only (<see cref="LyricEditState.ReadOnly"/>):
    /// they are faded and take no input at all, and a text box inside that has focus when the lock starts loses it.
    /// </summary>
    public partial class ReadOnlyShield : Container
    {
        private readonly IBindable<bool> readOnly;

        public ReadOnlyShield(IBindable<bool> readOnly)
        {
            this.readOnly = readOnly.GetBoundCopy();
        }

        public bool Shielding => readOnly.Value;

        public override bool PropagatePositionalInputSubTree => !readOnly.Value && base.PropagatePositionalInputSubTree;

        public override bool PropagateNonPositionalInputSubTree => !readOnly.Value && base.PropagateNonPositionalInputSubTree;

        protected override void LoadComplete()
        {
            base.LoadComplete();

            readOnly.BindValueChanged(e =>
            {
                this.FadeTo(e.NewValue ? 0.4f : 1, 150, Easing.OutQuint);

                if (e.NewValue)
                    releaseFocus();
            }, true);
        }

        private void releaseFocus()
        {
            for (Drawable? d = GetContainingInputManager()?.FocusedDrawable; d != null; d = d.Parent)
            {
                if (d != this)
                    continue;

                GetContainingFocusManager()?.ChangeFocus(null);
                return;
            }
        }
    }
}

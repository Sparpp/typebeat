// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Input.States;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Overlays;

namespace typebeat.Game.Screens.Play
{
    public partial class HotkeyRetryOverlay : HoldToConfirmOverlay, IKeyBindingHandler<GlobalAction>
    {
        /// <summary>Whether the key that was just pressed types in the play, which then has it instead of the retry.</summary>
        public Func<InputState, bool> TypesInPlay { get; init; } = _ => false;

        public bool OnPressed(KeyBindingPressEvent<GlobalAction> e)
        {
            if (e.Repeat)
                return false;

            if (e.Action != GlobalAction.QuickRetry) return false;

            if (TypesInPlay(e.CurrentState)) return false;

            BeginConfirm();
            return true;
        }

        public void OnReleased(KeyBindingReleaseEvent<GlobalAction> e)
        {
            if (e.Action != GlobalAction.QuickRetry) return;

            AbortConfirm();
        }

        protected override void Confirm()
        {
            base.Confirm();

            // Not removing immediately can lead to delays due to async disposal.
            // This is done here rather than in `Player` because it's simpler to handle.
            RemoveAudioAdjustments();
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input;
using osu.Framework.Input.Events;
using osuTK;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// Sits behind the contents of one of song select's wings (the panels either side of the hand) and handles the mouse
    /// there: the hand neither turns nor reveals the background over a wing, and it can go back to the selection when the
    /// mouse comes into one.
    /// </summary>
    internal partial class WingInteractionContainer : Container
    {
        private readonly Action? resetCarouselPosition;

        /// <summary>
        /// Narrows the area down to where the wing shows something, if set. Takes a position in screen space.
        /// </summary>
        public Func<Vector2, bool>? Area { get; init; }

        private bool mouseContained;

        private InputManager inputManager = null!;

        /// <param name="resetCarouselPosition">Run when the mouse comes into the wing, if set.</param>
        public WingInteractionContainer(Action? resetCarouselPosition = null)
        {
            this.resetCarouselPosition = resetCarouselPosition;
        }

        // we want to block plain scrolls over a wing so that they don't turn the hand (a panel that scrolls takes them first),
        // but also we *don't* want to handle scrolls when they're combined with keyboard modifiers
        // as those will usually correspond to other interactions like adjusting volume.
        protected override bool OnScroll(ScrollEvent e) => !e.ControlPressed && !e.AltPressed && !e.ShiftPressed && !e.SuperPressed;

        protected override bool OnMouseDown(MouseDownEvent e) => true;

        public override bool ReceivePositionalInputAt(Vector2 screenSpacePos) => base.ReceivePositionalInputAt(screenSpacePos) && Area?.Invoke(screenSpacePos) != false;

        protected override void LoadComplete()
        {
            inputManager = GetContainingInputManager()!;
            base.LoadComplete();
        }

        protected override void Update()
        {
            base.Update();

            // We want to trigger an action whenever the cursor is in the wing.
            // Other elements in song select handle input, so rather than using `OnHover` let's check the true mouse position.
            if (ReceivePositionalInputAt(inputManager.CurrentState.Mouse.Position))
            {
                if (!mouseContained)
                {
                    mouseContained = true;
                    resetCarouselPosition?.Invoke();
                }
            }
            else
            {
                mouseContained = false;
            }
        }
    }
}

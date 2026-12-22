// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Utils;
using osuTK;
using typebeat.Game.Input;
using typebeat.Game.Screens.Play;

namespace typebeat.Game.Graphics.Containers
{
    /// <summary>
    /// Fits its content into the part of the screen the <see cref="IOnScreenKeyboard"/> leaves free. Does nothing where there is none.
    /// A pause closes the keyboard but keeps the content as it is, for when both are over.
    /// </summary>
    public partial class OnScreenKeyboardAvoidingContainer : Container
    {
        /// <summary>
        /// The least height the content is laid out in. A phone held sideways has less than this left above its keyboard, so the
        /// content is drawn smaller there instead of being squashed.
        /// </summary>
        private const float minimum_height = 360;

        protected override Container<Drawable> Content { get; }

        [Resolved(canBeNull: true)]
        private IOnScreenKeyboard? keyboard { get; set; }

        [Resolved]
        private OsuGameBase game { get; set; } = null!;

        [Resolved(canBeNull: true)]
        private IGameplayClock? gameplayClock { get; set; }

        private IBindable<bool>? isPaused;

        private bool frozen;

        /// <summary><see cref="IOnScreenKeyboard.CoveredHeight"/>, eased.</summary>
        private float covered;

        public OnScreenKeyboardAvoidingContainer()
        {
            RelativeSizeAxes = Axes.Both;
            InternalChild = Content = new Container { RelativeSizeAxes = Axes.Both };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            // From the first change on: the clock is stopped before the play starts too, and that is when the keyboard comes up.
            isPaused = gameplayClock?.IsPaused.GetBoundCopy();
            isPaused?.BindValueChanged(paused => frozen = paused.NewValue);
        }

        protected override void Update()
        {
            base.Update();

            if (keyboard == null || frozen || DrawHeight <= 0)
                return;

            covered = (float)Interpolation.DampContinuously(covered, keyboard.CoveredHeight.Value, 30, game.Clock.ElapsedFrameTime);

            var window = game.ScreenSpaceDrawQuad.AABBFloat;
            float free = Math.Clamp(ToLocalSpace(new Vector2(window.Centre.X, window.Bottom - covered * window.Height)).Y, 1, DrawHeight);
            float scale = Math.Min(1, free / minimum_height);

            Content.Scale = new Vector2(scale);
            Content.Size = new Vector2(1, free / DrawHeight) / scale;
        }
    }
}

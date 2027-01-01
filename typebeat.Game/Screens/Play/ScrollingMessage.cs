// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics;
using osu.Framework.Graphics.Pooling;

namespace typebeat.Game.Screens.Play
{
    /// <summary>
    /// Moves its content from the right edge to the left, at <see cref="Speed"/>: round and round for the replay ticker, or
    /// once across (<see cref="Repeats"/> off), which is how a danmu flies. Poolable, so the many one-shot passes of the danmu
    /// reuse their drawables; the ticker is never in a pool.
    /// </summary>
    public partial class ScrollingMessage : PoolableDrawable
    {
        /// <summary>The ticker's speed: 50 pixels a second.</summary>
        public const float DEFAULT_SPEED = 0.05f;

        /// <summary>The gap between the right edge and where the content starts from.</summary>
        public const float START_GAP = 10;

        private Drawable messageContent = null!;

        /// <summary>Pixels per millisecond of <see cref="MovementElapsed"/>.</summary>
        public float Speed { get; set; } = DEFAULT_SPEED;

        /// <summary>Whether the content comes round again from the right once it has left on the left.</summary>
        public bool Repeats { get; set; } = true;

        /// <summary>Whether the content fades in as it first appears.</summary>
        public bool FadesIn { get; set; } = true;

        /// <summary>Whether the content has crossed and left on the left, which only a message that does not repeat does.</summary>
        public bool HasPassed { get; private set; }

        /// <summary>How far the content has moved from where a pass starts.</summary>
        public float Travelled => pendingStart ?? DrawWidth + START_GAP - messageContent.X;

        /// <summary>How far on from the start the content is placed at its next update, after a <see cref="Restart"/>; null otherwise.</summary>
        private float? pendingStart;

        public ScrollingMessage(Drawable messageContent)
            : this()
        {
            SetContent(messageContent);
        }

        protected ScrollingMessage()
        {
            RelativeSizeAxes = Axes.X;
            AutoSizeAxes = Axes.Y;
        }

        /// <summary>Sets what moves. Once, before load.</summary>
        protected void SetContent(Drawable content) => InternalChild = messageContent = content;

        protected override void LoadComplete()
        {
            base.LoadComplete();

            if (FadesIn)
                messageContent.FadeInFromZero(2000, Easing.OutQuint);

            if (pendingStart == null)
                resetMessagePosition();
        }

        /// <summary>
        /// Starts a pass over: the content goes back to the right edge, moved on by <paramref name="travelled"/> pixels, as if
        /// the pass had begun that long ago.
        /// </summary>
        public void Restart(float travelled = 0)
        {
            HasPassed = false;
            pendingStart = travelled;
        }

        /// <summary>How long the content has moved for this frame, in milliseconds. The frame's own by default.</summary>
        protected virtual double MovementElapsed => Clock.ElapsedFrameTime;

        protected override void Update()
        {
            base.Update();

            if (pendingStart is float travelled)
            {
                pendingStart = null;
                resetMessagePosition();
                messageContent.X -= travelled;
                checkPassed();
                return;
            }

            if (HasPassed)
                return;

            if (messageContent.X + messageContent.DrawWidth > 0)
                messageContent.X -= (float)MovementElapsed * Speed;
            else if (Repeats)
                resetMessagePosition();

            checkPassed();
        }

        private void checkPassed()
        {
            if (Repeats || HasPassed || messageContent.X + messageContent.DrawWidth > 0)
                return;

            HasPassed = true;
            OnPassed();
        }

        /// <summary>Called once a message that does not repeat has left on the left.</summary>
        protected virtual void OnPassed()
        {
        }

        private void resetMessagePosition()
        {
            messageContent.X = DrawWidth + START_GAP;
        }
    }
}

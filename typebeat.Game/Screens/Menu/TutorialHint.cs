// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// "Click me!" with an arrow, both drawn by hand, growing and shrinking the whole time. Its origin is the tip of the arrow.
    /// </summary>
    public partial class TutorialHint : CompositeDrawable
    {
        /// <summary>
        /// How much larger it gets.
        /// </summary>
        public const float GROWTH = 1.04f;

        private const double beat_duration = 550;

        // Everything below is in pixels of a 1920x1080 screen, as it was drawn. The pictures have twice as many.
        private const float to_units = 768f / 1080;

        private static readonly Vector2 drawing = new Vector2(327, 179);
        private static readonly Vector2 tip = new Vector2(324, 170);
        private static readonly RectangleF words = new RectangleF(0, 0, 293, 95);
        private static readonly RectangleF arrow = new RectangleF(159, 71, 168, 108);

        /// <summary>
        /// The corner the arrow points to.
        /// </summary>
        public readonly Anchor PointsTo;

        /// <param name="pointsTo">The corner the arrow points to. The words stay the right way round to the left as well.</param>
        public TutorialHint(Anchor pointsTo = Anchor.BottomRight)
        {
            PointsTo = pointsTo;

            Size = drawing * to_units;
            OriginPosition = new Vector2(pointsTo == Anchor.BottomLeft ? drawing.X - tip.X : tip.X, tip.Y) * to_units;
        }

        [BackgroundDependencyLoader]
        private void load(TextureStore textures)
        {
            bool toTheLeft = PointsTo == Anchor.BottomLeft;

            InternalChildren = new Drawable[]
            {
                new Sprite
                {
                    Position = new Vector2(toTheLeft ? drawing.X - words.Right : words.X, words.Y) * to_units,
                    Size = words.Size * to_units,
                    Texture = textures.Get(@"Menu/click-me-words"),
                },
                new Sprite
                {
                    Origin = toTheLeft ? Anchor.TopRight : Anchor.TopLeft,
                    Position = new Vector2(toTheLeft ? drawing.X - arrow.Right : arrow.X, arrow.Y) * to_units,
                    Size = arrow.Size * to_units,
                    Scale = new Vector2(toTheLeft ? -1 : 1, 1),
                    Texture = textures.Get(@"Menu/click-me-arrow"),
                },
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            this.ScaleTo(GROWTH, beat_duration, Easing.InOutSine)
                .Then()
                .ScaleTo(1, beat_duration, Easing.InOutSine)
                .Loop();
        }
    }
}

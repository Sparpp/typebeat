// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Graphics;
using typebeat.Game.Screens.Edit.Components.Timelines.Summary.Parts;
using osuTK;

namespace typebeat.Game.Screens.Edit.Compose.Components.Timeline
{
    /// <summary>
    /// The bookmarks, as lines over the waveform.
    /// </summary>
    public partial class TimelineBookmarkDisplay : TimelinePart<TimelineBookmarkDisplay.BookmarkPiece>
    {
        private readonly BindableList<int> bookmarks = new BindableList<int>();

        // The timeline is dragged and clicked through them.
        public override bool PropagatePositionalInputSubTree => false;

        protected override void LoadBeatmap(EditorBeatmap beatmap)
        {
            base.LoadBeatmap(beatmap);

            bookmarks.UnbindAll();
            bookmarks.BindTo(beatmap.Bookmarks);
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            bookmarks.BindCollectionChanged((_, _) =>
            {
                Clear();
                foreach (int bookmark in bookmarks)
                    Add(new BookmarkPiece(bookmark));
            }, true);
        }

        public partial class BookmarkPiece : CompositeDrawable
        {
            private const float line_width = 2;

            public BookmarkPiece(int time)
            {
                RelativePositionAxes = Axes.X;
                X = time;

                RelativeSizeAxes = Axes.Y;
                Width = line_width;
                Origin = Anchor.TopCentre;
            }

            [BackgroundDependencyLoader]
            private void load(OsuColour colours)
            {
                Colour = colours.Blue;

                InternalChildren = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both },
                    // Beside the line and not on it, as the playhead covers the line of a bookmark that was just added.
                    new SpriteIcon
                    {
                        Anchor = Anchor.TopRight,
                        Position = new Vector2(3, 2),
                        Size = new Vector2(12),
                        Icon = FontAwesome.Solid.Bookmark,
                    },
                };
            }
        }
    }
}

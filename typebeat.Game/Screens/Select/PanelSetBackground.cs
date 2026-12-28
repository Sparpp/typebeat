// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Threading;
using osu.Framework.Allocation;
using osu.Framework.Extensions.PolygonExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Colour;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Beatmaps;
using typebeat.Game.Overlays;

namespace typebeat.Game.Screens.Select
{
    public partial class PanelSetBackground : Container
    {
        [Resolved]
        private BeatmapCarousel? beatmapCarousel { get; set; }

        private Sprite? sprite;

        private WorkingBeatmap? working;

        private CancellationTokenSource? loadCancellation;

        /// <summary>
        /// The picture being loaded on a load thread, until it is shown.
        /// </summary>
        private PanelBeatmapBackground? pendingPicture;

        /// <summary>
        /// Whether <see cref="DropLoadOutOfView"/> dropped the load, which then starts again only in view.
        /// </summary>
        private bool loadDropped;

        private double timeSinceUnpool;

        /// <summary>
        /// Whether a picture is being loaded on a load thread, queued or under way.
        /// </summary>
        internal bool IsLoading => pendingPicture != null;

        /// <summary>
        /// How many loads have been queued for a load thread, to tell one that goes on from one dropped and queued again.
        /// </summary>
        internal int LoadsQueued { get; private set; }

        public WorkingBeatmap? Beatmap
        {
            get => working;
            set
            {
                if (working == null && value == null)
                    return;

                // this guard papers over excessive refreshes of the background asset which occur if `working == value` type guards are used.
                // the root cause of why `working == value` type guards fail here is that `SongSelect` will invalidate working beatmaps very often
                // (via https://github.com/ppy/osu/blob/d3ae20dd882381e109c20ca00ee5237e4dd1750d/typebeat.Game/Screens/SelectV2/SongSelect.cs#L506-L507),
                // due to a variety of causes, ranging from "someone typed a letter in the search box" (which triggers a refilter -> presentation of new items -> `ensureGlobalBeatmapValid()`),
                // to "someone just went into the editor and replaced every single file in the set, including the background".
                // the following guard approximates the most appropriate debounce criterion, which is the contents of the actual asset that is supposed to be displayed in the background,
                // i.e. if the hash of the new background file matches the old, then we do not bother updating the working beatmap here.
                //
                // note that this is basically a reimplementation of the caching scheme in `WorkingBeatmapCache.getBackgroundFromStore()`,
                // which cannot be used directly by retrieving the texture and checking texture reference equality,
                // because missing the cache would incur a synchronous texture load on the update thread.
                if (getBackgroundFileHash(working) == getBackgroundFileHash(value))
                    return;

                working = value;

                loadCancellation?.Cancel();
                loadCancellation = null;
                pendingPicture = null;
                loadDropped = false;

                previousSprite?.Expire();
                previousSprite = null;

                // A picture that is replaced by another stays until that one is there.
                if (value != null)
                    previousSprite = sprite;
                else
                    sprite?.Expire();

                sprite = null;
                shownBy = null;

                timeSinceUnpool = 0;
            }
        }

        /// <summary>
        /// The picture before the current one, while that is not there yet.
        /// </summary>
        private Sprite? previousSprite;

        /// <summary>
        /// Where the picture can be found already loaded.
        /// </summary>
        private PanelSetBackground? shownBy;

        /// <summary>
        /// Shows the picture of another card, at once if that has it on display.
        /// </summary>
        public void ShowSameAs(PanelSetBackground other)
        {
            Beatmap = other.Beatmap;

            if (sprite != null)
                return;

            shownBy = other;

            // Now rather than at the next update, which for a card that has already updated this frame comes only after the frame is drawn.
            if (IsLoaded && (other.sprite ?? other.shownBy?.sprite) != null)
                loadContentIfRequired();
        }

        private static string? getBackgroundFileHash(WorkingBeatmap? working)
            => working?.BeatmapSetInfo.GetFile(working.BackgroundFile)?.File.Hash;

        public PanelSetBackground()
        {
            RelativeSizeAxes = Axes.Both;
            CornerRadius = HandGeometry.CORNER_RADIUS;
            Masking = true;

            // Add some level of smoothness around the rounded edges to give more visual polish (make it anti-aliased).
            MaskingSmoothness = 2f;
        }

        protected override void Update()
        {
            base.Update();

            loadContentIfRequired();
        }

        [BackgroundDependencyLoader]
        private void load(OverlayColourProvider colourProvider)
        {
            // The card lays its own scrim over the picture where its text sits.
            InternalChildren = new Drawable[]
            {
                new Box
                {
                    Depth = 1,
                    RelativeSizeAxes = Axes.Both,
                    Colour = ColourInfo.GradientVertical(colourProvider.Background3, colourProvider.Background4),
                },
            };
        }

        private void loadContentIfRequired()
        {
            // A load is already in progress if the cancellation token is non-null.
            if (loadCancellation != null || working == null)
                return;

            if (loadDropped)
            {
                if (!inView())
                    return;

                loadDropped = false;
            }

            // The other card may itself only just have taken over from a third.
            var loaded = shownBy?.sprite ?? shownBy?.shownBy?.sprite;
            shownBy = null;

            if (loaded != null)
            {
                // It is in memory while the other card shows it, so there is nothing to wait for.
                loadCancellation = new CancellationTokenSource();

                var picture = createPicture(working);
                LoadComponent(picture);
                show(picture, loaded.Alpha);
                return;
            }

            if (beatmapCarousel != null)
            {
                Quad containingSsdq = beatmapCarousel.ScreenSpaceDrawQuad;

                // One may ask why we are not using `DelayedLoadWrapper` for this delayed load logic.
                //
                // - Using `DelayedLoadWrapper` would only allow us to load content when on screen, but we want to preload while panels are off-screen.
                //   This allows a more seamless experience when a user is scrolling at a moderate speed, as we are loading in backgrounds before they
                //   enter the visible viewport.
                // - By using a slightly customised formula to decide when to start the load, we can coerce the loading of backgrounds into an order that
                //   prioritises cards which are closest to the middle of the hand. Basically, we want to load backgrounds "outwards" from the visual
                //   centre to give the user the best experience possible.
                float timeUpdatingBeforeLoad = Math.Abs(containingSsdq.Centre.X - ScreenSpaceDrawQuad.Centre.X) / containingSsdq.Width * 100;

                timeSinceUnpool += Time.Elapsed;

                // We only trigger a load after this set has been in an updating state for a set amount of time.
                if (timeSinceUnpool <= timeUpdatingBeforeLoad)
                    return;
            }

            loadCancellation = new CancellationTokenSource();

            var pending = pendingPicture = createPicture(working);
            LoadsQueued++;

            LoadComponentAsync(pending, s =>
            {
                pendingPicture = null;
                show(s, 0);
            }, loadCancellation.Token);
        }

        /// <summary>
        /// For a card on its way out of the hand (its item is gone and it is fading away), which calls this every frame until it is gone (see
        /// <see cref="HandCard.Pictures"/>): out of view, the picture drops a load that no load thread has begun yet. The card would be gone
        /// before the picture could be seen, and the load threads are better spent on the cards that stay, as a fast turn of the hand sends a
        /// stream of cards past, each queueing a load while it is in view. A load that has begun is left to finish, as its work is done either
        /// way. What is already shown stays, and so does <see cref="Beatmap"/>, for the cards that take its place (<see cref="ShowSameAs"/>).
        /// In view (on its way to another card's place, or in the ring) it goes on loading, and one that dropped its load loads again once it is
        /// in view.
        /// </summary>
        public void DropLoadOutOfView()
        {
            if (pendingPicture?.LoadState != LoadState.NotLoaded || inView())
                return;

            loadCancellation!.Cancel();
            loadCancellation = null;
            pendingPicture = null;
            loadDropped = true;
        }

        private bool inView() => beatmapCarousel?.ScreenSpaceDrawQuad.Intersects(ScreenSpaceDrawQuad) != false;

        private static PanelBeatmapBackground createPicture(WorkingBeatmap working) => new PanelBeatmapBackground(working)
        {
            RelativeSizeAxes = Axes.Both,
            Anchor = Anchor.Centre,
            Origin = Anchor.Centre,
            FillMode = FillMode.Fill,
        };

        private void show(Sprite picture, float initialAlpha)
        {
            AddInternal(sprite = picture);
            bool spriteOnScreen = beatmapCarousel?.ScreenSpaceDrawQuad.Intersects(sprite.ScreenSpaceDrawQuad) != false;
            double fadeDuration = spriteOnScreen ? 400 : 0;

            sprite.Alpha = initialAlpha;
            sprite.FadeIn(fadeDuration, Easing.OutQuint);

            previousSprite?.Delay(fadeDuration).Expire();
            previousSprite = null;
        }

        public partial class PanelBeatmapBackground : Sprite
        {
            private readonly IWorkingBeatmap working;

            public PanelBeatmapBackground(IWorkingBeatmap working)
            {
                ArgumentNullException.ThrowIfNull(working);

                this.working = working;
            }

            [BackgroundDependencyLoader]
            private void load()
            {
                // The whole picture rather than the panel texture: that one is cropped to a thin strip for the old
                // list panels, while a card shows the picture upright.
                Texture = working.GetBackground();
            }
        }
    }
}

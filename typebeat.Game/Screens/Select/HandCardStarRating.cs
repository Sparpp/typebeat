// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Threading;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Drawables;
using typebeat.Game.Graphics.UserInterface;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// The row at the top of a card for one difficulty: the local rank on it, its star rating, and that in stars.
    /// </summary>
    public partial class HandCardStarRating : FillFlowContainer
    {
        private PanelLocalRankDisplay localRank = null!;
        private StarRatingDisplay starRatingDisplay = null!;
        private StarCounter starCounter = null!;

        private IBindable<StarDifficulty>? starDifficultyBindable;
        private CancellationTokenSource? starDifficultyCancellationSource;

        [Resolved]
        private BeatmapDifficultyCache difficultyCache { get; set; } = null!;

        /// <summary>
        /// The colour the star rating is shown in.
        /// </summary>
        public Color4 DifficultyColour => starRatingDisplay.DisplayedDifficultyColour;

        public HandCardStarRating()
        {
            Direction = FillDirection.Horizontal;
            Spacing = new Vector2(4);
            AutoSizeAxes = Axes.Both;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            Children = new Drawable[]
            {
                localRank = new PanelLocalRankDisplay
                {
                    Scale = new Vector2(0.8f),
                    Origin = Anchor.CentreLeft,
                    Anchor = Anchor.CentreLeft,
                },
                starRatingDisplay = new StarRatingDisplay(default, StarRatingDisplaySize.Small, animated: true)
                {
                    Origin = Anchor.CentreLeft,
                    Anchor = Anchor.CentreLeft,
                },
                starCounter = new StarCounter
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Scale = new Vector2(0.4f)
                }
            };
        }

        /// <summary>
        /// Shows the rating of <paramref name="beatmap"/>, or with <see langword="null"/> stops following that of the last one.
        /// </summary>
        public void ShowRatingOf(BeatmapInfo? beatmap)
        {
            StopCalculating();

            localRank.Beatmap = beatmap;
            starDifficultyBindable = null;

            if (beatmap == null)
                return;

            starDifficultyCancellationSource = new CancellationTokenSource();
            starDifficultyBindable = difficultyCache.GetBindableDifficulty(beatmap, starDifficultyCancellationSource.Token, SongSelect.DIFFICULTY_CALCULATION_DEBOUNCE);
            starDifficultyBindable.BindValueChanged(starDifficulty =>
            {
                starRatingDisplay.Current.Value = starDifficulty.NewValue;
                starCounter.Current = (float)starDifficulty.NewValue.Stars;
            }, true);
        }

        /// <summary>
        /// Gives up on a star rating still being calculated. What is shown stays.
        /// </summary>
        public void StopCalculating()
        {
            starDifficultyCancellationSource?.Cancel();
            starDifficultyCancellationSource = null;
        }

        protected override void Update()
        {
            base.Update();
            starCounter.Colour = DifficultyColour;
        }
    }
}

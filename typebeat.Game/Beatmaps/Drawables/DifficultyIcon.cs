// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using typebeat.Game.Graphics;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Mods;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Beatmaps.Drawables
{
    public partial class DifficultyIcon : CompositeDrawable, IHasCustomTooltip<DifficultyIconTooltipContent>
    {
        /// <summary>
        /// Size of this difficulty icon.
        /// </summary>
        public new Vector2 Size
        {
            get => iconContainer.Size;
            set => iconContainer.Size = value;
        }

        /// <summary>
        /// Which type of tooltip to show. Only works if a beatmap was provided at construction time.
        /// </summary>
        public DifficultyIconTooltipType TooltipType { get; set; } = DifficultyIconTooltipType.StarRating;

        /// <summary>
        /// Draw a rounded square instead of lazer's disc.
        /// </summary>
        public bool SquareBackground { get; init; }

        private const float square_corner_radius_ratio = 0.2f;

        private readonly IBeatmapInfo? beatmap;

        private readonly IRulesetInfo ruleset;

        private readonly Mod[]? mods;

        private Drawable background = null!;

        private Container backgroundContainer = null!;

        private readonly Container iconContainer;

        [Resolved]
        private OsuColour colours { get; set; } = null!;

        private readonly BindableWithCurrent<StarDifficulty> difficulty = new BindableWithCurrent<StarDifficulty>();

        // TODO: remove this after old song select is gone.
        public virtual Bindable<StarDifficulty> Current
        {
            get => difficulty.Current;
            set => difficulty.Current = value;
        }

        /// <summary>
        /// Creates a new <see cref="DifficultyIcon"/>. Will use provided beatmap's <see cref="BeatmapInfo.StarRating"/> for initial value.
        /// </summary>
        /// <param name="beatmap">The beatmap to be displayed in the tooltip, and to be used for the initial star rating value.</param>
        /// <param name="mods">An array of mods to account for in the calculations</param>
        /// <param name="ruleset">An optional ruleset to be used for the icon display, in place of the beatmap's ruleset.</param>
        public DifficultyIcon(IBeatmapInfo beatmap, IRulesetInfo? ruleset = null, Mod[]? mods = null)
        {
            this.beatmap = beatmap;
            this.mods = mods;
            this.ruleset = ruleset ?? beatmap.Ruleset;

            Current.Value = new StarDifficulty(beatmap.StarRating, 0);

            AutoSizeAxes = Axes.Both;
            InternalChild = iconContainer = new Container { Size = new Vector2(20f) };
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            iconContainer.Children = new Drawable[]
            {
                backgroundContainer = (SquareBackground ? new Container() : new CircularContainer()).With(c =>
                {
                    c.RelativeSizeAxes = Axes.Both;
                    c.Anchor = Anchor.Centre;
                    c.Origin = Anchor.Centre;
                    c.Masking = true;
                    c.EdgeEffect = new EdgeEffectParameters
                    {
                        Colour = Color4.Black.Opacity(0.06f),
                        Type = EdgeEffectType.Shadow,
                        Radius = 3,
                    };
                    c.Child = background = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                    };
                }),
            };
        }

        protected override void Update()
        {
            base.Update();

            if (SquareBackground)
                backgroundContainer.CornerRadius = backgroundContainer.DrawWidth * square_corner_radius_ratio;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            Current.BindValueChanged(difficulty =>
            {
                background.FadeColour(colours.ForStarDifficulty(difficulty.NewValue.Stars), 200);
            }, true);

            background.FinishTransforms();
        }

        ITooltip<DifficultyIconTooltipContent> IHasCustomTooltip<DifficultyIconTooltipContent>.
            GetCustomTooltip() => new DifficultyIconTooltip();

        DifficultyIconTooltipContent IHasCustomTooltip<DifficultyIconTooltipContent>.
            TooltipContent => (TooltipType != DifficultyIconTooltipType.None && beatmap != null ? new DifficultyIconTooltipContent(beatmap, Current, ruleset, mods, TooltipType) : null)!;
    }

    public enum DifficultyIconTooltipType
    {
        /// <summary>
        /// No tooltip.
        /// </summary>
        None,

        /// <summary>
        /// Star rating only.
        /// </summary>
        StarRating,

        /// <summary>
        /// Star rating, OD, HP, CS, AR, length, and max combo.
        /// </summary>
        Extended,
    }
}

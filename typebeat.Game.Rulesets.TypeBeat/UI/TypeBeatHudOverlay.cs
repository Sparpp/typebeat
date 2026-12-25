// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Beatmaps;
using typebeat.Game.Input;
using typebeat.Game.Rulesets.UI;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Screens.Play;
using typebeat.Game.Skinning;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    /// <summary>
    /// Skin layout layer for the typing readouts. Each counter is a separate serialisable drawable,
    /// so the skin editor can move and scale it without changing its neighbours. It stays inside
    /// the playfield's lyric clock container, alongside the engine ticker and lyric stage.
    /// </summary>
    public partial class TypeBeatHudOverlay : SkinnableContainer
    {
        public const string INELIGIBLE_TEXT = PerformancePointsDisplay.INELIGIBLE_TEXT;

        [Resolved(canBeNull: true)]
        private DrawableRuleset? drawableRuleset { get; set; }

        private readonly Bindable<bool> interfaceShown = new Bindable<bool>(true);

        public TypeBeatHudOverlay(RulesetInfo? ruleset = null)
            : base(new GlobalSkinnableContainerLookup(GlobalSkinnableContainers.TypeBeatCounters, ruleset), createDefaultComponents)
        {
            RelativeSizeAxes = Axes.Both;
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            if (drawableRuleset != null)
                interfaceShown.BindTo(drawableRuleset.InterfaceShown);

            interfaceShown.BindValueChanged(shown => this.FadeTo(shown.NewValue ? 1 : 0, HUDOverlay.FADE_DURATION, HUDOverlay.FADE_EASING), true);
            FinishTransforms();
        }

        /// <summary>
        /// The rating the LIVE pp counter prices at. Unlike every finished surface it does not
        /// require a ranked map: a run on a local, pending or otherwise unranked map still shows
        /// what it would be worth, so a mapper testing their own map or a player on a set awaiting
        /// nomination sees a number rather than a dash. The unranked-mod and custom-rate gates
        /// stay, since those make the play worthless wherever it is set. The results screen keeps
        /// the map gate (<see cref="PerformancePointsDisplay.ForScore"/>), so the dash there is
        /// still the honest reading of what was earned.
        /// </summary>
        public static double? StarRatingFor(IBeatmap? playableBeatmap, IReadOnlyList<Mod>? mods)
            => PerformancePointsDisplay.StarRatingFor(playableBeatmap, mods, requireRankedMap: false);

        private static Container createDefaultComponents() => new DefaultComponents { RelativeSizeAxes = Axes.Both };

        /// <summary>
        /// The counters on either side of the middle, at the top. On a phone held upright the health bar reaches past the middle, so
        /// they go between it and the accuracy.
        /// </summary>
        private partial class DefaultComponents : Container
        {
            /// <summary>Less than a phone held sideways or a tablet has, more than a phone held upright.</summary>
            private const float narrow_width = 820;

            [Resolved(canBeNull: true)]
            private IOnScreenKeyboard? onScreenKeyboard { get; set; }

            private readonly Drawable wpm;
            private readonly Drawable pp;

            private bool narrow;

            public DefaultComponents()
            {
                Children = new[]
                {
                    wpm = new TypeBeatWpmCounter
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Position = new Vector2(-58, 24),
                    },
                    pp = new TypeBeatPpCounter
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Position = new Vector2(58, 24),
                    },
                };
            }

            protected override void Update()
            {
                base.Update();

                if (narrow == (onScreenKeyboard != null && DrawWidth < narrow_width))
                    return;

                // Only as it changes, so the layout editor can still move them.
                narrow = !narrow;
                wpm.X = narrow ? 42 : -58;
                pp.X = narrow ? 130 : 58;
            }
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.UI;
using typebeat.Game.Rulesets;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Play.HUD;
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

        // Only default layouts use this wrapper. Saved skins supply their own container.
        private partial class DefaultComponents : Container
        {
            [Resolved(canBeNull: true)]
            private HUDOverlay? hud { get; set; }

            private readonly ArcadeRankAccuracyBar accuracyBar;
            private readonly Drawable wpm;
            private readonly Drawable pp;
            private Vector2 barPosition = new Vector2(0, 20);
            private Vector2 wpmPosition = new Vector2(-58, 86);
            private Vector2 ppPosition = new Vector2(58, 86);
            private Vector2 barScale = Vector2.One;
            private bool customPlacement;

            public DefaultComponents()
            {
                Children = new Drawable[]
                {
                    accuracyBar = new ArcadeRankAccuracyBar
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Position = barPosition,
                    },
                    wpm = new TypeBeatWpmCounter
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Position = wpmPosition,
                    },
                    pp = new TypeBeatPpCounter
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Position = ppPosition,
                    },
                };
            }

            private static bool moved(Drawable item, Vector2 position) =>
                item.Anchor != Anchor.TopCentre || item.Origin != Anchor.TopCentre || item.Position != position;

            protected override void Update()
            {
                base.Update();

                if (customPlacement || DrawWidth <= 0 || DrawHeight <= 0)
                    return;

                // Stop automatic placement as soon as the editor changes this group.
                if (moved(accuracyBar, barPosition) || moved(wpm, wpmPosition) || moved(pp, ppPosition)
                    || accuracyBar.Scale != barScale || accuracyBar.Rotation != 0)
                {
                    customPlacement = true;
                    return;
                }

                float left = 12;
                float right = DrawWidth - 12;
                float top = 20;
                var side = hud?.RulesetHudReadouts;
                if (side != null)
                {
                    for (int i = 0; i < side.Count; i++)
                    {
                        if (side[i] is not DrawableGameplayLeaderboard board || !board.IsPresent || !board.HasVisibleScores)
                            continue;

                        var box = board.ScreenSpaceDrawQuad.AABBFloat;
                        var start = ToLocalSpace(box.TopLeft);
                        var end = ToLocalSpace(box.BottomRight);
                        if (start.Y > 220 || end.Y < top)
                            continue;

                        if (start.X < DrawWidth / 2 && end.X + 224 <= DrawWidth)
                            left = Math.Max(left, end.X + 10);
                        else if (start.X >= DrawWidth / 2 && start.X >= 224)
                            right = Math.Min(right, start.X - 10);
                        else if (end.Y + 150 < DrawHeight / 2)
                            top = Math.Max(top, end.Y + 10);
                    }
                }

                if (right <= left)
                    return;

                float scale = Math.Clamp((right - left) / Math.Max(1, accuracyBar.Width), 0.01f, DrawWidth < 820 ? 0.8f : 1f);
                float half = Math.Min((right - left) / 2, Math.Max(112, accuracyBar.Width * scale / 2));
                float centre = Math.Clamp(DrawWidth / 2, left + half, Math.Max(left + half, right - half));
                var main = hud?.MainHudReadouts;
                if (main != null)
                {
                    for (int i = 0; i < main.Count; i++)
                    {
                        if (main[i] is not Drawable item || !item.IsPresent || !item.Anchor.HasFlag(Anchor.y0) || item is LegacyHealthDisplay)
                            continue;

                        var box = item.ScreenSpaceDrawQuad.AABBFloat;
                        var start = ToLocalSpace(box.TopLeft);
                        var end = ToLocalSpace(box.BottomRight);
                        if (start.X < centre + half + 10 && end.X > centre - half - 10 && start.Y < 150 && end.Y < DrawHeight * 0.45f)
                            top = Math.Max(top, end.Y + 10);
                    }
                }

                float x = centre - DrawWidth / 2;
                float row = top + accuracyBar.Height * scale + 10;
                float spacing = Math.Max(58, (wpm.DrawWidth + pp.DrawWidth) / 4 + 6);
                accuracyBar.Scale = barScale = new Vector2(scale);
                accuracyBar.Position = barPosition = new Vector2(x, top);
                wpm.Position = wpmPosition = new Vector2(x - spacing, row);
                pp.Position = ppPosition = new Vector2(x + spacing, row);
            }
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Play.HUD;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Tutorial
{
    /// <summary>
    /// The counters of a play where they are in the game, with an outline around the ones that are being talked about.
    /// </summary>
    internal partial class TutorialCounters : CompositeDrawable
    {
        private readonly Outlined score;
        private readonly Outlined combo;
        private readonly Outlined pp;
        private readonly Outlined accuracy;

        public TutorialCounters()
        {
            RelativeSizeAxes = Axes.Both;

            InternalChildren = new Drawable[]
            {
                new ArgonWedgePiece
                {
                    Size = new Vector2(380, 72),
                    Position = new Vector2(-50, 15),
                },
                new ArgonWedgePiece
                {
                    Size = new Vector2(380, 72),
                    Position = new Vector2(-46, 20),
                },
                score = new Outlined(new ArgonScoreCounter { ShowLabel = { Value = false } })
                {
                    Origin = Anchor.TopRight,
                    Position = new Vector2(250, 50),
                },
                accuracy = new Outlined(new ArgonAccuracyCounter())
                {
                    Anchor = Anchor.TopRight,
                    Origin = Anchor.TopRight,
                    Position = new Vector2(-20, 20),
                },
                combo = new Outlined(new ArgonComboCounter())
                {
                    Anchor = Anchor.BottomLeft,
                    Origin = Anchor.BottomLeft,
                    Position = new Vector2(36, -66),
                    Scale = new Vector2(1.3f),
                },
                new TypeBeatWpmCounter
                {
                    Anchor = Anchor.TopCentre,
                    Origin = Anchor.TopCentre,
                    Position = new Vector2(-58, 24),
                },
                pp = new Outlined(new TypeBeatPpCounter())
                {
                    Anchor = Anchor.TopCentre,
                    Origin = Anchor.TopCentre,
                    Position = new Vector2(58, 24),
                },
            };
        }

        public TutorialFocus Focus
        {
            set
            {
                score.Shown = value == TutorialFocus.Score;
                combo.Shown = value == TutorialFocus.Score;
                pp.Shown = value == TutorialFocus.PerformancePoints;
                accuracy.Shown = value == TutorialFocus.Accuracy;
            }
        }

        private partial class Outlined : Container
        {
            private readonly TutorialOutline outline = new TutorialOutline();

            public Outlined(Drawable content)
            {
                AutoSizeAxes = Axes.Both;
                Children = new[] { content, outline };
            }

            public bool Shown
            {
                set => outline.Shown = value;
            }
        }
    }
}

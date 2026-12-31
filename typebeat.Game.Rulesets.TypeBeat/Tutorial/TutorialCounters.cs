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
    /// The counters of a play where they are in the game, with an outline around the ones that are being talked about, which are never grey.
    /// </summary>
    internal partial class TutorialCounters : CompositeDrawable
    {
        private readonly Outlined score;
        private readonly Outlined combo;
        private readonly Outlined pp;
        private readonly Outlined accuracy;

        private readonly TutorialGreyable others;
        private readonly Container talkedAbout;

        /// <param name="greyed">Whether they are grey until <see cref="BringBack"/>.</param>
        public TutorialCounters(bool greyed)
        {
            RelativeSizeAxes = Axes.Both;

            InternalChildren = new Drawable[]
            {
                others = new TutorialGreyable(greyed),
                talkedAbout = new Container { RelativeSizeAxes = Axes.Both },
            };

            others.Children = new Drawable[]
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
                talkAbout(score, value == TutorialFocus.Score);
                talkAbout(combo, value == TutorialFocus.Score);
                talkAbout(pp, value == TutorialFocus.PerformancePoints);
                talkAbout(accuracy, value == TutorialFocus.Accuracy);
            }
        }

        /// <inheritdoc cref="TutorialGreyable.BringBack"/>
        public void BringBack() => others.BringBack();

        private void talkAbout(Outlined counter, bool talkedAboutNow)
        {
            if (counter.Shown == talkedAboutNow)
                return;

            counter.Shown = talkedAboutNow;

            Container before = talkedAboutNow ? others : talkedAbout;
            Container now = talkedAboutNow ? talkedAbout : others;

            before.Remove(counter, false);
            now.Add(counter);
        }

        private partial class Outlined : Container
        {
            private readonly TutorialOutline outline = new TutorialOutline();
            private bool shown;

            public Outlined(Drawable content)
            {
                AutoSizeAxes = Axes.Both;
                Children = new[] { content, outline };
            }

            public bool Shown
            {
                get => shown;
                set => outline.Shown = shown = value;
            }
        }
    }
}

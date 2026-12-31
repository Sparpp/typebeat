// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Utils;
using typebeat.Game.Graphics;
using typebeat.Game.Screens.OnlinePlay.Matchmaking.RankedPlay;
using typebeat.Game.Screens.Play.HUD;
using osuTK;

namespace typebeat.Game.Screens.OnlinePlay.Matchmaking.Match.Gameplay
{
    /// <summary>
    /// The live scores of two sides, the local user's on the left, with a crown beside the higher one.
    /// </summary>
    public partial class SidesScoreDisplay : MatchScoreDisplay
    {
        private const float crown_size = 44;
        private const float crown_spacing = 12;

        public SpriteIcon Crown { get; private set; } = null!;

        private float crownTarget;

        public SidesScoreDisplay()
        {
            Team1Colour = RankedPlayColourScheme.BLUE.Primary;
            Team2Colour = RankedPlayColourScheme.RED.Primary;
        }

        [BackgroundDependencyLoader]
        private void load(OsuColour colours)
        {
            AddInternal(Crown = new SpriteIcon
            {
                Anchor = Anchor.TopCentre,
                Origin = Anchor.Centre,
                Icon = FontAwesome.Solid.Crown,
                Size = new Vector2(crown_size),
                Colour = colours.Yellow,
                Alpha = 0,
                AlwaysPresent = true,
            });
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            Team1Score.BindValueChanged(_ => updateCrown());
            Team2Score.BindValueChanged(_ => updateCrown(), true);
        }

        private void updateCrown() => Crown.FadeTo(Team1Score.Value == Team2Score.Value ? 0 : 1, 200);

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            if (Team1Score.Value > Team2Score.Value)
                crownTarget = Score1Text.X - Score1Text.DrawWidth / 2 - crown_spacing - crown_size / 2;
            else if (Team1Score.Value < Team2Score.Value)
                crownTarget = Score2Text.X + Score2Text.DrawWidth / 2 + crown_spacing + crown_size / 2;

            Crown.X = (float)Interpolation.DampContinuously(Crown.X, crownTarget, 80, Math.Abs(Time.Elapsed));
            Crown.Y = Score1Text.Y + Score1Text.Margin.Top + Score1Text.DrawHeight / 2;
        }
    }
}

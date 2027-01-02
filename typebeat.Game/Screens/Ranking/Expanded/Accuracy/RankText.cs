// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Online.Leaderboards;
using typebeat.Game.Scoring;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Screens.Ranking.Expanded.Accuracy
{
    /// <summary>
    /// The text that appears in the middle of the <see cref="AccuracyCircle"/> displaying the user's rank.
    /// </summary>
    public partial class RankText : CompositeDrawable
    {
        private readonly ScoreRank rank;

        private BufferedContainer flash = null!;
        private BufferedContainer superFlash = null!;
        private Drawable? animatedX;
        private GlowingSpriteText rankText = null!;
        private OsuSpriteText flashText = null!;

        public RankText(ScoreRank rank)
        {
            this.rank = rank;

            Anchor = Anchor.Centre;
            Origin = Anchor.Centre;

            Alpha = 0;
            AutoSizeAxes = Axes.Both;
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            InternalChildren = new Drawable[]
            {
                rankText = new GlowingSpriteText
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    UseFullGlyphHeight = false
                },
                superFlash = new BufferedContainer(cachedFrameBuffer: true)
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    BlurSigma = new Vector2(85),
                    Size = new Vector2(600),
                    Blending = BlendingParameters.Additive,
                    Alpha = 0,
                    Children = new[]
                    {
                        new Box
                        {
                            Colour = Color4.White,
                            Size = new Vector2(150),
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                        },
                    },
                },
                flash = new BufferedContainer(cachedFrameBuffer: true)
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    BlurSigma = new Vector2(35),
                    BypassAutoSizeAxes = Axes.Both,
                    Size = new Vector2(200),
                    Blending = BlendingParameters.Additive,
                    Alpha = 0,
                    Scale = new Vector2(1.8f),
                    Children = new[]
                    {
                        flashText = new OsuSpriteText
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            UseFullGlyphHeight = false,
                            Shadow = false
                        },
                    },
                },
            };

            SetLetters(rank, DrawableRank.GetRankLetter(rank));
        }

        // Reuse the same glyphs and flash buffers throughout the cycle.
        internal void SetLetters(ScoreRank colourRank, string letters)
        {
            bool triple = letters.Length == 3;
            flash.Colour = rankText.GlowColour = OsuColour.ForRank(colourRank);
            bool showX = colourRank == ScoreRank.EX && letters == "X";
            if (showX && animatedX == null)
            {
                animatedX = DrawableRank.CreateAnimatedX(76, false, true);
                AddInternal(animatedX);
            }
            if (animatedX != null)
                animatedX.Alpha = showX ? 1 : 0;
            rankText.Alpha = showX ? 0.38f : 1;
            rankText.TextColour = colourRank is ScoreRank.S or ScoreRank.SH or ScoreRank.X or ScoreRank.XH or ScoreRank.SSS
                ? DrawableRank.GetRankLetterColour(colourRank)
                : (osu.Framework.Graphics.Colour.ColourInfo)Color4.White;
            rankText.Spacing = flashText.Spacing = new Vector2(triple ? -9 : -15, 0);
            rankText.Font = flashText.Font = OsuFont.Numeric.With(size: triple ? 54 : 76);
            rankText.Text = flashText.Text = letters;
        }

        public void Appear()
        {
            this.FadeIn();

            if (rank < ScoreRank.A)
            {
                this
                    .MoveToOffset(new Vector2(0, -20))
                    .MoveToOffset(new Vector2(0, 20), 200, Easing.OutBounce);

                if (rank <= ScoreRank.D)
                {
                    this.Delay(700)
                        .RotateTo(5, 150, Easing.In)
                        .MoveToOffset(new Vector2(0, 3), 150, Easing.In);
                }

                this.FadeInFromZero(200, Easing.OutQuint);
                return;
            }

            if (animatedX != null)
                animatedX.ScaleTo(1.05f).ScaleTo(1, 3000, Easing.OutQuint);

            if (rank >= ScoreRank.S)
                rankText.ScaleTo(1.05f).ScaleTo(1, 3000, Easing.OutQuint);

            if (rank >= ScoreRank.X)
            {
                flash.FadeOutFromOne(3000);
                superFlash.FadeOutFromOne(800, Easing.OutQuint);
            }
            else
            {
                flash.FadeOutFromOne(1200, Easing.OutQuint);
            }
        }
    }
}

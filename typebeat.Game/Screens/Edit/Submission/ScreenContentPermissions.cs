// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays;

namespace typebeat.Game.Screens.Edit.Submission
{
    [LocalisableDescription(typeof(BeatmapSubmissionStrings), nameof(BeatmapSubmissionStrings.ContentPermissions))]
    public partial class ScreenContentPermissions : WizardScreen
    {
        [BackgroundDependencyLoader]
        private void load(OsuColour colours)
        {
            Content.Add(new OsuTextFlowContainer(cp => cp.Font = OsuFont.Default.With(size: CONTENT_FONT_SIZE))
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Anchor = Anchor.TopCentre,
                Origin = Anchor.TopCentre,
                Text = BeatmapSubmissionStrings.ContentPermissionsDisclaimer,
            });

            OsuTextFlowContainer ranking;

            Content.Add(ranking = new OsuTextFlowContainer(cp => cp.Font = OsuFont.Default.With(size: 24))
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Colour = colours.Red1,
            });

            ranking.AddText(BeatmapSubmissionStrings.RankedThreadDisclaimer);
            ranking.AddParagraph(BeatmapSubmissionStrings.AutoAlignerDisclaimer);
            ranking.AddText(BeatmapSubmissionStrings.AutoAlignerDisclaimerNot, cp => cp.Font = cp.Font.With(weight: FontWeight.Bold));
            ranking.AddText(BeatmapSubmissionStrings.AutoAlignerDisclaimerEnd);
            ranking.AddParagraph(BeatmapSubmissionStrings.TimingTip, cp =>
            {
                // Slanted, as the font has no italics. A slanted word takes up more room, which would widen the gaps.
                cp.Shear = OsuGame.SHEAR;
                cp.Margin = new MarginPadding { Right = -OsuGame.SHEAR.X * cp.Font.Size };
            });
        }

        public override LocalisableString? NextStepText => BeatmapSubmissionStrings.ContentPermissionsAcknowledgement;
    }
}

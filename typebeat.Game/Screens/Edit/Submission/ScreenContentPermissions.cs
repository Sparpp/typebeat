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

            Content.Add(new OsuTextFlowContainer(cp => cp.Font = OsuFont.Default.With(size: 24, weight: FontWeight.Bold))
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Text = LocalisableString.Interpolate($"{BeatmapSubmissionStrings.TimingDisclaimer} {BeatmapSubmissionStrings.TimingReviewDisclaimer}"),
                Colour = colours.Red1,
            });
        }

        public override LocalisableString? NextStepText => BeatmapSubmissionStrings.ContentPermissionsAcknowledgement;
    }
}

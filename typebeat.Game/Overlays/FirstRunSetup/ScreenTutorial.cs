// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Localisation;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;

namespace typebeat.Game.Overlays.FirstRunSetup
{
    /// <summary>
    /// Suggests the tutorial, as the last thing before the game.
    /// </summary>
    [LocalisableDescription(typeof(FirstRunSetupOverlayStrings), nameof(FirstRunSetupOverlayStrings.Tutorial))]
    public partial class ScreenTutorial : WizardScreen
    {
        [BackgroundDependencyLoader]
        private void load(FirstRunSetupOverlay setup)
        {
            Content.Children = new Drawable[]
            {
                new OsuTextFlowContainer(cp => cp.Font = OsuFont.Default.With(size: CONTENT_FONT_SIZE))
                {
                    Text = FirstRunSetupOverlayStrings.TutorialDescription,
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                },
                new RoundedButton
                {
                    RelativeSizeAxes = Axes.X,
                    Text = FirstRunSetupOverlayStrings.PlayTutorial,
                    Action = setup.PlayTutorial,
                },
            };
        }
    }
}

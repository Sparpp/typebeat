// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.FirstRunSetup;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The first-run setup's auto-aligner step, which a returning player can open with the aligner, Demucs or both already installed.
    /// </summary>
    public partial class TestSceneFirstRunLocalAligner : OsuTestScene
    {
        private ScreenStack stack = null!;
        private ScreenLocalAligner step = null!;

        [Test]
        public void TestStepOpensWhateverIsInstalled([Values] bool aligner, [Values] bool demucs)
        {
            AddStep("show the step", () => Child = new DependencyProvidingContainer
            {
                RelativeSizeAxes = Axes.Both,
                CachedDependencies = new (Type, object)[]
                {
                    (typeof(OverlayColourProvider), new OverlayColourProvider(OverlayColourScheme.Purple)),
                    (typeof(ILocalAlignerManager), new TestSceneImportLyricsAlignerGate.FakeAlignerManager { IsInstalled = aligner, DemucsInstalled = demucs }),
                },
                Child = stack = new ScreenStack { RelativeSizeAxes = Axes.Both },
            });
            AddStep("enter it", () => stack.Push(step = new ScreenLocalAligner()));
            AddUntilStep("the step is shown", () => step.IsLoaded && step.IsCurrentScreen() && buttons().Length == 2);

            AddAssert("only what is missing can be installed", () => buttons().Select(b => b.Enabled.Value), () => Is.EqualTo(new[] { !aligner, !demucs }));
            AddUntilStep("what is installed is ticked", () => buttons().Select(isTicked), () => Is.EqualTo(new[] { aligner, demucs }));
        }

        private ProgressRoundedButton[] buttons() => step.ChildrenOfType<ProgressRoundedButton>().ToArray();

        private static bool isTicked(ProgressRoundedButton button)
            => button.ChildrenOfType<SpriteIcon>().Single(i => i.Icon.Equals(FontAwesome.Solid.Check)).Alpha == 1;
    }
}

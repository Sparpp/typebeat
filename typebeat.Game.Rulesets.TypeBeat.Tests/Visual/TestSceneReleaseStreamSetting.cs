// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Settings;
using typebeat.Game.Overlays.Settings.Sections.General;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Updater;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The "Release stream" setting: it moves the install between Linear and Tactile, and says when that has to wait.
    /// </summary>
    public partial class TestSceneReleaseStreamSetting : OsuTestScene
    {
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Purple);

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        private TestUpdateManager manager = null!;

        [TearDownSteps]
        public void TearDownSteps() => AddStep("back to Linear", () => config.SetValue(OsuSetting.ReleaseStreamChoice, ReleaseStream.Linear));

        [Test]
        public void TestThePlayerPicksAStream()
        {
            show(null);

            AddStep("Tactile has a build of its own", () => manager.Differ(true));
            AddUntilStep("the setting can be changed", () => dropdown!.Current.Disabled, () => Is.False);
            AddAssert("no note", () => note.Value, () => Is.Null);
            AddAssert("on Linear", () => dropdown!.Current.Value, () => Is.EqualTo(ReleaseStream.Linear));
            AddStep("pick Tactile", () => dropdown!.Current.Value = ReleaseStream.Tactile);
            AddAssert("the setting follows", () => config.Get<ReleaseStream>(OsuSetting.ReleaseStreamChoice), () => Is.EqualTo(ReleaseStream.Tactile));
            AddAssert("and the updates", () => manager.Stream, () => Is.EqualTo(ReleaseStream.Tactile));
        }

        [Test]
        public void TestTactileCannotBePickedWhileItIsTheSameAsLinear()
        {
            show(null);

            AddAssert("not before the website has said", () => dropdown!.Current.Disabled);
            AddAssert("no note yet", () => note.Value, () => Is.Null);
            AddStep("it is the same", () => manager.Differ(false));
            AddUntilStep("the note shows", () => note.Value, () => Is.Not.Null);
            AddAssert("still not", () => dropdown!.Current.Disabled);

            AddStep("Tactile gets a build of its own", () => manager.Differ(true));
            AddUntilStep("now it can be", () => dropdown!.Current.Disabled, () => Is.False);
            AddStep("pick it", () => dropdown!.Current.Value = ReleaseStream.Tactile);

            AddStep("Linear catches up", () => manager.Differ(false));
            AddUntilStep("the note is back", () => note.Value, () => Is.Not.Null);
            AddAssert("still on Tactile", () => manager.Stream, () => Is.EqualTo(ReleaseStream.Tactile));
            AddStep("go to Linear", () => dropdown!.Current.Value = ReleaseStream.Linear);
            AddAssert("on it", () => manager.Stream, () => Is.EqualTo(ReleaseStream.Linear));
            AddAssert("and no way back for now", () => dropdown!.Current.Disabled);
        }

        [Test]
        public void TestASwitchThatHasToWaitSaysSo()
        {
            show(null);

            AddAssert("no note", () => note.Value, () => Is.Null);
            AddStep("no Linear build can open the database", () => manager.Wait(true));
            AddUntilStep("the note shows", () => note.Value, () => Is.Not.Null);
            AddStep("one can", () => manager.Wait(false));
            AddUntilStep("the note goes", () => note.Value, () => Is.Null);
        }

        /// <summary>Whoever packages the game decides its stream.</summary>
        [Test]
        public void TestAPackagedGameHasNoChoice()
        {
            AddStep("Tactile was picked once", () => config.SetValue(OsuSetting.ReleaseStreamChoice, ReleaseStream.Tactile));
            show(ReleaseStream.Linear);

            AddAssert("no dropdown", () => dropdown, () => Is.Null);
            AddAssert("the updates are Linear's", () => manager.Stream, () => Is.EqualTo(ReleaseStream.Linear));
        }

        private FormEnumDropdown<ReleaseStream>? dropdown => this.ChildrenOfType<FormEnumDropdown<ReleaseStream>>().SingleOrDefault();

        private Bindable<SettingsNote.Data?> note => this.ChildrenOfType<SettingsItemV2>().First().Note;

        private void show(ReleaseStream? fixedStream)
        {
            AddStep("show the update settings", () =>
            {
                var notifications = new NotificationOverlay();
                manager = new TestUpdateManager(fixedStream);

                Child = new DependencyProvidingContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    CachedDependencies = new (Type, object)[] { (typeof(INotificationOverlay), notifications), (typeof(UpdateManager), manager) },
                    Children = new Drawable[]
                    {
                        new Box { RelativeSizeAxes = Axes.Both, Colour = colourProvider.Background4 },
                        manager,
                        new Container
                        {
                            Width = SettingsPanel.PANEL_WIDTH,
                            AutoSizeAxes = Axes.Y,
                            Child = new UpdateSettings(),
                        },
                    },
                };
            });
            AddUntilStep("loaded", () => this.ChildrenOfType<UpdateSettings>().SingleOrDefault()?.IsLoaded == true);
        }

        private partial class TestUpdateManager : UpdateManager
        {
            public override ReleaseStream? FixedReleaseStream { get; }

            public ReleaseStream Stream => ReleaseStream;

            public TestUpdateManager(ReleaseStream? fixedStream)
            {
                FixedReleaseStream = fixedStream;
            }

            public void Wait(bool waiting) => SetWaitingToSwitch(waiting);

            public void Differ(bool differs) => SetTactileDiffers(differs);
        }
    }
}

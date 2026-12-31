// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Threading.Tasks;
using osu.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Localisation;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.Multiplayer;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Updater;

namespace typebeat.Game.Overlays.Settings.Sections.General
{
    public partial class UpdateSettings : SettingsSubsection
    {
        protected override LocalisableString Header => GeneralSettingsStrings.UpdateHeader;

        private SettingsButtonV2 checkForUpdatesButton = null!;

        [Resolved]
        private UpdateManager? updateManager { get; set; }

        [Resolved]
        private INotificationOverlay? notifications { get; set; }

        [Resolved]
        private OsuGame? game { get; set; }

        private readonly IBindable<bool> waitingToSwitch = new BindableBool();

        private readonly IBindable<bool?> tactileDiffers = new Bindable<bool?>();

        private Bindable<ReleaseStream> chosenStream = null!;

        /// <summary>
        /// What the dropdown shows. Not the setting itself, which must stay free to change while the dropdown is locked.
        /// </summary>
        private readonly Bindable<ReleaseStream> shownStream = new Bindable<ReleaseStream>();

        private SettingsItemV2 streamSetting = null!;

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            // Phones have no test releases.
            if (RuntimeInfo.IsDesktop && updateManager != null && updateManager.FixedReleaseStream == null)
            {
                Add(streamSetting = new SettingsItemV2(new FormEnumDropdown<ReleaseStream>
                {
                    Caption = GeneralSettingsStrings.ReleaseStream,
                    Current = shownStream,
                })
                {
                    Keywords = new[] { @"version", @"beta", @"prerelease" },
                });

                chosenStream = config.GetBindable<ReleaseStream>(OsuSetting.ReleaseStreamChoice);
                waitingToSwitch.BindTo(updateManager.WaitingToSwitch);
                tactileDiffers.BindTo(updateManager.TactileDiffers);

                chosenStream.BindValueChanged(_ => updateStream());
                waitingToSwitch.BindValueChanged(_ => updateStream());
                tactileDiffers.BindValueChanged(_ => updateStream());
                updateStream();

                shownStream.BindValueChanged(stream => chosenStream.Value = stream.NewValue);
            }

            Add(checkForUpdatesButton = new SettingsButtonV2
            {
                Text = GeneralSettingsStrings.CheckUpdate,
                Action = () => checkForUpdates().FireAndForget()
            });
        }

        /// <summary>
        /// Tactile can only be picked while it has a build that isn't the same as Linear's. Somebody already on it can always go back to Linear.
        /// </summary>
        private void updateStream()
        {
            shownStream.Disabled = false;
            shownStream.Value = chosenStream.Value;
            shownStream.Disabled = chosenStream.Value == ReleaseStream.Linear && tactileDiffers.Value != true;

            if (waitingToSwitch.Value)
                streamSetting.Note.Value = new SettingsNote.Data(GeneralSettingsStrings.TactileUpgradedLibrary, SettingsNote.Type.Informational);
            else if (tactileDiffers.Value == false)
                streamSetting.Note.Value = new SettingsNote.Data(GeneralSettingsStrings.TactileSameAsLinear, SettingsNote.Type.Informational);
            else
                streamSetting.Note.Value = null;
        }

        private async Task checkForUpdates()
        {
            if (updateManager == null || game == null)
                return;

            checkForUpdatesButton.Enabled.Value = false;

            var checkingNotification = new ProgressNotification
            {
                Text = GeneralSettingsStrings.CheckingForUpdates,
            };
            notifications?.Post(checkingNotification);

            try
            {
                bool foundUpdate = await updateManager.CheckForUpdateAsync(checkingNotification.CancellationToken).ConfigureAwait(true);

                if (!foundUpdate)
                {
                    notifications?.Post(new SimpleNotification
                    {
                        Text = GeneralSettingsStrings.RunningLatestRelease(game.Version),
                        Icon = FontAwesome.Solid.CheckCircle,
                    });
                }
            }
            catch
            {
            }
            finally
            {
                checkingNotification.CompleteSilently();
                checkForUpdatesButton.Enabled.Value = true;
            }
        }
    }
}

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

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            // Phones have no test releases.
            if (RuntimeInfo.IsDesktop && updateManager != null && updateManager.FixedReleaseStream == null)
            {
                var chosenStream = config.GetBindable<ReleaseStream>(OsuSetting.UpdateStream);

                SettingsItemV2 streamSetting;

                Add(streamSetting = new SettingsItemV2(new FormEnumDropdown<ReleaseStream>
                {
                    Caption = GeneralSettingsStrings.ReleaseStream,
                    Current = chosenStream,
                })
                {
                    Keywords = new[] { @"version", @"beta", @"prerelease" },
                });

                waitingToSwitch.BindTo(updateManager.WaitingToSwitch);
                waitingToSwitch.BindValueChanged(waiting => streamSetting.Note.Value = waiting.NewValue
                    ? new SettingsNote.Data(GeneralSettingsStrings.TactileUpgradedLibrary, SettingsNote.Type.Informational)
                    : null, true);
            }

            Add(checkForUpdatesButton = new SettingsButtonV2
            {
                Text = GeneralSettingsStrings.CheckUpdate,
                Action = () => checkForUpdates().FireAndForget()
            });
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

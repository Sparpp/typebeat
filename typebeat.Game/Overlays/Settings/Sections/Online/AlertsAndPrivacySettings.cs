// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Localisation;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;

namespace typebeat.Game.Overlays.Settings.Sections.Online
{
    public partial class AlertsAndPrivacySettings : SettingsSubsection
    {
        protected override LocalisableString Header => OnlineSettingsStrings.AlertsAndPrivacyHeader;

        [BackgroundDependencyLoader]
        private void load(OsuConfigManager config)
        {
            Children = new Drawable[]
            {
                new SettingsItemV2(new FormCheckBox
                {
                    Caption = OnlineSettingsStrings.NotifyOnChatMention,
                    Current = config.GetBindable<bool>(OsuSetting.NotifyOnChatMention),
                })
                {
                    Keywords = new[] { "chat", "mention", "highlight" },
                },
                new SettingsItemV2(new FormCheckBox
                {
                    Caption = OnlineSettingsStrings.NotifyOnDirectMessage,
                    Current = config.GetBindable<bool>(OsuSetting.NotifyOnDirectMessage),
                })
                {
                    Keywords = new[] { "chat", "direct message", "private message", "pm" },
                },
                new SettingsItemV2(new FormCheckBox
                {
                    Caption = OnlineSettingsStrings.NotifyOnMapReview,
                    Current = config.GetBindable<bool>(OsuSetting.NotifyOnMapReview),
                })
                {
                    Keywords = new[] { "review", "flag", "beatmap nominator" },
                },
                new SettingsItemV2(new FormCheckBox
                {
                    Caption = OnlineSettingsStrings.NotifyOnMapReviewAnswer,
                    HintText = OnlineSettingsStrings.NotifyOnMapReviewAnswerTooltip,
                    Current = config.GetBindable<bool>(OsuSetting.NotifyOnMapReviewAnswer),
                })
                {
                    Keywords = new[] { "review", "flag", "answer", "fixed", "won't fix", "reopened" },
                },
                new SettingsItemV2(new FormCheckBox
                {
                    Caption = OnlineSettingsStrings.NotifyOnFollowedPresence,
                    Current = config.GetBindable<bool>(OsuSetting.NotifyOnFollowedPresence),
                })
                {
                    Keywords = new[] { "friend", "follow", "status" },
                },
                new SettingsItemV2(new FormCheckBox
                {
                    Caption = OnlineSettingsStrings.NotifyOnMapUpload,
                    Current = config.GetBindable<bool>(OsuSetting.NotifyOnMapUpload),
                })
                {
                    Keywords = new[] { "upload", "version", "collaborator" },
                },
                new SettingsItemV2(new FormCheckBox
                {
                    Caption = OnlineSettingsStrings.DirectMessagesFromFollowedOnly,
                    HintText = OnlineSettingsStrings.DirectMessagesFromFollowedOnlyTooltip,
                    Current = config.GetBindable<bool>(OsuSetting.DirectMessagesFromFollowedOnly),
                })
                {
                    Keywords = new[] { "chat", "direct message", "private message", "pm", "friends", "follow", "privacy" },
                },
            };
        }
    }
}

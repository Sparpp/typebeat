// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using osuTK;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays.Dialog;

namespace typebeat.Game.Screens.Edit.History
{
    /// <summary>
    /// Opens while the charts are read, as only they say which is the open difficulty. <see cref="Offer"/> then says what can be chosen.
    /// </summary>
    public partial class GoBackDialog : PopupDialog
    {
        private readonly int version;
        private readonly LoadingSpinner loading;
        private readonly PopupDialogOkButton thisDifficulty;

        private Action? goBack;

        public GoBackDialog(int version, Action wholeSet)
        {
            this.version = version;

            HeaderText = VersionHistoryStrings.GoBackTo(version);
            BodyText = VersionHistoryStrings.LookingForDifficulty(version);
            Icon = FontAwesome.Solid.History;

            MainContent.Add(loading = new LoadingSpinner
            {
                Anchor = Anchor.TopCentre,
                Origin = Anchor.TopCentre,
                Size = new Vector2(30),
                Margin = new MarginPadding { Top = 20 },
            });
            loading.Show();

            Buttons = new PopupDialogButton[]
            {
                thisDifficulty = new PopupDialogOkButton
                {
                    Text = VersionHistoryStrings.ThisDifficulty,
                    Action = () => goBack?.Invoke(),
                },
                new PopupDialogOkButton
                {
                    Text = VersionHistoryStrings.WholeSet,
                    Action = wholeSet,
                },
                new PopupDialogCancelButton { Text = DialogStrings.Cancel },
            };

            // after the buttons are set, which enables them all.
            thisDifficulty.Enabled.Value = false;
        }

        /// <param name="goBack">Takes this difficulty back, or null when the version does not have it.</param>
        public void Offer(Action? goBack)
        {
            this.goBack = goBack;

            loading.Hide();
            BodyText = goBack == null ? VersionHistoryStrings.DifficultyMissing(version) : VersionHistoryStrings.GoBackDescription(version);
            thisDifficulty.Enabled.Value = goBack != null;
        }
    }

    public partial class AudioChangedDialog : PopupDialog
    {
        public AudioChangedDialog(int version, Action goBack, Action wholeSet)
        {
            HeaderText = VersionHistoryStrings.GoBackTo(version);
            BodyText = VersionHistoryStrings.AudioChanged(version);
            Icon = FontAwesome.Solid.ExclamationTriangle;

            Buttons = new PopupDialogButton[]
            {
                new PopupDialogOkButton
                {
                    Text = VersionHistoryStrings.WholeSet,
                    Action = wholeSet,
                },
                new PopupDialogOkButton
                {
                    Text = VersionHistoryStrings.ThisDifficultyAnyway,
                    Action = goBack,
                },
                new PopupDialogCancelButton { Text = DialogStrings.Cancel },
            };
        }
    }

    public partial class GoBackSetDialog : DangerousActionDialog
    {
        public GoBackSetDialog(int version, Action goBack)
        {
            HeaderText = VersionHistoryStrings.GoBackTo(version);
            BodyText = VersionHistoryStrings.ReplacesLocalCopy(version);
            DangerousAction = goBack;
        }
    }
}

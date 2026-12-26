// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Localisation;
using osuTK;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Screens.Edit.Setup
{
    /// <summary>
    /// Who works on the map's difficulties, as on its page on the website. Hidden from anybody it does not concern.
    /// </summary>
    public partial class CollaboratorsSection : SetupSection
    {
        public override LocalisableString Title => CollaboratorStrings.Header;

        // A sign-in has to be able to show it again.
        public override bool IsPresent => base.IsPresent || Scheduler.HasPendingTasks;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        [Resolved]
        private IDialogOverlay? dialogOverlay { get; set; }

        [Resolved]
        private EditorReviewSession? reviewSession { get; set; }

        [Resolved]
        private SetupScreen? setupScreen { get; set; }

        private IBindable<APIUser> localUser = null!;

        /// <summary>
        /// The newest request, the only one whose answer is shown.
        /// </summary>
        private MapCollaboratorsRequest? running;

        private FillFlowContainer rows = null!;
        private FillFlowContainer inviteForm = null!;
        private DifficultyDropdown difficulty = null!;
        private FormTextBox username = null!;
        private RoundedButton invite = null!;
        private OsuTextFlowContainer error = null!;

        private long setId => Beatmap.BeatmapInfo.BeatmapSet?.OnlineID ?? 0;

        [BackgroundDependencyLoader]
        private void load()
        {
            Alpha = 0;
            localUser = api.LocalUser.GetBoundCopy();

            var uploaded = Beatmap.BeatmapInfo.BeatmapSet?.Beatmaps.Where(b => b.OnlineID > 0).ToList() ?? [];

            Children = new Drawable[]
            {
                rows = createFlow(),
                inviteForm = createFlow().With(f => f.Children = new Drawable[]
                {
                    difficulty = new DifficultyDropdown { Caption = CollaboratorStrings.Difficulty, Items = uploaded },
                    username = new FormTextBox { Caption = CollaboratorStrings.Username },
                    invite = new RoundedButton
                    {
                        RelativeSizeAxes = Axes.X,
                        Text = CollaboratorStrings.Invite,
                        Action = () => send(MapCollaboratorsRequest.Invite(setId, difficulty.Current.Value.OnlineID, username.Current.Value.Trim()),
                            () => username.Current.Value = string.Empty),
                    },
                }),
                error = new OsuTextFlowContainer(s => s.Font = OsuFont.GetFont(size: 14))
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Colour = Colours.Red1,
                },
            };

            if (uploaded.FirstOrDefault(b => b.OnlineID == Beatmap.BeatmapInfo.OnlineID) is BeatmapInfo open)
                difficulty.Current.Value = open;

            static FillFlowContainer createFlow() => new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(5),
            };
        }

        protected override void LoadComplete()
        {
            base.LoadComplete();

            username.Current.BindValueChanged(_ => updateButton());

            // On each visit to the tab, as others answer their invites meanwhile.
            setupScreen?.State.BindValueChanged(state =>
            {
                // One still running answers with the list too.
                if (state.NewValue == Visibility.Visible && running == null)
                    refresh();
            });

            // The API changes it off the update thread.
            localUser.BindValueChanged(_ => Schedule(refresh));
            refresh();
        }

        private void refresh()
        {
            if (setId > 0 && localUser.Value.OnlineID > APIUser.SYSTEM_USER_ID)
                send(MapCollaboratorsRequest.List(setId));
            else
            {
                running = null;
                Alpha = 0;
            }
        }

        private void send(MapCollaboratorsRequest request, Action? done = null)
        {
            running = request;

            // Only a change says what went wrong, and that stays through a refresh.
            if (done != null)
                error.Clear();

            updateButton();

            request.Success += answer => finish(() =>
            {
                show(answer);
                done?.Invoke();
            });

            request.Failure += e => finish(() =>
            {
                if (done != null)
                    error.Text = CollaboratorStrings.FailureOf(e);
            });

            api.Queue(request);

            // Not scheduled: that would wait until the tab is open again.
            void finish(Action action)
            {
                if (running != request || IsDisposed)
                    return;

                running = null;
                action();
                updateButton();
            }
        }

        private void updateButton() => invite.Enabled.Value = running == null && !string.IsNullOrWhiteSpace(username.Current.Value);

        private void show(APIMapCollaborators answer)
        {
            rows.ChildrenEnumerable = answer.Collaborators.Select(createRow);
            inviteForm.Alpha = answer.CanInvite && difficulty.Items.Any() ? 1 : 0;
            Alpha = answer.Collaborators.Length > 0 || inviteForm.Alpha > 0 ? 1 : 0;
        }

        private Drawable createRow(APIMapCollaborator row)
        {
            bool own = row.UserId == localUser.Value.OnlineID;

            var buttons = new FillFlowContainer
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                AutoSizeAxes = Axes.Both,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(5),
            };

            if (own && !row.Accepted && row.OnMap)
                buttons.Add(createButton(CollaboratorStrings.Accept, () => change(MapCollaboratorsRequest.Accept(setId, row.BeatmapId))));

            if (row.Accepted)
            {
                buttons.Add(createButton(own ? CollaboratorStrings.Leave : CollaboratorStrings.Remove, () => dialogOverlay?.Push(new ConfirmDialog(
                    own ? CollaboratorStrings.ConfirmLeave(row.Difficulty) : CollaboratorStrings.ConfirmRemove(row.Username, row.Difficulty), end))));
            }
            else
                buttons.Add(createButton(own ? CollaboratorStrings.Decline : CollaboratorStrings.Cancel, end));

            return new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 30,
                ColumnDimensions = new[] { new Dimension(), new Dimension(GridSizeMode.AutoSize) },
                Content = new[]
                {
                    new Drawable[]
                    {
                        new TruncatingSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            RelativeSizeAxes = Axes.X,
                            Padding = new MarginPadding { Horizontal = 9 },
                            Text = row.Accepted ? CollaboratorStrings.Row(row.Difficulty, row.Username) : CollaboratorStrings.InvitedRow(row.Difficulty, row.Username),
                            Font = OsuFont.GetFont(size: 14),
                        },
                        buttons,
                    },
                },
            };

            void end() => change(MapCollaboratorsRequest.End(setId, row.BeatmapId, row.UserId));

            // The session knows whose difficulty is whose, which the rest of the editor goes by.
            void change(MapCollaboratorsRequest request) => send(request, () => reviewSession?.Refresh());

            static RoundedButton createButton(LocalisableString text, Action action) => new RoundedButton
            {
                Size = new Vector2(80, 30),
                Text = text,
                Action = action,
            };
        }

        private partial class DifficultyDropdown : FormDropdown<BeatmapInfo>
        {
            protected override LocalisableString GenerateItemText(BeatmapInfo item) => item.DifficultyName;
        }
    }
}

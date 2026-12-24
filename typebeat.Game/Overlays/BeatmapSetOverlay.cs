// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable disable

using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Sprites;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Placeholders;
using typebeat.Game.Overlays.BeatmapSet;
using typebeat.Game.Overlays.BeatmapSet.Scores;
using typebeat.Game.Overlays.Comments;
using osuTK;
using osuTK.Graphics;

namespace typebeat.Game.Overlays
{
    public partial class BeatmapSetOverlay : OnlineOverlay<BeatmapSetHeader>
    {
        public const float Y_PADDING = 25;
        public const float RIGHT_WIDTH = 275;

        private readonly Bindable<APIBeatmapSet> beatmapSet = new Bindable<APIBeatmapSet>();

        [Resolved]
        private IAPIProvider api { get; set; }

        private IBindable<APIUser> apiUser;

        private (BeatmapSetLookupType type, int id)? lastLookup;

        /// <summary>
        /// The latest request for a set. An answer to an older one is for a set no longer asked for.
        /// </summary>
        private GetBeatmapSetRequest request;

        private readonly Info info;
        private readonly ClickablePlaceholder failedPlaceholder;

        public BeatmapSetOverlay()
            : base(OverlayColourScheme.Pink, guestReadable: true)
        {
            CommentsSection comments;

            Child = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0, 20),
                Children = new Drawable[]
                {
                    failedPlaceholder = new ClickablePlaceholder(UserProfileOverlayStrings.CouldNotLoadSection, FontAwesome.Solid.Sync)
                    {
                        Anchor = Anchor.TopCentre,
                        Origin = Anchor.TopCentre,
                        Alpha = 0,
                        Action = performFetch,
                    },
                    info = new Info
                    {
                        Beatmap = { BindTarget = Header.HeaderContent.Picker.Beatmap }
                    },
                    new ScoresContainer
                    {
                        Beatmap = { BindTarget = Header.HeaderContent.Picker.Beatmap }
                    },
                    // GET comments?commentable_type=beatmapset: the website's set comments, read only.
                    comments = new CommentsSection()
                }
            };

            Header.BeatmapSet.BindTo(beatmapSet);
            info.BeatmapSet.BindTo(beatmapSet);
            comments.BeatmapSet.BindTo(beatmapSet);

            Header.HeaderContent.Picker.Beatmap.ValueChanged += _ => ScrollFlow.ScrollToStart();
        }

        [BackgroundDependencyLoader]
        private void load()
        {
            apiUser = api.LocalUser.GetBoundCopy();
            // refetched for a guest too: the set is a public read, and the signed-in user's own fields on it
            // (has favourited, their score) belong to whoever is signed in now.
            apiUser.BindValueChanged(_ => Schedule(performFetch));
        }

        protected override BeatmapSetHeader CreateHeader() => new BeatmapSetHeader();

        protected override Color4 BackgroundColour => ColourProvider.Background6;

        protected override void PopOutComplete()
        {
            base.PopOutComplete();
            beatmapSet.Value = null;
        }

        public void FetchAndShowBeatmap(int beatmapId)
        {
            lastLookup = (BeatmapSetLookupType.BeatmapId, beatmapId);
            beatmapSet.Value = null;

            performFetch();
            Show();
        }

        public void FetchAndShowBeatmapSet(int beatmapSetId)
        {
            lastLookup = (BeatmapSetLookupType.SetId, beatmapSetId);

            beatmapSet.Value = null;

            performFetch();
            Show();
        }

        /// <summary>
        /// Show an already fully-populated beatmap set.
        /// </summary>
        /// <param name="set">The set to show.</param>
        public void ShowBeatmapSet(APIBeatmapSet set)
        {
            setFetchState(loading: false, failed: false);
            beatmapSet.Value = set;
            Show();
        }

        private void performFetch()
        {
            if (lastLookup == null)
                return;

            // A set already shown (this is a refetch for another account) stays on the page until the answer, and if there is none.
            if (beatmapSet.Value == null)
                setFetchState(loading: true, failed: false);

            request?.Cancel();

            var req = request = new GetBeatmapSetRequest(lastLookup.Value.id, lastLookup.Value.type);
            req.Success += res =>
            {
                if (request != req)
                    return;

                beatmapSet.Value = res;
                // The difficulty a card's link named (beatmapsets/lookup?beatmap_id=). Should it be missing from the set,
                // the picker keeps its own default selection rather than throwing on the update thread.
                if (lastLookup.Value.type == BeatmapSetLookupType.BeatmapId
                    && Header.BeatmapSet.Value.Beatmaps.FirstOrDefault(b => b.OnlineID == lastLookup.Value.id) is APIBeatmap requested)
                    Header.HeaderContent.Picker.Beatmap.Value = requested;
            };
            // Also reached by a request that was cancelled for a newer one.
            req.Failure += _ =>
            {
                if (request == req && beatmapSet.Value == null)
                    setFetchState(loading: false, failed: true);
            };
            API.Queue(req);
        }

        private void setFetchState(bool loading, bool failed)
        {
            Header.HeaderContent.IsLoading = loading;
            failedPlaceholder.Alpha = failed ? 1 : 0;
            info.Alpha = failed ? 0 : 1;
        }

        private partial class CommentsSection : BeatmapSetLayoutSection
        {
            public readonly Bindable<APIBeatmapSet> BeatmapSet = new Bindable<APIBeatmapSet>();

            public CommentsSection()
            {
                CommentsContainer comments;

                Add(comments = new CommentsContainer());

                BeatmapSet.BindValueChanged(beatmapSet =>
                {
                    if (beatmapSet.NewValue?.OnlineID > 0)
                    {
                        Show();
                        comments.ShowComments(CommentableType.Beatmapset, beatmapSet.NewValue.OnlineID);
                    }
                    else
                    {
                        Hide();
                    }
                }, true);
            }
        }
    }
}

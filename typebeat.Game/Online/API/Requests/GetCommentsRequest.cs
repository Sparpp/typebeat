// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.IO.Network;
using typebeat.Game.Extensions;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.Comments;

namespace typebeat.Game.Online.API.Requests
{
    public class GetCommentsRequest : APIRequest<CommentBundle>
    {
        private readonly long commentableId;
        private readonly CommentableType type;
        private readonly CommentsSortCriteria sort;
        private readonly int page;

        public GetCommentsRequest(long commentableId, CommentableType type, CommentsSortCriteria sort = CommentsSortCriteria.New, int page = 1)
        {
            this.commentableId = commentableId;
            this.type = type;
            this.sort = sort;
            this.page = page;
        }

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();

            req.AddParameter("commentable_id", commentableId.ToString());
            req.AddParameter("commentable_type", type.ToString().ToSnakeCase().ToLowerInvariant());
            req.AddParameter("page", page.ToString());
            req.AddParameter("sort", sort.ToString().ToLowerInvariant());

            return req;
        }

        protected override string Target => "comments";

        // public read: the website shows the same comments to anyone. Posting stays signed-in.
        public override bool AllowsAnonymous => true;
    }

    public enum CommentableType
    {
        Build,
        Beatmapset,
        NewsPost
    }
}

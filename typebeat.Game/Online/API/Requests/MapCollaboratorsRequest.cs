// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Net.Http;
using Newtonsoft.Json;
using osu.Framework.IO.Network;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// Reads or changes who works on a set, under <c>/api/v2/beatmapsets/{setId}/collaborators</c>. Each answers with the
    /// list as it is afterwards.
    /// </summary>
    public class MapCollaboratorsRequest : APIRequest<APIMapCollaborators>
    {
        public HttpMethod Method { get; }

        /// <summary>
        /// The JSON body exactly as it will be sent, if any.
        /// </summary>
        public string? Body { get; }

        private readonly string target;

        private MapCollaboratorsRequest(HttpMethod method, long setId, string path = "", string? body = null)
        {
            Method = method;
            Body = body;
            target = $@"beatmapsets/{setId}/collaborators{path}";
        }

        public static MapCollaboratorsRequest List(long setId) => new MapCollaboratorsRequest(HttpMethod.Get, setId);

        public static MapCollaboratorsRequest Invite(long setId, long beatmapId, string username)
            => new MapCollaboratorsRequest(HttpMethod.Post, setId, body: JsonConvert.SerializeObject(new { beatmap_id = beatmapId, username }));

        public static MapCollaboratorsRequest Accept(long setId, long beatmapId)
            => new MapCollaboratorsRequest(HttpMethod.Post, setId, $@"/{beatmapId}/accept");

        /// <summary>
        /// Decline or leave (the player), cancel or remove (the owner).
        /// </summary>
        public static MapCollaboratorsRequest End(long setId, long beatmapId, long userId)
            => new MapCollaboratorsRequest(HttpMethod.Delete, setId, $@"/{beatmapId}/{userId}");

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();
            req.Method = Method;

            if (Body != null)
            {
                req.ContentType = @"application/json";
                req.AddRaw(Body);
            }

            return req;
        }

        protected override string Target => target;
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using typebeat.Game.Extensions;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    public class GetWikiRequest : APIRequest<APIWikiPage>
    {
        public readonly string Path;

        private readonly Language language;

        public GetWikiRequest(string path, Language language = Language.en)
        {
            Path = path;
            this.language = language;
        }

        // The path is the rest of a link someone else wrote. Its segments are escaped and its dot segments
        // dropped so it stays under wiki/: "../../x?y" would otherwise choose what the signed-in client asks for.
        protected override string Target => $"wiki/{language.ToCultureCode()}/{string.Join('/', Path.Split('/').Where(s => s != "." && s != "..").Select(System.Uri.EscapeDataString))}";
    }
}

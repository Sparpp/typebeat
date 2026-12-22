// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets;

namespace typebeat.Game.Online.API.Requests
{
    public class GetUserRequest : APIRequest<APIUser>
    {
        public readonly string Lookup;
        public readonly IRulesetInfo? Ruleset;
        private readonly LookupType lookupType;

        /// <summary>
        /// Gets a user from their ID.
        /// </summary>
        /// <param name="userId">The user to get.</param>
        /// <param name="ruleset">The ruleset to get the user's info for.</param>
        public GetUserRequest(long? userId = null, IRulesetInfo? ruleset = null)
        {
            Lookup = userId.ToString()!;
            lookupType = LookupType.Id;
            Ruleset = ruleset;
        }

        /// <summary>
        /// Gets a user from their username.
        /// </summary>
        /// <param name="username">The user to get.</param>
        /// <param name="ruleset">The ruleset to get the user's info for.</param>
        public GetUserRequest(string username, IRulesetInfo? ruleset = null)
        {
            Lookup = username;
            lookupType = LookupType.Username;
            Ruleset = ruleset;
        }

        // Escaped, so the lookup stays one segment of the path: a username can come from a replay file,
        // and one of dot segments (or holding a ? or #) would otherwise choose what the signed-in client asks for.
        protected override string Target => $@"users/{System.Uri.EscapeDataString(Lookup)}/{Ruleset?.ShortName}?key={lookupType.ToString().ToLowerInvariant()}";

        // a named profile is public. An empty lookup names no profile, so it keeps the signed-in rule.
        public override bool AllowsAnonymous => !string.IsNullOrEmpty(Lookup);

        private enum LookupType
        {
            Id,
            Username
        }
    }
}

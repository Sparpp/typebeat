// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Bindables;
using typebeat.Game.Online.API.Requests;

namespace typebeat.Game.Screens.Edit.Submission
{
    public class BeatmapSubmissionSettings
    {
        public GetBeatmapSetRequest? LatestOnlineStateRequest { get; set; }

        /// <summary>
        /// The map's owner as the editor knows them, for as long as <see cref="LatestOnlineStateRequest"/> does not tell. 0 if it does not either.
        /// </summary>
        public int OwnerId { get; init; }

        public Bindable<BeatmapSubmissionTarget> Target { get; } = new Bindable<BeatmapSubmissionTarget>();

        /// <summary>
        /// Whether the mapset is flagged as containing explicit content (adult language, themes, ...).
        /// </summary>
        /// <remarks>
        /// This is a property of the mapset, not a user preference, so it is never persisted to local
        /// config; it defaults to unchecked and is prefilled from the set's online state when one exists.
        /// </remarks>
        public Bindable<bool> ExplicitContent { get; } = new Bindable<bool>();

        /// <summary>
        /// Whether the map is known to be somebody else's than <paramref name="userId"/>'s, so that its status and flag are not theirs to set.
        /// </summary>
        public bool IsOfAnother(int userId)
        {
            // an author that was not sent has an ID too.
            int owner = LatestOnlineStateRequest?.Response?.Author is { Username.Length: > 0 } author ? author.Id : OwnerId;

            return owner > 0 && owner != userId;
        }
    }
}

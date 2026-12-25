// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Diagnostics;
using System.Net;
using typebeat.Game.Database;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;

namespace typebeat.Game.Beatmaps
{
    /// <summary>
    /// Performs online metadata lookups using the osu-web API.
    /// </summary>
    public class APIBeatmapMetadataSource : IOnlineBeatmapMetadataSource
    {
        private readonly IAPIProvider api;

        public APIBeatmapMetadataSource(IAPIProvider api)
        {
            this.api = api;
        }

        /// <summary>
        /// Online, or a guest (<see cref="APIState.Offline"/>: no login at all), since a lookup is a public read
        /// (<see cref="GetBeatmapRequest.AllowsAnonymous"/>) and a guest's imports must learn their online id and
        /// ranked status too. Not while <see cref="APIState.Connecting"/> or <see cref="APIState.Failing"/>, as before.
        /// </summary>
        public bool Available => IsAvailableIn(api.State.Value);

        internal static bool IsAvailableIn(APIState state) => state == APIState.Online || state == APIState.Offline;

        /// <summary>
        /// Whether a failed lookup is the server's verdict that the map is not online, which is what clears a
        /// map's online state, rather than a lookup that never got an answer.
        /// </summary>
        /// <remarks>
        /// Only a 404 is a verdict, for a guest and a signed-in player alike. A lookup also fails with no network, on a
        /// server that refuses it, and while the site restarts, when a session still reads <see cref="APIState.Online"/>.
        /// Reading those as "not online" would wipe the online id of every map looked up meanwhile, which no later lookup
        /// recovers (the reprocess pass only revisits maps that still HAVE an online id). They report the source
        /// unavailable instead, so the lookup leaves the map as it is.
        /// </remarks>
        internal static bool IsNotFoundVerdict(Exception? failure)
            => failure is APIException { StatusCode: HttpStatusCode.NotFound }
               || (failure is WebException webException && webException.Message == nameof(HttpStatusCode.NotFound));

        /// <summary>
        /// How many lookups the server has refused because too many came at once. Asked again a little later, it answers them.
        /// </summary>
        public int RefusedLookups { get; private set; }

        private static bool isRefusal(Exception? failure)
            => failure is APIException { StatusCode: HttpStatusCode.TooManyRequests }
               || (failure is WebException webException && webException.Message == nameof(HttpStatusCode.TooManyRequests));

        public bool TryLookup(BeatmapInfo beatmapInfo, out OnlineBeatmapMetadata? onlineMetadata)
        {
            if (!Available)
            {
                onlineMetadata = null;
                return false;
            }

            Debug.Assert(beatmapInfo.BeatmapSet != null);

            // The one deviation from upstream, which sends the MD5 and the filename only: a copy that has an online id
            // sends it too. The server resolves the checksum, then the filename, then the id (osu-web's order), and the
            // id is what settles a filename two live difficulties share. An unlinked copy sends none.
            var req = new GetBeatmapRequest(onlineId: beatmapInfo.OnlineID > 0 ? beatmapInfo.OnlineID : -1, md5Hash: beatmapInfo.MD5Hash, filename: beatmapInfo.Path);

            try
            {
                // intentionally blocking to limit web request concurrency
                api.Perform(req);

                if (req.CompletionState == APIRequestCompletionState.Failed)
                {
                    logForModel(beatmapInfo.BeatmapSet, $@"Online retrieval failed for {beatmapInfo}");

                    if (isRefusal(req.FailureException))
                        RefusedLookups++;

                    onlineMetadata = null;
                    return IsNotFoundVerdict(req.FailureException);
                }

                var res = req.Response;

                if (res != null)
                {
                    logForModel(beatmapInfo.BeatmapSet, $@"Online retrieval mapped {beatmapInfo} to {res.OnlineBeatmapSetID} / {res.OnlineID}.");

                    onlineMetadata = new OnlineBeatmapMetadata
                    {
                        BeatmapID = res.OnlineID,
                        BeatmapSetID = res.OnlineBeatmapSetID,
                        AuthorID = res.AuthorID,
                        BeatmapStatus = res.Status,
                        BeatmapSetStatus = res.BeatmapSet?.Status,
                        DateRanked = res.BeatmapSet?.Ranked,
                        DateSubmitted = res.BeatmapSet?.Submitted,
                        MD5Hash = res.MD5Hash,
                        LastUpdated = res.LastUpdated,
                        // type!beat's own song language, not osu-web's `language` object (see APIBeatmapSet.SongLanguage).
                        // Total: an older server that omits it, or a name this build does not know, reads as Unspecified.
                        // Since backlog 472 the whole list (song_languages), with song_language as the fallback.
                        Languages = res.BeatmapSet?.SongLanguageList ?? Array.Empty<BeatmapLanguage>(),
                        // The current online version's tracked-file manifest (backlog 396). A server that
                        // predates file_manifest still sends has_vocals_stem, which describes the same thing.
                        FileManifest = res.BeatmapSet is { } onlineSet ? SetFileManifest.Online(onlineSet.FileManifest, onlineSet.HasVocalsStem) : null,
                        SetBeatmapIDs = res.BeatmapSet?.BeatmapIDs,
                        VersionNo = res.BeatmapSet?.PackageRevision,
                        FilesDigest = res.BeatmapSet?.FilesDigest,
                        // Tags are not populated because the response does not contain tag data.
                        // TODO: consider web change to include the tag data? or a second web request for the set to retrieve tags?
                    };
                    return true;
                }
            }
            catch (Exception e)
            {
                logForModel(beatmapInfo.BeatmapSet, $@"Online retrieval failed for {beatmapInfo} ({e.Message})");
                onlineMetadata = null;
                return false;
            }

            onlineMetadata = null;
            return false;
        }

        private void logForModel(BeatmapSetInfo set, string message) =>
            RealmArchiveModelImporter<BeatmapSetInfo>.LogForModel(set, $@"[{nameof(APIBeatmapMetadataSource)}] {message}");

        public void Dispose()
        {
        }
    }
}

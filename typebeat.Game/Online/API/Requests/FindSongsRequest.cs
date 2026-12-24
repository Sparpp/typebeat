// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using Newtonsoft.Json;
using osu.Framework.IO.Network;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Online.API.Requests
{
    /// <summary>
    /// Asks which song a map is of: the best guesses for the map (<see cref="ForMap"/>), or what fits a typed search
    /// (<see cref="ForSearch"/>). The mapper's pick goes into <see cref="PutBeatmapSetRequest.Song"/>.
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public class FindSongsRequest : APIRequest<FindSongsResponse>
    {
        /// <summary>
        /// The most bytes a body may have. Some networks lose requests of about 20 KB.
        /// </summary>
        public const int MAX_BODY_BYTES = 12000;

        protected override string Uri
        {
            get
            {
                if (API!.Endpoints.BeatmapSubmissionServiceUrl == null)
                    throw new NotSupportedException("Beatmap submission not supported in this configuration!");

                return $@"{API!.Endpoints.BeatmapSubmissionServiceUrl}/songs";
            }
        }

        protected override string Target => throw new NotSupportedException();

        /// <summary>
        /// The set being submitted again, or null for a new one.
        /// </summary>
        [JsonProperty(@"beatmapset_id")]
        public long? BeatmapSetID { get; private init; }

        [JsonProperty(@"title", NullValueHandling = NullValueHandling.Ignore)]
        public string? Title { get; private init; }

        [JsonProperty(@"title_unicode", NullValueHandling = NullValueHandling.Ignore)]
        public string? TitleUnicode { get; private init; }

        [JsonProperty(@"artist", NullValueHandling = NullValueHandling.Ignore)]
        public string? Artist { get; private init; }

        [JsonProperty(@"artist_unicode", NullValueHandling = NullValueHandling.Ignore)]
        public string? ArtistUnicode { get; private init; }

        /// <summary>
        /// The words of each difficulty as they are typed, one lyric line per '\n'. Each different text is in it once.
        /// </summary>
        [JsonProperty(@"lyrics", NullValueHandling = NullValueHandling.Ignore)]
        public string[]? Lyrics { get; private set; }

        /// <summary>
        /// The same for the words in the song's own script.
        /// </summary>
        [JsonProperty(@"lyrics_original", NullValueHandling = NullValueHandling.Ignore)]
        public string[]? LyricsOriginal { get; private set; }

        /// <summary>
        /// What the mapper typed to look for the song, or null to ask for the best guesses.
        /// </summary>
        [JsonProperty(@"query", NullValueHandling = NullValueHandling.Ignore)]
        public string? Query { get; private init; }

        private FindSongsRequest()
        {
        }

        /// <param name="beatmapSetId">The set being submitted again, or null for a new one.</param>
        /// <param name="metadata">The set's metadata.</param>
        /// <param name="difficulties">The words of each difficulty, see <see cref="Rulesets.Ruleset.GetLyrics"/>.</param>
        public static FindSongsRequest ForMap(long? beatmapSetId, IBeatmapMetadataInfo metadata, IEnumerable<(string Typed, string Original)> difficulties)
        {
            var request = new FindSongsRequest
            {
                BeatmapSetID = beatmapSetId,
                Title = metadata.Title,
                TitleUnicode = metadata.TitleUnicode,
                Artist = metadata.Artist,
                ArtistUnicode = metadata.ArtistUnicode,
            };

            request.setLyrics(difficulties.Distinct().ToList());
            return request;
        }

        public static FindSongsRequest ForSearch(long? beatmapSetId, string query) => new FindSongsRequest
        {
            BeatmapSetID = beatmapSetId,
            Query = query,
        };

        /// <summary>
        /// Takes as much of the lyrics as fits <see cref="MAX_BODY_BYTES"/>: later difficulties are left out first, then
        /// the last lines of the only one left.
        /// </summary>
        private void setLyrics(List<(string Typed, string Original)> difficulties)
        {
            while (!fits(difficulties) && difficulties.Count > 1)
                difficulties.RemoveAt(difficulties.Count - 1);

            if (fits(difficulties))
                return;

            string[] typed = difficulties[0].Typed.Split('\n');
            string[] original = difficulties[0].Original.Split('\n');

            int fitting = 0;
            int tooMany = Math.Max(typed.Length, original.Length);

            while (tooMany - fitting > 1)
            {
                int lines = (fitting + tooMany) / 2;

                if (fits(firstLines(lines)))
                    fitting = lines;
                else
                    tooMany = lines;
            }

            fits(firstLines(fitting));

            (string, string)[] firstLines(int count) => new[] { (string.Join('\n', typed.Take(count)), string.Join('\n', original.Take(count))) };
        }

        /// <summary>
        /// Puts the lyrics in the body and returns whether it is small enough with them.
        /// </summary>
        private bool fits(IReadOnlyCollection<(string Typed, string Original)> difficulties)
        {
            Lyrics = texts(difficulties.Select(d => d.Typed));
            LyricsOriginal = texts(difficulties.Select(d => d.Original));

            return difficulties.Count == 0 || Encoding.UTF8.GetByteCount(CreateBody()) <= MAX_BODY_BYTES;

            static string[] texts(IEnumerable<string> all) => all.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct().ToArray();
        }

        internal string CreateBody() => JsonConvert.SerializeObject(this);

        protected override WebRequest CreateWebRequest()
        {
            var req = base.CreateWebRequest();
            req.Method = HttpMethod.Post;
            req.ContentType = @"application/json";
            req.AddRaw(CreateBody());
            return req;
        }
    }
}

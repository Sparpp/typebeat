// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Extensions;
using typebeat.Game.Models;

namespace typebeat.Game.Online.API.Requests.Responses
{
    public class APIBeatmapSet : IBeatmapSetOnlineInfo, IBeatmapSetInfo
    {
        [JsonProperty("metadata_revision")]
        public long? MetadataRevision { get; set; }

        [JsonProperty("package_revision")]
        public int? PackageRevision { get; set; }

        [JsonProperty(@"covers")]
        public BeatmapSetOnlineCovers Covers { get; set; }

        [JsonProperty(@"id")]
        public int OnlineID { get; set; }

        [JsonProperty(@"status")]
        public BeatmapOnlineStatus Status { get; set; }

        [JsonProperty(@"preview_url")]
        public string Preview { get; set; } = string.Empty;

        [JsonProperty(@"has_favourited")]
        public bool HasFavourited { get; set; }

        [JsonProperty(@"play_count")]
        public int PlayCount { get; set; }

        [JsonProperty(@"favourite_count")]
        public int FavouriteCount { get; set; }

        [JsonProperty(@"bpm")]
        public double BPM { get; set; }

        /// <summary>Where the first downbeat falls in the preview clip, in milliseconds. Null when the server has not measured it.</summary>
        [JsonProperty(@"preview_first_beat")]
        public double? PreviewFirstBeat { get; set; }

        /// <summary>How long a beat is in the preview clip, in milliseconds.</summary>
        [JsonProperty(@"preview_beat_length")]
        public double? PreviewBeatLength { get; set; }

        [JsonProperty(@"nsfw")]
        public bool HasExplicitContent { get; set; }

        /// <summary>
        /// Helper property to accept the explicit content flag under the key the type!beat submission
        /// wire contract uses (<c>explicit</c>), in addition to the legacy osu-web <c>nsfw</c> key.
        /// </summary>
        /// <remarks>
        /// Write-only, so it is never serialised back out; only ever raises the flag, so the order the
        /// two keys arrive in cannot make a flagged set read as unflagged.
        /// </remarks>
        [JsonProperty(@"explicit")]
        private bool explicitContent
        {
            set => HasExplicitContent |= value;
        }

        [JsonProperty(@"spotlight")]
        public bool FeaturedInSpotlight { get; set; }

        [JsonProperty(@"video")]
        public bool HasVideo { get; set; }

        [JsonProperty(@"storyboard")]
        public bool HasStoryboard { get; set; }

        [JsonProperty(@"submitted_date")]
        public DateTimeOffset Submitted { get; set; }

        [JsonProperty(@"ranked_date")]
        public DateTimeOffset? Ranked { get; set; }

        [JsonProperty(@"last_updated")]
        public DateTimeOffset? LastUpdated { get; set; }

        [JsonProperty("ratings")]
        public int[] Ratings { get; set; } = Array.Empty<int>();

        [JsonProperty(@"track_id")]
        public int? TrackId { get; set; }

        [JsonProperty(@"hype")]
        public BeatmapSetHypeStatus? HypeStatus { get; set; }

        [JsonProperty(@"nominations_summary")]
        public BeatmapSetNominationStatus? NominationStatus { get; set; }

        public string Title { get; set; } = string.Empty;

        [JsonProperty("title_unicode")]
        public string TitleUnicode { get; set; } = string.Empty;

        public string Artist { get; set; } = string.Empty;

        [JsonProperty("artist_unicode")]
        public string ArtistUnicode { get; set; } = string.Empty;

        /// <summary>
        /// The creator of this beatmap set.
        /// </summary>
        /// <remarks>
        /// This property is set differently depending on the API endpoint. When retrieved via <see cref="SearchBeatmapSetsRequest"/>,
        /// detailed user info is not included and the creator's ID and username are filled from the <see cref="AuthorID"/> and
        /// <see cref="AuthorString"/> properties. For other API endpoints, this property is set by the <see cref="author"/> setter.
        /// </remarks>
        public APIUser Author = new APIUser();

        /// <summary>
        /// Helper property to deserialize the detailed user info to <see cref="Author"/>
        /// </summary>
        /// <remarks>
        /// User IDs belong to the type!beat server, including ID 1. The provided user info replaces
        /// the existing <see cref="Author"/> data so the creator's avatar is retained.
        /// </remarks>
        [JsonProperty(@"user")]
        private APIUser author
        {
            set => Author = value;
        }

        /// <summary>
        /// The ID of the beatmap set's creator.
        /// </summary>
        /// <remarks>
        /// Helper property to deserialize the ID to <see cref="Author"/>.
        /// </remarks>
        [JsonProperty(@"user_id")]
        public int AuthorID
        {
            get => Author.Id;
            set => Author.Id = value;
        }

        /// <summary>
        /// The username of the beatmap set's creator.
        /// </summary>
        /// <remarks>
        /// Helper property to deserialize the username to <see cref="Author"/>.
        /// </remarks>
        [JsonProperty(@"creator")]
        public string AuthorString
        {
            get => Author.Username;
            set => Author.Username = value;
        }

        [JsonProperty(@"availability")]
        public BeatmapSetOnlineAvailability Availability { get; set; }

        [JsonProperty(@"genre")]
        public BeatmapSetOnlineGenre Genre { get; set; }

        [JsonProperty(@"language")]
        public BeatmapSetOnlineLanguage Language { get; set; }

        /// <summary>
        /// The set's song language as the type!beat server stores it (<c>beatmapsets.language</c>), spelled as
        /// <see cref="BeatmapLanguageExtensions.ToCanonicalName"/> spells it, or empty when the server has none.
        /// </summary>
        /// <remarks>
        /// A separate property and not <see cref="Language"/>, which is osu-web's {id, name} object and is read by
        /// the listing overlays as such. Its one consumer is the metadata lookup, which fills the language of a
        /// local row whose file predates the <c>[Metadata] Language:</c> line (see
        /// <see cref="BeatmapUpdaterMetadataLookup"/>). A response from a server that does not send it (or any
        /// older response) deserialises to empty, which decodes to <see cref="BeatmapLanguage.Unspecified"/>.
        /// </remarks>
        [JsonProperty(@"song_language")]
        public string SongLanguage { get; set; } = string.Empty;

        /// <summary>
        /// Every song language the server stores for the set (backlog 472), as canonical names in the mapper's order,
        /// or empty when the server has none or predates the list. <see cref="SongLanguage"/> stays the set's PRIMARY
        /// language (<see cref="BeatmapLanguageExtensions.PrimaryOf"/>) beside it, so a client that predates this
        /// property keeps reading the one language it can hold.
        /// </summary>
        /// <remarks>
        /// Read through <see cref="SongLanguageList"/>, which falls back to <see cref="SongLanguage"/> for a server
        /// that does not send it.
        /// </remarks>
        [JsonProperty(@"song_languages")]
        public string[] SongLanguages { get; set; } = [];

        /// <summary>
        /// The set's song languages as this build understands them: <see cref="SongLanguages"/> when the server sent
        /// a list naming anything this build knows, else the single <see cref="SongLanguage"/> (an older server), else
        /// empty.
        /// </summary>
        [JsonIgnore]
        public IReadOnlyList<BeatmapLanguage> SongLanguageList
        {
            get
            {
                var list = BeatmapLanguageExtensions.Normalise(SongLanguages.Select(BeatmapLanguageExtensions.FromCanonicalName));
                return list.Count > 0 ? list : BeatmapLanguageExtensions.FromCanonicalList(SongLanguage);
            }
        }

        /// <summary>
        /// Whether the set's CURRENT online version carries an isolated vocals stem
        /// (<c>vocals.ogg</c> / <c>vocals.wav</c>, backlog 392/393), as the server's
        /// <c>has_vocals_stem</c>.
        /// </summary>
        /// <remarks>
        /// Set-level because a stem lives beside the song, not per difficulty. The metadata lookup reads it
        /// to offer UPDATE when the online version offers a stem the local copy lacks (backlog 396): a
        /// stem-only version cut changes no <c>.osu</c> bytes, so neither the MD5 path nor the version-time
        /// path can see it. A server that predates the field sends no key, which deserialises to false,
        /// meaning "nothing to offer" rather than manufacturing an offer for every map.
        /// </remarks>
        [JsonProperty(@"has_vocals_stem")]
        public bool HasVocalsStem { get; set; }

        /// <summary>
        /// The tracked-file manifest of the set's CURRENT online version (see <see cref="Beatmaps.SetFileManifest"/>),
        /// as the server's <c>file_manifest</c>, or null from a server that predates it.
        /// </summary>
        /// <remarks>
        /// Supersedes <see cref="HasVocalsStem"/> as the update signal, since one manifest covers every tracked file
        /// kind. Read through <see cref="Beatmaps.SetFileManifest.Online"/>, which falls back to the stem flag when
        /// this is absent.
        /// </remarks>
        [JsonProperty(@"file_manifest")]
        public string? FileManifest { get; set; }

        /// <summary>
        /// The IDs of the set's difficulties, sent with the set of a beatmap lookup, which has no <see cref="Beatmaps"/>.
        /// Null from a server that predates it.
        /// </summary>
        [JsonProperty(@"beatmap_ids")]
        public int[]? BeatmapIDs { get; set; }

        /// <summary>What the files of version <see cref="PackageRevision"/> add up to, see <see cref="Beatmaps.SetFileManifest.DigestOf"/>. Null from an older server.</summary>
        [JsonProperty(@"files_digest")]
        public string? FilesDigest { get; set; }

        /// <summary>The creator's plain-text description (empty when none).</summary>
        [JsonProperty(@"description")]
        public string Description { get; set; } = string.Empty;

        [JsonProperty(@"download_count")]
        public int DownloadCount { get; set; }

        /// <summary>False for sets with no uploaded package (available in-game only).</summary>
        [JsonProperty(@"has_package")]
        public bool HasPackage { get; set; } = true;

        [JsonProperty(@"current_nominations")]
        public BeatmapSetOnlineNomination[]? CurrentNominations { get; set; }

        [JsonProperty(@"related_users")]
        public APIUser[]? RelatedUsers { get; set; }

        public string Source { get; set; } = string.Empty;

        [JsonProperty(@"tags")]
        public string Tags { get; set; } = string.Empty;

        [JsonProperty(@"beatmaps")]
        public APIBeatmap[] Beatmaps { get; set; } = Array.Empty<APIBeatmap>();

        [JsonProperty(@"converts")]
        public APIBeatmap[]? Converts { get; set; }

        [JsonProperty(@"related_tags")]
        public APITag[]? RelatedTags { get; set; }

        private BeatmapMetadata metadata => new BeatmapMetadata
        {
            Title = Title,
            TitleUnicode = TitleUnicode,
            Artist = Artist,
            ArtistUnicode = ArtistUnicode,
            Author = new RealmUser
            {
                OnlineID = Author.OnlineID,
                Username = Author.Username
            },
            Source = Source,
            Tags = Tags,
        };

        #region Implementation of IBeatmapSetInfo

        IEnumerable<IBeatmapInfo> IBeatmapSetInfo.Beatmaps => Beatmaps;

        IBeatmapMetadataInfo IBeatmapSetInfo.Metadata => metadata;

        DateTimeOffset IBeatmapSetInfo.DateAdded => throw new NotImplementedException();
        IEnumerable<INamedFileUsage> IHasNamedFiles.Files => throw new NotImplementedException();
        double IBeatmapSetInfo.MaxStarDifficulty => throw new NotImplementedException();
        double IBeatmapSetInfo.MaxLength => throw new NotImplementedException();
        double IBeatmapSetInfo.MaxBPM => BPM;

        #endregion

        public bool Equals(IBeatmapSetInfo? other) => other is APIBeatmapSet b && this.MatchesOnlineID(b);

        // ReSharper disable once NonReadonlyMemberInGetHashCode
        public override int GetHashCode() => OnlineID.GetHashCode();
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Text;
using typebeat.Game.Beatmaps;
using typebeat.Game.IO;
using typebeat.Game.Rulesets;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Storyboards;
using Decoder = typebeat.Game.Beatmaps.Formats.Decoder;

namespace typebeat.Game.Screens.Edit.History
{
    /// <summary>One chart's text, read and written through the ruleset's native format.</summary>
    internal sealed class ChartFile
    {
        private readonly Ruleset ruleset;
        private readonly Beatmap beatmap;
        private readonly Storyboard storyboard;

        private string? content;

        private ChartFile(Ruleset ruleset, Beatmap beatmap, Storyboard storyboard)
        {
            this.ruleset = ruleset;
            this.beatmap = beatmap;
            this.storyboard = storyboard;
        }

        public static ChartFile Read(byte[] content, Ruleset ruleset)
        {
            Beatmap beatmap;

            using (var reader = new LineBufferedReader(new MemoryStream(content)))
            {
                var decoder = Decoder.GetDecoder<Beatmap>(reader);

                // any other decoder leaves out the notes, and the chart would be written without them.
                if (!ruleset.CanEncodeToNativeFormat || decoder.GetType().Assembly != ruleset.GetType().Assembly)
                    throw new InvalidDataException(@"A chart is not in the ruleset's own format.");

                beatmap = decoder.Decode(reader);
            }

            // the video is a storyboard element of the same file.
            using (var reader = new LineBufferedReader(new MemoryStream(content)))
                return new ChartFile(ruleset, beatmap, Decoder.GetDecoder<Storyboard>(reader).Decode(reader));
        }

        public OwnerFields Fields
        {
            get
            {
                var metadata = beatmap.Metadata;
                var video = storyboard.PrimaryVideo;

                return new OwnerFields(
                    // written this way too when it has no form of its own.
                    metadata.Title, string.IsNullOrEmpty(metadata.TitleUnicode) ? metadata.Title : metadata.TitleUnicode,
                    metadata.Artist, string.IsNullOrEmpty(metadata.ArtistUnicode) ? metadata.Artist : metadata.ArtistUnicode,
                    metadata.Source, metadata.Tags, metadata.Author.Username, metadata.LanguageIDs,
                    metadata.AudioFile, metadata.AudioGain, video?.Path ?? string.Empty, (int)Math.Round(video?.StartTime ?? 0));
            }
            set
            {
                var metadata = beatmap.Metadata;

                metadata.Title = value.Title;
                metadata.TitleUnicode = value.TitleUnicode;
                metadata.Artist = value.Artist;
                metadata.ArtistUnicode = value.ArtistUnicode;
                metadata.Source = value.Source;
                metadata.Tags = value.Tags;
                metadata.Author.Username = value.Creator;
                metadata.LanguageIDs = value.LanguageIDs;
                metadata.AudioFile = value.AudioFile;
                metadata.AudioGain = value.AudioGain;

                ResourcesSection.ApplyVideoChange(storyboard, value.VideoFile.Length > 0 ? value.VideoFile : null);
                ResourcesSection.ApplyVideoOffsetChange(storyboard, value.VideoOffset);
            }
        }

        public string BackgroundFile
        {
            get => beatmap.Metadata.BackgroundFile;
            set => beatmap.Metadata.BackgroundFile = value;
        }

        public string DifficultyName
        {
            get => beatmap.BeatmapInfo.DifficultyName;
            set
            {
                beatmap.BeatmapInfo.DifficultyName = value;
                content = null;
            }
        }

        public string LyricFontFile => beatmap.Metadata.LyricFontFile;

        /// <summary>0 if it has none.</summary>
        public int OnlineId
        {
            get => Math.Max(0, beatmap.BeatmapInfo.OnlineID);
            set => beatmap.BeatmapInfo.OnlineID = value;
        }

        public int OnlineSetId
        {
            set => beatmap.BeatmapInfo.BeatmapSet = new BeatmapSetInfo { OnlineID = value };
        }

        public void RemoveReviewEdits() => beatmap.ReviewEdits = null;

        /// <summary>The name the editor would save it under.</summary>
        public string Filename => BeatmapManager.CreateBeatmapFilenameFromMetadata(beatmap.BeatmapInfo);

        public byte[] Write()
        {
            using var stream = new MemoryStream();

            using (var writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                ruleset.EncodeToNativeFormat(beatmap, storyboard, writer);

            return stream.ToArray();
        }

        /// <summary>
        /// What counts as the difficulty itself: the chart as it would be written, without <see cref="Fields"/>, background, online IDs and notes
        /// for a review. Two files that only differ because the game saved one again have the same.
        /// </summary>
        public string Content()
        {
            if (content != null)
                return content;

            var (fields, background, onlineId, set, reviewEdits) = (Fields, BackgroundFile, beatmap.BeatmapInfo.OnlineID, beatmap.BeatmapInfo.BeatmapSet, beatmap.ReviewEdits);

            Fields = OwnerFields.NONE;
            BackgroundFile = string.Empty;
            beatmap.BeatmapInfo.OnlineID = 0;
            beatmap.BeatmapInfo.BeatmapSet = null;
            beatmap.ReviewEdits = null;

            using (var writer = new StringWriter())
            {
                ruleset.EncodeToNativeFormat(beatmap, storyboard, writer);
                content = writer.ToString();
            }

            Fields = fields;
            BackgroundFile = background;
            beatmap.BeatmapInfo.OnlineID = onlineId;
            beatmap.BeatmapInfo.BeatmapSet = set;
            beatmap.ReviewEdits = reviewEdits;

            return content;
        }
    }

    /// <summary>What a chart says that only the map's owner may change, apart from the background.</summary>
    internal sealed record OwnerFields(
        string Title, string TitleUnicode, string Artist, string ArtistUnicode, string Source, string Tags, string Creator, string LanguageIDs,
        string AudioFile, double AudioGain, string VideoFile, int VideoOffset)
    {
        public static readonly OwnerFields NONE = new OwnerFields(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty,
            string.Empty, BeatmapMetadata.DEFAULT_AUDIO_GAIN, string.Empty, 0);
    }
}

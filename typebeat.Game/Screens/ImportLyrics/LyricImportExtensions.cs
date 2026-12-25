// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Linq;

namespace typebeat.Game.Screens.ImportLyrics
{
    /// <summary>
    /// The raw-input file extensions the lyric-import flow accepts (audio + lyrics). Distinct from
    /// the packaged <c>.osz</c> that beatmap import already handles, so registering these routes the
    /// raw inputs to <see cref="ImportLyricsScreen"/> without shadowing normal beatmap-set drops.
    /// </summary>
    public static class LyricImportExtensions
    {
        /// <summary>The creator an imported map carries when nobody was signed in to name.</summary>
        public const string PLACEHOLDER_CREATOR = "typebeat-lyriclab";

        public static readonly string[] AUDIO = { ".mp3", ".ogg", ".wav" };

        /// <summary>
        /// Video containers accepted in the audio slot: the importer SPLITS one, so the audio track
        /// becomes a standalone file (the map's audio, and what alignment runs on) and the container
        /// stays on as the map's background video. The split needs an extractor (ffmpeg, see
        /// <c>FfmpegAudioTrackExtractor</c>); without one the import fails and says so, because a
        /// video is never a map's audio (BASS on Linux decodes no AAC/MP4, so the map would be silent
        /// there).
        /// </summary>
        public static readonly string[] VIDEO = { ".mp4" };

        /// <summary>
        /// Lyrics files: plain text, LRC line stamps, enhanced LRC word stamps, and Apple Music TTML.
        /// Word-timed files are converted directly instead of aligning them
        /// (see <c>LyricMapImporter.SynthesizeTimingJsonFromTtml</c>).
        /// </summary>
        public static readonly string[] LYRICS = { ".txt", ".lrc", ".elrc", ".ttml" };
        public static readonly string[] ALL = AUDIO.Concat(VIDEO).Concat(LYRICS).ToArray();

        public static bool IsAudio(string path) => AUDIO.Contains(extension(path)) || IsVideo(path);
        public static bool IsVideo(string path) => VIDEO.Contains(extension(path));
        public static bool IsLyrics(string path) => LYRICS.Contains(extension(path));

        private static string extension(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant();
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

namespace typebeat.Game.Audio
{
    /// <summary>
    /// The shared wording for an audio file <see cref="AudioFormatProbe"/> refused, used by the importer,
    /// the editor's audio chooser and submission. It states the rule rather than a platform limitation:
    /// some refused content (ADPCM WAV, AIFF) does play on some platforms, and data that is not audio at
    /// all plays nowhere.
    /// </summary>
    public static class AudioProbeMessages
    {
        /// <summary>
        /// What is wrong with the file, phrased to follow its name: "does not look like audio (unrecognised
        /// data)" or "contains an MP4/M4A container, which is not an audio format maps can use".
        /// </summary>
        public static string Problem(AudioProbeResult probe)
            => AudioFormatProbe.IsNotAudio(probe)
                ? $"does not look like audio ({probe.Description})"
                : $"contains {probe.Description}, which is not an audio format maps can use";
    }
}

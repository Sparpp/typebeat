// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Reflection;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace typebeat.Game.Graphics
{
    /// <summary>
    /// Holds the videos of downloaded maps to 4K. A few kilobytes can declare 16384x16384 pixels, of which FFmpeg keeps
    /// several frames, and FFmpeg's own limit for this is not reachable through osu-framework. So the two functions that open a
    /// decoder are replaced where the framework looks them up. The test fails if they move.
    /// </summary>
    public static unsafe class VideoDecodingGuard
    {
        /// <summary>The largest frame of H.264 level 5.2.</summary>
        private const int max_pixels = 4096 * 2304;

        public static void Apply()
        {
            // FFmpeg.AutoGen is for these three: its static constructor throws anywhere else, where the framework
            // has a decoder of its own (Android) or none (the browser).
            if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
                return;

            replace("avcodec_open2", nameof(openDecoder));
            replace("avformat_find_stream_info", nameof(findStreamInfo));
        }

        private static void replace(string function, string replacement)
        {
            var field = typeof(ffmpeg).GetField($"{function}_fptr", BindingFlags.NonPublic | BindingFlags.Static);
            field?.SetValue(null, typeof(VideoDecodingGuard).GetMethod(replacement, BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate(field.FieldType));
        }

        private static int openDecoder(AVCodecContext* context, AVCodec* codec, AVDictionary** options)
        {
            context->max_pixels = max_pixels;
            return ((delegate* unmanaged[Cdecl]<AVCodecContext*, AVCodec*, AVDictionary**, int>)native("avcodec", "avcodec_open2"))(context, codec, options);
        }

        /// <summary>
        /// Decodes the first frames by itself, before any limit can reach the decoders of a file that adds its streams while it is
        /// read (FLV). The framework needs nothing from those frames, so no decoder is allowed here.
        /// </summary>
        private static int findStreamInfo(AVFormatContext* format, AVDictionary** options)
        {
            format->codec_whitelist = ffmpeg.av_strdup("none");
            return ((delegate* unmanaged[Cdecl]<AVFormatContext*, AVDictionary**, int>)native("avformat", "avformat_find_stream_info"))(format, options);
        }

        private static IntPtr native(string library, string function) => NativeLibrary.GetExport(ffmpeg.GetOrLoadLibrary(library), function);
    }
}

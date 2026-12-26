// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using typebeat.Game.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Import
{
    /// <summary>
    /// The text of a lyrics file. Files are UTF-8, or UTF-16 or UTF-32 with a byte order mark; one that is
    /// neither is read in the older encoding computers in its language used, since reading it as UTF-8 loses
    /// every letter outside ASCII.
    /// </summary>
    public static class LyricFileText
    {
        /// <summary>
        /// What is said of a file <see cref="Decode"/> cannot read.
        /// </summary>
        public const string UNREADABLE = "This lyrics file could not be read. Save it as UTF-8 and try again";

        /// <summary>
        /// Decodes <paramref name="bytes"/>. <paramref name="language"/> is the song's (the primary of several),
        /// which names the older encoding; null for bytes that are no UTF-8 and cannot be read in that one either.
        /// </summary>
        public static string? Decode(byte[] bytes, BeatmapLanguage language)
        {
            string? text = read(bytes, language);

            if (text == null)
                return null;

            // XML has its entities read by its own parser.
            return TtmlParser.LooksLikeTtml(text) ? text : entity.Replace(text, decodeEntity);
        }

        private static readonly Regex entity = new Regex("&(?:#(?<dec>[0-9]{1,7})|#[xX](?<hex>[0-9a-fA-F]{1,6})|(?<name>amp|apos|quot|lt|gt|nbsp));",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// The character a web entity stands for ("don&amp;#39;t"), which some tools leave in the files they save. A bare
        /// ampersand is an authoring mark and is no entity; one that names no printable character stays as written.
        /// </summary>
        private static string decodeEntity(Match match)
        {
            switch (match.Groups["name"].Value)
            {
                case "amp": return "&";
                case "apos": return "'";
                case "quot": return "\"";
                case "lt": return "<";
                case "gt": return ">";
                case "nbsp": return " ";
            }

            int code = match.Groups["dec"].Success
                ? int.Parse(match.Groups["dec"].Value, CultureInfo.InvariantCulture)
                : int.Parse(match.Groups["hex"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

            return Rune.TryCreate(code, out Rune rune) && !Rune.IsControl(rune) ? rune.ToString() : match.Value;
        }

        private static string? read(byte[] bytes, BeatmapLanguage language)
        {
            string text;

            using (var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            {
                text = reader.ReadToEnd();

                if (reader.CurrentEncoding.CodePage != Encoding.UTF8.CodePage)
                    return text;
            }

            // No text has one of these between its letters: this is UTF-16 without a mark, or no text at all.
            if (text.TrimEnd('\0').Contains('\0'))
                return null;

            // U+FFFD stands for bytes that could not be read. A few of them among letters that could are a damaged UTF-8 file.
            int unread = text.Count(c => c == '\uFFFD');

            if (unread == 0 || text.Count(c => c > '\u007F') > unread * 2)
                return text;

            // A file may also just contain that character.
            if (tryDecode(new UTF8Encoding(false, true), bytes) != null)
                return text;

            if (codePageOf(language) is not int codePage)
                return null;

            var older = CodePagesEncodingProvider.Instance.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            return older == null ? null : tryDecode(older, bytes);
        }

        private static string? tryDecode(Encoding encoding, byte[] bytes)
        {
            try
            {
                return encoding.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
        }

        /// <summary>The Windows code page of a language, or null where there is not one clear answer.</summary>
        private static int? codePageOf(BeatmapLanguage language)
        {
            switch (language)
            {
                case BeatmapLanguage.Japanese:
                    return 932; // Shift-JIS

                case BeatmapLanguage.Chinese:
                    return 54936; // GB18030, which holds GBK and GB2312

                case BeatmapLanguage.Korean:
                    return 949; // EUC-KR, extended

                case BeatmapLanguage.Russian:
                case BeatmapLanguage.Ukrainian:
                case BeatmapLanguage.Belarusian:
                case BeatmapLanguage.Bulgarian:
                    return 1251;

                case BeatmapLanguage.Polish:
                case BeatmapLanguage.Czech:
                case BeatmapLanguage.Slovak:
                case BeatmapLanguage.Hungarian:
                case BeatmapLanguage.Croatian:
                case BeatmapLanguage.Romanian:
                    return 1250;

                case BeatmapLanguage.Arabic:
                    return 1256;

                case BeatmapLanguage.English:
                case BeatmapLanguage.French:
                case BeatmapLanguage.German:
                case BeatmapLanguage.Spanish:
                case BeatmapLanguage.Italian:
                case BeatmapLanguage.Swedish:
                case BeatmapLanguage.Afrikaans:
                case BeatmapLanguage.Bavarian:
                case BeatmapLanguage.Danish:
                case BeatmapLanguage.Dutch:
                case BeatmapLanguage.LowGerman:
                case BeatmapLanguage.Norwegian:
                case BeatmapLanguage.SwissGerman:
                case BeatmapLanguage.Finnish:
                case BeatmapLanguage.Catalan:
                case BeatmapLanguage.Neapolitan:
                case BeatmapLanguage.Portuguese:
                case BeatmapLanguage.Latin:
                    return 1252;

                default:
                    return null;
            }
        }
    }
}

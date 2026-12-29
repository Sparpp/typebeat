// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using osu.Framework.Logging;
using typebeat.Game.Beatmaps;
using typebeat.Game.Screens.Select.Filter;

namespace typebeat.Game.Screens.Select
{
    /// <summary>
    /// Utility class used for parsing song select filter queries entered via the search box.
    /// </summary>
    public static class FilterQueryParser
    {
        // A value may stand after a space ("artist: ado"), as the website reads it too, unless the text after the space is a filter itself.
        private static readonly Regex query_syntax_regex = new Regex(
            @"\b(?<key>\w+)(?<op>(!?(:|=)|(>|<)(:|=)?))(\s+(?=\S)(?!\w+(!?[:=]|[<>])))?(?<value>("".*?""[!]?)|(\S*))",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>A comparison written after the colon: <c>star:&gt;4</c>.</summary>
        private static readonly Regex value_comparison_regex = new Regex(@"^([<>]=?|=)", RegexOptions.Compiled);

        /// <summary>
        /// The search that finds a map by <paramref name="text"/>, its title or artist. Square brackets in the search box name a difficulty,
        /// so a text with one ("Song [TV Size]") is written as the filter <paramref name="key"/>, whose value is taken as it stands.
        /// </summary>
        internal static string SearchFor(string key, string text) => text.Contains('[') && !text.Contains('"') ? $@"{key}=""{text}""" : text;

        internal static void ApplyQueries(FilterCriteria criteria, string query)
        {
            try
            {
                query = query_syntax_regex.Replace(query, match =>
                {
                    var term = new FilterCriteria { RulesetCriteria = criteria.RulesetCriteria };

                    if (!tryParseTerm(term, match.Groups["key"].Value.ToLowerInvariant(), match.Groups["op"].Value, match.Groups["value"].Value))
                        return match.Value;

                    criteria.Terms.Add(term);
                    return string.Empty;
                });
            }
            catch (Exception e)
            {
                Logger.Log($"Failed to parse query ({e.Message})", level: LogLevel.Important);
            }

            criteria.SearchText = query;
        }

        /// <summary>
        /// One filter as typed. Besides <c>key</c>, operator and value, a number or a date may be written the website's two
        /// other ways (typebeat-web <c>Search/BeatmapSearchQuery.cs</c>): its comparison after the colon (<c>star:&gt;4</c>), and
        /// a range with both ends included (<c>star:4-6</c>, <c>date:2025..2026</c>).
        /// </summary>
        private static bool tryParseTerm(FilterCriteria term, string key, string op, string value)
        {
            if (tryParseKeywordCriteria(term, key, value, parseOperator(op)))
                return true;

            if (op == ":" && value_comparison_regex.Match(value) is { Success: true } comparison)
                return tryParseKeywordCriteria(term, key, value[comparison.Length..], parseOperator(comparison.Value));

            return op is ":" or "="
                   && trySplitRange(value, out string low, out string high)
                   && tryParseKeywordCriteria(term, key, low, Operator.GreaterOrEqual)
                   && tryParseKeywordCriteria(term, key, high, Operator.LessOrEqual);
        }

        private static bool trySplitRange(string value, out string low, out string high)
        {
            string separator = value.Contains("..", StringComparison.Ordinal) ? ".." : "-";
            int at = value.IndexOf(separator, StringComparison.Ordinal);

            low = at > 0 ? value[..at] : string.Empty;
            high = at > 0 ? value[(at + separator.Length)..] : string.Empty;

            return low.Length > 0 && high.Length > 0;
        }

        private static bool tryParseKeywordCriteria(FilterCriteria criteria, string key, string value, Operator op)
        {
            switch (key)
            {
                case "star":
                case "stars":
                case "sr":
                    return TryUpdateCriteriaRange(ref criteria.StarDifficulty, op, value, 0);

                case "ar":
                    return TryUpdateCriteriaRange(ref criteria.ApproachRate, op, value);

                case "dr":
                case "hp":
                    return TryUpdateCriteriaRange(ref criteria.DrainRate, op, value);

                case "cs":
                    return TryUpdateCriteriaRange(ref criteria.CircleSize, op, value);

                case "od":
                    return TryUpdateCriteriaRange(ref criteria.OverallDifficulty, op, value);

                case "length":
                case "len":
                    return tryUpdateLengthRange(criteria, op, value);

                case "bpm":
                    return TryUpdateCriteriaRange(ref criteria.BPM, op, value, 0.5f);

                case "target":
                    return tryUpdatePaceRange(ref criteria.TargetWpm, op, value);

                case "wpm":
                    return tryUpdatePaceRange(ref criteria.AverageWpm, op, value);

                case "cpm":
                    return tryUpdatePaceRange(ref criteria.AverageCpm, op, value);

                case "freestyle":
                case "fs":
                    return tryUpdateFreestyleRange(ref criteria.Freestyle, op, value);

                case "id":
                    return TryUpdateCriteriaRange(ref criteria.OnlineSetID, op, value, tryParseInt);

                case "lastplayed":
                    return tryUpdateDateAgoRange(ref criteria.LastPlayed, op, value);

                case "ranked":
                    return tryUpdateRankedDateRange(ref criteria.DateRanked, op, value);

                case "created":
                case "submitted":
                case "date":
                    return tryUpdateRankedDateRange(ref criteria.DateSubmitted, op, value);

                case "played":
                    if (!tryParseBool(value, out bool played))
                        return false;

                    // Unplayed beatmaps are filtered on DateTimeOffset.MinValue.
                    if (op == Operator.NotEqual)
                        played = !played;

                    if (played)
                    {
                        criteria.LastPlayed.Min = DateTimeOffset.MinValue;
                        criteria.LastPlayed.Max = DateTimeOffset.MaxValue;
                        criteria.LastPlayed.IsLowerInclusive = false;
                    }
                    else
                    {
                        criteria.LastPlayed.Min = DateTimeOffset.MinValue;
                        criteria.LastPlayed.Max = DateTimeOffset.MinValue;
                        criteria.LastPlayed.IsLowerInclusive = true;
                        criteria.LastPlayed.IsUpperInclusive = true;
                    }

                    return true;

                case "divisor":
                    return TryUpdateCriteriaRange(ref criteria.BeatDivisor, op, value, tryParseInt);

                case "status":
                    return TryUpdateCriteriaSet(ref criteria.OnlineStatus, op, statusAsStored(value));

                case "creator":
                case "author":
                case "mapper":
                    return TryUpdateCriteriaText(ref criteria.Creator, op, value);

                case "artist":
                    return TryUpdateCriteriaText(ref criteria.Artist, op, value);

                case "title":
                    return TryUpdateCriteriaText(ref criteria.Title, op, value);

                case "diff":
                    return TryUpdateCriteriaText(ref criteria.DifficultyName, op, value);

                case "source":
                    return TryUpdateCriteriaText(ref criteria.Source, op, value);

                case "lang":
                case "language":
                    return tryUpdateLanguage(criteria, op, value);

                case "tag":
                case "tags":
                    return TryUpdateCriteriaText(ref criteria.Tags, op, value);

                default:
                    return criteria.RulesetCriteria?.TryParseCustomKeywordCriteria(key, op, value) ?? false;
            }
        }

        /// <summary>
        /// <c>lang:</c> and <c>language:</c>, read exactly as the website's search box reads them
        /// (typebeat-web <c>Search/BeatmapSearchQuery.cs</c>, folding through <c>Packages/BeatmapLanguages.cs</c>):
        /// equality and inequality only, the value matched case-insensitively against a language's name or one of the
        /// site's aliases, quotes dropped. Anything else, "unspecified" included, is left as search text.
        /// Each one given must be one of the map's languages (backlog 472), so two different languages match the maps
        /// that declare both, and a map whose language is not set never matches. Each one excluded must be none of them,
        /// which a map whose language is not set always passes. Pinned against the site by
        /// typebeat-web's <c>SearchOperatorParityTest</c>.
        /// </summary>
        private static bool tryUpdateLanguage(FilterCriteria criteria, Operator op, string value)
        {
            if (op != Operator.Equal && op != Operator.NotEqual)
                return false;

            var language = languageFromSearchTerm(value.Replace("\"", string.Empty));

            if (language == BeatmapLanguage.Unspecified)
                return false;

            (op == Operator.NotEqual ? criteria.ExcludedLanguages : criteria.Languages).Add(language);
            return true;
        }

        /// <summary>
        /// <paramref name="value"/> with "respected", or the start of it, as the name <see cref="BeatmapOnlineStatus"/> has for it:
        /// the loved status is shown as "Respected" (<see cref="Localisation.RespectedStrings"/>). "r" alone stays the start of "ranked".
        /// </summary>
        private static string statusAsStored(string value) => string.Join(',', value.Split(',').Select(name =>
            name.Trim() is { Length: > 1 } start && "respected".StartsWith(start, StringComparison.OrdinalIgnoreCase) ? nameof(BeatmapOnlineStatus.Loved) : name));

        private static BeatmapLanguage languageFromSearchTerm(string term)
        {
            term = term.Trim();

            // A whole member name only. Enum.TryParse (and so FromCanonicalName) also reads a comma list
            // as the members OR'd together ("english,japanese" is Chinese), which the site keeps as text.
            foreach (var language in Enum.GetValues<BeatmapLanguage>())
            {
                if (language != BeatmapLanguage.Unspecified && string.Equals(term, language.ToString(), StringComparison.OrdinalIgnoreCase))
                    return language;
            }

            return language_aliases.TryGetValue(term, out var aliased) ? aliased : BeatmapLanguage.Unspecified;
        }

        /// <summary>
        /// The website's input aliases for <c>lang:</c>, entry for entry (<c>BeatmapLanguages.aliases</c> in
        /// typebeat-web): ISO codes, common shorthands, endonyms and spelling variants. The names themselves
        /// are matched by <see cref="languageFromSearchTerm"/> and are not repeated here.
        /// </summary>
        private static readonly Dictionary<string, BeatmapLanguage> language_aliases = new Dictionary<string, BeatmapLanguage>(StringComparer.OrdinalIgnoreCase)
        {
            ["en"] = BeatmapLanguage.English, ["eng"] = BeatmapLanguage.English, ["engl"] = BeatmapLanguage.English,
            ["en-us"] = BeatmapLanguage.English, ["en-gb"] = BeatmapLanguage.English,
            ["jp"] = BeatmapLanguage.Japanese, ["ja"] = BeatmapLanguage.Japanese, ["jpn"] = BeatmapLanguage.Japanese,
            ["jap"] = BeatmapLanguage.Japanese, ["nihongo"] = BeatmapLanguage.Japanese,
            ["cn"] = BeatmapLanguage.Chinese, ["zh"] = BeatmapLanguage.Chinese, ["chn"] = BeatmapLanguage.Chinese,
            ["chi"] = BeatmapLanguage.Chinese, ["zho"] = BeatmapLanguage.Chinese,
            ["mandarin"] = BeatmapLanguage.Chinese, ["cantonese"] = BeatmapLanguage.Chinese,
            ["kr"] = BeatmapLanguage.Korean, ["ko"] = BeatmapLanguage.Korean, ["kor"] = BeatmapLanguage.Korean, ["hangul"] = BeatmapLanguage.Korean,
            ["fr"] = BeatmapLanguage.French, ["fra"] = BeatmapLanguage.French, ["fre"] = BeatmapLanguage.French, ["francais"] = BeatmapLanguage.French,
            ["de"] = BeatmapLanguage.German, ["ger"] = BeatmapLanguage.German, ["deu"] = BeatmapLanguage.German, ["deutsch"] = BeatmapLanguage.German,
            ["es"] = BeatmapLanguage.Spanish, ["esp"] = BeatmapLanguage.Spanish, ["spa"] = BeatmapLanguage.Spanish,
            ["espanol"] = BeatmapLanguage.Spanish, ["castellano"] = BeatmapLanguage.Spanish,
            ["it"] = BeatmapLanguage.Italian, ["ita"] = BeatmapLanguage.Italian, ["italiano"] = BeatmapLanguage.Italian,
            ["ru"] = BeatmapLanguage.Russian, ["rus"] = BeatmapLanguage.Russian,
            ["pl"] = BeatmapLanguage.Polish, ["pol"] = BeatmapLanguage.Polish, ["polski"] = BeatmapLanguage.Polish,
            ["sv"] = BeatmapLanguage.Swedish, ["se"] = BeatmapLanguage.Swedish, ["swe"] = BeatmapLanguage.Swedish, ["svenska"] = BeatmapLanguage.Swedish,
            ["inst"] = BeatmapLanguage.Instrumental, ["instr"] = BeatmapLanguage.Instrumental,
            ["none"] = BeatmapLanguage.Instrumental, ["nolyrics"] = BeatmapLanguage.Instrumental,
            ["misc"] = BeatmapLanguage.Other, ["various"] = BeatmapLanguage.Other,
            ["la"] = BeatmapLanguage.Latin, ["lat"] = BeatmapLanguage.Latin, ["latina"] = BeatmapLanguage.Latin,
            ["ar"] = BeatmapLanguage.Arabic, ["ara"] = BeatmapLanguage.Arabic, ["arabi"] = BeatmapLanguage.Arabic,
            ["عربي"] = BeatmapLanguage.Arabic, ["العربية"] = BeatmapLanguage.Arabic,
            ["af"] = BeatmapLanguage.Afrikaans, ["bar"] = BeatmapLanguage.Bavarian, ["da"] = BeatmapLanguage.Danish, ["nl"] = BeatmapLanguage.Dutch,
            ["nds"] = BeatmapLanguage.LowGerman, ["no"] = BeatmapLanguage.Norwegian, ["gsw"] = BeatmapLanguage.SwissGerman, ["be"] = BeatmapLanguage.Belarusian,
            ["bg"] = BeatmapLanguage.Bulgarian, ["hr"] = BeatmapLanguage.Croatian, ["cs"] = BeatmapLanguage.Czech, ["sr"] = BeatmapLanguage.Serbian,
            ["sk"] = BeatmapLanguage.Slovak, ["uk"] = BeatmapLanguage.Ukrainian, ["fi"] = BeatmapLanguage.Finnish, ["hu"] = BeatmapLanguage.Hungarian,
            ["ca"] = BeatmapLanguage.Catalan, ["nap"] = BeatmapLanguage.Neapolitan, ["pt"] = BeatmapLanguage.Portuguese, ["ro"] = BeatmapLanguage.Romanian,
            ["taigi"] = BeatmapLanguage.Taiwanese, ["hokkien"] = BeatmapLanguage.Taiwanese, ["minnan"] = BeatmapLanguage.Taiwanese,
            ["nan"] = BeatmapLanguage.Taiwanese, ["台語"] = BeatmapLanguage.Taiwanese, ["臺語"] = BeatmapLanguage.Taiwanese,
            ["台语"] = BeatmapLanguage.Taiwanese,
            ["vi"] = BeatmapLanguage.Vietnamese, ["vie"] = BeatmapLanguage.Vietnamese, ["vn"] = BeatmapLanguage.Vietnamese,
            ["viet"] = BeatmapLanguage.Vietnamese, ["việt"] = BeatmapLanguage.Vietnamese,
        };

        private static Operator parseOperator(string value)
        {
            switch (value)
            {
                case "=":
                case ":":
                    return Operator.Equal;

                case "!=":
                case "!:":
                    return Operator.NotEqual;

                case "<":
                    return Operator.Less;

                case "<=":
                case "<:":
                    return Operator.LessOrEqual;

                case ">":
                    return Operator.Greater;

                case ">=":
                case ">:":
                    return Operator.GreaterOrEqual;

                default:
                    throw new ArgumentOutOfRangeException(nameof(value), $"Unsupported operator {value}");
            }
        }

        private static int getLengthScale(string value) =>
            value.EndsWith("ms", StringComparison.Ordinal) ? 1 :
            value.EndsWith('s') ? 1000 :
            value.EndsWith('m') ? 60000 :
            value.EndsWith('h') ? 3600000 : 1000;

        private static bool tryParseFloatWithPoint(string value, out float result) =>
            float.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out result);

        private static bool tryParseDoubleWithPoint(string value, out double result) =>
            double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out result);

        private static bool tryParseInt(string value, out int result) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);

        private static bool tryParseBool(string value, out bool result)
        {
            switch (value)
            {
                case "1":
                case "yes":
                    result = true;
                    return true;

                case "0":
                case "no":
                    result = false;
                    return true;

                default:
                    return bool.TryParse(value, out result);
            }
        }

        private static bool tryParseEnum<TEnum>(string value, out TEnum result) where TEnum : struct
        {
            // First try an exact match.
            if (Enum.TryParse(value, true, out result))
                return true;

            // Then try a prefix match.
            string? prefixMatch = Enum.GetNames(typeof(TEnum)).FirstOrDefault(name => name.StartsWith(value, true, CultureInfo.InvariantCulture));

            if (prefixMatch == null)
                return false;

            return Enum.TryParse(prefixMatch, true, out result);
        }

        private static GroupCollection? tryMatchRegex(string value, string regex)
        {
            try
            {
                Match matches = Regex.Match(value, regex);
                if (matches.Success)
                    return matches.Groups;
            }
            catch (Exception e)
            {
                Logger.Log($"Failed to parse query ({e.Message})", level: LogLevel.Important);
            }

            return null;
        }

        /// <summary>
        /// Attempts to parse a keyword filter with the specified <paramref name="op"/> and textual <paramref name="value"/>.
        /// If the value indicates a valid textual filter, the function returns <c>true</c> and the resulting data is stored into
        /// <paramref name="textFilter"/>.
        /// </summary>
        /// <param name="textFilter">The <see cref="FilterCriteria.OptionalTextFilter"/> to store the parsed data into, if successful.</param>
        /// <param name="op">
        /// The operator for the keyword filter.
        /// Only <see cref="Operator.Equal"/> is valid for textual filters.
        /// </param>
        /// <param name="value">The value of the keyword filter.</param>
        public static bool TryUpdateCriteriaText(ref FilterCriteria.OptionalTextFilter textFilter, Operator op, string value)
        {
            switch (op)
            {
                case Operator.NotEqual:
                    textFilter.ExcludeTerm = true;
                    goto case Operator.Equal;

                case Operator.Equal:
                    textFilter.SearchTerm = value;
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Attempts to parse a keyword filter of type <see cref="float"/>
        /// from the specified <paramref name="op"/> and <paramref name="val"/>.
        /// If <paramref name="val"/> can be parsed as a <see cref="float"/>, the function returns <c>true</c>
        /// and the resulting range constraint is stored into <paramref name="range"/>.
        /// </summary>
        /// <param name="range">
        /// The <see cref="float"/>-typed <see cref="FilterCriteria.OptionalRange{T}"/>
        /// to store the parsed data into, if successful.
        /// </param>
        /// <param name="op">The operator for the keyword filter.</param>
        /// <param name="val">The value of the keyword filter.</param>
        /// <param name="tolerance">Allowed tolerance of the parsed range boundary value.</param>
        public static bool TryUpdateCriteriaRange(ref FilterCriteria.OptionalRange<float> range, Operator op, string val, float tolerance = 0.05f)
            => tryParseFloatWithPoint(val, out float value) && tryUpdateCriteriaRange(ref range, op, value, tolerance);

        private static bool tryUpdateCriteriaRange(ref FilterCriteria.OptionalRange<float> range, Operator op, float value, float tolerance = 0.05f)
        {
            range.InvertRange = false;

            switch (op)
            {
                default:
                    return false;

                case Operator.NotEqual:
                    range.InvertRange = true;
                    goto case Operator.Equal;

                case Operator.Equal:
                    range.Min = value - tolerance;
                    range.Max = value + tolerance;
                    if (tolerance == 0)
                        range.IsLowerInclusive = range.IsUpperInclusive = true;
                    break;

                case Operator.Greater:
                    range.Min = value + tolerance;
                    break;

                case Operator.GreaterOrEqual:
                    range.Min = value - tolerance;
                    break;

                case Operator.Less:
                    range.Max = value - tolerance;
                    break;

                case Operator.LessOrEqual:
                    range.Max = value + tolerance;
                    break;
            }

            return true;
        }

        /// <summary>
        /// Attempts to parse a keyword filter of type <see cref="double"/>
        /// from the specified <paramref name="op"/> and <paramref name="val"/>.
        /// If <paramref name="val"/> can be parsed as a <see cref="double"/>, the function returns <c>true</c>
        /// and the resulting range constraint is stored into <paramref name="range"/>.
        /// </summary>
        /// <param name="range">
        /// The <see cref="double"/>-typed <see cref="FilterCriteria.OptionalRange{T}"/>
        /// to store the parsed data into, if successful.
        /// </param>
        /// <param name="op">The operator for the keyword filter.</param>
        /// <param name="val">The value of the keyword filter.</param>
        /// <param name="tolerance">Allowed tolerance of the parsed range boundary value.</param>
        public static bool TryUpdateCriteriaRange(ref FilterCriteria.OptionalRange<double> range, Operator op, string val, double tolerance = 0.05)
            => tryParseDoubleWithPoint(val, out double value) && tryUpdateCriteriaRange(ref range, op, value, tolerance);

        private static bool tryUpdateCriteriaRange(ref FilterCriteria.OptionalRange<double> range, Operator op, double value, double tolerance = 0.05)
        {
            range.InvertRange = false;

            switch (op)
            {
                default:
                    return false;

                case Operator.NotEqual:
                    range.InvertRange = true;
                    goto case Operator.Equal;

                case Operator.Equal:
                    range.Min = value - tolerance;
                    range.Max = value + tolerance;
                    if (tolerance == 0)
                        range.IsLowerInclusive = range.IsUpperInclusive = true;
                    break;

                case Operator.Greater:
                    range.Min = value + tolerance;
                    break;

                case Operator.GreaterOrEqual:
                    range.Min = value - tolerance;
                    if (tolerance == 0)
                        range.IsLowerInclusive = true;
                    break;

                case Operator.Less:
                    range.Max = value - tolerance;
                    break;

                case Operator.LessOrEqual:
                    range.Max = value + tolerance;
                    if (tolerance == 0)
                        range.IsUpperInclusive = true;
                    break;
            }

            return true;
        }

        /// <summary>
        /// Used to determine whether the string value <paramref name="val"/> can be converted to type <typeparamref name="T"/>.
        /// If conversion can be performed, the delegate returns <c>true</c>
        /// and the conversion result is returned in the <c>out</c> parameter <paramref name="parsed"/>.
        /// </summary>
        /// <param name="val">The string value to attempt parsing for.</param>
        /// <param name="parsed">The parsed value, if conversion is possible.</param>
        public delegate bool TryParseFunction<T>(string val, out T parsed);

        /// <summary>
        /// Attempts to parse a keyword filter of type <typeparamref name="T"/>,
        /// from the specified <paramref name="op"/> and <paramref name="val"/>.
        /// If <paramref name="val"/> can be parsed into <typeparamref name="T"/> using <paramref name="parseFunction"/>, the function returns <c>true</c>
        /// and the resulting range constraint is stored into <paramref name="range"/>.
        /// </summary>
        /// <param name="range">The <see cref="FilterCriteria.OptionalRange{T}"/> to store the parsed data into, if successful.</param>
        /// <param name="op">The operator for the keyword filter.</param>
        /// <param name="val">The value of the keyword filter.</param>
        /// <param name="parseFunction">Function used to determine if <paramref name="val"/> can be converted to type <typeparamref name="T"/>.</param>
        public static bool TryUpdateCriteriaRange<T>(ref FilterCriteria.OptionalRange<T> range, Operator op, string val, TryParseFunction<T> parseFunction)
            where T : struct
            => parseFunction.Invoke(val, out var converted) && tryUpdateCriteriaRange(ref range, op, converted);

        /// <summary>
        /// Attempts to parse a keyword filter of type <typeparamref name="T"/>,
        /// from the specified <paramref name="op"/> and <paramref name="filterValue"/>.
        /// If <paramref name="filterValue"/> can be parsed successfully, the function returns <c>true</c>
        /// and the resulting range constraint is stored into the <paramref name="range"/>'s expected values.
        /// </summary>
        /// <param name="range">The <see cref="FilterCriteria.OptionalSet{T}"/> to store the parsed data into, if successful.</param>
        /// <param name="op">The operator for the keyword filter.</param>
        /// <param name="filterValue">The value of the keyword filter.</param>
        public static bool TryUpdateCriteriaSet<T>(ref FilterCriteria.OptionalSet<T> range, Operator op, string filterValue)
            where T : struct, Enum
        {
            var matchingValues = new HashSet<T>();

            if (filterValue.Contains(','))
            {
                string[] splitValues = filterValue.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                HashSet<T> parsedValues = new HashSet<T>();

                foreach (string splitValue in splitValues)
                {
                    if (!tryParseEnum<T>(splitValue, out var parsedValue))
                        return false;

                    parsedValues.Add(parsedValue);
                }

                if (op == Operator.Equal)
                {
                    matchingValues.UnionWith(parsedValues);
                }
                else if (op == Operator.NotEqual)
                {
                    matchingValues.UnionWith(Enum.GetValues<T>());
                    matchingValues.ExceptWith(parsedValues);
                }
                else
                    return false;
            }
            else
            {
                if (!tryParseEnum<T>(filterValue, out var pivotValue))
                    return false;

                var allDefinedValues = Enum.GetValues<T>();

                foreach (var val in allDefinedValues)
                {
                    int compareResult = Comparer<T>.Default.Compare(val, pivotValue);

                    switch (op)
                    {
                        case Operator.Less:
                            if (compareResult < 0) matchingValues.Add(val);
                            break;

                        case Operator.LessOrEqual:
                            if (compareResult <= 0) matchingValues.Add(val);
                            break;

                        case Operator.Equal:
                            if (compareResult == 0) matchingValues.Add(val);
                            break;

                        case Operator.GreaterOrEqual:
                            if (compareResult >= 0) matchingValues.Add(val);
                            break;

                        case Operator.Greater:
                            if (compareResult > 0) matchingValues.Add(val);
                            break;

                        case Operator.NotEqual:
                            if (compareResult != 0) matchingValues.Add(val);
                            break;

                        default:
                            return false;
                    }
                }
            }

            range.Values.IntersectWith(matchingValues);
            return true;
        }

        private static bool tryUpdateCriteriaRange<T>(ref FilterCriteria.OptionalRange<T> range, Operator op, T value)
            where T : struct
        {
            switch (op)
            {
                default:
                    return false;

                case Operator.NotEqual:
                    range.InvertRange = true;
                    goto case Operator.Equal;

                case Operator.Equal:
                    range.IsLowerInclusive = range.IsUpperInclusive = true;
                    range.Min = value;
                    range.Max = value;
                    break;

                case Operator.Greater:
                    range.IsLowerInclusive = false;
                    range.Min = value;
                    break;

                case Operator.GreaterOrEqual:
                    range.IsLowerInclusive = true;
                    range.Min = value;
                    break;

                case Operator.Less:
                    range.IsUpperInclusive = false;
                    range.Max = value;
                    break;

                case Operator.LessOrEqual:
                    range.IsUpperInclusive = true;
                    range.Max = value;
                    break;
            }

            return true;
        }

        /// <summary>
        /// A typing pace. <c>=</c> and <c>!=</c> compare the whole number the game shows, every other operator the stored
        /// figure, as on the website.
        /// </summary>
        private static bool tryUpdatePaceRange(ref FilterCriteria.OptionalRange<double> range, Operator op, string val)
        {
            if (op != Operator.Equal && op != Operator.NotEqual)
                return TryUpdateCriteriaRange(ref range, op, val, 0);

            if (!tryParseDoubleWithPoint(val, out double value))
                return false;

            // No whole number is a fraction, so one matches nothing.
            double tolerance = double.IsInteger(value) ? 0.5 : 0;

            range.Min = value - tolerance;
            range.Max = value + tolerance;
            range.IsLowerInclusive = tolerance > 0;
            range.InvertRange = op == Operator.NotEqual;
            return true;
        }

        /// <summary>
        /// A percentage, where an equality is on the whole number as a pace's is, but for none and all of the map: those are exact,
        /// so that <c>fs=0</c> leaves out a map with a single freestyle character.
        /// </summary>
        private static bool tryUpdateFreestyleRange(ref FilterCriteria.OptionalRange<double> range, Operator op, string val)
            => op is Operator.Equal or Operator.NotEqual && tryParseDoubleWithPoint(val, out double value) && value is 0 or 100
                ? TryUpdateCriteriaRange(ref range, op, val, 0)
                : tryUpdatePaceRange(ref range, op, val);

        private static bool tryUpdateLengthRange(FilterCriteria criteria, Operator op, string val)
        {
            List<string> parts = new List<string>();

            GroupCollection? match = null;

            match ??= tryMatchRegex(val, @"^((?<hours>\d+):)?(?<minutes>\d+):(?<seconds>\d+)$");
            match ??= tryMatchRegex(val, @"^((?<hours>\d+(\.\d+)?)h)?((?<minutes>\d+(\.\d+)?)m)?((?<seconds>\d+(\.\d+)?)s)?$");
            match ??= tryMatchRegex(val, @"^(?<seconds>\d+(\.\d+)?)$");

            if (match == null)
                return false;

            if (match["seconds"].Success)
                parts.Add(match["seconds"].Value + "s");
            if (match["minutes"].Success)
                parts.Add(match["minutes"].Value + "m");
            if (match["hours"].Success)
                parts.Add(match["hours"].Value + "h");

            double totalLength = 0;
            int minScale = 3600000;

            for (int i = 0; i < parts.Count; i++)
            {
                string part = parts[i];
                string partNoUnit = part.TrimEnd('m', 's', 'h');
                if (!tryParseDoubleWithPoint(partNoUnit, out double length))
                    return false;

                if (i != parts.Count - 1 && length >= 60)
                    return false;
                if (i != 0 && partNoUnit.Contains('.'))
                    return false;

                int scale = getLengthScale(part);
                totalLength += length * scale;
                minScale = Math.Min(minScale, scale);
            }

            return tryUpdateCriteriaRange(ref criteria.Length, op, totalLength, minScale / 2.0);
        }

        /// <summary>
        /// This function is intended for parsing "days / months / years ago" type filters.
        /// </summary>
        private static bool tryUpdateDateAgoRange(ref FilterCriteria.OptionalRange<DateTimeOffset> dateRange, Operator op, string val)
        {
            switch (op)
            {
                case Operator.NotEqual:
                case Operator.Equal:
                    // an equality or inequality filter is difficult to define for support here.
                    // if "3 months 2 days ago" means a single concrete time instant, such a filter is basically useless.
                    // if it means a range of 24 hours, then that is annoying to write and also comes with its own implications
                    // (does it mean "time instant 3 months 2 days ago, within 12 hours of tolerance either direction"?
                    // does it mean "the full calendar day, from midnight to midnight, 3 months 2 days ago"?)
                    // as such, for simplicity, just refuse to support this.
                    // same applies to inequality, but instead 24 hours would be need to be left out
                    return false;

                // for the remaining operators, since the value provided to this function is an "ago" type value
                // (as in, referring to some amount of time back),
                // we'll want to flip the operator, such that `>5d` means "more than five days ago", as in "*before* five days ago",
                // as intended by the user.
                case Operator.Less:
                    op = Operator.Greater;
                    break;

                case Operator.LessOrEqual:
                    op = Operator.GreaterOrEqual;
                    break;

                case Operator.Greater:
                    op = Operator.Less;
                    break;

                case Operator.GreaterOrEqual:
                    op = Operator.LessOrEqual;
                    break;
            }

            GroupCollection? match = null;

            match ??= tryMatchRegex(val, @"^((?<years>\d+)y)?((?<months>\d+)M)?((?<days>\d+(\.\d+)?)d)?((?<hours>\d+(\.\d+)?)h)?((?<minutes>\d+(\.\d+)?)m)?((?<seconds>\d+(\.\d+)?)s)?$");
            match ??= tryMatchRegex(val, @"^(?<days>\d+(\.\d+)?)$");

            if (match == null)
                return false;

            DateTimeOffset? dateTimeOffset = null;
            DateTimeOffset now = DateTimeOffset.Now;

            try
            {
                List<string> keys = new List<string> { @"seconds", @"minutes", @"hours", @"days", @"months", @"years" };

                foreach (string key in keys)
                {
                    if (!match.TryGetValue(key, out var group) || !group.Success)
                        continue;

                    if (group.Success)
                    {
                        if (!tryParseDoubleWithPoint(group.Value, out double length))
                            return false;

                        switch (key)
                        {
                            case @"seconds":
                                dateTimeOffset = (dateTimeOffset ?? now).AddSeconds(-length);
                                break;

                            case @"minutes":
                                dateTimeOffset = (dateTimeOffset ?? now).AddMinutes(-length);
                                break;

                            case @"hours":
                                dateTimeOffset = (dateTimeOffset ?? now).AddHours(-length);
                                break;

                            case @"days":
                                dateTimeOffset = (dateTimeOffset ?? now).AddDays(-length);
                                break;

                            case @"months":
                                dateTimeOffset = (dateTimeOffset ?? now).AddMonths(-(int)length);
                                break;

                            case @"years":
                                dateTimeOffset = (dateTimeOffset ?? now).AddYears(-(int)length);
                                break;
                        }
                    }
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                dateTimeOffset = DateTimeOffset.MinValue.AddMilliseconds(1);
            }

            if (!dateTimeOffset.HasValue)
                return false;

            return tryUpdateCriteriaRange(ref dateRange, op, dateTimeOffset.Value);
        }

        /// <summary>
        /// Helper function for building a UTC date from only the year, month and day.
        /// UTC is used to keep consistent search results with type!beatweb.
        /// </summary>
        private static DateTimeOffset dateTimeOffsetFromDateOnly(int year, int month, int day) =>
            new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero);

        /// <summary>
        /// Parses a string containing a ranked or submitted date filter.
        /// Returns a boolean depending on whether parsing was successful or not.
        /// Accepted dates are in the formats `yyyy`, `yyyy-mm` and `yyyy-mm-dd`.
        /// Leading zeros are accepted. Numbers can be separated by `-`, `/`, or `.`
        /// </summary>
        /// <param name="dateRange">The <see cref="FilterCriteria.OptionalRange{DateTimeOffset}"/> to store the parsed data into, if successful.</param>
        /// <param name="op">The operator of the filtering query</param>
        /// <param name="val">The string value to attempt parsing for.</param>
        private static bool tryUpdateRankedDateRange(ref FilterCriteria.OptionalRange<DateTimeOffset> dateRange, Operator op, string val)
        {
            GroupCollection? match = tryMatchRegex(val, @"^(?<year>\d+)([-/.](?<month>\d+)([-/.](?<day>\d+))?)?$");

            if (match == null)
                return false;

            int? year = null;
            int? month = null;
            int? day = null;

            List<string> keys = new List<string> { @"year", @"month", @"day" };

            foreach (string key in keys)
            {
                if (!match.TryGetValue(key, out var group) || !group.Success)
                    continue;

                if (group.Success)
                {
                    if (!tryParseDoubleWithPoint(group.Value, out double value))
                        return false;

                    switch (key)
                    {
                        case @"year":
                            year = (int)value;
                            break;

                        case @"month":
                            month = (int)value;
                            break;

                        case @"day":
                            day = (int)value;
                            break;
                    }
                }
            }

            if (year == null)
            {
                return false;
            }

            try
            {
                DateTimeOffset dateTimeOffset;
                dateRange.InvertRange = false;

                switch (op)
                {
                    case Operator.Less:
                        month ??= 1;
                        day ??= 1;

                        dateTimeOffset = dateTimeOffsetFromDateOnly(year.Value, month.Value, day.Value);
                        return tryUpdateCriteriaRange(ref dateRange, op, dateTimeOffset);

                    case Operator.LessOrEqual:
                        if (month == null)
                        {
                            month = 1;
                            day = 1;
                            dateTimeOffset = dateTimeOffsetFromDateOnly(year.Value, month.Value, day.Value).AddYears(1);
                            return tryUpdateCriteriaRange(ref dateRange, Operator.Less, dateTimeOffset);
                        }

                        if (day == null)
                        {
                            day = 1;
                            dateTimeOffset = dateTimeOffsetFromDateOnly(year.Value, month.Value, day.Value).AddMonths(1);
                            return tryUpdateCriteriaRange(ref dateRange, Operator.Less, dateTimeOffset);
                        }

                        dateTimeOffset = dateTimeOffsetFromDateOnly(year.Value, month.Value, day.Value).AddDays(1);
                        return tryUpdateCriteriaRange(ref dateRange, Operator.Less, dateTimeOffset);

                    case Operator.GreaterOrEqual:
                        month ??= 1;
                        day ??= 1;

                        dateTimeOffset = dateTimeOffsetFromDateOnly(year.Value, month.Value, day.Value);
                        return tryUpdateCriteriaRange(ref dateRange, op, dateTimeOffset);

                    case Operator.Greater:
                        if (month == null)
                        {
                            month = 1;
                            day = 1;
                            dateTimeOffset = dateTimeOffsetFromDateOnly(year.Value, month.Value, day.Value).AddYears(1);
                            return tryUpdateCriteriaRange(ref dateRange, Operator.GreaterOrEqual, dateTimeOffset);
                        }

                        if (day == null)
                        {
                            day = 1;
                            dateTimeOffset = dateTimeOffsetFromDateOnly(year.Value, month.Value, day.Value).AddMonths(1);
                            return tryUpdateCriteriaRange(ref dateRange, Operator.GreaterOrEqual, dateTimeOffset);
                        }

                        dateTimeOffset = dateTimeOffsetFromDateOnly(year.Value, month.Value, day.Value).AddDays(1);
                        return tryUpdateCriteriaRange(ref dateRange, Operator.GreaterOrEqual, dateTimeOffset);

                    case Operator.NotEqual:

                        dateRange.InvertRange = true;
                        goto case Operator.Equal;

                    case Operator.Equal:

                        DateTimeOffset minDateTimeOffset;
                        DateTimeOffset maxDateTimeOffset;

                        if (month == null)
                        {
                            month = 1;
                            day = 1;
                            minDateTimeOffset = dateTimeOffsetFromDateOnly(year.Value, month.Value, day.Value);
                            maxDateTimeOffset = dateTimeOffsetFromDateOnly(year.Value, month.Value, day.Value).AddYears(1);
                            return tryUpdateCriteriaRange(ref dateRange, Operator.GreaterOrEqual, minDateTimeOffset)
                                   && tryUpdateCriteriaRange(ref dateRange, Operator.Less, maxDateTimeOffset);
                        }

                        if (day == null)
                        {
                            day = 1;
                            minDateTimeOffset = dateTimeOffsetFromDateOnly(year.Value, month.Value, day.Value);
                            maxDateTimeOffset = dateTimeOffsetFromDateOnly(year.Value, month.Value, day.Value).AddMonths(1);
                            return tryUpdateCriteriaRange(ref dateRange, Operator.GreaterOrEqual, minDateTimeOffset)
                                   && tryUpdateCriteriaRange(ref dateRange, Operator.Less, maxDateTimeOffset);
                        }

                        minDateTimeOffset = dateTimeOffsetFromDateOnly(year.Value, month.Value, day.Value);
                        maxDateTimeOffset = dateTimeOffsetFromDateOnly(year.Value, month.Value, day.Value).AddDays(1);
                        return tryUpdateCriteriaRange(ref dateRange, Operator.GreaterOrEqual, minDateTimeOffset)
                               && tryUpdateCriteriaRange(ref dateRange, Operator.Less, maxDateTimeOffset);

                    default:
                        return false;
                }
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
        }
    }
}

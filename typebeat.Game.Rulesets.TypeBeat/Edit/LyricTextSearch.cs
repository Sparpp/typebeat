// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    /// <summary>
    /// Finding and replacing text in the line list (<see cref="LyricSearchBar"/>). Matches are made on the text a row SHOWS
    /// (no subdivision pipes, no hold marks), and a replacement is written into the text its box EDITS, so the
    /// subdivisions and holds around it, and those inside it that still fit, are kept. A search with pipes of its own only
    /// finds words divided in those places, and its replacement says where they are divided instead.
    /// </summary>
    public static class LyricTextSearch
    {
        /// <summary>Longest a pattern may take on one line before it counts as invalid.</summary>
        private static readonly TimeSpan timeout = TimeSpan.FromMilliseconds(50);

        /// <summary>What to find in the lines.</summary>
        /// <param name="Expression">Finds the text, in what a row shows.</param>
        /// <param name="Cuts">
        /// Where the searched text has its pipes, as places in a match: 0 is before its first character, its length is after its
        /// last. Null when it has none, which finds the text however it is divided.
        /// </param>
        public sealed record Search(Regex Expression, IReadOnlySet<int>? Cuts);

        /// <summary>The search for <paramref name="query"/>, or null when it is empty or not a valid regular expression.</summary>
        public static Search? Compile(string query, bool matchCase, bool wholeWord, bool useRegex)
        {
            if (query.Length == 0)
                return null;

            // In an expression a pipe means "or".
            string text = useRegex ? query : LineListPanel.RestTextOf(query);
            var cuts = text.Length == query.Length || text.Length == 0 ? null : cutsIn(LyricEscapes.Mask(query));

            string pattern = useRegex ? query : Regex.Escape(cuts == null ? query : text);
            var options = RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase);

            try
            {
                // On its own first: "a)(b" is only valid inside the brackets a whole word search adds.
                var regex = new Regex(pattern, options, timeout);
                return new Search(wholeWord ? new Regex($@"(?<!\w)(?:{pattern})(?!\w)", options, timeout) : regex, cuts);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        /// <summary>
        /// Every match in the text a row shows for <paramref name="boxText"/> that has a character in it and cuts no escape in
        /// half. Throws <see cref="RegexMatchTimeoutException"/>.
        /// </summary>
        public static IReadOnlyList<Match> MatchesIn(Search search, string boxText)
        {
            string text = ShownTextOf(boxText);
            string mask = LyricEscapes.Mask(text);
            var cuts = search.Cuts == null ? null : cutsIn(LyricEscapes.Mask(HoldTickMarkers.WithoutMarks(boxText)));
            var found = new List<Match>();
            var match = search.Expression.Match(text);

            while (match.Success)
            {
                // Divided in other places, starts on the mark of an escape, or ends on its backslash. A match it overlaps may
                // still be one.
                if (match.Length > 0 && ((match.Index > 0 && mask[match.Index - 1] == '\0') || mask[match.Index + match.Length - 1] == '\0' || !dividedAsSearched(match)))
                {
                    match = search.Expression.Match(text, match.Index + 1);
                    continue;
                }

                if (match.Length > 0)
                    found.Add(match);

                match = match.NextMatch();
            }

            return found;

            bool dividedAsSearched(Match match)
            {
                if (search.Cuts == null)
                    return true;

                for (int i = 0; i <= match.Length; i++)
                {
                    bool searched = search.Cuts.Contains(i);

                    // Next to the match, a cut that was not searched for doesn't matter.
                    if (cuts!.Contains(match.Index + i) != searched && (searched || (i > 0 && i < match.Length)))
                        return false;
                }

                return true;
            }
        }

        /// <summary>Before which characters of <paramref name="text"/> without its pipes those pipes stand.</summary>
        private static HashSet<int> cutsIn(string text)
        {
            var cuts = new HashSet<int>();
            int character = 0;

            foreach (char c in text)
            {
                if (c == Typeability.SPLIT_MARKER)
                    cuts.Add(character);
                else
                    character++;
            }

            return cuts;
        }

        /// <summary>The text a row shows for the text its box edits.</summary>
        public static string ShownTextOf(string boxText) => LineListPanel.RestTextOf(HoldTickMarkers.WithoutMarks(boxText));

        /// <summary>What <paramref name="match"/> is replaced with: groups ($1) only for a regular expression, and the case of the match with <paramref name="preserveCase"/>.</summary>
        public static string ReplacementFor(Match match, string replacement, bool useRegex, bool preserveCase)
        {
            string result = useRegex ? match.Result(replacement) : replacement;
            return preserveCase ? withCaseOf(match.Value, result) : result;
        }

        /// <summary><paramref name="boxText"/> with each of the matches <paramref name="search"/> <paramref name="found"/> in it replaced.</summary>
        public static string ReplaceMatches(string boxText, Search search, IEnumerable<Match> found, Func<Match, string> replacementFor)
        {
            // From the last one back, so the places of those before it still hold.
            foreach (var match in found.OrderByDescending(m => m.Index))
                boxText = Replace(boxText, match.Index, match.Length, replacementFor(match), search.Cuts);

            return boxText;
        }

        private static string withCaseOf(string match, string text)
        {
            if (text.Length == 0)
                return text;

            bool hasUpper = match.Any(char.IsUpper);
            bool hasLower = match.Any(char.IsLower);

            if (hasUpper && !hasLower)
                return text.ToUpperInvariant();

            if (hasLower && !hasUpper)
                return text.ToLowerInvariant();

            return char.IsUpper(match[0]) ? char.ToUpperInvariant(text[0]) + text[1..]
                : char.IsLower(match[0]) ? char.ToLowerInvariant(text[0]) + text[1..]
                : text;
        }

        /// <summary>
        /// <paramref name="boxText"/> with the shown characters from <paramref name="start"/> replaced. A pipe or hold mark
        /// among them stays when its letter does: in what the two texts begin or end with alike, or by place when they are
        /// as long as each other. A <paramref name="replacement"/> with pipes of its own says where the cuts are instead, as
        /// does any for a search that had some (<paramref name="searchedCuts"/>, see <see cref="Search"/>).
        /// An escape is one letter: <paramref name="start"/> and <paramref name="length"/> never cut one (<see cref="MatchesIn"/>).
        /// </summary>
        public static string Replace(string boxText, int start, int length, string replacement, IReadOnlySet<int>? searchedCuts = null)
        {
            bool fromCut = searchedCuts?.Contains(0) == true;
            bool toCut = searchedCuts?.Contains(length) == true;

            string shown = LyricEscapes.Mask(ShownTextOf(boxText));
            int end = start + length;

            start = shown[..start].Count(c => c != '\0');
            length = shown[..end].Count(c => c != '\0') - start;

            // One character per letter from here on.
            boxText = LyricEscapes.Parse(boxText);
            // A backslash left over would join whatever it lands against.
            replacement = LyricEscapes.Parse(replacement).Replace(@"\", string.Empty);

            bool[] isMark = HoldTickMarkers.MarkMask(boxText);
            int[] letters = Enumerable.Range(0, boxText.Length).Where(i => !isMark[i] && boxText[i] != Typeability.SPLIT_MARKER).ToArray();

            int from = letters[start];
            int to = marksEnd(letters[start + length - 1]);

            // The pipes searched for at either end are replaced too.
            if (fromCut && from > 0 && boxText[from - 1] == Typeability.SPLIT_MARKER)
                from--;

            if (toCut && to < boxText.Length && boxText[to] == Typeability.SPLIT_MARKER)
                to++;

            var cuts = searchedCuts != null || replacement.Contains(Typeability.SPLIT_MARKER) ? cutsIn(replacement) : null;

            // Hold marks of its own say what is held, as its pipes say where it is divided.
            string middle = cuts != null && HoldTickMarkers.MarkMask(replacement).Contains(true)
                ? replacement
                : withDividers(letters.AsSpan(start, length).ToArray(), cuts == null ? replacement : LineListPanel.RestTextOf(replacement), cuts);

            return LyricEscapes.Escape(joinEmptyPieces(boxText[..from] + middle + boxText[to..], from, from + middle.Length));

            // A letter's hold marks follow it directly.
            int marksEnd(int letter)
            {
                int end = letter + 1;

                while (end < boxText.Length && isMark[end])
                    end++;

                return end;
            }

            string withDividers(int[] replaced, string text, IReadOnlySet<int>? cuts)
            {
                int prefix = 0;
                int shorter = Math.Min(length, text.Length);

                while (prefix < shorter && alike(boxText[replaced[prefix]], text[prefix]))
                    prefix++;

                int suffix = 0;

                while (suffix < shorter - prefix && alike(boxText[replaced[length - 1 - suffix]], text[text.Length - 1 - suffix]))
                    suffix++;

                var pipes = cuts?.ToHashSet() ?? new HashSet<int>();
                var marks = new Dictionary<int, string>();

                for (int i = 0; i < length; i++)
                {
                    if (cuts == null && i > 0 && boxText[(replaced[i - 1] + 1)..replaced[i]].Contains(Typeability.SPLIT_MARKER)
                                     && (i <= prefix ? i : placeOf(i)) is int cut)
                        pipes.Add(cut);

                    string held = boxText[(replaced[i] + 1)..marksEnd(replaced[i])];

                    if (held.Length > 0 && placeOf(i) is int letter)
                        marks[letter] = held;
                }

                var result = new StringBuilder();

                for (int i = 0; i <= text.Length; i++)
                {
                    if (pipes.Contains(i))
                        result.Append(Typeability.SPLIT_MARKER);

                    if (i == text.Length)
                        break;

                    result.Append(text[i]);

                    if (marks.TryGetValue(i, out string? held))
                        result.Append(held);
                }

                return result.ToString();

                int? placeOf(int i) => i < prefix || text.Length == length ? i
                    : i >= length - suffix ? i + text.Length - length
                    : null;
            }
        }

        private static bool alike(char a, char b) => char.ToUpperInvariant(a) == char.ToUpperInvariant(b);

        /// <summary>
        /// The words of <paramref name="text"/> that reach into <paramref name="from"/> to <paramref name="to"/>, with every
        /// piece that has no letter left joined to the one before it (or after it, at the start of a word).
        /// </summary>
        private static string joinEmptyPieces(string text, int from, int to)
        {
            int start = from == 0 ? 0 : text.LastIndexOf(' ', from - 1) + 1;
            int end = to >= text.Length ? -1 : text.IndexOf(' ', to);

            if (end < 0)
                end = text.Length;

            var words = text[start..end].Split(' ').Select(word =>
            {
                var pieces = new List<string>();

                foreach (string piece in word.Split(Typeability.SPLIT_MARKER))
                {
                    if (pieces.Count > 0 && (!hasLetter(piece) || !hasLetter(pieces[^1])))
                        pieces[^1] += piece;
                    else
                        pieces.Add(piece);
                }

                return string.Join(Typeability.SPLIT_MARKER, pieces);
            });

            return text[..start] + string.Join(' ', words) + text[end..];

            static bool hasLetter(string piece) => piece.Any(c => char.IsLetterOrDigit(c) || Typeability.IsFreestyle(c));
        }
    }
}

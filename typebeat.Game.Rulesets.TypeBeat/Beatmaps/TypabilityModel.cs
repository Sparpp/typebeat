// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace typebeat.Game.Rulesets.TypeBeat.Beatmaps
{
    /// <summary>
    /// Language-fair QWERTY biomechanical &amp; empirical-bigram ML typability model.
    ///
    /// <para>Trained multi-task on de-confounded keystroke speed and error rates from type!beat
    /// replays (4.47M keystrokes across 5,261 replays) plus TypeGG's public quote complexity
    /// ratings (20,799 quotes, domain-debiased so punctuation/Shift scales cleanly without
    /// introducing English-vocabulary bias against Japanese romaji, Latin, or other non-English
    /// lyrics).</para>
    ///
    /// <para>Uses 38 strictly scale-invariant QWERTY biomechanical, orthographic, and empirical
    /// physical-bigram features evaluated by a compact 64-tree depth-4 gradient-boosted decision
    /// tree ensemble (<c>Resources/typability/typability_gbdt.tsv</c> and
    /// <c>learned_bigrams.tsv</c>, ~34 KB total). Runs in pure deterministic C# with zero external
    /// ML runtime dependencies.</para>
    /// </summary>
    internal static class TypabilityModel
    {
        private const string resource_prefix = "typebeat.Game.Rulesets.TypeBeat.Resources.typability.";

        /// <summary>Model output for one lyric line: z-score (positive = easier, negative = harder) and ASCII QWERTY key coverage.</summary>
        internal readonly record struct Reading(double Z, double Coverage);

        private readonly record struct KeyInfo(int Hand, int Finger, int Row, double X, int Shifted);
        private readonly record struct TreeNode(bool IsLeaf, double Value, int FeatIdx, double Threshold, int Left, int Right);

        private static readonly Dictionary<char, KeyInfo> key_layout = buildLayout();

        private static readonly (int Row, double X)[] finger_home =
        {
            (2, 0.50), (2, 1.50), (2, 2.50), (2, 3.50),
            (2, 6.50), (2, 7.50), (2, 8.50), (2, 9.50),
        };

        private static readonly double[] finger_effort = { 1.6, 1.25, 1.0, 1.0, 1.0, 1.0, 1.25, 1.6 };

        private static readonly Lazy<ModelData> data = new Lazy<ModelData>(ModelData.Load);

        /// <summary>The four English Hunspell dictionaries, retained for <see cref="anyDictionaryKnows"/> (used by Japanese English-phrase detection).</summary>
        private static readonly Lazy<HunspellDictionary[]> dictionaries = new Lazy<HunspellDictionary[]>(() => new[]
        {
            loadDictionary("en_US"),
            loadDictionary("en_GB"),
            loadDictionary("en_CA"),
            loadDictionary("en_AU"),
        });

        /// <summary>
        /// Scores one line using the language-fair QWERTY biomechanical + physical-bigram GBDT.
        /// Returns false only when the line contains no scoreable QWERTY keystrokes.
        /// </summary>
        internal static bool TryScore(string line, out Reading reading)
        {
            reading = default;

            if (string.IsNullOrWhiteSpace(line))
                return false;

            string sentence = standardiseSymbols(line);
            Span<double> features = stackalloc double[39]; // 38 features + is_tgg = 0

            if (!extractFeatures(sentence, data.Value.Bigrams, features, out double coverage))
                return false;

            double z = data.Value.PredictZ(features);

            if (!double.IsFinite(z))
                return false;

            reading = new Reading(z, Math.Clamp(coverage, 0, 1));
            return true;
        }

        /// <summary>
        /// Scores one Cyrillic Polyglot line mapped onto its physical ЙЦУКЕН (JCUKEN) key positions:
        /// uses real physical finger/hand/row/SFB/roll mechanics while treating punctuation-shaped
        /// JCUKEN letter keys (<c>[ ] ; ' , . `</c>) as letters, checking Cyrillic vowels on
        /// <paramref name="originalForVowels"/>, and neutralizing QWERTY-specific English bigram costs.
        /// </summary>
        internal static bool TryScoreCyrillic(string physicalKeys, string originalForVowels, out Reading reading)
        {
            reading = default;

            if (string.IsNullOrWhiteSpace(physicalKeys))
                return false;

            Span<double> features = stackalloc double[39]; // 38 features + is_tgg = 0

            if (!extractFeatures(physicalKeys, data.Value.Bigrams, features, out double coverage, isCyrillic: true, originalForVowels: originalForVowels))
                return false;

            double z = data.Value.PredictZ(features);

            if (!double.IsFinite(z))
                return false;

            reading = new Reading(z, Math.Clamp(coverage, 0, 1));
            return true;
        }

        /// <summary>
        /// Scores a continuous spaceless keystroke stream (such as Japanese Polyglot romaji, where
        /// words are joined without spacebars): physical keystroke, bigram, trigram, and same-hand-run
        /// features are measured on the actual typed <paramref name="continuousText"/> (capturing real
        /// cross-word transitions and the lack of thumb spacebar resets), while blending the
        /// word-segmented prediction (82%) with the full continuous prediction (18%) so the lack of
        /// spacebar resets registers smoothly without triggering the English long-word jargon cliff.
        /// </summary>
        internal static bool TryScoreContinuous(string continuousText, string wordSegmentedText, out Reading reading)
        {
            reading = default;

            if (string.IsNullOrWhiteSpace(continuousText))
                return false;

            string contClean = standardiseSymbols(continuousText);
            Span<double> features = stackalloc double[39]; // 38 features + is_tgg = 0

            if (!extractFeatures(contClean, data.Value.Bigrams, features, out double coverage))
                return false;

            double zCont = data.Value.PredictZ(features);

            if (!double.IsFinite(zCont))
                return false;

            double z = zCont;

            if (!string.IsNullOrWhiteSpace(wordSegmentedText) && !string.Equals(continuousText, wordSegmentedText, StringComparison.Ordinal))
            {
                Span<double> wordFeatures = stackalloc double[39];

                if (extractFeatures(standardiseSymbols(wordSegmentedText), data.Value.Bigrams, wordFeatures, out _))
                {
                    features[0] = wordFeatures[0];
                    features[1] = wordFeatures[1];
                    features[2] = wordFeatures[2];

                    double zBio = data.Value.PredictZ(features);

                    if (double.IsFinite(zBio))
                        z = 0.82 * zBio + 0.18 * zCont;
                }
            }

            reading = new Reading(z, Math.Clamp(coverage, 0, 1));
            return true;
        }

        /// <summary>
        /// Folds common typographic variants (curly quotes, en/em dashes, non-breaking spaces,
        /// ellipsis) onto ASCII forms so authored lines score consistently on QWERTY.
        /// </summary>
        internal static string standardiseSymbols(string sentence)
        {
            var builder = new StringBuilder(sentence.Length);

            foreach (char c in sentence)
            {
                switch (c)
                {
                    case '\u00A0' or '\u202F':
                        builder.Append(' ');
                        break;

                    case '\u2013' or '\u2014' or '\u2212':
                        builder.Append('-');
                        break;

                    case '\u2018' or '\u2019' or '\u02BC':
                        builder.Append('\'');
                        break;

                    case '\u201C' or '\u201D' or '\u00AB' or '\u00BB':
                        builder.Append('"');
                        break;

                    case '\u2026':
                        builder.Append("...");
                        break;

                    case '\u00D7':
                        builder.Append('x');
                        break;

                    default:
                        builder.Append(c);
                        break;
                }
            }

            return builder.ToString();
        }

        /// <summary>
        /// Whether any of the four English Hunspell dictionaries recognises <paramref name="word"/>.
        /// Retained for <c>JapaneseLyricGenerator.EnglishPhrases</c>.
        /// </summary>
        internal static bool anyDictionaryKnows(string word) => dictionaries.Value.Any(dictionary => dictionary.Contains(word));

        private static bool extractFeatures(string text, Dictionary<string, double> bgCost, Span<double> f, out double coverage,
                                            bool isCyrillic = false, string? originalForVowels = null)
        {
            coverage = 0;

            int nTotal = text.Length;
            int nSpace = 0, nUpper = 0, nDigit = 0, nPunctUn = 0, nPunctSh = 0, nUnknown = 0;
            double homeDist = 0, fingerEff = 0;
            int nPinky = 0, nRing = 0, nRow0 = 0, nRow1 = 0, nRow3 = 0;
            int nLeft = 0, nRight = 0, nShifted = 0, shiftTrans = 0, prevSh = 0;
            int nKeys = 0;

            int sameHandRunCount = 0, sameHandRunSum = 0, longShChars = 0;
            int curH = -1, curRun = 0;

            int nBg = 0, nSfb = 0, nSfb2u = 0, nDouble = 0, nAlt = 0;
            int nInRoll = 0, nOutRoll = 0, nLat = 0, nRowJump = 0, nPrSh = 0;
            double bgDist = 0, bgCSum = 0;
            int bgCN = 0, bgCHard = 0;
            int nTg = 0, nSfs = 0, nSfs2u = 0, nRedir = 0, nBadRedir = 0, nAltTg = 0;

            var wk = new List<(char Ch, int H, int F, int R, double X)>(16);

            void flush()
            {
                int m = wk.Count;

                for (int i = 1; i < m; i++)
                {
                    var (c0, h0, f0, r0, x0) = wk[i - 1];
                    var (c1, h1, f1, r1, x1) = wk[i];
                    nBg++;

                    char l0 = char.ToLowerInvariant(c0);
                    char l1 = char.ToLowerInvariant(c1);

                    if (!isCyrillic)
                    {
                        string bg = string.Create(2, (l0, l1), static (sp, st) =>
                        {
                            sp[0] = st.l0;
                            sp[1] = st.l1;
                        });

                        if (bgCost.TryGetValue(bg, out double bc))
                        {
                            bgCSum += bc;
                            bgCN++;

                            if (bc > 0.25)
                                bgCHard++;
                        }
                    }

                    if (h0 != h1)
                    {
                        nAlt++;
                    }
                    else
                    {
                        int dr = Math.Abs(r1 - r0);
                        double dx = Math.Abs(x1 - x0);
                        bgDist += Math.Sqrt(dr * dr + dx * dx);

                        if (l0 == l1)
                        {
                            nDouble++;
                        }
                        else if (f0 == f1)
                        {
                            nSfb++;

                            if (dr >= 2)
                                nSfb2u++;
                        }
                        else
                        {
                            bool inward = h0 == 0 ? f1 > f0 : f1 < f0;

                            if (inward)
                                nInRoll++;
                            else
                                nOutRoll++;

                            if (dr >= 2)
                                nRowJump++;

                            if ((f0 <= 1 && f1 <= 1) || (f0 >= 6 && f1 >= 6))
                                nPrSh++;

                            if (dx > Math.Abs(f1 - f0) + 0.65)
                                nLat++;
                        }
                    }
                }

                for (int i = 2; i < m; i++)
                {
                    var (c0, h0, f0, r0, _) = wk[i - 2];
                    var (_, h1, f1, _, _) = wk[i - 1];
                    var (c2, h2, f2, r2, _) = wk[i];
                    nTg++;

                    if (h0 == h2 && h0 != h1)
                        nAltTg++;

                    if (f0 == f2 && char.ToLowerInvariant(c0) != char.ToLowerInvariant(c2))
                    {
                        nSfs++;

                        if (Math.Abs(r2 - r0) >= 2)
                            nSfs2u++;
                    }

                    if (h0 == h1 && h1 == h2 && f0 != f1 && f1 != f2)
                    {
                        int d1 = f1 - f0;
                        int d2 = f2 - f1;

                        if ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0))
                        {
                            nRedir++;

                            if (f0 != 3 && f0 != 4 && f1 != 3 && f1 != 4 && f2 != 3 && f2 != 4)
                                nBadRedir++;
                        }
                    }
                }

                wk.Clear();
            }

            void endRun()
            {
                if (curRun > 0)
                {
                    sameHandRunCount++;
                    sameHandRunSum += curRun;

                    if (curRun >= 4)
                        longShChars += curRun;

                    curRun = 0;
                    curH = -1;
                }
            }

            int wordCount = 0, wordLenSum = 0, longWordChars = 0, shortWords = 0, curWordLen = 0;
            int consRun = 0, ccChars = 0;

            for (int i = 0; i < nTotal; i++)
            {
                char ch = text[i];
                char origCh = isCyrillic && originalForVowels != null && i < originalForVowels.Length ? originalForVowels[i] : ch;
                char lc = char.ToLowerInvariant(origCh);

                if (char.IsLetter(lc))
                {
                    bool isVowel = lc is 'a' or 'e' or 'i' or 'o' or 'u' or 'y'
                        || (isCyrillic && lc is 'а' or 'е' or 'ё' or 'и' or 'о' or 'у' or 'ы' or 'э' or 'ю' or 'я' or 'і' or 'ї' or 'є' or 'ў' or 'ә' or 'ө' or 'ү' or 'ұ');

                    if (!isVowel)
                    {
                        consRun++;

                        if (consRun >= 3)
                            ccChars++;
                    }
                    else
                    {
                        consRun = 0;
                    }
                }
                else
                {
                    consRun = 0;
                }

                if (char.IsWhiteSpace(ch))
                {
                    nSpace++;

                    if (curWordLen > 0)
                    {
                        wordCount++;
                        wordLenSum += curWordLen;

                        if (curWordLen >= 7)
                            longWordChars += curWordLen;

                        if (curWordLen <= 3)
                            shortWords++;

                        curWordLen = 0;
                    }

                    endRun();
                    prevSh = 0;
                    flush();
                    continue;
                }

                curWordLen++;

                bool isLetterChar = isCyrillic ? char.IsLetter(origCh) : char.IsLetter(ch);

                if (isCyrillic ? char.IsUpper(origCh) : (ch >= 'A' && ch <= 'Z'))
                    nUpper++;
                else if (ch >= '0' && ch <= '9')
                    nDigit++;

                if (!key_layout.TryGetValue(ch, out KeyInfo info))
                {
                    nUnknown++;
                    flush();
                    continue;
                }

                if (!isLetterChar && !char.IsDigit(ch))
                {
                    if (info.Shifted != 0)
                        nPunctSh++;
                    else
                        nPunctUn++;
                }

                var (hr, hx) = finger_home[info.Finger];
                double drH = info.Row - hr;
                double dxH = info.X - hx;
                homeDist += Math.Sqrt(drH * drH + dxH * dxH);
                fingerEff += finger_effort[info.Finger];

                if (info.Finger is 0 or 7)
                    nPinky++;
                else if (info.Finger is 1 or 6)
                    nRing++;

                if (info.Row == 0)
                    nRow0++;
                else if (info.Row == 1)
                    nRow1++;
                else if (info.Row == 3)
                    nRow3++;

                if (info.Hand == 0)
                    nLeft++;
                else
                    nRight++;

                if (info.Shifted != 0)
                    nShifted++;

                if (info.Shifted != prevSh)
                    shiftTrans++;

                prevSh = info.Shifted;

                if (info.Hand == curH)
                {
                    curRun++;
                }
                else
                {
                    endRun();
                    curH = info.Hand;
                    curRun = 1;
                }

                nKeys++;
                wk.Add((ch, info.Hand, info.Finger, info.Row, info.X));
            }

            if (curWordLen > 0)
            {
                wordCount++;
                wordLenSum += curWordLen;

                if (curWordLen >= 7)
                    longWordChars += curWordLen;

                if (curWordLen <= 3)
                    shortWords++;
            }

            endRun();
            flush();

            if (nKeys == 0)
                return false;

            double nk = Math.Max(1, nKeys);
            double nns = Math.Max(1, nTotal - nSpace);
            double nbg = Math.Max(1, nBg);
            double ntg = Math.Max(1, nTg);
            double nw = Math.Max(1, wordCount);
            double wsum = Math.Max(1, wordLenSum);

            coverage = nKeys / nns;

            f[0] = wordLenSum / nw;
            f[1] = longWordChars / wsum;
            f[2] = shortWords / nw;
            f[3] = ccChars / nns;
            f[4] = nUpper / nns;
            f[5] = nDigit / nns;
            f[6] = nPunctUn / nns;
            f[7] = nPunctSh / nns;
            f[8] = nShifted / nk;
            f[9] = shiftTrans / nk;
            f[10] = nUnknown / nns;
            f[11] = homeDist / nk;
            f[12] = fingerEff / nk;
            f[13] = nPinky / nk;
            f[14] = nRing / nk;
            f[15] = nRow0 / nk;
            f[16] = nRow1 / nk;
            f[17] = nRow3 / nk;
            f[18] = Math.Abs(nLeft - nRight) / nk;
            f[19] = sameHandRunCount > 0 ? (double)sameHandRunSum / sameHandRunCount : 1.0;
            f[20] = longShChars / nk;
            f[21] = nSfb / nbg;
            f[22] = nSfb2u / nbg;
            f[23] = nDouble / nbg;
            f[24] = nAlt / nbg;
            f[25] = nInRoll / nbg;
            f[26] = nOutRoll / nbg;
            f[27] = nLat / nbg;
            f[28] = nRowJump / nbg;
            f[29] = nPrSh / nbg;
            f[30] = bgDist / Math.Max(1, nBg - nAlt);
            f[31] = nSfs / ntg;
            f[32] = nSfs2u / ntg;
            f[33] = nRedir / ntg;
            f[34] = nBadRedir / ntg;
            f[35] = nAltTg / ntg;
            f[36] = isCyrillic ? 0.040 : (bgCN > 0 ? bgCSum / bgCN : 0.0);
            f[37] = isCyrillic ? 0.088 : bgCHard / nbg;
            f[38] = 0.0; // domain indicator is_tgg = 0 at inference
            return true;
        }

        private static Dictionary<char, KeyInfo> buildLayout()
        {
            var map = new Dictionary<char, KeyInfo>();

            void addRows((string Chars, int[] Hands, int[] Fingers, double XOff)[] rows, int shifted)
            {
                for (int r = 0; r < rows.Length; r++)
                {
                    var (chars, hands, fingers, xoff) = rows[r];

                    for (int i = 0; i < chars.Length; i++)
                        map[chars[i]] = new KeyInfo(hands[i], fingers[i], r, i + xoff, shifted);
                }
            }

            addRows(new[]
            {
                ("`1234567890-=", new[] { 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1 }, new[] { 0, 0, 1, 2, 3, 3, 4, 4, 5, 6, 7, 7, 7 }, -0.25),
                ("qwertyuiop[]\\", new[] { 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1 }, new[] { 0, 1, 2, 3, 3, 4, 4, 5, 6, 7, 7, 7, 7 }, 0.25),
                ("asdfghjkl;'", new[] { 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1 }, new[] { 0, 1, 2, 3, 3, 4, 4, 5, 6, 7, 7 }, 0.50),
                ("zxcvbnm,./", new[] { 0, 0, 0, 0, 0, 1, 1, 1, 1, 1 }, new[] { 0, 1, 2, 3, 3, 4, 4, 5, 6, 7 }, 1.00),
            }, 0);

            addRows(new[]
            {
                ("~!@#$%^&*()_+", new[] { 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1 }, new[] { 0, 0, 1, 2, 3, 3, 4, 4, 5, 6, 7, 7, 7 }, -0.25),
                ("QWERTYUIOP{}|", new[] { 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1 }, new[] { 0, 1, 2, 3, 3, 4, 4, 5, 6, 7, 7, 7, 7 }, 0.25),
                ("ASDFGHJKL:\"", new[] { 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1 }, new[] { 0, 1, 2, 3, 3, 4, 4, 5, 6, 7, 7 }, 0.50),
                ("ZXCVBNM<>?", new[] { 0, 0, 0, 0, 0, 1, 1, 1, 1, 1 }, new[] { 0, 1, 2, 3, 3, 4, 4, 5, 6, 7 }, 1.00),
            }, 1);

            return map;
        }

        private static HunspellDictionary loadDictionary(string language)
            => HunspellDictionary.Load(resource($"{resource_prefix}dictionaries.{language}.aff"), resource($"{resource_prefix}dictionaries.{language}.dic"));

        private static string resource(string name)
        {
            Assembly assembly = typeof(TypabilityModel).GetTypeInfo().Assembly;
            string? match = assembly.GetManifestResourceNames().FirstOrDefault(candidate => candidate.EndsWith(name, StringComparison.Ordinal));

            if (match == null)
                throw new FileNotFoundException($"The typability model's resource '{name}' is missing.");

            using Stream stream = assembly.GetManifestResourceStream(match)
                                  ?? throw new FileNotFoundException($"The typability model's resource '{name}' cannot be read.");
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        private sealed class ModelData
        {
            public readonly Dictionary<string, double> Bigrams = new Dictionary<string, double>(StringComparer.Ordinal);
            private double baseline;
            private double corpusMean;
            private double corpusStd = 1.0;
            private TreeNode[][] trees = Array.Empty<TreeNode[]>();

            public static ModelData Load()
            {
                var loaded = new ModelData();

                foreach (string raw in lines($"{resource_prefix}learned_bigrams.tsv"))
                {
                    if (raw.Length == 0 || raw[0] == '#')
                        continue;

                    int tab = raw.IndexOf('\t');

                    if (tab > 0 && double.TryParse(raw.AsSpan(tab + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                        loaded.Bigrams[raw.Substring(0, tab)] = v;
                }

                var treeList = new List<TreeNode[]>(64);
                List<TreeNode>? cur = null;

                foreach (string raw in lines($"{resource_prefix}typability_gbdt.tsv"))
                {
                    if (raw.Length == 0 || raw[0] == '#')
                        continue;

                    string[] p = raw.Split('\t');

                    if (p[0] == "META" && p.Length >= 4)
                    {
                        loaded.baseline = double.Parse(p[1], CultureInfo.InvariantCulture);
                        loaded.corpusMean = double.Parse(p[2], CultureInfo.InvariantCulture);
                        loaded.corpusStd = Math.Max(1e-9, double.Parse(p[3], CultureInfo.InvariantCulture));
                    }
                    else if (p[0] == "T" && p.Length >= 3)
                    {
                        if (cur != null)
                            treeList.Add(cur.ToArray());

                        cur = new List<TreeNode>(int.Parse(p[2], CultureInfo.InvariantCulture));
                    }
                    else if (p[0] == "L" && p.Length >= 2 && cur != null)
                    {
                        cur.Add(new TreeNode(true, double.Parse(p[1], CultureInfo.InvariantCulture), -1, 0, -1, -1));
                    }
                    else if (p[0] == "N" && p.Length >= 5 && cur != null)
                    {
                        cur.Add(new TreeNode(
                            false,
                            0,
                            int.Parse(p[1], CultureInfo.InvariantCulture),
                            double.Parse(p[2], CultureInfo.InvariantCulture),
                            int.Parse(p[3], CultureInfo.InvariantCulture),
                            int.Parse(p[4], CultureInfo.InvariantCulture)));
                    }
                }

                if (cur != null)
                    treeList.Add(cur.ToArray());

                loaded.trees = treeList.ToArray();
                return loaded;
            }

            public double PredictZ(ReadOnlySpan<double> f)
            {
                double raw = baseline;

                for (int t = 0; t < trees.Length; t++)
                {
                    TreeNode[] nodes = trees[t];
                    int idx = 0;

                    while (true)
                    {
                        TreeNode n = nodes[idx];

                        if (n.IsLeaf)
                        {
                            raw += n.Value;
                            break;
                        }

                        idx = f[n.FeatIdx] <= n.Threshold ? n.Left : n.Right;
                    }
                }

                return -(raw - corpusMean) / corpusStd;
            }

            private static IEnumerable<string> lines(string name)
                => resource(name).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }
    }
}

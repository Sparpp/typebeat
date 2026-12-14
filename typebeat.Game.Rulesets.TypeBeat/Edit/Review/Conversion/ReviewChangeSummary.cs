// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using osu.Framework.Graphics;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Storyboards;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion
{
    /// <summary>
    /// What a difficulty's note says: the changes that have no word or line to stand on (a whole-map move, the song's
    /// metadata, its files, its timing) and the lyric changes no flag can carry (holds, pauses, backing vocals, the original
    /// script, seal grace, how the map is timed), each as one sentence.
    /// </summary>
    /// <remarks>
    /// Built by comparing the two decoded charts, never their text, so a file written by an older version of the editor
    /// says nothing it does not mean. Left out: the online ids, the creator, the format version and the editor's beat divisor.
    /// </remarks>
    public sealed class ReviewChangeSummary
    {
        private string? mapShift;
        private readonly List<string> settings = new List<string>();
        private string? granularity;

        private readonly SortedSet<int> holds = new SortedSet<int>();
        private readonly SortedSet<int> pauses = new SortedSet<int>();
        private readonly SortedSet<int> backing = new SortedSet<int>();
        private readonly SortedSet<int> originals = new SortedSet<int>();
        private readonly SortedSet<int> sealGrace = new SortedSet<int>();

        /// <summary>The note's sentences in order: the whole-map move first, then the settings, then the lyric changes.</summary>
        public IReadOnlyList<string> Items
        {
            get
            {
                var items = new List<string>();

                if (mapShift != null)
                    items.Add(mapShift);

                items.AddRange(settings);

                addLines(items, "Holds", holds);
                addLines(items, "Pauses", pauses);
                addLines(items, "Backing vocals", backing);
                addLines(items, "The original script", originals);
                addLines(items, "Seal grace", sealGrace);

                if (granularity != null)
                    items.Add(granularity);

                return items;
            }
        }

        /// <summary>The whole map moved by <paramref name="deltaMs"/>.</summary>
        public void MapShift(double deltaMs) => mapShift = $"Move the whole map {ReviewChangeText.Shift(deltaMs)}";

        /// <summary>The holds of a word on uploaded line <paramref name="line"/> changed.</summary>
        public void Holds(int line) => holds.Add(line);

        public void Pauses(int line) => pauses.Add(line);

        public void BackingVocals(int line) => backing.Add(line);

        public void Originals(int line) => originals.Add(line);

        public void SealGrace(int line) => sealGrace.Add(line);

        /// <summary>
        /// One side times whole lines and the other words: the loader spreads a line-timed map's words over the line, so
        /// their times are not compared, and this is said once instead.
        /// </summary>
        public void Granularity(bool uploadByLine, bool localByLine)
        {
            if (uploadByLine == localByLine)
                return;

            granularity = localByLine ? "Timing should be by whole line, not by word" : "Timing should be by word, not by whole line";
        }

        /// <summary>Compares everything of the two charts outside their lyric lines.</summary>
        public void CompareSettings(IBeatmap upload, Storyboard? uploadStoryboard, IBeatmap local, Storyboard? localStoryboard)
        {
            var a = upload.Metadata;
            var b = local.Metadata;

            // A file always writes the unicode title, the romanised one standing in when there is none, so one that only
            // follows the romanised title says nothing of its own.
            text("Title", a.Title, b.Title);

            if (a.TitleUnicode != a.Title || b.TitleUnicode != b.Title)
                text("Unicode title", a.TitleUnicode, b.TitleUnicode);

            text("Artist", a.Artist, b.Artist);

            if (a.ArtistUnicode != a.Artist || b.ArtistUnicode != b.Artist)
                text("Unicode artist", a.ArtistUnicode, b.ArtistUnicode);
            text("Source", a.Source, b.Source);
            text("Tags", a.Tags, b.Tags);

            if (a.Languages.ToCanonicalList() != b.Languages.ToCanonicalList())
            {
                var languages = b.Languages.Where(l => l != BeatmapLanguage.Unspecified).Select(l => l.ToString()).ToList();

                settings.Add(languages.Count switch
                {
                    0 => "The language should be unspecified",
                    1 => $"The language should be {languages[0]}",
                    _ => $"The languages should be {ReviewChangeText.And(languages)}",
                });
            }

            text("Difficulty name", upload.BeatmapInfo.DifficultyName, local.BeatmapInfo.DifficultyName);

            file("Audio file", "There should be no audio file", a.AudioFile, b.AudioFile);
            file("Background", "There should be no background", a.BackgroundFile, b.BackgroundFile);

            var videoA = uploadStoryboard?.PrimaryVideo;
            var videoB = localStoryboard?.PrimaryVideo;

            file("Video", "There should be no video", videoA?.Path, videoB?.Path);

            if (videoA != null && videoB != null && differs(Math.Round(videoA.StartTime), Math.Round(videoB.StartTime)))
                settings.Add($"The video offset should be {ms(videoB.StartTime)}");

            if (a.PreviewTime != b.PreviewTime)
                settings.Add(b.PreviewTime < 0 ? "There should be no preview point" : $"The preview point should be at {ReviewChangeText.Time(b.PreviewTime)}");

            if (differs(Math.Round(upload.AudioLeadIn), Math.Round(local.AudioLeadIn)))
                settings.Add($"Audio lead-in should be {ms(local.AudioLeadIn)}");

            if (differs(a.AudioGain * 100, b.AudioGain * 100))
                settings.Add(string.Create(CultureInfo.InvariantCulture, $"Audio gain should be {b.AudioGain * 100:0.#}%"));

            file("Lyric font", "The lyric font should be the default", a.LyricFont, b.LyricFont);
            file("Lyric font file", "There should be no lyric font file", a.LyricFontFile, b.LyricFontFile);

            string? colourA = FreestyleColourKey.Normalise(upload.FreestyleColour) is Colour4 ca ? FreestyleColourKey.Format(ca) : null;
            string? colourB = FreestyleColourKey.Normalise(local.FreestyleColour) is Colour4 cb ? FreestyleColourKey.Format(cb) : null;

            if (colourA != colourB)
                settings.Add(colourB == null ? "The freestyle colour should be the default" : $"The freestyle colour should be {colourB}");

            if (upload.IntroBeatdropTime != local.IntroBeatdropTime
                && !(upload.IntroBeatdropTime is double dropA && local.IntroBeatdropTime is double dropB && !differs(dropA, dropB)))
            {
                settings.Add(local.IntroBeatdropTime is double drop ? $"The intro beatdrop should be at {ReviewChangeText.Time(drop)}" : "There should be no intro beatdrop");
            }

            compareTiming(upload, local);
            compareKiai(upload, local);
        }

        private void compareTiming(IBeatmap upload, IBeatmap local)
        {
            var a = upload.ControlPointInfo.TimingPoints;
            var b = local.ControlPointInfo.TimingPoints;

            bool same = a.Count == b.Count && a.Zip(b).All(p => !differs(p.First.Time, p.Second.Time)
                                                                 && Math.Abs(p.First.BeatLength - p.Second.BeatLength) < 1e-6
                                                                 && p.First.TimeSignature.Equals(p.Second.TimeSignature)
                                                                 && p.First.OmitFirstBarLine == p.Second.OmitFirstBarLine);

            if (same)
                return;

            if (b.Count == 0)
            {
                settings.Add("There should be no timing points");
                return;
            }

            settings.Add("The timing points should be " + string.Join(", ", b.Select(p =>
            {
                string point = string.Create(CultureInfo.InvariantCulture, $"{ReviewChangeText.Time(p.Time)} {Math.Round(p.BPM, 2)} BPM");

                if (p.TimeSignature.Numerator != 4)
                    point += string.Create(CultureInfo.InvariantCulture, $" {p.TimeSignature.Numerator}/4");

                return point;
            })));
        }

        private void compareKiai(IBeatmap upload, IBeatmap local)
        {
            var a = kiai(upload);
            var b = kiai(local);

            if (a.Count == b.Count && a.Zip(b).All(p => !differs(p.First.Start, p.Second.Start) && !differs(p.First.End, p.Second.End)))
                return;

            settings.Add(b.Count == 0
                ? "There should be no kiai"
                : "Kiai should be " + string.Join(", ", b.Select(k => double.IsPositiveInfinity(k.End)
                    ? $"from {ReviewChangeText.Time(k.Start)} to the end"
                    : $"from {ReviewChangeText.Time(k.Start)} to {ReviewChangeText.Time(k.End)}")));
        }

        /// <summary>The map's kiai sections, read off its effect points however they were written.</summary>
        private static List<(double Start, double End)> kiai(IBeatmap beatmap)
        {
            var sections = new List<(double Start, double End)>();
            double? from = null;

            foreach (var point in beatmap.ControlPointInfo.EffectPoints)
            {
                if (point.KiaiMode && from == null)
                    from = point.Time;
                else if (!point.KiaiMode && from is double start)
                {
                    sections.Add((start, point.Time));
                    from = null;
                }
            }

            if (from is double open)
                sections.Add((open, double.PositiveInfinity));

            return sections;
        }

        private void text(string name, string? a, string? b)
        {
            a ??= string.Empty;
            b ??= string.Empty;

            if (string.Equals(a, b, StringComparison.Ordinal))
                return;

            settings.Add(b.Length == 0 ? $"The {name.ToLowerInvariant()} should be empty" : $"{name} should be {ReviewChangeText.Quote(b)}");
        }

        private void file(string name, string none, string? a, string? b)
        {
            a ??= string.Empty;
            b ??= string.Empty;

            if (string.Equals(a, b, StringComparison.Ordinal))
                return;

            settings.Add(b.Length == 0 ? none : $"{name} should be {ReviewChangeText.Quote(b)}");
        }

        private static void addLines(List<string> items, string what, SortedSet<int> lines)
        {
            if (lines.Count > 0)
                items.Add($"{what} changed on {ReviewChangeText.Lines(lines)}");
        }

        private static string ms(double milliseconds) => string.Create(CultureInfo.InvariantCulture, $"{Math.Round(milliseconds):0} ms");

        private static bool differs(double a, double b) => Math.Abs(a - b) > ReviewChangeConverter.TOLERANCE_MS;
    }
}

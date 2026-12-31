// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using osu.Framework.Logging;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// What was done to a copy of someone else's map in one go, kept in the copy's file (<see cref="IBeatmap.ReviewEdits"/>).
    /// </summary>
    /// <remarks>
    /// Each edit is noted inside the change that makes it, so undoing the change takes the note back. A note only helps to
    /// word the flags: the copy is always compared with the upload, and a note that no longer fits it is left out there.
    /// </remarks>
    public static class ReviewEditLog
    {
        /// <summary>How many edits are kept. The oldest go first.</summary>
        internal const int MAX_EDITS = 40;

        // A map file can come from anyone, and a small one could unpack into far more than any map needs.
        private const int max_unpacked_bytes = 64 * 1024 * 1024;

        /// <summary>Notes that the whole map was moved.</summary>
        public static void Shifted(EditorBeatmap beatmap, double ms) => note(beatmap, _ => new ReviewOffset(ms));

        /// <summary>Notes that <paramref name="lines"/> were snapped to the <paramref name="grid"/>.</summary>
        public static void Quantized(EditorBeatmap beatmap, IReadOnlyCollection<TypeBeatHitObject> lines, int grid) => note(beatmap, all =>
        {
            var sheet = sheetOf(all, Enumerable.Range(0, all.Count).Where(i => lines.Contains(all[i])).ToArray());
            return sheet == null ? null : new ReviewQuantize(grid, sheet.On == null ? null : sheet, lines.SequenceEqual(all));
        });

        /// <summary>Notes that the map was given new timing: all of it, or only <paramref name="lines"/>.</summary>
        public static void Retimed(EditorBeatmap beatmap, IReadOnlyList<int>? lines = null) => note(beatmap, all =>
            sheetOf(all, lines ?? Enumerable.Range(0, all.Count).ToArray()) is ReviewSheet sheet ? new ReviewRetime(sheet) : null);

        /// <summary>Notes that every match in the map was replaced.</summary>
        public static void Replaced(EditorBeatmap beatmap, ReviewReplace replace) => note(beatmap, _ => replace);

        private static void note(EditorBeatmap beatmap, Func<IReadOnlyList<TypeBeatHitObject>, ReviewEdit?> edit)
        {
            if (beatmap.KeepsReviewEdits && edit(TypeBeatEditorOperations.OrderedLines(beatmap)) is ReviewEdit made)
                beatmap.ReviewEdits = Write(With(Read(beatmap.ReviewEdits), made));
        }

        private static ReviewSheet? sheetOf(IReadOnlyList<TypeBeatHitObject> all, IReadOnlyList<int> on)
            => on.Count == 0 ? null : withOn(new ReviewSheet(all.Select(h => h.Line).ToArray(), all[0].Granularity), on);

        /// <summary><paramref name="sheet"/> on the lines <paramref name="on"/>, which is the whole map once it is every line that has a word.</summary>
        private static ReviewSheet withOn(ReviewSheet sheet, IReadOnlyList<int> on)
            => sheet with { On = Enumerable.Range(0, sheet.Lines.Count).All(i => sheet.Lines[i].Units.Count == 0 || on.Contains(i)) ? null : on };

        #region Merging

        /// <summary><paramref name="edits"/> and then <paramref name="next"/>, in as few edits as come to the same.</summary>
        internal static IReadOnlyList<ReviewEdit> With(IReadOnlyList<ReviewEdit> edits, ReviewEdit next)
        {
            var result = edits.ToList();

            switch (next)
            {
                case ReviewOffset offset:
                    move(result, offset.Ms);
                    break;

                case ReviewReplace:
                    result.Remove(next);
                    result.Add(next);
                    break;

                case ReviewQuantize { Sheet: null }:
                    result.RemoveAll(e => e is ReviewQuantize);
                    result.Add(next);
                    break;

                case ReviewRetime { Sheet.On: null }:
                    result.RemoveAll(e => e is not ReviewReplace);
                    result.Add(next);
                    break;

                case ReviewQuantize { Sheet: ReviewSheet sheet } quantize:
                {
                    if (result.Count > 0 && result[^1] is ReviewQuantize { Sheet: ReviewSheet last } before && before.Grid == quantize.Grid && sameLines(last, sheet))
                    {
                        result.RemoveAt(result.Count - 1);
                        sheet = withOn(sheet, last.On!.Union(sheet.On!).Order().ToArray());
                        return With(result, new ReviewQuantize(quantize.Grid, sheet.On == null ? null : sheet));
                    }

                    result.Add(next);
                    break;
                }

                case ReviewRetime { Sheet: ReviewSheet sheet }:
                {
                    if (result.Count > 0 && result[^1] is ReviewRetime { Sheet: { On: not null } last } && sameLines(last, sheet))
                    {
                        result.RemoveAt(result.Count - 1);
                        var lines = sheet.Lines.Select((line, i) => last.On.Contains(i) && !sheet.On!.Contains(i) ? last.Lines[i] : line).ToArray();
                        return With(result, new ReviewRetime(withOn(sheet with { Lines = lines }, last.On.Union(sheet.On!).Order().ToArray())));
                    }

                    result.Add(next);
                    break;
                }
            }

            if (result.Count > MAX_EDITS)
                result.RemoveRange(0, result.Count - MAX_EDITS);

            return result;
        }

        /// <summary>Moves the whole map: into the last edit that placed all of it, or as an edit of its own when it was snapped since.</summary>
        private static void move(List<ReviewEdit> edits, double ms)
        {
            int at = edits.FindLastIndex(e => e is ReviewOffset or ReviewQuantize or ReviewRetime { Sheet.On: null });

            if (at < 0 || edits[at] is ReviewQuantize)
            {
                edits.Add(new ReviewOffset(ms));
                return;
            }

            for (int i = at; i < edits.Count; i++)
            {
                if (edits[i] is ReviewRetime { Sheet: ReviewSheet sheet })
                    edits[i] = new ReviewRetime(sheet with { Lines = sheet.Lines.Select(line => TypeBeatEditorOperations.ShiftLine(line, ms)).ToArray() });
            }

            if (edits[at] is not ReviewOffset offset)
                return;

            if (offset.Ms + ms == 0)
                edits.RemoveAt(at);
            else
                edits[at] = new ReviewOffset(offset.Ms + ms);
        }

        private static bool sameLines(ReviewSheet a, ReviewSheet b) => a.Lines.Select(l => l.RawText).SequenceEqual(b.Lines.Select(l => l.RawText));

        #endregion

        #region In the map's file

        /// <summary>The edits as one line of a map's file, or null for none. Never has the "//" that starts a comment there.</summary>
        internal static string? Write(IReadOnlyList<ReviewEdit> edits)
        {
            if (edits.Count == 0)
                return null;

            using var packed = new MemoryStream();

            using (var pack = new DeflateStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            using (var json = new Utf8JsonWriter(pack))
            {
                json.WriteStartArray();

                foreach (var edit in edits)
                    write(json, edit);

                json.WriteEndArray();
            }

            return Base64Url.EncodeToString(packed.ToArray());
        }

        /// <summary>The edits written in a map's file: none when there are none, or when they can't be read.</summary>
        internal static IReadOnlyList<ReviewEdit> Read(string? text)
        {
            if (string.IsNullOrEmpty(text))
                return Array.Empty<ReviewEdit>();

            try
            {
                using var json = JsonDocument.Parse(unpack(Base64Url.DecodeFromChars(text)));
                return json.RootElement.EnumerateArray().Select(read).OfType<ReviewEdit>().ToArray();
            }
            catch (Exception e) when (e is FormatException or InvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException or ArgumentException)
            {
                Logger.Log($"Couldn't read what was done to a map in one go: {e.Message}");
                return Array.Empty<ReviewEdit>();
            }
        }

        private static byte[] unpack(byte[] packed)
        {
            using var unpack = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress);
            using var unpacked = new MemoryStream();

            byte[] buffer = new byte[81920];
            int read;

            while ((read = unpack.Read(buffer)) > 0)
            {
                if (unpacked.Length + read > max_unpacked_bytes)
                    throw new InvalidDataException("too long");

                unpacked.Write(buffer, 0, read);
            }

            return unpacked.ToArray();
        }

        private static void write(Utf8JsonWriter json, ReviewEdit edit)
        {
            json.WriteStartObject();

            switch (edit)
            {
                case ReviewOffset offset:
                    json.WriteNumber("offset", offset.Ms);
                    break;

                case ReviewQuantize quantize:
                    json.WriteNumber("quantize", quantize.Grid);

                    if (quantize.LineStarts)
                        json.WriteBoolean("line_starts", true);

                    if (quantize.Sheet != null)
                        writeSheet(json, quantize.Sheet, withWords: false);

                    break;

                case ReviewRetime retime:
                    json.WriteNumber("retime", (int)retime.Sheet.Granularity);
                    writeSheet(json, retime.Sheet, withWords: retime.Sheet.Granularity != TimingGranularity.Line);
                    break;

                case ReviewReplace replace:
                    json.WriteString("replace", replace.Find);
                    json.WriteString("with", replace.Replacement);
                    json.WriteBoolean("match_case", replace.MatchCase);
                    json.WriteBoolean("whole_word", replace.WholeWord);
                    json.WriteBoolean("preserve_case", replace.PreserveCase);
                    json.WriteBoolean("original", replace.Original);
                    break;
            }

            json.WriteEndObject();
        }

        private static void writeSheet(Utf8JsonWriter json, ReviewSheet sheet, bool withWords)
        {
            if (sheet.On != null)
            {
                json.WriteStartArray("on");

                foreach (int line in sheet.On)
                    json.WriteNumberValue(line);

                json.WriteEndArray();
            }

            json.WriteNumber("song_end_ms", sheet.Lines[^1].EndTime);
            json.WriteStartArray("lines");

            for (int i = 0; i < sheet.Lines.Count; i++)
                TypeBeatBeatmapEncoder.WriteLine(json, sheet.Lines[i], withWords && (sheet.On == null || sheet.On.Contains(i)));

            json.WriteEndArray();
        }

        /// <summary>One edit, or null for one this version doesn't know or that no map can have had done to it.</summary>
        private static ReviewEdit? read(JsonElement edit)
        {
            if (edit.TryGetProperty("offset", out var offset))
                return new ReviewOffset(offset.GetDouble());

            if (edit.TryGetProperty("quantize", out var step))
            {
                int grid = step.GetInt32();

                // Four beats is the longest the grid steps by.
                if (grid is 0 or < -4)
                    return null;

                if (!edit.TryGetProperty("lines", out _))
                    return new ReviewQuantize(grid, null, edit.TryGetProperty("line_starts", out var starts) && starts.GetBoolean());

                return readSheet(edit, TimingGranularity.Line) is ReviewSheet snapped ? new ReviewQuantize(grid, snapped) : null;
            }

            if (edit.TryGetProperty("retime", out var granularity))
                return readSheet(edit, (TimingGranularity)granularity.GetInt32()) is ReviewSheet timed ? new ReviewRetime(timed) : null;

            if (edit.TryGetProperty("replace", out var replace) && replace.GetString() is string find && edit.GetProperty("with").GetString() is string with)
            {
                return new ReviewReplace(find, with, edit.GetProperty("match_case").GetBoolean(), edit.GetProperty("whole_word").GetBoolean(),
                    edit.GetProperty("preserve_case").GetBoolean(), edit.GetProperty("original").GetBoolean());
            }

            return null;
        }

        private static ReviewSheet? readSheet(JsonElement edit, TimingGranularity granularity)
        {
            var raw = new List<TimingJsonLoader.RawLine>();

            foreach (var line in edit.GetProperty("lines").EnumerateArray())
            {
                // Without it the lines after it would no longer be the ones counted.
                if (!TimingJsonLoader.TryParseRawLine(line, out var parsed))
                    return null;

                raw.Add(parsed);
            }

            int[]? on = edit.TryGetProperty("on", out var lines) ? lines.EnumerateArray().Select(l => l.GetInt32()).ToArray() : null;

            return new ReviewSheet(TimingJsonLoader.BuildLines(raw, edit.GetProperty("song_end_ms").GetDouble()), granularity, on);
        }

        #endregion
    }
}

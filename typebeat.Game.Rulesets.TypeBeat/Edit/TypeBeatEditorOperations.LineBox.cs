// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    public static partial class TypeBeatEditorOperations
    {
        /// <summary>
        /// The text a line's box in the line list edits: its <see cref="PipeDisplayText"/> with its backing vocals in brackets
        /// after it, or in the <paramref name="original"/> view its <see cref="OriginalPipeDisplayText"/> when it has one, else its
        /// text. The holds that view shows are the ones marked there.
        /// </summary>
        public static string LineBoxText(EditorBeatmap editorBeatmap, LyricLine line, bool original)
        {
            string? language = OriginalSubdivisionLanguage(editorBeatmap, line);

            return original
                ? OriginalPipeDisplayText(line, language) ?? PipeDisplayText(withOnlyMarkedHolds(line), language)
                : PipeDisplayText(line, language) + BackingSuffix(line);
        }

        /// <summary>A line without an original as Polyglot plays it: its own letters, held where they are marked.</summary>
        private static LyricLine withOnlyMarkedHolds(LyricLine line)
            => line.Units.All(u => u.Objects.IsEmpty) ? line : rebuild(line, units: line.Units.Select(u => u.WithObjects(u.Objects with
            {
                Holds = u.Objects.Holds.Where(h => h.OriginalChar == h.Char).Select(h => h with { Ticks = Array.Empty<double>() }).ToArray(),
            })).ToArray());

        /// <summary>Commits an edited <see cref="LineBoxText"/>. Returns false when the line cannot take it, which leaves the line as it was.</summary>
        public static bool SetLineBoxText(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject, string text, bool original, Action? holdMarksRefused = null)
        {
            if (original)
                return SetLineOriginal(editorBeatmap, hitObject, text, holdMarksRefused);

            // The row shows the line's BACKING VOCALS in round brackets after its text (backlog 445),
            // so a trailing bracketed group is edited back into them rather than into the lyric.
            // Escapes are read first: an escaped bracket belongs to no group.
            text = LyricEscapes.Parse(text);
            string lineText = LyricEscapes.Parse(PipeDisplayText(hitObject.Line, OriginalSubdivisionLanguage(editorBeatmap, hitObject.Line)));
            var (main, backing) = SplitBackingSuffix(text, lineText, hitObject.Line.BackingVocals.Count > 0);

            editorBeatmap.BeginChange();
            bool committed = main == lineText || SetLineText(editorBeatmap, hitObject, main, holdMarksRefused);

            if (committed && backing != null)
                SetBackingVocalText(editorBeatmap, hitObject, backing);

            editorBeatmap.EndChange();
            return committed;
        }
    }
}

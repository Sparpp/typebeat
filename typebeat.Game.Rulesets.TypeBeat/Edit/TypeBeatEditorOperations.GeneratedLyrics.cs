// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Import;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    public static partial class TypeBeatEditorOperations
    {
        /// <summary>
        /// Adds generated originals in one undo step. A lookup made against older map content must
        /// never overwrite edits made while it was running: a line whose words or original changed since
        /// <paramref name="snapshot"/> gets nothing. Romanized text and all timings survive.
        /// </summary>
        public static int AddGeneratedOriginals(EditorBeatmap beatmap, IReadOnlyList<LyricLine> snapshot, IReadOnlyList<string?> originals, bool replaceExisting = false)
        {
            if (snapshot.Count != originals.Count)
                throw new ArgumentException("Generated lyrics must correspond to the requested lines.");

            var targets = OrderedLines(beatmap);
            var matches = MapRealignment.Match(targets.Select(h => wordsOf(h.Line)).ToArray(), snapshot.Select(wordsOf).ToArray());

            int changed = 0;
            beatmap.BeginChange();

            try
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    if (matches[i] is not int asked)
                        continue;

                    var line = targets[i].Line;
                    string? original = LyricOriginals.OriginalFor(originals[asked], line.RawText);

                    if (original == null || (!replaceExisting && LyricOriginals.HasOriginals(new[] { line })))
                        continue;

                    string?[] words = OriginalLyricGenerator.MatchWords(line, original, beatmap.Metadata.Language);
                    var units = line.Units.Select((u, w) => words[w] == null && !replaceExisting ? u : LrcParser.WithOriginal(u, words[w])).ToArray();
                    setLine(beatmap, targets[i], normalizeOriginalSubdivisions(beatmap, rebuild(line, units: units, originals: (original, replaceExisting ? Array.Empty<UnromanisedWord>() : line.UnromanisedWords))));
                    changed++;
                }
            }
            finally
            {
                beatmap.EndChange();
            }

            return changed;

            static string wordsOf(LyricLine line)
                => string.Join('\u0001', line.Units.SelectMany(u => new[] { u.Text, u.Original }).Prepend(line.Original).Prepend(line.RawText));
        }
    }
}

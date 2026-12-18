// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Testing;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// While the song plays, the compose screen checks every frame which word starts and syllable
    /// boundaries the playhead crossed. It used to collect those times from the whole song every
    /// frame (about 40 KiB a frame on a 120 line map); it now collects them only when a line
    /// instance changes, and must still hear an edit on the very frame it lands.
    /// </summary>
    public partial class EditorIdleAllocationTest
    {
        private LyricComposeScreen compose => Editor.ChildrenOfType<LyricComposeScreen>().Single();

        private static (double[] Words, double[] Syllables) collectedFresh(IEnumerable<TypeBeatHitObject> lines)
        {
            var (words, syllables) = EditorTickTimes.Collect(lines.Select(h => h.Line));
            return (words.ToArray(), syllables.ToArray());
        }

        private bool matchesTheLiveLines()
        {
            var (words, syllables) = compose.NoteTickTimes;
            var fresh = collectedFresh(EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>());
            return words.SequenceEqual(fresh.Words) && syllables.SequenceEqual(fresh.Syllables);
        }

        [Test]
        public void TestNoteTickTimesFollowEveryLineReplacement()
        {
            TypeBeatHitObject edited = null!;
            LyricLine original = null!;
            IReadOnlyList<double> wordsBefore = null!;

            AddUntilStep("compose loaded", () => Editor.ChildrenOfType<LyricComposeScreen>().SingleOrDefault()?.IsLoaded == true);
            AddAssert("tick times match the song", matchesTheLiveLines);
            AddAssert("every word and subdivision ticks", () =>
                compose.NoteTickTimes.WordStarts.Count == line_count * 3 && compose.NoteTickTimes.SyllableBoundaries.Count == line_count * 2);

            AddStep("note the times", () => wordsBefore = compose.NoteTickTimes.WordStarts);
            AddAssert("unchanged lines are not collected again", () => ReferenceEquals(compose.NoteTickTimes.WordStarts, wordsBefore));
            AddAssert("checking them allocates nothing", () =>
            {
                var screen = compose;
                _ = screen.NoteTickTimes;
                long before = GC.GetAllocatedBytesForCurrentThread();

                for (int i = 0; i < frames; i++)
                    _ = screen.NoteTickTimes;

                long perFrame = (GC.GetAllocatedBytesForCurrentThread() - before) / frames;
                TestContext.Progress.WriteLine($"note tick check: {perFrame} bytes per frame");
                return perFrame == 0;
            });

            // Replaced directly, with no beatmap event at all, as the frame of a drag sees it before
            // the beatmap reports the update: the check is by instance, not by revision.
            AddStep("move a word and a subdivision of one line", () =>
            {
                edited = EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().ElementAt(7);
                original = edited.Line;
                var units = original.Units.ToArray();
                units[1] = new TimedUnit
                {
                    Text = units[1].Text,
                    StartTime = units[1].StartTime + 40,
                    EndTime = units[1].EndTime,
                    SyllableBoundaries = new[] { units[1].SyllableBoundaries[0] + 25, units[1].SyllableBoundaries[1] },
                };

                edited.Line = new LyricLine
                {
                    RawText = original.RawText,
                    StartTime = original.StartTime,
                    EndTime = original.EndTime,
                    SingEndTime = original.SingEndTime,
                    Units = units,
                    Original = original.Original,
                    BackingVocals = original.BackingVocals,
                };
            });
            AddAssert("the new times are heard at once", matchesTheLiveLines);
            AddAssert("the moved word ticks at its new start", () =>
                compose.NoteTickTimes.WordStarts.Contains(original.Units[1].StartTime + 40) && !compose.NoteTickTimes.WordStarts.Contains(original.Units[1].StartTime));
            AddAssert("so does the moved subdivision", () =>
                compose.NoteTickTimes.SyllableBoundaries.Contains(original.Units[1].SyllableBoundaries[0] + 25)
                && !compose.NoteTickTimes.SyllableBoundaries.Contains(original.Units[1].SyllableBoundaries[0]));

            AddStep("put the line back", () => edited.Line = original);
            AddAssert("the original times are back", () => matchesTheLiveLines() && compose.NoteTickTimes.WordStarts.SequenceEqual(wordsBefore));

            AddStep("remove a line", () => EditorBeatmap.Remove(EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().Last()));
            AddAssert("its ticks are gone", () => matchesTheLiveLines() && compose.NoteTickTimes.WordStarts.Count == (line_count - 1) * 3);
            AddStep("undo", () => Editor.Undo());
            AddUntilStep("its ticks are back", () => matchesTheLiveLines() && compose.NoteTickTimes.WordStarts.Count == line_count * 3);
        }
    }
}

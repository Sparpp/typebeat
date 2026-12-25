// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Moving words BETWEEN THE TRACKS (<see cref="TypeBeatEditorOperations.MoveWordsToBacking"/>,
    /// <see cref="TypeBeatEditorOperations.MoveBackingToMain"/>): a word changes track and keeps its
    /// exact times, the typed text follows, and a move that cannot keep them is refused whole.
    /// </summary>
    public partial class TypeBeatEditorOperationsTest
    {
        [Test]
        public void TrackTransferMovesTypedWordsToBackingAtTheirOwnTimes()
        {
            var editorBeatmap = createBeatmap();
            var hitObject = lineAt(editorBeatmap, 1); // "gamma delta": gamma [3000,4200], delta [4300,5500]

            // The line renders across half the stage, so its text runs from 0.25 to 0.75 of it.
            int[]? landed = TypeBeatEditorOperations.MoveWordsToBacking(editorBeatmap, hitObject, new[] { 0 }, lineShare: 0.5);

            var line = hitObject.Line;
            Assert.That(landed, Is.EqualTo(new[] { 0 }));
            Assert.That(line.RawText, Is.EqualTo("delta"), "the word leaves the typed text");
            Assert.That(line.Units.Select(u => (u.Text, u.StartTime, u.EndTime)), Is.EqualTo(new[] { ("delta", 4300d, 5500d) }));
            Assert.That(line.BackingVocals.Select(w => (w.Text, w.StartTime, w.EndTime, w.Joined)), Is.EqualTo(new[] { ("gamma", 3000d, 4200d, false) }));

            // "gamma" is the first 5 of the 11 letters of "gamma delta": placed over its middle, 2.5 in.
            Assert.That(line.BackingVocals[0].Anchor, Is.EqualTo(BackingVocals.RoundAnchor(0.25 + 0.5 * 2.5 / 11)));
            Assert.That((line.StartTime, line.EndTime, line.SingEndTime), Is.EqualTo((3000d, 6000d, 5500d)), "the window and the sung end are untouched");

            assertReloadStable(editorBeatmap);

            // The line's last word goes too: its sung end follows the word that is last now, and the
            // moved word still keeps its time. Without a known width, it takes the default place.
            editorBeatmap = createBeatmap();
            hitObject = lineAt(editorBeatmap, 1);

            Assert.That(TypeBeatEditorOperations.MoveWordsToBacking(editorBeatmap, hitObject, new[] { 1 }), Is.EqualTo(new[] { 0 }));
            Assert.That(hitObject.Line.RawText, Is.EqualTo("gamma"));
            Assert.That(hitObject.Line.SingEndTime, Is.EqualTo(4200));
            Assert.That(hitObject.Line.BackingVocals, Is.EqualTo(new[] { new BackingVocal("delta", 4300, 5500) }));

            assertReloadStable(editorBeatmap);
        }

        /// <summary>The map's reader drops a line with nothing to type in it, so no edit may leave one behind.</summary>
        [Test]
        public void ALoneDashIsNotLeftAsALine()
        {
            var editorBeatmap = createBeatmap();
            var hitObject = lineAt(editorBeatmap, 1);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, hitObject, "gamma - delta");
            var before = hitObject.Line;

            Assert.That(TypeBeatEditorOperations.LeavesNothingToType(before, new[] { 0, 2 }));
            Assert.That(TypeBeatEditorOperations.LeavesNothingToType(before, new[] { 0, 1 }), Is.False);
            Assert.That(TypeBeatEditorOperations.LeavesNothingToType(before, Array.Empty<int>()), Is.False);

            Assert.That(TypeBeatEditorOperations.MoveWordsToBacking(editorBeatmap, hitObject, new[] { 0, 2 }), Is.Null);
            Assert.That(hitObject.Line, Is.SameAs(before));

            TypeBeatEditorOperations.SetLineText(editorBeatmap, hitObject, "gamma delta -");
            Assert.That(TypeBeatEditorOperations.CanSplitLine(hitObject, 1));
            Assert.That(TypeBeatEditorOperations.CanSplitLine(hitObject, 2), Is.False, "\"-\" would be a line of its own");

            TypeBeatEditorOperations.SetLineText(editorBeatmap, hitObject, "- gamma delta");
            Assert.That(TypeBeatEditorOperations.CanSplitLine(hitObject, 1), Is.False);
            Assert.That(TypeBeatEditorOperations.CanSplitLine(hitObject, 2));
        }

        [Test]
        public void TrackTransferRoundTripRestoresTheLine()
        {
            var editorBeatmap = createBeatmap();
            var hitObject = lineAt(editorBeatmap, 1);

            // "gam|ma" subdivided at 3600, beside an existing backing word.
            subdivideGamma(editorBeatmap, hitObject);
            TypeBeatEditorOperations.AddBackingVocal(editorBeatmap, hitObject, 5600, "hey");
            var before = hitObject.Line;

            int[]? up = TypeBeatEditorOperations.MoveWordsToBacking(editorBeatmap, hitObject, new[] { 0 }, lineShare: 1);

            Assert.That(up, Is.EqualTo(new[] { 0, 1 }), "a subdivided word becomes one backing word in pieces");
            Assert.That(hitObject.Line.BackingVocals.Select(w => (w.Text, w.StartTime, w.EndTime, w.Joined)),
                Is.EqualTo(new[] { ("gam", 3000d, 3600d, false), ("ma", 3600d, 4200d, true), ("hey", 5600d, 6000d, false) }));
            Assert.That(hitObject.Line.BackingVocals.Take(2).Select(w => w.Anchor), Is.Ordered.Ascending.And.All.Not.Null, "each piece placed over its own letters");
            Assert.That(hitObject.Line.BackingVocals[0].Anchor, Is.Not.EqualTo(hitObject.Line.BackingVocals[1].Anchor));

            assertReloadStable(editorBeatmap);

            // Either piece names the whole word.
            int[]? down = TypeBeatEditorOperations.MoveBackingToMain(editorBeatmap, hitObject, new[] { 1 });

            var line = hitObject.Line;
            Assert.That(down, Is.EqualTo(new[] { 0 }));
            Assert.That(line.RawText, Is.EqualTo(before.RawText));
            Assert.That(line.Units.Select(u => (u.Text, u.StartTime, u.EndTime)), Is.EqualTo(before.Units.Select(u => (u.Text, u.StartTime, u.EndTime))));
            Assert.That(line.Units[0].SyllableBoundaries, Is.EqualTo(new[] { 3600d }));
            Assert.That(SyllableSegments.SplitsFor(line.Units[0]), Is.EqualTo(SyllableSegments.SplitsFor(before.Units[0])));
            Assert.That(line.BackingVocals, Is.EqualTo(before.BackingVocals), "the other backing word stays");
            Assert.That((line.StartTime, line.EndTime, line.SingEndTime), Is.EqualTo((before.StartTime, before.EndTime, before.SingEndTime)));
            Assert.That(hitObject.Granularity, Is.EqualTo(TimingGranularity.Syllable));

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void TrackTransferDropsWhatTheBackingTrackCannotHold()
        {
            var editorBeatmap = createBeatmap();
            var hitObject = lineAt(editorBeatmap, 1);
            var line = hitObject.Line;

            // "delta" breathes after "de", and has an original spelling.
            var delta = new TimedUnit
            {
                Text = "delta", StartTime = 4300, EndTime = 5500, Source = TimingSource.Explicit,
                Original = "DELTA", Pauses = new[] { new WordPause(4800, 4900, 2) },
            };

            hitObject.Line = new LyricLine
            {
                RawText = line.RawText, StartTime = line.StartTime, EndTime = line.EndTime, SingEndTime = line.SingEndTime,
                Units = new[] { line.Units[0], delta },
            };

            TypeBeatEditorOperations.MoveWordsToBacking(editorBeatmap, hitObject, new[] { 1 });

            Assert.That(hitObject.Line.BackingVocals, Is.EqualTo(new[] { new BackingVocal("delta", 4300, 5500) }), "the word whole, in one piece: its rest and original stay behind");

            TypeBeatEditorOperations.MoveBackingToMain(editorBeatmap, hitObject, new[] { 0 });

            var back = hitObject.Line.Units[1];
            Assert.That((back.Text, back.StartTime, back.EndTime), Is.EqualTo(("delta", 4300d, 5500d)));
            Assert.That(back.Pauses, Is.Empty);
            Assert.That(back.Original, Is.Null);
        }

        [Test]
        public void TrackTransferPutsBackingWordsIntoTheTypedTextInTimeOrder()
        {
            var editorBeatmap = createBeatmap();
            var hitObject = lineAt(editorBeatmap, 0); // "alpha beta": alpha [1000,1800], beta [1900,2800]; line [1000,3000]

            // "Yeah" in the tail after "beta", "oh" in the gap between the two words; listed tail first.
            setBacking(hitObject, new BackingVocal("Yeah", 2850, 3000, 0.9), new BackingVocal("oh", 1800, 1900));

            int[]? landed = TypeBeatEditorOperations.MoveBackingToMain(editorBeatmap, hitObject, new[] { 0, 1 });

            var line = hitObject.Line;
            Assert.That(landed, Is.EqualTo(new[] { 1, 3 }));
            Assert.That(line.RawText, Is.EqualTo("alpha oh beta Yeah"));
            Assert.That(line.Units.Select(u => (u.Text, u.StartTime, u.EndTime)),
                Is.EqualTo(new[] { ("alpha", 1000d, 1800d), ("oh", 1800d, 1900d), ("beta", 1900d, 2800d), ("Yeah", 2850d, 3000d) }));
            Assert.That(line.Units.All(u => u.Source == TimingSource.Explicit));
            Assert.That(line.BackingVocals, Is.Empty);
            Assert.That(line.SingEndTime, Is.EqualTo(3000), "the sung end follows the new last word");

            assertReloadStable(editorBeatmap);
        }

        [Test]
        public void TrackTransferRefusalsChangeNothing()
        {
            // Backing words over typed ones: the typed track has no room, and nothing is shifted to make it.
            assertRefused(createBeatmapWithBacking(), 1, null, (b, h) => TypeBeatEditorOperations.MoveBackingToMain(b, h, new[] { 0 }));

            // Two moved words over each other, though each alone would fit.
            assertRefused(createBeatmap(), 0, h => setBacking(h, new BackingVocal("oh", 2800, 2950), new BackingVocal("ah", 2900, 3000)),
                (b, h) => TypeBeatEditorOperations.MoveBackingToMain(b, h, new[] { 0, 1 }));

            // A backing word with nothing to type.
            assertRefused(createBeatmap(), 0, h => setBacking(h, new BackingVocal("...", 2850, 3000)),
                (b, h) => TypeBeatEditorOperations.MoveBackingToMain(b, h, new[] { 0 }));

            // The line's only typed word, and every typed word of a line.
            assertRefused(createBeatmap(), 2, null, (b, h) => TypeBeatEditorOperations.MoveWordsToBacking(b, h, new[] { 0 }));
            assertRefused(createBeatmap(), 1, null, (b, h) => TypeBeatEditorOperations.MoveWordsToBacking(b, h, new[] { 0, 1 }));

            // No word, or one that is not there.
            assertRefused(createBeatmap(), 1, null, (b, h) => TypeBeatEditorOperations.MoveWordsToBacking(b, h, Array.Empty<int>()));
            assertRefused(createBeatmap(), 1, null, (b, h) => TypeBeatEditorOperations.MoveWordsToBacking(b, h, new[] { 5 }));

            // A freestyle word.
            var freestyle = createBeatmap();
            Assert.That(TypeBeatEditorOperations.ConvertWordsToFreestyle(freestyle, lineAt(freestyle, 1), new[] { 0 }), Is.True);
            assertRefused(freestyle, 1, null, (b, h) => TypeBeatEditorOperations.MoveWordsToBacking(b, h, new[] { 0 }));

            // A Line-granularity map keeps no word timing to keep.
            assertRefused(createLineGranularityBeatmap(), 1, null, (b, h) => TypeBeatEditorOperations.MoveWordsToBacking(b, h, new[] { 0 }));

            // The LAST line's window follows its sung end and reaches 3 s past it at most, so moving a later
            // word off the typed track would leave it outside: refused rather than clipped. The word carries the
            // map's only subdivision, so the attempt passes through Word granularity, which is undone too.
            var lastLine = createBeatmap();
            var last = lineAt(lastLine, 2);

            last.Line = new LyricLine
            {
                RawText = "omega psi", StartTime = 6000, EndTime = 11000, SingEndTime = 10900,
                Units = new[]
                {
                    last.Line.Units[0],
                    new TimedUnit { Text = "psi", StartTime = 10000, EndTime = 10900, Source = TimingSource.Explicit, SyllableBoundaries = new[] { 10400d } },
                },
            };

            foreach (var o in lastLine.HitObjects.OfType<TypeBeatHitObject>())
                o.Granularity = TimingGranularity.Syllable;

            assertRefused(lastLine, 2, null, (b, h) => TypeBeatEditorOperations.MoveWordsToBacking(b, h, new[] { 1 }));
            Assert.That(last.Granularity, Is.EqualTo(TimingGranularity.Syllable));
        }

        [Test]
        public void TrackTransferIsOneUndoStep()
        {
            var editorBeatmap = createBeatmap();
            var changeHandler = new RulesetBeatmapChangeHandler(editorBeatmap, new TypeBeatRuleset());
            string encoded = encode(editorBeatmap);

            Assert.That(TypeBeatEditorOperations.MoveWordsToBacking(editorBeatmap, lineAt(editorBeatmap, 1), new[] { 0 }), Is.Not.Null);
            Assert.That(lineAt(editorBeatmap, 1).Line.RawText, Is.EqualTo("delta"));

            changeHandler.RestoreState(-1);

            Assert.Multiple(() =>
            {
                Assert.That(lineAt(editorBeatmap, 1).Line.RawText, Is.EqualTo("gamma delta"));
                Assert.That(lineAt(editorBeatmap, 1).Line.BackingVocals, Is.Empty);
                Assert.That(encode(editorBeatmap), Is.EqualTo(encoded));
                Assert.That(changeHandler.CanUndo.Value, Is.False, "the move was one step");
            });
        }

        [Test]
        public void TheLastLinesLastWordMovesToBackingAtItsOwnTime()
        {
            var editorBeatmap = createBeatmap();
            var last = lineAt(editorBeatmap, 2);

            last.Line = new LyricLine
            {
                RawText = "omega psi", StartTime = 6000, EndTime = 8000, SingEndTime = 7900,
                Units = new[] { last.Line.Units[0], new TimedUnit { Text = "psi", StartTime = 7000, EndTime = 7900, Source = TimingSource.Explicit } },
            };

            Assert.That(TypeBeatEditorOperations.MoveWordsToBacking(editorBeatmap, last, new[] { 1 }), Is.EqualTo(new[] { 0 }));
            Assert.That(last.Line.BackingVocals.Select(w => (w.Text, w.StartTime, w.EndTime)), Is.EqualTo(new[] { ("psi", 7000d, 7900d) }));
            assertReloadStable(editorBeatmap);
        }

        /// <summary>
        /// Prepares line <paramref name="lineIndex"/> with <paramref name="setup"/>, runs <paramref name="edit"/>
        /// on it and asserts it was refused: null, the map exactly as the setup left it, and no undo step.
        /// </summary>
        private static void assertRefused(EditorBeatmap editorBeatmap, int lineIndex, Action<TypeBeatHitObject>? setup,
                                          Func<EditorBeatmap, TypeBeatHitObject, int[]?> edit)
        {
            var hitObject = lineAt(editorBeatmap, lineIndex);
            setup?.Invoke(hitObject);

            var before = hitObject.Line;
            string encoded = encode(editorBeatmap);
            var changeHandler = new RulesetBeatmapChangeHandler(editorBeatmap, new TypeBeatRuleset());

            int[]? result = edit(editorBeatmap, hitObject);

            Assert.Multiple(() =>
            {
                Assert.That(result, Is.Null, "refused");
                Assert.That(hitObject.Line, Is.SameAs(before), "the line is the very one it was");
                Assert.That(encode(editorBeatmap), Is.EqualTo(encoded), "the map is as it was");
                Assert.That(changeHandler.CanUndo.Value, Is.False, "no undo step");
            });
        }

        /// <summary>Gives a line exactly these backing words, outside any undo history.</summary>
        private static void setBacking(TypeBeatHitObject hitObject, params BackingVocal[] words) => hitObject.Line = BackingVocals.With(hitObject.Line, words);

        /// <summary>Subdivides line 1's "gamma" as "gam|ma" at 3600 (an authored split), and makes the map a syllable-timed one.</summary>
        private static void subdivideGamma(EditorBeatmap editorBeatmap, TypeBeatHitObject hitObject)
        {
            var line = hitObject.Line;
            var gamma = line.Units[0];

            hitObject.Line = new LyricLine
            {
                RawText = line.RawText, StartTime = line.StartTime, EndTime = line.EndTime, SingEndTime = line.SingEndTime,
                Units = new[]
                {
                    new TimedUnit
                    {
                        Text = gamma.Text, StartTime = gamma.StartTime, EndTime = gamma.EndTime, Source = TimingSource.Explicit,
                        SyllableBoundaries = new[] { 3600d }, SyllableSplits = new[] { 3 },
                    },
                    line.Units[1],
                },
            };

            foreach (var o in editorBeatmap.HitObjects.OfType<TypeBeatHitObject>())
                o.Granularity = TimingGranularity.Syllable;
        }
    }
}

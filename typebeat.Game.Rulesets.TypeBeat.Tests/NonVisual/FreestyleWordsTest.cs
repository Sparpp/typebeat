// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class FreestyleWordsTest
    {
        [Test]
        public void SelectedWordsBecomeFreestyleAndEveryCharacterKeepsItsTime()
        {
            var map = create(
                unit("I", 1000, 1500),
                // A cut after the dropped apostrophe, and a rest.
                new TimedUnit
                {
                    Text = "couldn't", StartTime = 1500, EndTime = 3000, SyllableBoundaries = new[] { 2000d }, SyllableSplits = new[] { 7 },
                    Pauses = new[] { new WordPause(1700, 1800, 3) },
                },
                unit("wait,", 3000, 4000),
                // A subdivision the syllabifier derives, which the new spelling would cut elsewhere.
                new TimedUnit { Text = "beautiful", StartTime = 4000, EndTime = 6000, SyllableBoundaries = new[] { 4500d, 5000d } },
                new TimedUnit { Text = "day", StartTime = 6000, EndTime = 7000, Objects = new WordObjects { Holds = new[] { new WordHold(2, 6500, 7000) } } });

            var hitObject = first(map);
            var before = targets(hitObject.Line);
            var untouched = hitObject.Line.Units[0];

            Assert.That(TypeBeatEditorOperations.ConvertWordsToFreestyle(map, hitObject, new[] { 1, 2, 3, 4 }), Is.True);

            Assert.That(hitObject.Line.RawText, Is.EqualTo("I &&&&&&& &&&& &&&&&&&&& &&&"));
            Assert.That(hitObject.Line.Units[0], Is.SameAs(untouched));
            Assert.That(hitObject.Line.Units[4].Objects.Holds, Is.EqualTo(new[] { new WordHold(2, 6500, 7000) }));
            Assert.That(targets(hitObject.Line), Is.EqualTo(before).Within(0.001));
            Assert.That(targets(OriginalTextFormatTest.Decode(OriginalTextFormatTest.Encode(map)).HitObjects.OfType<TypeBeatHitObject>().Single().Line),
                Is.EqualTo(before).Within(0.001), "after a save");

            Assert.That(TypeBeatEditorOperations.ConvertWordsToFreestyle(map, hitObject, new[] { 1, 2, 3, 4 }), Is.False, "already freestyle");
        }

        [Test]
        public void OneCharacterPerSyllableStartsWhenTheSyllableDoes()
        {
            var map = create(
                unit("day", 1000, 1500),
                // Cut at 2000, and a rest until 1800.
                new TimedUnit
                {
                    Text = "couldn't", StartTime = 1500, EndTime = 3000, SyllableBoundaries = new[] { 2000d }, SyllableSplits = new[] { 7 },
                    Pauses = new[] { new WordPause(1700, 1800, 3) },
                },
                unit("well-known,", 3000, 4000),
                // A subdivision the syllabifier derives.
                new TimedUnit { Text = "beautiful", StartTime = 4000, EndTime = 6000, SyllableBoundaries = new[] { 4500d, 5000d } },
                // Holds in the last syllable and in a word that has no subdivision.
                new TimedUnit
                {
                    Text = "away", StartTime = 6000, EndTime = 7000, SyllableBoundaries = new[] { 6300d }, SyllableSplits = new[] { 1 },
                    Objects = new WordObjects { Holds = new[] { new WordHold(2, 6600, 6900) } },
                },
                new TimedUnit { Text = "hey", StartTime = 7000, EndTime = 8000, Objects = new WordObjects { Holds = new[] { new WordHold(2, 7700, 8000) } } });

            var hitObject = first(map);

            Assert.That(TypeBeatEditorOperations.ConvertWordsToFreestyle(map, hitObject, new[] { 0, 1, 2, 3, 4, 5 }, perSyllable: true), Is.True);
            check(hitObject.Line);
            check(OriginalTextFormatTest.Decode(OriginalTextFormatTest.Encode(map)).HitObjects.OfType<TypeBeatHitObject>().Single().Line);

            Assert.That(TypeBeatEditorOperations.ConvertWordsToFreestyle(map, hitObject, new[] { 0, 1, 2, 3, 4, 5 }, perSyllable: true), Is.False, "already one each");

            void check(LyricLine line)
            {
                Assert.That(line.RawText, Is.EqualTo("& &&& & &&& && &"));
                Assert.That(line.Units.Select(u => (u.StartTime, u.EndTime)), Is.EqualTo(new[] { (1000d, 1500d), (1500d, 3000d), (3000d, 4000d), (4000d, 6000d), (6000d, 7000d), (7000d, 8000d) }));
                Assert.That(TypingLine.FromLyricLine(line, alignSubdivisionTargets: true).Cells.Where(c => c.Expected == Typeability.FREESTYLE_MARKER).Select(c => c.TargetTime),
                    Is.EqualTo(new[] { 1000d, 1500, 1800, 2000, 3000, 4000, 4500, 5000, 6000, 6300, 7000 }).Within(0.001));
                Assert.That(HeldWord.UsableHolds(line.Units[4]), Is.EqualTo(new[] { new WordHold(1, 6300, 6900) }));
                Assert.That(HeldWord.UsableHolds(line.Units[5]), Is.EqualTo(new[] { new WordHold(0, 7000, 8000) }));
            }
        }

        /// <summary>Words that are freestyle already, one character for each letter, can still be cut down.</summary>
        [Test]
        public void FreestyleWordsCanBeCutDownToOneCharacterPerSyllable()
        {
            var map = create(new TimedUnit { Text = "&&&&&", StartTime = 1000, EndTime = 2000, SyllableBoundaries = new[] { 1400d }, SyllableSplits = new[] { 3 } });

            Assert.That(TypeBeatEditorOperations.ConvertWordsToFreestyle(map, first(map), new[] { 0 }, perSyllable: true), Is.True);
            Assert.That(first(map).Line.RawText, Is.EqualTo("&&"));
            Assert.That(first(map).Line.Units[0].SyllableBoundaries, Is.EqualTo(new[] { 1400d }));
        }

        private static double[] targets(LyricLine line)
            => TypingLine.FromLyricLine(line, alignSubdivisionTargets: true).Cells.Where(c => c.IsTypeable).Select(c => c.TargetTime).ToArray();

        private static TimedUnit unit(string text, double start, double end) => new TimedUnit { Text = text, StartTime = start, EndTime = end };

        private static TypeBeatHitObject first(EditorBeatmap map) => map.HitObjects.OfType<TypeBeatHitObject>().Single();

        private static EditorBeatmap create(params TimedUnit[] units) => new EditorBeatmap(OriginalTextFormatTest.BuildBeatmap(new[]
        {
            new LyricLine
            {
                RawText = string.Join(' ', units.Select(u => u.Text)), Units = units,
                StartTime = units[0].StartTime, EndTime = units[^1].EndTime + 1000, SingEndTime = units[^1].EndTime,
            },
        }));
    }
}

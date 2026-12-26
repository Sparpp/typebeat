// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.History;
using static typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual.ReviewChangeConverterTest;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>What a flag suggests, as lines, against the edit that made the flag.</summary>
    [TestFixture]
    public class ReviewSuggestionTest
    {
        [SetUp]
        public void SetUp() => LyricBeatmapDecoder.Register();

        #region Each sentence the converter writes, back to the copy it was written from

        private static IEnumerable<TestCaseData> edits()
        {
            var plain = new[] { words(1000, "we", "were", "young"), words(3000, "so", "long", "now"), words(5000, "the", "end") };
            var touching = new[] { lineFrom(1000, word("we", 1000, 1400), word("walk", 1400, 2000), word("on", 2000, 2400)) };
            var gone = new[] { words(1000, "we", "were"), lineFrom(3000, word("gone", 3000, 3800), word("now", 4000, 4300)), words(6000, "end") };
            var cut = new[] { lineFrom(1000, word("we", 1000, 1300), split(word("wanna", 1400, 2200, 1800), 2), word("go", 2300, 2600)) };
            var pausedOnce = with(gone, w => paused(w, new WordPause(3300, 3500, 2)));
            var pausedTwice = new[] { lineFrom(1000, paused(word("forever", 1000, 3000), new WordPause(1400, 1600, 2), new WordPause(2000, 2200, 4)), word("now", 3200, 3500)) };
            var heldOnce = with(gone, w => held(w, new WordHold(1, 3200, 3400)));
            var ticked = with(gone, w => held(w, new WordHold(1, 3200, 3600) { Ticks = new[] { 3300d, 3400d } }));
            var backed = new[] { plain[0], withBacking(plain[1], new BackingVocal("ooh", 3100, 3500)), plain[2] };

            // Times.
            yield return edit("word start", plain, null, (m, l) => TypeBeatEditorOperations.SetUnitTiming(m, l[0], 1, 1450, 1700));
            yield return edit("word end", plain, null, (m, l) => TypeBeatEditorOperations.SetUnitEnd(m, l[0], 1, 1400, 1650));
            yield return edit("last word's end", plain, null, (m, l) => TypeBeatEditorOperations.SetUnitEnd(m, l[0], 2, 1800, 2300));
            yield return edit("whole word", plain, null, (m, l) => TypeBeatEditorOperations.MoveUnit(m, l[0], 1, 1440));
            yield return edit("cut", cut, null, (m, l) => TypeBeatEditorOperations.SetSyllableBoundary(m, l[0], 1, 0, 1700));
            yield return edit("shared edge", touching, "\"we\" should end and \"walk\" should start at 00:01:500", (m, l) => TypeBeatEditorOperations.SetSharedUnitBoundary(m, l[0], 0, 1500));
            yield return edit("end of line", plain, "End of the line should be at 00:02:300", (m, l) => TypeBeatEditorOperations.SetSingEnd(m, l[0], 2300));
            yield return edit("line start", plain, null, (m, l) => TypeBeatEditorOperations.SetLineStart(m, l[1], 2950));
            yield return edit("move line", plain, "Move this line 100 ms later", (m, l) => move(m, l[1], 100));
            yield return edit("move lines", plain, "Move these lines 40 ms earlier", (m, l) =>
            {
                move(m, l[1], -40);
                move(m, l[2], -40);
            });

            // Subdivisions.
            yield return edit("split", cut, null, (m, l) => TypeBeatEditorOperations.SetWordText(m, l[0], 1, "w|an|na"));
            yield return edit("one piece", cut, null, (m, l) => TypeBeatEditorOperations.SetWordText(m, l[0], 1, "wanna"));

            // Text.
            yield return edit("word retyped", plain, "Should read \"yung\"", (m, l) => TypeBeatEditorOperations.SetWordText(m, l[0], 2, "yung"));
            yield return edit("line retyped", plain, "Should read \"we are old\"", (m, l) => TypeBeatEditorOperations.SetLineBoxText(m, l[0], "we are old", false));
            yield return edit("line retyped around a cut", cut, "Should read \"I wanna run\"", (m, l) => TypeBeatEditorOperations.SetLineBoxText(m, l[0], "I wa|nna run", false));
            yield return edit("word removed", plain, "Remove this word", (m, l) => TypeBeatEditorOperations.RemoveWord(m, l[0], 1));
            yield return edit("word added", plain, "Add \"all\" after \"were\"", (m, l) => TypeBeatEditorOperations.SetLineBoxText(m, l[0], "we were all young", false));
            yield return edit("word added first", new[] { lineFrom(1000, word("we", 1400, 1700), word("were", 1800, 2100)) }, "Add \"oh\" before \"we\"", (m, l) => TypeBeatEditorOperations.SetLineBoxText(m, l[0], "oh we were", false));
            yield return edit("words added", plain, "Add \"all so\" after \"were\"", (m, l) => TypeBeatEditorOperations.SetLineBoxText(m, l[0], "we were all so young", false));
            yield return edit("line removed", plain, "Remove this line", (m, l) => TypeBeatEditorOperations.DeleteLine(m, l[1]));
            yield return edit("lines removed", plain, "Remove these lines", (m, l) => TypeBeatEditorOperations.DeleteLines(m, new[] { l[1], l[2] }));
            yield return edit("line added after", plain, "Add a line after this one at 00:02:400: \"and free\"", (m, l) => TypeBeatEditorOperations.AddLine(m, 2400, "and free"));
            yield return edit("line added before", plain, "Add a line before this one at 00:00:200: \"first\"", (m, l) => TypeBeatEditorOperations.AddLine(m, 200, "first"));
            yield return edit("line split", plain, "Split after \"were\": \"we were\" / \"young\"", (m, l) => TypeBeatEditorOperations.SplitLine(m, l[0], 2));
            yield return edit("lines joined", plain, "Join into one line: \"we were young so long now\"", (m, l) => TypeBeatEditorOperations.MergeWithNext(m, l[0]));

            // Marks that a backslash makes plain characters.
            var escaped = new[] { gone[0], lineFrom(3000, word(LyricEscapes.Parse(@"r\&b"), 3000, 3800), word("now", 4000, 4300)), gone[2] };
            yield return edit("word retyped with a plain mark", plain, @"Should read ""yo\&u""", (m, l) => TypeBeatEditorOperations.SetWordText(m, l[0], 2, @"yo\&u"));
            yield return edit("word added beside a plain mark", escaped, @"Add ""x\=y"" after ""r\&b""", (m, l) => TypeBeatEditorOperations.SetLineBoxText(m, l[1], @"r\&b x\=y now", false));
            yield return edit("pause added to a word with a plain mark", escaped, @"""r\&b"" should have a pause from 00:03:300 to 00:03:500", (m, l) =>
            {
                TypeBeatEditorOperations.InsertWordPause(m, l[1], 0, 3300);
                TypeBeatEditorOperations.SetWordPauseEnd(m, l[1], 0, 0, 3500);
            });

            // Pauses.
            yield return edit("pause added", gone, "\"gone\" should have a pause from 00:03:300 to 00:03:500", (m, l) =>
            {
                TypeBeatEditorOperations.InsertWordPause(m, l[1], 0, 3300);
                TypeBeatEditorOperations.SetWordPauseEnd(m, l[1], 0, 0, 3500);
            });
            yield return edit("cut opened into a pause", cut, "\"wanna\" should have a pause from 00:01:800 to 00:01:950",
                (m, l) => TypeBeatEditorOperations.ExtendSubdivisionIntoPause(m, l[0], 1, 0, 1800, 1950));
            yield return edit("pause moved", pausedOnce, "\"gone\"'s pause should be from 00:03:300 to 00:03:450", (m, l) => TypeBeatEditorOperations.SetWordPauseEnd(m, l[1], 0, 0, 3450));
            yield return edit("2nd pause moved", pausedTwice, "\"forever\"'s 2nd pause should be from 00:02:000 to 00:02:300",
                (m, l) => TypeBeatEditorOperations.SetWordPauseEnd(m, l[0], 0, 1, 2300));
            yield return edit("one pause removed", pausedTwice, "\"forever\" should have no pause from 00:02:000 to 00:02:200", (m, l) => TypeBeatEditorOperations.RemoveWordPause(m, l[0], 0, 1));
            yield return edit("only pause removed", pausedOnce, "\"gone\" should have no pause", (m, l) => TypeBeatEditorOperations.RemoveWordPause(m, l[1], 0, 0));

            // Holds.
            yield return edit("hold added", gone, "\"gone\" should be held from 00:03:200 to 00:03:500", (m, l) => TypeBeatEditorOperations.AddHold(m, l[1], 0, null, 3150));
            yield return edit("hold moved", heldOnce, "\"gone\"'s hold should be from 00:03:200 to 00:03:500", (m, l) => TypeBeatEditorOperations.SetHoldEnd(m, l[1], 0, 0, 3500));
            yield return edit("hold removed", heldOnce, "\"gone\" should not be held", (m, l) => TypeBeatEditorOperations.RemoveHold(m, l[1], 0, 0));
            yield return edit("ticks written as marks", heldOnce, "Should read \"go=**ne\"", (m, l) => TypeBeatEditorOperations.SetLineBoxText(m, l[1], "go=**ne now", false));
            yield return edit("ticks moved", ticked, "\"gone\"'s hold should have ticks at 00:03:300 and 00:03:450", (m, l) => TypeBeatEditorOperations.SetHoldTickTime(m, l[1], 0, 0, 1, 3450));

            // Backing vocals.
            yield return edit("backing vocals retyped", backed, "Backing vocals should read \"ooh ah\"", (m, l) => TypeBeatEditorOperations.SetBackingVocalText(m, l[1], "ooh ah"));
            yield return edit("backing vocals removed", backed, "There should be no backing vocals here", (m, l) => TypeBeatEditorOperations.SetBackingVocalText(m, l[1], null));
        }

        [TestCaseSource(nameof(edits))]
        public void TestAConvertedFlagGivesTheCopysLines(LyricLine[] upload, string? sentence, Action<EditorBeatmap, IReadOnlyList<TypeBeatHitObject>> edit)
        {
            string local = edited(upload, edit);
            var flag = convert(chart(upload), local).Flags.Single();

            Assert.That(flag.Text, Is.EqualTo(sentence));

            var suggested = suggest(flag, mapOf(upload));

            Assert.That(suggested, Is.Not.Null);
            Assert.That(shown(suggested!), Is.EqualTo(shown(linesOf(new EditorBeatmap(decode(local))))));
        }

        [Test]
        public void TestSnapSnapsTheFlaggedLines()
        {
            var up = new[] { lineFrom(1010, word("we", 1010, 1260), word("were", 1380, 1760)), words(3000, "so", "long") };
            var map = new EditorBeatmap(decode(chart(up, withBeat)));

            var suggested = suggest(onLines(map, 0, 1, "Snap this line to 1/16"), map)!;

            Assert.That(suggested[0].Units.Select(u => u.StartTime), Is.EqualTo(new[] { 1000d, 1375d }));
            Assert.That(suggested[1], Is.SameAs(linesOf(map)[1]));
        }

        #endregion

        #region Flags placed by hand

        [Test]
        public void TestATimeOnLinesMovesThemAll()
        {
            var map = mapOf(words(1000, "we", "were"), words(3000, "so", "long"), words(5000, "the", "end"));
            var flag = onLines(map, 0, 2, null);
            flag.Kind = MapReviewWire.KIND_EARLY;
            flag.TargetMs = 1200;

            var suggested = suggest(flag, map)!;

            Assert.That(suggested.Select(l => l.StartTime), Is.EqualTo(new[] { 1200d, 3200, 5000 }));
            Assert.That(suggested.Select(l => l.Units[1].StartTime), Is.EqualTo(new[] { 1600d, 3600, 5400 }));
            Assert.That(suggested.Take(2).Select(l => l.EndTime), Is.EqualTo(new[] { 3200d, 5000 }));
        }

        [TestCase(2, "wa|nna")]
        [TestCase(5, "w|a|n|n|a")]
        public void TestACountSplitsEvenly(int count, string expected)
        {
            var map = mapOf(lineFrom(1000, split(word("wanna", 1000, 2000, 1100, 1200), 1, 4), word("go", 2100, 2400)));
            var suggested = suggest(onWord(map, 0, 0, null, f => f.TargetCount = count), map)!;

            Assert.That(TypeBeatEditorOperations.PipeDisplayText(suggested[0]), Is.EqualTo(expected + " go"));
            Assert.That(suggested[0].Units[0].SyllableBoundaries, Is.EqualTo(Enumerable.Range(1, count - 1).Select(i => 1000d + 1000d * i / count)).Within(0.01));
        }

        [TestCase("city should have a pause from 00:01:300 to 00:01:500")]
        [TestCase("\"city\" should have a pause from 00:01:300 to 00:01:500")]
        public void TestTheWordMayBeUnquoted(string text)
        {
            var map = mapOf(lineFrom(1000, word("city", 1000, 1800), word("now", 2000, 2300)));
            var pause = suggest(onWord(map, 0, 0, text), map)![0].Units[0].Pauses.Single();

            Assert.That((pause.StartTime, pause.EndTime), Is.EqualTo((1300d, 1500d)));
        }

        /// <summary>What a converted flag says on the line, of a word that is only there once a replace is done.</summary>
        [TestCase("\"wanna\" should end at 00:02:100", "wa|nna", 1700, 2100)]
        [TestCase("\"wanna\"'s 1st cut should be at 00:01:600", "wa|nna", 1600, 2000)]
        [TestCase("\"wanna\" should be split as \"wan|na\"", "wan|na", 1700, 2000)]
        [TestCase("\"wanna\" should have 2 pieces", null, 0, 0)]
        public void TestALineNoteMayBeAboutAWordByName(string text, string? marks, double cut, double end)
        {
            var map = mapOf(lineFrom(1000, word("we", 1000, 1300), split(word("wanna", 1400, 2000, 1700), 2), word("go", 2300, 2600)));
            var line = suggest(onLines(map, 0, 1, text), map)?[0];

            Assert.That(line == null ? null : TypeBeatEditorOperations.PipeDisplayText(line), Is.EqualTo(marks == null ? null : $"we {marks} go"));

            if (line != null)
                Assert.That((line.Units[1].SyllableBoundaries.Single(), line.Units[1].EndTime), Is.EqualTo((cut, end)));
        }

        [Test]
        public void TestRetypingAWordKeepsTheOthersMarks()
        {
            var map = mapOf(lineFrom(1000, split(word("wanna", 1000, 1600, 1300), 2), held(word("gone", 1700, 2500), new WordHold(1, 1900, 2100)), word("no", 2600, 2900)));
            var before = linesOf(map)[0];

            var line = suggest(onLines(map, 0, 1, "Should read \"wanna gone now\""), map)![0];

            Assert.That(line.RawText, Is.EqualTo("wanna gone now"));
            Assert.That(shown(new[] { line }).Take(2), Is.EqualTo(shown(new[] { before }).Take(2)));
            Assert.That(line.Units[1].Objects.Holds, Is.EqualTo(before.Units[1].Objects.Holds));
        }

        #endregion

        #region Nothing to show

        [TestCase("this feels off")]
        [TestCase("")]
        [TestCase("Should read")]
        [TestCase("Should read \"")]
        [TestCase("Should read \"\"")]
        [TestCase("Should read \"gone\"")]
        [TestCase("Should read \"gon\". Or \"goon\"")]
        [TestCase("I think it should have a pause from 00:03:300 to 00:03:500")]
        [TestCase("\"gone\" should have a pause from 00:03:300 to 00:03:500 maybe")]
        [TestCase("\"gone\" should have a pause from 99:99:999 to 1:2")]
        [TestCase("\"gone\" should have a pause from 00:03:500 to 00:03:300")]
        [TestCase("\"gone\" should have a pause from 00:09:300 to 00:09:500")]
        [TestCase("\"gone\"'s 99999999999999999999th pause should be from 00:03:300 to 00:03:500")]
        [TestCase("\"gone\"'s 0th pause should be from 00:03:300 to 00:03:500")]
        [TestCase("\"gone\"'s hold should have ticks at 00:03:300 and soon")]
        [TestCase("\"gone\" should have no pause")]
        [TestCase("\"gone\" should end at 00:09:000")]
        [TestCase("\"gone\" should be split as \"other|word\"")]
        [TestCase("Re-time the ticks on \"gone\"'s hold")]
        [TestCase("Remove this line")]
        [TestCase("Add \"x\" after \"gone\"")]
        public void TestAWordNoteThatSaysNothingToDoGivesNull(string text)
        {
            var map = mapOf(words(1000, "we", "were"), lineFrom(3000, word("gone", 3000, 3800), word("now", 4000, 4300)));

            Assert.That(suggest(onWord(map, 1, 0, text), map), Is.Null);
        }

        [TestCase("sounds late to me")]
        [TestCase("Should read \"we were na na\"")]
        [TestCase("Re-time this line")]
        [TestCase("Snap this line to 1/0")]
        [TestCase("Add \"x\" after \"gone\"")]
        [TestCase("Add \"x\" after \"na\"")]
        [TestCase("Add \"were\" after \"we\"")]
        [TestCase("Add a line after this one at 00:01:000: \"x\"")]
        [TestCase("Add a line after this one at soon: \"x\"")]
        [TestCase("Split after \"were\": \"we were\" / \"young\"")]
        [TestCase("Join into one line: \"we were na na\"")]
        [TestCase("There should be no backing vocals here")]
        [TestCase("Original script should read \"x\"")]
        [TestCase("Move this line 99999999999999999999 ms earlier")]
        [TestCase("Move this line 5000 ms earlier")]
        [TestCase("Move this line \u0663 ms later")] // Another script's digit.
        public void TestALineNoteThatSaysNothingToDoGivesNull(string text)
        {
            var map = mapOf(words(1000, "we", "were", "na", "na"), words(4000, "so", "long"));

            Assert.That(suggest(onLines(map, 0, 1, text), map), Is.Null);
        }

        [TestCase("99999999999999999999999999999999999999999")]
        [TestCase("36000001")]
        public void TestTheLastLineIsNotMovedPastAnyMapsEnd(string ms)
        {
            var map = mapOf(words(1000, "we", "were"), words(4000, "so", "long"));

            Assert.That(suggest(onLines(map, 1, 1, $"Move this line {ms} ms later"), map), Is.Null);
        }

        [TestCase(1100)] // Into the word before it.
        [TestCase(1400)] // Where it is.
        [TestCase(double.NaN)]
        [TestCase(double.PositiveInfinity)]
        public void TestATimeTheWordCannotBeAtGivesNull(double target)
        {
            var map = mapOf(words(1000, "we", "were", "young"));

            Assert.That(suggest(onWord(map, 0, 1, null, f => f.TargetMs = target), map), Is.Null);
        }

        [Test]
        public void TestWhatHasNoPlaceGivesNull()
        {
            var map = mapOf(words(1000, "we", "were"));
            var flag = onLines(map, 0, 1, "Remove this line");

            Assert.That(ReviewSuggestion.LinesOf(flag, ResolvedAnchor.Detached, map), Is.Null);
            Assert.That(ReviewSuggestion.LinesOf(flag, ResolvedAnchor.Unanchored, map), Is.Null);
        }

        /// <summary>What was removed already is not looked for in what stands there now, nor in a neighbour that reads the same.</summary>
        [Test]
        public void TestALineAlreadyRetypedIsNotTheNextOneThatReadsTheSame()
        {
            var map = mapOf(words(1000, "na", "na"), words(3000, "na", "na"));
            var flag = onLines(map, 0, 1, "Should read \"la la\"");
            TypeBeatEditorOperations.SetLineText(map, TypeBeatEditorOperations.OrderedLines(map)[0], "la la");

            Assert.That(suggest(flag, map), Is.Null);
        }

        [TestCase("Should read \"close\"")]
        [TestCase("Remove this word")]
        public void TestAWordAlreadyDoneIsNotTheOneInTheNextLine(string text)
        {
            var map = mapOf(words(1000, "hold", "me", "now"), words(3000, "hold", "me", "now"));
            var flag = onWord(map, 0, 2, text);
            var line = TypeBeatEditorOperations.OrderedLines(map)[0];

            if (text == "Remove this word")
                TypeBeatEditorOperations.RemoveWord(map, line, 2);
            else
                TypeBeatEditorOperations.SetWordText(map, line, 2, "close");

            Assert.That(suggest(flag, map), Is.Null);
        }

        [Test]
        public void TestALineIsStillFoundWhenTheOneBeforeItIsSplit()
        {
            var map = mapOf(words(1000, "we", "were", "so", "young"), words(2600, "so", "long"));
            var flag = onLines(map, 1, 1, "Should read \"so far\"");
            TypeBeatEditorOperations.SplitLine(map, TypeBeatEditorOperations.OrderedLines(map)[0], 3);

            Assert.That(suggest(flag, map)![2].RawText, Is.EqualTo("so far"));
        }

        [Test]
        public void TestAWordThatCannotBeTypedIsNotShownAsRemoved()
        {
            var map = mapOf(words(1000, "hold", "me", "now"));
            Assert.That(suggest(onWord(map, 0, 1, "Should read \"\u05e9\u05dc\u05d5\u05dd\""), map), Is.Null);
            Assert.That(suggest(onLines(map, 0, 1, "Should read \"hold \u05e9\u05dc\u05d5\u05dd now\""), map), Is.Null);

            // Nor in a line that already has another one.
            TypeBeatEditorOperations.SetLineText(map, TypeBeatEditorOperations.OrderedLines(map)[0], "hold me now \u05e9\u05dc");
            Assert.That(linesOf(map)[0].UnromanisedWords, Has.Count.EqualTo(1));
            Assert.That(suggest(onWord(map, 0, 1, "Should read \"\u05e9\u05dc\u05d5\u05dd\""), map), Is.Null);
        }

        [Test]
        public void TestACommentWithATimeKeepsItsTime()
        {
            var map = mapOf(words(1000, "we", "were", "young"));
            var flag = onWord(map, 0, 1, "this should end at 00:01:650", f => (f.Kind, f.Part, f.TargetMs) = ("early", "end", 1650));

            Assert.That(suggest(flag, map)![0].Units[1].EndTime, Is.EqualTo(1650));
        }

        [Test]
        public void TestARemovalAlreadyDoneGivesNull()
        {
            var up = new[] { words(1000, "na", "na", "hey", "now"), words(4000, "so", "long"), words(6500, "so", "long"), words(9000, "end") };

            foreach (int word in new[] { 0, 1, 2, 3 })
            {
                var map = mapOf(up);
                var flag = onWord(map, 0, word, "Remove this word");
                Assert.That(suggest(flag, map), Is.Not.Null);

                TypeBeatEditorOperations.RemoveWord(map, TypeBeatEditorOperations.OrderedLines(map)[0], word);
                Assert.That(suggest(flag, map), Is.Null);
            }

            foreach (int line in new[] { 0, 1, 2, 3 })
            {
                var map = mapOf(up);
                var flag = onLines(map, line, 1, "Remove this line");
                Assert.That(suggest(flag, map), Is.Not.Null);

                TypeBeatEditorOperations.DeleteLine(map, TypeBeatEditorOperations.OrderedLines(map)[line]);
                Assert.That(suggest(flag, map), Is.Null);
            }
        }

        [TestCaseSource(nameof(edits))]
        public void TestAMapThatAlreadyIsThatWayGivesNull(LyricLine[] upload, string? sentence, Action<EditorBeatmap, IReadOnlyList<TypeBeatHitObject>> edit)
        {
            string local = edited(upload, edit);

            Assert.That(suggest(convert(chart(upload), local).Flags.Single(), new EditorBeatmap(decode(local))), Is.Null);
        }

        #endregion

        [Test]
        public void TestTheMapAndItsUndoStackAreLeftAlone()
        {
            var map = mapOf(words(1000, "we", "were", "young"), words(3000, "so", "long"));
            using var handler = new RulesetBeatmapChangeHandler(map, new TypeBeatRuleset());
            var objects = map.HitObjects.ToArray();
            var lines = linesOf(map);
            string state = handler.CurrentStateHash;

            foreach (string text in new[] { "Remove this line", "Should read \"x\"", "Move this line 50 ms later", "Join into one line: \"we were young so long\"" })
                Assert.That(suggest(onLines(map, 0, text.StartsWith("Join", StringComparison.Ordinal) ? 2 : 1, text), map), Is.Not.Null, text);

            Assert.That(map.HitObjects, Is.EqualTo(objects));
            Assert.That(linesOf(map).Zip(lines).All(l => ReferenceEquals(l.First, l.Second)), Is.True);
            Assert.That(map.HitObjects.Select(h => h.StartTime), Is.EqualTo(new[] { 1000d, 3000 }));
            Assert.That(handler.CurrentStateHash, Is.EqualTo(state));
            Assert.That(handler.CanUndo.Value, Is.False);
        }

        #region As a preview

        [Test]
        public void TestThePreviewOpensOnTheLineWhereItIsNow()
        {
            var map = mapOf(words(3000, "we", "were"), words(6000, "so", "long"), words(9000, "the", "end"));
            var flag = onWord(map, 1, 0, "Should read \"to\"");
            TypeBeatEditorOperations.AddLine(map, 500, "first");

            Assert.That(rangeOf(preview(flag, map)!), Is.EqualTo((5000d, linesOf(map)[2].SingEndTime + 1000)));
        }

        [TestCase(0, 1, "Add a line after this one at 00:02:400: \"and free\"")]
        [TestCase(0, 1, "Add a line after this one at 00:09:400: \"and free\"")]
        [TestCase(0, 1, "Split after \"were\": \"we were\" / \"young\"")]
        [TestCase(0, 2, "Join into one line: \"we were young so long now\"")]
        [TestCase(1, 1, "Remove this line")]
        [TestCase(1, 1, "Move this line 600 ms later")]
        [TestCase(1, 2, "Move these lines 500 ms earlier")]
        public void TestThePreviewShowsEveryChangedLineInFull(int line, int count, string text)
        {
            var map = mapOf(words(1000, "we", "were", "young"), words(4000, "so", "long", "now"), words(7000, "the", "end"));
            var shown = preview(onLines(map, line, count, text), map)!;
            var item = shown.Items.Single();
            var (start, end) = rangeOf(shown);

            foreach (var changed in VersionPreviewComparison.ChangedLines(item.Before, item.After))
                Assert.That((changed.StartTime, changed.SungEndTime), Is.EqualTo((Math.Max(start, changed.StartTime), Math.Min(end, changed.SungEndTime))));
        }

        [TestCase("\"gone\" should be held from 00:03:500 to 00:03:700")]
        [TestCase("\"gone\" should have a pause from 00:03:300 to 00:03:500")]
        [TestCase("Should read \"g|one\"")]
        public void TestThePreviewShowsWhatIsInsideAWord(string text)
        {
            var map = mapOf(words(1000, "we", "were"), lineFrom(3000, split(word("gone", 3000, 3800, 3400), 2), word("now", 4000, 4300)));
            var item = preview(onWord(map, 1, 0, text), map)!.Items.Single();

            Assert.That(VersionPreviewComparison.Compare(item.Before, item.After).Changed.Select(w => w.StartTime), Is.EqualTo(new[] { 3000d, 3000 }));
        }

        [Test]
        public void TestThePreviewShowsACutTheSameWordHasElsewhere()
        {
            var map = mapOf(lineFrom(1000, split(word("wanna", 1000, 1600, 1300), 2)), lineFrom(4000, split(word("wanna", 4000, 4600, 4300), 3)));
            var item = preview(onWord(map, 0, 0, null, f => (f.Kind, f.TargetSplit) = ("subdivisions", "wan|na")), map)!.Items.Single();

            Assert.That(VersionPreviewComparison.Compare(item.Before, item.After).Changed, Is.Not.Empty);
        }

        [Test]
        public void TestThePreviewShowsAPlainMarkAsTheLineBoxDoes()
        {
            var item = preview(onWord(mapOf(words(1000, "you")), 0, 0, @"Should read ""yo\&u"""), mapOf(words(1000, "you")))!.Items.Single();

            Assert.That(item.After[0].Words[0].Text, Is.EqualTo(@"yo\&u"));
        }

        private static VersionPreview? preview(APIMapReviewFlag flag, EditorBeatmap map)
            => ReviewSuggestion.PreviewOf(flag, ReviewAnchorResolver.Resolve(flag, linesOf(map)), map);

        private static (double, double) rangeOf(VersionPreview preview) => VersionPreviewComparison.RangeOf(preview.Items.Single());

        #endregion

        private static TestCaseData edit(string name, LyricLine[] upload, string? sentence, Action<EditorBeatmap, IReadOnlyList<TypeBeatHitObject>> change)
            => new TestCaseData(upload, sentence, change).SetArgDisplayNames(name);

        private static LyricLine[] with(LyricLine[] lines, Func<TimedUnit, TimedUnit> change) => lines.Select((l, i) => i == 1 ? withWord(l, 0, change) : l).ToArray();

        /// <summary>A line and its words moved by hand: its start out of the way first, or last.</summary>
        private static void move(EditorBeatmap map, TypeBeatHitObject line, double delta)
        {
            var units = line.Line.Units;
            double start = line.Line.StartTime + delta;

            if (delta < 0)
                TypeBeatEditorOperations.SetLineStart(map, line, start);

            TypeBeatEditorOperations.EditUnitGroup(map, line, Enumerable.Range(0, units.Count).ToList(), units.Select(u => u.StartTime).ToList(), units.Select(u => u.EndTime).ToList(), delta,
                TypeBeatEditorOperations.UnitGroupEdit.Move);

            if (delta > 0)
                TypeBeatEditorOperations.SetLineStart(map, line, start);
        }

        private static EditorBeatmap mapOf(params LyricLine[] lines) => new EditorBeatmap(decode(chart(lines)));

        private static LyricLine[] linesOf(EditorBeatmap map) => TypeBeatEditorOperations.OrderedLines(map).Select(h => h.Line).ToArray();

        private static IReadOnlyList<LyricLine>? suggest(APIMapReviewFlag flag, EditorBeatmap map)
            => ReviewSuggestion.LinesOf(flag, ReviewAnchorResolver.Resolve(flag, linesOf(map)), map);

        private static APIMapReviewFlag onLines(EditorBeatmap map, int first, int count, string? text)
            => ReviewChangeText.Flag(ReviewAnchors.CaptureLines(linesOf(map), first, count), ReviewFlagKind.Other, text: text);

        private static APIMapReviewFlag onWord(EditorBeatmap map, int line, int word, string? text, Action<APIMapReviewFlag>? detail = null)
        {
            var flag = ReviewChangeText.Flag(ReviewAnchors.CaptureWord(linesOf(map), line, word, ReviewFlagPart.Whole), ReviewFlagKind.Other, text: text);
            detail?.Invoke(flag);
            return flag;
        }

        /// <summary>Everything of a line that is seen or heard, one string for each word and one for the line.</summary>
        private static string[] shown(IEnumerable<LyricLine> lines) => lines.SelectMany(l => l.Units.Select(u =>
                $"{u.Text} {u.StartTime:0}-{u.EndTime:0} cuts {string.Join(',', u.SyllableBoundaries.Select(b => $"{b:0}"))} pauses {string.Join(',', u.Pauses)} holds "
                + string.Join(',', u.Objects.Holds.Select(h => $"{h.Char} {h.StartTime:0}-{h.EndTime:0} {string.Join('/', h.Ticks)}")))
            .Append($"{TypeBeatEditorOperations.PipeDisplayText(l)} ({string.Join(',', l.BackingVocals)}) {l.StartTime:0}-{l.SingEndTime:0}-{l.EndTime:0}")).ToArray();
    }
}

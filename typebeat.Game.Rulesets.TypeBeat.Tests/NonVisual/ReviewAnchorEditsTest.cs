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
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Review flags against the editor's own edits: a flag on a word or line an edit left alone stays on it, whatever was
    /// added, removed, joined or split before it, and however often its text is repeated around it.
    /// </summary>
    [TestFixture]
    public class ReviewAnchorEditsTest
    {
        private const double word_ms = 350;

        private static readonly string[] words = "I you want la la oh no no baby tonight feel the the love yeah yeah go away never know".Split(' ');

        [SetUp]
        public void SetUp() => LyricBeatmapDecoder.Register();

        [Test]
        public void TestAWordAddedBefore() => assertStays(map("I want you so bad"), 0, 2, (b, h) => TypeBeatEditorOperations.AddWord(b, h, 0, "really"), 3);

        [Test]
        public void TestAWordAddedInTheLineBox() => assertStays(map("I want you so bad"), 0, 2, (b, h) => TypeBeatEditorOperations.SetLineText(b, h, "I just want you so bad"), 3);

        [Test]
        public void TestAWordRemovedBefore() => assertStays(map("I really want you bad"), 0, 3, (b, h) => TypeBeatEditorOperations.RemoveWord(b, h, 1), 2);

        [Test]
        public void TestTwoWordsJoinedBefore() => assertStays(map("I wan na be with you"), 0, 4, (b, h) => TypeBeatEditorOperations.MergeWords(b, h, 1), 3);

        [Test]
        public void TestARepeatedWordRemovedBefore() => assertStays(map("la la la la yeah"), 0, 2, (b, h) => TypeBeatEditorOperations.RemoveWord(b, h, 0), 1);

        [Test]
        public void TestAWordRetimedAndThenOneAddedBefore()
        {
            assertStays(map("I want you so bad"), 0, 2, (b, h) =>
            {
                retime(h, 2, 25, 0);
                return TypeBeatEditorOperations.AddWord(b, h, 0, "really");
            }, 3);

            assertStays(map("I want you so bad"), 0, 2, (b, h) =>
            {
                retime(h, 2, 0, -60);
                return TypeBeatEditorOperations.AddWord(b, h, 0, "really");
            }, 3);
        }

        [Test]
        public void TestALineDeletedAboveRepeatedLines()
        {
            var beatmap = map("oh hello", "no no no", "no no no", "no no no", "bye now");
            var word = ReviewAnchors.CaptureWord(lines(beatmap), 2, 1, ReviewFlagPart.Start);
            var line = ReviewAnchors.CaptureLines(lines(beatmap), 2, 1);

            TypeBeatEditorOperations.DeleteLine(beatmap, TypeBeatEditorOperations.OrderedLines(beatmap)[0]);

            Assert.Multiple(() =>
            {
                Assert.That(ReviewAnchorResolver.Resolve(word, lines(beatmap)), Is.EqualTo(new ResolvedAnchor(ReviewAnchorState.Moved, 1, 1, 1, -1)));
                Assert.That(ReviewAnchorResolver.Resolve(line, lines(beatmap)), Is.EqualTo(new ResolvedAnchor(ReviewAnchorState.Moved, 1, 1, -1, -1)));
            });
        }

        /// <summary>
        /// The whole line moved by exactly the time between two repeats of a word: the repeat now stands at the flagged time,
        /// but the line reads as it did, so the flag stays on its own word.
        /// </summary>
        [Test]
        public void TestALineMovedByOneRepeatedWord()
        {
            var beatmap = map("la la la la yeah");
            var flag = ReviewAnchors.CaptureWord(lines(beatmap), 0, 2, ReviewFlagPart.Whole);

            for (int i = 0; i < 5; i++)
                retime(TypeBeatEditorOperations.OrderedLines(beatmap)[0], i, word_ms, word_ms);

            Assert.That(ReviewAnchorResolver.Resolve(flag, lines(beatmap)), Is.EqualTo(new ResolvedAnchor(ReviewAnchorState.Exact, 0, 1, 2, -1)));
        }

        /// <summary>
        /// Every word of lyrics full of repeats flagged, then one edit: each flag whose word is still there, with the same text
        /// and times, points at it.
        /// </summary>
        [Test]
        public void TestEveryFlagOnAWordTheEditLeftAlone([Values("add", "remove", "join", "split line", "delete line", "join lines")] string edit)
        {
            for (int seed = 0; seed < 50; seed++)
            {
                var random = new Random(seed);
                var beatmap = map(Enumerable.Range(0, 6).Select(_ => string.Join(' ', Enumerable.Range(0, random.Next(2, 8)).Select(_ => words[random.Next(words.Length)]))).ToArray());
                var before = lines(beatmap);
                var flags = before.SelectMany((l, i) => l.Units.Select((_, u) => ReviewAnchors.CaptureWord(before, i, u, ReviewFlagPart.Start))).ToArray();

                var hitObject = TypeBeatEditorOperations.OrderedLines(beatmap)[random.Next(6)];
                int count = hitObject.Line.Units.Count;

                switch (edit)
                {
                    case "add":
                        TypeBeatEditorOperations.AddWord(beatmap, hitObject, random.Next(count) - 1, "new");
                        break;

                    case "remove":
                        TypeBeatEditorOperations.RemoveWord(beatmap, hitObject, random.Next(count));
                        break;

                    case "join":
                        TypeBeatEditorOperations.MergeWords(beatmap, hitObject, random.Next(count - 1));
                        break;

                    case "split line":
                        TypeBeatEditorOperations.SplitLine(beatmap, hitObject, random.Next(1, count));
                        break;

                    case "delete line":
                        TypeBeatEditorOperations.DeleteLine(beatmap, hitObject);
                        break;

                    case "join lines":
                        TypeBeatEditorOperations.MergeWithNext(beatmap, hitObject);
                        break;
                }

                var after = lines(beatmap);

                foreach (var flag in flags)
                {
                    if (!after.Any(l => l.Units.Any(u => isWordOf(flag, u))))
                        continue;

                    var anchor = ReviewAnchorResolver.Resolve(flag, after);
                    Assert.That(anchor.UnitIndex >= 0 && isWordOf(flag, after[anchor.LineIndex].Units[anchor.UnitIndex]), $"seed {seed}: \"{flag.WordText}\" at {flag.WordStartMs}, {anchor}");
                }
            }
        }

        private static bool isWordOf(APIMapReviewFlag flag, TimedUnit unit) => unit.Text == flag.WordText && unit.StartTime == flag.WordStartMs && unit.EndTime == flag.WordEndMs;

        /// <summary>Flags a word, makes an edit in its line, and expects the flag on the same word at <paramref name="expectedUnit"/>.</summary>
        private static void assertStays(EditorBeatmap beatmap, int line, int unit, Func<EditorBeatmap, TypeBeatHitObject, bool> edit, int expectedUnit)
        {
            var flag = ReviewAnchors.CaptureWord(lines(beatmap), line, unit, ReviewFlagPart.Start);

            Assert.That(edit(beatmap, TypeBeatEditorOperations.OrderedLines(beatmap)[line]), "the edit was made");
            Assert.That(lines(beatmap)[line].Units[expectedUnit].Text, Is.EqualTo(flag.WordText));
            Assert.That(ReviewAnchorResolver.Resolve(flag, lines(beatmap)), Is.EqualTo(new ResolvedAnchor(ReviewAnchorState.Moved, line, 1, expectedUnit, -1)));
        }

        private static void retime(TypeBeatHitObject hitObject, int unit, double startBy, double endBy)
        {
            var line = hitObject.Line;
            var units = line.Units.ToArray();
            units[unit] = new TimedUnit { Text = units[unit].Text, StartTime = units[unit].StartTime + startBy, EndTime = units[unit].EndTime + endBy, Source = units[unit].Source };

            hitObject.Line = new LyricLine { RawText = line.RawText, StartTime = line.StartTime, EndTime = line.EndTime, SingEndTime = line.SingEndTime, Units = units };
        }

        private static List<LyricLine> lines(EditorBeatmap beatmap) => TypeBeatEditorOperations.OrderedLines(beatmap).Select(h => h.Line).ToList();

        /// <summary>A map of <paramref name="texts"/> from 1000ms, a word every <see cref="word_ms"/>.</summary>
        private static EditorBeatmap map(params string[] texts)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;

            double start = 1000;

            for (int l = 0; l < texts.Length; l++)
            {
                double lineStart = start;
                var units = texts[l].Split(' ').Select((w, i) => new TimedUnit
                {
                    Text = w,
                    StartTime = lineStart + i * word_ms,
                    EndTime = lineStart + i * word_ms + 320,
                    Source = TimingSource.Explicit,
                }).ToArray();

                start += units.Length * word_ms + 400;

                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = lineStart,
                    LineIndex = l,
                    Granularity = TimingGranularity.Word,
                    Line = new LyricLine { RawText = texts[l], StartTime = lineStart, EndTime = start, SingEndTime = units[^1].EndTime, Units = units },
                });
            }

            return new EditorBeatmap(beatmap);
        }
    }
}

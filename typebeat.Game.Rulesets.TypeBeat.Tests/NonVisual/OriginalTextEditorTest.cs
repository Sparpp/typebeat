// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Backlog 330, the EDITOR half: the line box takes any script and proposes the romanisation,
    /// the two-row word editor overwrites it word by word (and is how an unromanised word gets its
    /// text), the '|' and '&amp;' gestures keep working on the romanised row, the originals survive
    /// every other edit, and the 339 clipboard carries them.
    /// </summary>
    [TestFixture]
    public class OriginalTextEditorTest
    {
        [SetUp]
        public void SetUp() => LyricBeatmapDecoder.Register();

        private static EditorBeatmap createBeatmap(BeatmapLanguage language = BeatmapLanguage.Unspecified)
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.Metadata.Artist = "Op";
            beatmap.Metadata.Title = "Test";
            beatmap.Metadata.AudioFile = "audio.mp3";
            beatmap.Metadata.Language = language;

            addLine(beatmap, 0, "alpha beta", 1000, 3000, 2800, (1000, 1800), (1900, 2800));
            addLine(beatmap, 1, "gamma delta", 3000, 6000, 5500, (3000, 4200), (4300, 5500));

            return new EditorBeatmap(beatmap);
        }

        private static void addLine(Beatmap beatmap, int index, string text, double start, double end, double singEnd, params (double s, double e)[] words)
        {
            string[] tokens = text.Split(' ');

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = start,
                LineIndex = index,
                Line = new LyricLine
                {
                    RawText = text,
                    StartTime = start,
                    EndTime = end,
                    SingEndTime = singEnd,
                    Units = words.Select((w, i) => new TimedUnit { Text = tokens[i], StartTime = w.s, EndTime = w.e, Source = TimingSource.Explicit }).ToArray(),
                },
                Granularity = TimingGranularity.Word,
            });
        }

        private static TypeBeatHitObject lineAt(EditorBeatmap editorBeatmap, int index) => TypeBeatEditorOperations.OrderedLines(editorBeatmap)[index];

        private static LyricLine reloaded(EditorBeatmap editorBeatmap, int index)
            => OriginalTextFormatTest.Decode(OriginalTextFormatTest.Encode(editorBeatmap)).HitObjects.OfType<TypeBeatHitObject>().OrderBy(h => h.LineIndex).ElementAt(index).Line;

        [Test]
        public void MandarinProposalAndManualCorrectionKeepTiming()
        {
            var map = createBeatmap(BeatmapLanguage.Chinese);
            var hit = lineAt(map, 0);
            Assert.That(TypeBeatEditorOperations.SetLineText(map, hit, "银行"), Is.True);
            Assert.That(hit.Line.RawText, Is.EqualTo("yin hang"));
            Assert.That(TypeBeatEditorOperations.SetWordText(map, hit, 1, "xing"), Is.True);
            var saved = reloaded(map, 0);
            Assert.That(saved.RawText, Is.EqualTo("yin xing"));
            Assert.That(saved.Units.Select(u => u.Original), Is.EqualTo(new[] { "银", "行" }));
            Assert.That(saved.Units.Select(u => u.StartTime), Is.EqualTo(new[] { 1000d, 1900d }));
            Assert.That(TypeBeatEditorOperations.SetWordOriginal(map, hit, 1, "音樂"), Is.True);
            Assert.That(hit.Line.Units[1].Text, Is.EqualTo("yinyue"));
        }

        [Test]
        public void TypingCyrillicIntoTheLineBoxProposesTheRomanisation()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "Привет мир"), Is.True);

            Assert.That(line.Line.RawText, Is.EqualTo("Privet mir"));
            Assert.That(line.Line.Original, Is.EqualTo("Привет мир"));
            Assert.That(line.Line.Units.Select(u => u.Original), Is.EqualTo(new[] { "Привет", "мир" }));

            // Two words over two: every word keeps its hand timing.
            Assert.That(line.Line.Units.Select(u => u.StartTime), Is.EqualTo(new[] { 1000.0, 1900.0 }));

            var saved = reloaded(editorBeatmap, 0);
            Assert.That(saved.Original, Is.EqualTo("Привет мир"));
            Assert.That(saved.Units.Select(u => u.Original), Is.EqualTo(new[] { "Привет", "мир" }));
        }

        /// <summary>The map's own language picks the table: the same letters read differently in Ukrainian.</summary>
        [Test]
        public void TheMapsLanguageSelectsTheTable()
        {
            var editorBeatmap = createBeatmap(BeatmapLanguage.Russian);
            TypeBeatEditorOperations.SetLineText(editorBeatmap, lineAt(editorBeatmap, 0), "гора");
            Assert.That(lineAt(editorBeatmap, 0).Line.RawText, Is.EqualTo("gora"));

            var ukrainian = createBeatmap(BeatmapLanguage.Ukrainian);
            TypeBeatEditorOperations.SetLineText(ukrainian, lineAt(ukrainian, 0), "гора");
            Assert.That(lineAt(ukrainian, 0).Line.RawText, Is.EqualTo("hora"));

            // No language on the map: the script decides, and a Ukrainian letter says Ukrainian.
            var unset = createBeatmap();
            TypeBeatEditorOperations.SetLineText(unset, lineAt(unset, 0), "гора їжак");
            Assert.That(lineAt(unset, 0).Line.RawText, Is.EqualTo("hora yizhak"));
        }

        /// <summary>
        /// The proposal is the mapper's to overwrite: typing Latin over it in the same box keeps every
        /// word's original (a same-count commit keeps originals by place), and the '|' gesture cuts
        /// the ROMANISED word.
        /// </summary>
        [Test]
        public void LatinTypedOverTheProposalKeepsTheOriginalsAndRomajiCuts()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "Привет мир");
            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "Pri|vyet mir"), Is.True);

            Assert.That(line.Line.RawText, Is.EqualTo("Privyet mir"));
            Assert.That(line.Line.Original, Is.EqualTo("Привет мир"));
            Assert.That(line.Line.Units.Select(u => u.Original), Is.EqualTo(new[] { "Привет", "мир" }));
            Assert.That(line.Line.Units[0].SyllableSplits, Is.EqualTo(new[] { 3 }));
            Assert.That(line.Line.Units[0].SyllableBoundaries, Has.Count.EqualTo(1));
            Assert.That(TypeBeatEditorOperations.OriginalPipeDisplayText(line.Line), Is.EqualTo("Привет мир"));
        }

        [Test]
        public void TheFreestyleGestureWorksOnTheRomanisedRow()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0);

            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "Привет мир");
            TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "Privet &&&");

            Assert.That(line.Line.RawText, Is.EqualTo("Privet &&&"));
            Assert.That(line.Line.Units.Select(u => u.Original), Is.EqualTo(new[] { "Привет", "мир" }));
            Assert.That(OriginalTextFormatTest.Encode(editorBeatmap), Does.Contain("\"freestyle\":true"));
        }

        /// <summary>
        /// A kanji the romaniser cannot read is placed like any typed word and then set aside as an
        /// unromanised word with that span; the word editor's lower row gives it its text, which makes
        /// it an ordinary hand-timed word at its place, and the submission veto lifts.
        /// </summary>
        [Test]
        public void AnUnromanisedWordIsRomanisedInTheWordEditor()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 0);

            Assert.That(TypeBeatEditorOperations.SetLineText(editorBeatmap, line, "鿿 が すき"), Is.True);

            Assert.That(line.Line.RawText, Is.EqualTo("ga suki"));
            Assert.That(line.Line.Original, Is.EqualTo("鿿 が すき"));
            var pending = line.Line.UnromanisedWords.Single();
            Assert.That(pending.Original, Is.EqualTo("鿿"));
            Assert.That(pending.Position, Is.Zero);
            Assert.That(pending.EndTime, Is.LessThanOrEqualTo(line.Line.Units[0].StartTime));

            Assert.That(new TypeBeatRuleset().GetSubmissionRefusal(editorBeatmap), Does.Contain("鿿"));

            var slots = TypeBeatEditorOperations.WordSlots(line.Line);
            Assert.That(slots.Select(s => s.Unromanised), Is.EqualTo(new[] { true, false, false }));

            Assert.That(TypeBeatEditorOperations.SetWordText(editorBeatmap, line, 0, "manual"), Is.True);

            Assert.That(line.Line.RawText, Is.EqualTo("manual ga suki"));
            Assert.That(line.Line.UnromanisedWords, Is.Empty);
            Assert.That(line.Line.Units[0].Original, Is.EqualTo("鿿"));
            Assert.That(line.Line.Units[0].StartTime, Is.EqualTo(pending.StartTime));
            Assert.That(line.Line.Units[0].Source, Is.EqualTo(TimingSource.Explicit));
            Assert.That(new TypeBeatRuleset().GetSubmissionRefusal(editorBeatmap), Is.Null);

            Assert.That(reloaded(editorBeatmap, 0).RawText, Is.EqualTo("manual ga suki"));
        }

        [Test]
        public void TheUpperRowSetsAnOriginalAndProposesItsRomanisation()
        {
            var editorBeatmap = createBeatmap();
            var line = lineAt(editorBeatmap, 1);

            // An English word given an original: the romaniser proposes the typed text too.
            Assert.That(TypeBeatEditorOperations.SetWordOriginal(editorBeatmap, line, 0, "гамма"), Is.True);
            Assert.That(line.Line.Units[0].Text, Is.EqualTo("gamma"));
            Assert.That(line.Line.Units[0].Original, Is.EqualTo("гамма"));
            Assert.That(TypeBeatEditorOperations.OriginalCaption(line.Line), Is.EqualTo("гамма delta"));

            // The lower row overwrites the proposal, and the original stays.
            Assert.That(TypeBeatEditorOperations.SetWordText(editorBeatmap, line, 0, "gammah"), Is.True);
            Assert.That(line.Line.RawText, Is.EqualTo("gammah delta"));
            Assert.That(line.Line.Units[0].Original, Is.EqualTo("гамма"));

            // An original the romaniser cannot spell leaves the typed text alone.
            Assert.That(TypeBeatEditorOperations.SetWordOriginal(editorBeatmap, line, 1, "鿿"), Is.True);
            Assert.That(line.Line.Units[1].Text, Is.EqualTo("delta"));
            Assert.That(line.Line.Units[1].Original, Is.EqualTo("鿿"));
            Assert.That(TypeBeatEditorOperations.SetWordOriginal(editorBeatmap, line, 1, "㐂"), Is.True);
            Assert.That(line.Line.Units[1].Text, Is.EqualTo("delta"));
            Assert.That(line.Line.Units[1].Original, Is.EqualTo("㐂"));

            // Emptying the lower row of a word with an original makes it unromanised again.
            Assert.That(TypeBeatEditorOperations.SetWordText(editorBeatmap, line, 1, string.Empty), Is.True);
            Assert.That(line.Line.RawText, Is.EqualTo("gammah"));
            Assert.That(line.Line.UnromanisedWords.Single().Original, Is.EqualTo("鿿"));

            // The line's own original is a caption of its own.
            Assert.That(TypeBeatEditorOperations.SetLineOriginal(editorBeatmap, line, "гамма  鿿"), Is.True);
            Assert.That(line.Line.Original, Is.EqualTo("гамма 鿿"));
        }

        /// <summary>Every other edit carries the originals along: a retime, a shift, a split and a merge.</summary>
        [Test]
        public void TheOriginalsSurviveTheOtherEdits()
        {
            var editorBeatmap = createBeatmap();
            TypeBeatEditorOperations.SetLineText(editorBeatmap, lineAt(editorBeatmap, 0), "Привет мир");

            TypeBeatEditorOperations.SetUnitTiming(editorBeatmap, lineAt(editorBeatmap, 0), 0, 1100, 1700);
            Assert.That(lineAt(editorBeatmap, 0).Line.Units[0].Original, Is.EqualTo("Привет"));
            Assert.That(lineAt(editorBeatmap, 0).Line.Original, Is.EqualTo("Привет мир"));

            TypeBeatEditorOperations.ShiftAllTimes(editorBeatmap, 50);
            Assert.That(lineAt(editorBeatmap, 0).Line.Units.Select(u => u.Original), Is.EqualTo(new[] { "Привет", "мир" }));

            TypeBeatEditorOperations.MergeWithNext(editorBeatmap, lineAt(editorBeatmap, 0));
            var merged = lineAt(editorBeatmap, 0).Line;
            Assert.That(merged.RawText, Is.EqualTo("Privet mir gamma delta"));
            Assert.That(merged.Original, Is.EqualTo("Привет мир gamma delta"));
            Assert.That(merged.Units.Select(u => u.Original), Is.EqualTo(new[] { "Привет", "мир", null, null }));

            TypeBeatEditorOperations.SplitLine(editorBeatmap, lineAt(editorBeatmap, 0), 2);
            Assert.That(lineAt(editorBeatmap, 0).Line.Original, Is.EqualTo("Привет мир"));
            Assert.That(lineAt(editorBeatmap, 1).Line.Original, Is.Null, "the English half has no original left");
        }

        /// <summary>The 339 clipboard carries the originals beside the text, and the text paste puts them down.</summary>
        [Test]
        public void TheLineClipboardCarriesTheOriginals()
        {
            var editorBeatmap = createBeatmap();
            TypeBeatEditorOperations.SetLineText(editorBeatmap, lineAt(editorBeatmap, 0), "Привет мир");

            var payload = TypeBeatEditorOperations.CopyLineTimings(new[] { lineAt(editorBeatmap, 0) });
            string serialized = LyricTimingClipboard.Serialize(payload);
            Assert.That(serialized, Does.Contain("\"original\""));

            var (parsed, _) = LyricTimingClipboard.TryParse(serialized);
            Assert.That(parsed!.Lines[0].Original, Is.EqualTo("Привет мир"));
            Assert.That(parsed.Lines[0].Units.Select(u => u.Original), Is.EqualTo(new[] { "Привет", "мир" }));

            TypeBeatEditorOperations.PasteLine(editorBeatmap, new[] { lineAt(editorBeatmap, 1) }, parsed);

            var pasted = lineAt(editorBeatmap, 1).Line;
            Assert.That(pasted.RawText, Is.EqualTo("Privet mir"));
            Assert.That(pasted.Original, Is.EqualTo("Привет мир"));
            Assert.That(pasted.Units.Select(u => u.Original), Is.EqualTo(new[] { "Привет", "мир" }));

            // A timing-only paste keeps the target's own text and originals.
            TypeBeatEditorOperations.SetLineText(editorBeatmap, lineAt(editorBeatmap, 0), "гора река");
            TypeBeatEditorOperations.PasteLineTimings(editorBeatmap, new[] { lineAt(editorBeatmap, 0) }, parsed);
            Assert.That(lineAt(editorBeatmap, 0).Line.Units.Select(u => u.Original), Is.EqualTo(new[] { "гора", "река" }));
        }

        /// <summary>
        /// A LINE-granularity map writes no words[], so a word's original set in the word editor must
        /// persist through the line's original, which the decode splits back over the words.
        /// </summary>
        [Test]
        public void AWordOriginalSurvivesTheSaveOfALineGranularityMap()
        {
            var editorBeatmap = createBeatmap();

            foreach (var h in TypeBeatEditorOperations.OrderedLines(editorBeatmap))
            {
                h.Granularity = TimingGranularity.Line;
                h.Line = new LyricLine
                {
                    RawText = h.Line.RawText,
                    StartTime = h.Line.StartTime,
                    EndTime = h.Line.EndTime,
                    SingEndTime = h.Line.SingEndTime,
                    Units = LrcParser.InterpolateUnits(h.Line.RawText, h.Line.StartTime, h.Line.SingEndTime),
                };
            }

            var line = lineAt(editorBeatmap, 1);
            Assert.That(TypeBeatEditorOperations.SetWordOriginal(editorBeatmap, line, 0, "гамма"), Is.True);
            Assert.That(line.Granularity, Is.EqualTo(TimingGranularity.Line), "the proposal spelled the word as it was, so nothing was hand timed");

            var saved = reloaded(editorBeatmap, 1);
            Assert.That(saved.Units.Select(u => u.Original), Is.EqualTo(new[] { "гамма", null }));
            Assert.That(saved.Original, Is.EqualTo("гамма delta"));
        }

        /// <summary>A plain Latin commit on a line without originals stores none (nothing moved).</summary>
        [Test]
        public void ALatinEditStoresNoOriginal()
        {
            var editorBeatmap = createBeatmap();
            TypeBeatEditorOperations.SetLineText(editorBeatmap, lineAt(editorBeatmap, 0), "alpha beta gamma");

            Assert.That(lineAt(editorBeatmap, 0).Line.Original, Is.Null);
            Assert.That(lineAt(editorBeatmap, 0).Line.Units.Select(u => u.Original), Is.All.Null);
            Assert.That(OriginalTextFormatTest.Encode(editorBeatmap), Does.Not.Contain("original"));
        }

        [Test]
        public void AddingOrDeletingWordsInTheLineBoxKeepsAnUnromanisedWordsPlace()
        {
            // "alpha" 1000-1800, an unromanised word at 1800, "beta" 1900-2800.
            var added = withUnromanised();
            Assert.That(TypeBeatEditorOperations.SetLineText(added, lineAt(added, 0), "new alpha beta"), Is.True);
            Assert.That(lineAt(added, 0).Line.UnromanisedWords.Single().Position, Is.EqualTo(2), "still after alpha");

            var deleted = withUnromanised();
            Assert.That(TypeBeatEditorOperations.SetLineText(deleted, lineAt(deleted, 0), "beta"), Is.True);
            Assert.That(lineAt(deleted, 0).Line.UnromanisedWords.Single().Position, Is.EqualTo(0), "still before beta");

            static EditorBeatmap withUnromanised()
            {
                var editorBeatmap = createBeatmap();
                var hit = lineAt(editorBeatmap, 0);

                hit.Line = new LyricLine
                {
                    RawText = hit.Line.RawText, StartTime = hit.Line.StartTime, EndTime = hit.Line.EndTime, SingEndTime = hit.Line.SingEndTime,
                    Units = hit.Line.Units, UnromanisedWords = new[] { new UnromanisedWord(1, "日", 1800, 1880) },
                };
                return editorBeatmap;
            }
        }

        /// <summary>
        /// Nothing keeps the typed words off one that is not romanised yet, so they may have been timed over it since:
        /// romanised, it takes the room they leave, or half of the word before it.
        /// </summary>
        [TestCase(1000, 1900, 1810, 1890, 1800, 1810, 1890, TestName = "its own time is free")]
        [TestCase(1000, 1900, 1850, 2400, 1800, 1800, 1900, TestName = "the next word was timed over it")]
        [TestCase(1300, 1900, 1000, 1200, 1800, 1800, 1900, TestName = "the word before was timed past it")]
        [TestCase(1000, 1800, 2200, 2600, 1400, 1400, 1800, TestName = "no room between them")]
        public void ARomanisedWordTakesTheRoomItsNeighboursLeave(double alpha, double beta, double from, double to, double alphaEnd, double start, double end)
        {
            foreach (bool withAnOriginal in new[] { false, true })
            {
                var editorBeatmap = createBeatmap();
                var hit = lineAt(editorBeatmap, 0);
                hit.Line = new LyricLine
                {
                    RawText = "alpha beta", StartTime = 1000, EndTime = 3000, SingEndTime = 2800,
                    Units = new[]
                    {
                        new TimedUnit { Text = "alpha", StartTime = alpha, EndTime = 1800, Source = TimingSource.Explicit },
                        new TimedUnit { Text = "beta", StartTime = beta, EndTime = 2800, Source = TimingSource.Explicit },
                    },
                    UnromanisedWords = new[] { new UnromanisedWord(1, "日", from, to) },
                };

                Assert.That(withAnOriginal
                    ? TypeBeatEditorOperations.SetWordOriginal(editorBeatmap, hit, 1, "мир")
                    : TypeBeatEditorOperations.SetWordText(editorBeatmap, hit, 1, "mir"), Is.True);

                var expected = new[] { ("alpha", alpha, alphaEnd), ("mir", start, end), ("beta", beta, 2800) };
                Assert.That(hit.Line.Units.Select(u => (u.Text, u.StartTime, u.EndTime)), Is.EqualTo(expected));
                Assert.That(reloaded(editorBeatmap, 0).Units.Select(u => (u.Text, u.StartTime, u.EndTime)), Is.EqualTo(expected));
            }
        }

        [Test]
        public void SplittingALineKeepsACaptionNoWordIsLinkedTo()
        {
            var editorBeatmap = createBeatmap();
            Assert.That(TypeBeatEditorOperations.SetLineOriginal(editorBeatmap, lineAt(editorBeatmap, 0), "совсем другие слова"), Is.True);
            Assert.That(lineAt(editorBeatmap, 0).Line.Units.Select(u => u.Original), Is.All.Null, "the premise");

            TypeBeatEditorOperations.SplitLine(editorBeatmap, lineAt(editorBeatmap, 0), 1);

            Assert.That(lineAt(editorBeatmap, 0).Line.Original, Is.EqualTo("совсем другие слова"));
            Assert.That(lineAt(editorBeatmap, 1).Line.Original, Is.Null);
        }

        /// <summary>A caption whose words can be told apart is divided with the line, though its words were never linked.</summary>
        [Test]
        public void SplittingALineDividesACaptionThatMatchesItsWords()
        {
            var editorBeatmap = createBeatmap();
            var hit = lineAt(editorBeatmap, 0);

            hit.Line = new LyricLine
            {
                RawText = "Privet mir", Original = "Привет мир", StartTime = 1000, EndTime = 3000, SingEndTime = 2800,
                Units = new[]
                {
                    new TimedUnit { Text = "Privet", StartTime = 1000, EndTime = 1800, Source = TimingSource.Explicit },
                    new TimedUnit { Text = "mir", StartTime = 1900, EndTime = 2800, Source = TimingSource.Explicit },
                },
            };

            TypeBeatEditorOperations.SplitLine(editorBeatmap, hit, 1);

            Assert.That(lineAt(editorBeatmap, 0).Line.Original, Is.EqualTo("Привет"));
            Assert.That(lineAt(editorBeatmap, 1).Line.Original, Is.EqualTo("мир"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void MergingWithALineOfNoTypedWordsAddsNoSpace(bool wordlessFirst)
        {
            var editorBeatmap = createBeatmap();
            var wordless = lineAt(editorBeatmap, wordlessFirst ? 0 : 1);
            var line = wordless.Line;

            wordless.Line = new LyricLine
            {
                RawText = string.Empty, Original = "日本", StartTime = line.StartTime, EndTime = line.EndTime, SingEndTime = line.SingEndTime,
                Units = System.Array.Empty<TimedUnit>(), UnromanisedWords = new[] { new UnromanisedWord(0, "日本", line.StartTime, line.StartTime + 400) },
            };

            TypeBeatEditorOperations.MergeWithNext(editorBeatmap, lineAt(editorBeatmap, 0));

            var merged = lineAt(editorBeatmap, 0);
            Assert.That(merged.Line.RawText, Is.EqualTo(wordlessFirst ? "gamma delta" : "alpha beta"));
            Assert.That(merged.Line.Original, Is.EqualTo(wordlessFirst ? "日本 gamma delta" : "alpha beta 日本"));
            Assert.That(TypeBeatEditorOperations.AddWord(editorBeatmap, merged, 1, "more"), Is.True, "its words can still be edited");
        }
    }
}

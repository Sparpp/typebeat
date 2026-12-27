// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

// Holds in the original script: the mapper marks the held character with a '=' in the original, and
// Polyglot plays the typed text's hold there. A hold with no mark is a plain press under Polyglot.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.ControlPoints;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Screens.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    [TestFixture]
    public class OriginalHoldsTest
    {
        private static readonly Mod[] polyglot_mods = { new TypeBeatModPolyglot() };

        [SetUp]
        public void SetUp() => LyricBeatmapDecoder.Register();

        #region In the editor

        [TestCase(BeatmapLanguage.Bulgarian, "kartini=", "картини", "картини=")]
        [TestCase(BeatmapLanguage.Russian, "lyublyu=", "люблю", "люблю=")]
        [TestCase(BeatmapLanguage.Russian, "moya=", "моя", "моя=")]
        [TestCase(BeatmapLanguage.Other, "agapi=", "αγάπη", "αγάπη=")]
        [TestCase(BeatmapLanguage.Korean, "sara=ng", "사랑", "사랑=")]
        [TestCase(BeatmapLanguage.Japanese, "sora=", "そら", "そら=")]
        [TestCase(BeatmapLanguage.Japanese, "kokoro=", "心", "心=")]
        [TestCase(BeatmapLanguage.Japanese, "kyo=", "きょ", "きょ=")]
        [TestCase(BeatmapLanguage.Spanish, "corazo=n", "corazón", "corazó=n")]
        public void AHoldThatPointsAtOneCharacterIsFilledIn(BeatmapLanguage language, string typed, string original, string expected)
        {
            var (map, hit) = create(language, (typed, original));

            Assert.That(box(map, hit), Is.EqualTo(original), "not marked yet, so not shown as held");
            Assert.That(TypeBeatEditorOperations.CanFillOriginalHolds(map), Is.True);
            Assert.That(TypeBeatEditorOperations.FillOriginalHolds(map), Is.True);

            Assert.That(box(map, hit), Is.EqualTo(expected));
            Assert.That(TypeBeatEditorOperations.LineBoxText(map, hit.Line, original: false), Is.EqualTo(typed), "the typed text keeps its hold");
            Assert.That(TypeBeatEditorOperations.CanFillOriginalHolds(map), Is.False);
            Assert.That(TypeBeatEditorOperations.FillOriginalHolds(map), Is.False);
        }

        [TestCase("a=", "あぁあぁ", TestName = "A cry that could be held on any of its characters")]
        [TestCase("na=", "なぁぁぁ", TestName = "A vowel drawn out over several characters")]
        [TestCase("ko=koro", "心", TestName = "A character of several syllables held on the first")]
        public void AHoldThatDoesNotIsLeftToTheMapper(string typed, string original)
        {
            var (map, hit) = create(BeatmapLanguage.Japanese, (typed, original));

            Assert.That(TypeBeatEditorOperations.CanFillOriginalHolds(map), Is.False);
            Assert.That(TypeBeatEditorOperations.FillOriginalHolds(map), Is.False);
            Assert.That(box(map, hit), Is.EqualTo(original));
        }

        [Test]
        public void TheMapperPicksTheCharacterOfAnUnclearHold()
        {
            var (map, hit) = create(BeatmapLanguage.Japanese, ("a=", "あぁあぁ"));

            Assert.That(commit(map, hit, "あぁあ=ぁ"), Is.True);
            Assert.That(marks(hit), Is.EqualTo(new int?[] { 2 }));
            Assert.That(box(map, hit), Is.EqualTo("あぁあ=ぁ"));

            Assert.That(commit(map, hit, "あ=ぁあぁ"), Is.True);
            Assert.That(marks(hit), Is.EqualTo(new int?[] { 0 }));
            Assert.That(hit.Line.Units[0].Original, Is.EqualTo("あぁあぁ"), "the mark is never stored as text");
            Assert.That(hit.Line.Original, Is.Null.Or.EqualTo("あぁあぁ"));
        }

        [Test]
        public void AMarkWithoutAHoldInTheTypedTextIsRefused()
        {
            var (map, hit) = create(BeatmapLanguage.Russian, ("privet", "привет"), ("mi=r", "мир"));
            var before = hit.Line;

            Assert.That(commit(map, hit, "приве=т мир"), Is.False);
            Assert.That(hit.Line, Is.SameAs(before));

            Assert.That(commit(map, hit, "приве=т ми=р"), Is.False, "one of the two is refused");
            Assert.That(box(map, hit), Is.EqualTo("привет ми=р"), "and the other is kept");
        }

        [Test]
        public void AMarkOnACharacterThatTakesNoKeyIsRefused()
        {
            var (map, hit) = create(BeatmapLanguage.Russian, ("mi=r", "мир!"));

            Assert.That(commit(map, hit, "мир!="), Is.False);
            Assert.That(marks(hit), Is.EqualTo(new int?[] { null }));
        }

        [Test]
        public void AnUntouchedBoxChangesNothing()
        {
            var (map, hit) = create(BeatmapLanguage.Bulgarian, ("na", "на"), ("ka=rti=ni", "картини"));
            TypeBeatEditorOperations.FillOriginalHolds(map);
            var before = hit.Line;

            Assert.That(box(map, hit), Is.EqualTo("на ка=рти=ни"));
            TypeBeatEditorOperations.SetLineBoxText(map, hit, box(map, hit), original: true);
            Assert.That(hit.Line, Is.SameAs(before));

            Assert.That(TypeBeatEditorOperations.SetWordOriginal(map, hit, 1, TypeBeatEditorOperations.OriginalWordText(before.Units[1], "bulgarian")), Is.False);
            Assert.That(hit.Line, Is.SameAs(before));
        }

        [Test]
        public void RemovingAMarkKeepsTheTypedHold()
        {
            var (map, hit) = create(BeatmapLanguage.Bulgarian, ("ka=rti=ni", "картини"));
            TypeBeatEditorOperations.FillOriginalHolds(map);

            Assert.That(commit(map, hit, "карти=ни"), Is.True);
            Assert.That(marks(hit), Is.EqualTo(new int?[] { null, 4 }), "the mark that is left stays with its own hold");
            Assert.That(TypeBeatEditorOperations.LineBoxText(map, hit.Line, original: false), Is.EqualTo("ka=rti=ni"));

            Assert.That(commit(map, hit, "картини"), Is.True);
            Assert.That(marks(hit), Is.EqualTo(new int?[] { null, null }));
        }

        [Test]
        public void AWordWithoutAnOriginalIsMarkedOnItsOwnHeldLetter()
        {
            var (map, hit) = create(BeatmapLanguage.Russian, ("lo=ve", null), ("mir", "мир"));

            Assert.That(box(map, hit), Is.EqualTo("love мир"));
            Assert.That(commit(map, hit, "l=ove мир"), Is.False, "it is not the held one");
            Assert.That(marks(hit), Is.EqualTo(new int?[] { null }));
            Assert.That(commit(map, hit, "lo=ve мир"), Is.True);
            Assert.That(marks(hit), Is.EqualTo(new int?[] { 1 }));
            Assert.That(box(map, hit), Is.EqualTo("lo=ve мир"));
        }

        [Test]
        public void AnEqualsSignOfTheLyricStaysText()
        {
            var (map, hit) = create(BeatmapLanguage.Russian, ("mi=r", "мир"));

            commit(map, hit, @"мир\=");
            Assert.That(marks(hit), Is.EqualTo(new int?[] { null }));
            Assert.That(box(map, hit), Is.EqualTo(@"мир\="));
            Assert.That(Typeability.ToPlain(hit.Line.Original ?? hit.Line.Units[0].Original!), Is.EqualTo("мир="));
        }

        [Test]
        public void AnAccentTypedApartIsHeldWithItsLetter()
        {
            string original = "corazo\u0301n";
            var (map, hit) = create(BeatmapLanguage.Spanish, ("corazo=n", original));
            TypeBeatEditorOperations.FillOriginalHolds(map);

            Assert.That(marks(hit), Is.EqualTo(new int?[] { 5 }));
            Assert.That(box(map, hit), Is.EqualTo("corazo\u0301=n"));
            var before = hit.Line;
            TypeBeatEditorOperations.SetLineBoxText(map, hit, box(map, hit), original: true);
            Assert.That(hit.Line, Is.SameAs(before));
            Assert.That(held(play(hit.Line, BeatmapLanguage.Spanish)), Is.EqualTo("ó"));
        }

        [Test]
        public void SplittingAndMergingAWordKeepsItsMarks()
        {
            var (map, hit) = create(BeatmapLanguage.Bulgarian, ("kartini", "картини"));
            Assert.That(TypeBeatEditorOperations.SetLineBoxText(map, hit, "kar|tini", original: false), Is.True);
            Assert.That(TypeBeatEditorOperations.AddHold(map, hit, 0, 1, 0), Is.Not.Null);
            Assert.That(TypeBeatEditorOperations.AddHold(map, hit, 0, 4, 0), Is.Not.Null);
            TypeBeatEditorOperations.FillOriginalHolds(map);
            Assert.That(box(map, hit), Is.EqualTo("ка=р|ти=ни"));

            Assert.That(TypeBeatEditorOperations.SplitWord(map, hit, 0, 0), Is.True);
            Assert.That(hit.Line.Units.Select(u => u.Original), Is.EqualTo(new[] { "кар", "тини" }));
            Assert.That(marks(hit), Is.EqualTo(new int?[] { 1, 1 }));

            Assert.That(TypeBeatEditorOperations.MergeWords(map, hit, 0), Is.True);
            Assert.That(marks(hit), Is.EqualTo(new int?[] { 1, 4 }));
        }

        [Test]
        public void CorrectingTheTypedSpellingKeepsTheMark()
        {
            var (map, hit) = create(BeatmapLanguage.Russian, ("lyublyu=", "люблю"));
            TypeBeatEditorOperations.FillOriginalHolds(map);

            Assert.That(TypeBeatEditorOperations.SetLineBoxText(map, hit, "liubliu=", original: false), Is.True);
            Assert.That(hit.Line.RawText, Is.EqualTo("liubliu"));
            Assert.That(marks(hit), Is.EqualTo(new int?[] { 4 }));
        }

        [Test]
        public void AnotherOriginalDropsTheMarks()
        {
            var (map, hit) = create(BeatmapLanguage.Russian, ("mi=r", "мир"));
            TypeBeatEditorOperations.FillOriginalHolds(map);

            Assert.That(TypeBeatEditorOperations.SetLineOriginal(map, hit, "свет"), Is.True);
            Assert.That(marks(hit), Is.EqualTo(new int?[] { null }));
        }

        [Test]
        public void TheHeldCharactersAreLitInTheRestingLine()
        {
            var (map, hit) = create(BeatmapLanguage.Bulgarian, ("na", "на"), ("kartini=", "картини"));
            TypeBeatEditorOperations.FillOriginalHolds(map);

            Assert.That(TypeBeatEditorOperations.OriginalHeldChars(hit.Line).Select(w => string.Concat(w.Select(h => h ? '1' : '0'))),
                Is.EqualTo(new[] { "00", "0000001" }));
        }

        #endregion

        #region Saved

        [Test]
        public void AMarkIsSavedAndKeepsTheRank()
        {
            var (map, hit) = create(BeatmapLanguage.Bulgarian, ("kartini=", "картини"));
            string before = OriginalTextFormatTest.Encode(map);
            TypeBeatEditorOperations.FillOriginalHolds(map);
            string after = OriginalTextFormatTest.Encode(map);
            var loaded = OriginalTextFormatTest.Decode(after).HitObjects.OfType<TypeBeatHitObject>().Single();

            Assert.Multiple(() =>
            {
                Assert.That(after, Is.Not.EqualTo(before));
                Assert.That(before, Does.Not.Contain("original_char"), "a map without marks is written as it always was");
                Assert.That(loaded.Line.Units[0].Objects, Is.EqualTo(hit.Line.Units[0].Objects));
                Assert.That(new TypeBeatRuleset().NativeEncodingsEquivalentForStatus(before, after), Is.True);
                Assert.That(new TypeBeatRuleset().NativeEncodingsEquivalentForStatus(before, after.Replace("\"char\":6", "\"char\":5")), Is.False, "the hold itself still counts");
            });
        }

        [Test]
        public void AMarkNoPlayCouldHonourKeepsTheMapFromBeingSubmitted()
        {
            var (map, hit) = create(BeatmapLanguage.Bulgarian, ("kartini=", "картини!"));
            TypeBeatEditorOperations.FillOriginalHolds(map);
            Assert.That(WordObjectsSubmission.Refusal(map), Is.Null);

            var unit = hit.Line.Units[0];
            hit.Line = TypeBeatEditorOperations.Timed(hit.Line, hit.Line.StartTime, hit.Line.EndTime, hit.Line.SingEndTime,
                new[] { unit.WithObjects(new WordObjects { Holds = unit.Objects.Holds.Select(h => h with { OriginalChar = 7 }).ToArray() }) }, hit.Line.BackingVocals);
            Assert.That(WordObjectsSubmission.Refusal(map), Is.Not.Null);
        }

        #endregion

        #region Under Polyglot

        [Test]
        public void AnUnmarkedHoldIsAPlainPress()
        {
            var (_, hit) = create(BeatmapLanguage.Bulgarian, ("kartini=", "картини"));
            var line = play(hit.Line, BeatmapLanguage.Bulgarian);

            Assert.That(held(line), Is.Empty);
            Assert.That(rated(hit.Line, BeatmapLanguage.Bulgarian), Is.EqualTo(rated(withoutHolds(hit.Line), BeatmapLanguage.Bulgarian)));
        }

        [TestCase(BeatmapLanguage.Bulgarian, "kartini=", "картини", "и")]
        [TestCase(BeatmapLanguage.Bulgarian, "ka=rti=ni", "картини", "аи")]
        [TestCase(BeatmapLanguage.Russian, "ya=", "я", "я")]
        [TestCase(BeatmapLanguage.Russian, "pros=to", "просто", "с")]
        [TestCase(BeatmapLanguage.Japanese, "sora=", "空", "空")]
        [TestCase(BeatmapLanguage.Japanese, "so=ra", "そら", "そ")]
        [TestCase(BeatmapLanguage.Japanese, "utawan=", "歌わん", "ん")]
        public void AMarkedHoldIsPlayedAtTheTypedHoldsTimes(BeatmapLanguage language, string typed, string original, string expected)
        {
            var (map, hit) = create(language, (typed, original));
            TypeBeatEditorOperations.FillOriginalHolds(map);
            var line = play(hit.Line, language);
            var holds = hit.Line.Units[0].Objects.Holds;
            var cells = line.Cells.Where(c => c.HoldEnd != null).ToArray();

            Assert.That(held(line), Is.EqualTo(expected));
            Assert.That(cells.Select(c => c.HoldEnd!.Value), Is.EqualTo(holds.Select(h => h.EndTime)).Within(1e-6));
            Assert.That(cells.Select(c => c.HoldKeyTime ?? c.HoldStart!.Value), Is.EqualTo(holds.Select(h => h.StartTime)).Within(1e-6));
            Assert.That(line.Cells.Select(c => c.TargetTime), Is.Ordered);
        }

        /// <summary>The characters before the held one are more than the letters before the hold, so they are not all sung before it.</summary>
        [Test]
        public void ADrawnOutVowelKeepsItsSpacing()
        {
            var (map, hit) = create(BeatmapLanguage.Japanese, ("na=", "なぁぁぁ"));
            Assert.That(commit(map, hit, "なぁぁぁ="), Is.True);

            var line = play(hit.Line, BeatmapLanguage.Japanese);
            Assert.That(line.Cells.Select(c => c.HoldEnd != null), Is.EqualTo(new[] { false, false, false, true }));
            Assert.That(line.Cells.Select(c => c.TargetTime), Is.EqualTo(play(withoutHolds(hit.Line), BeatmapLanguage.Japanese).Cells.Select(c => c.TargetTime)).Within(1e-6));
        }

        [Test]
        public void AHangulBlockIsHeldOnItsVowel()
        {
            var (map, hit) = create(BeatmapLanguage.Korean, ("sara=ng", "사랑"));
            TypeBeatEditorOperations.FillOriginalHolds(map);
            var line = play(hit.Line, BeatmapLanguage.Korean);

            Assert.That(line.Cells.Select(c => c.Expected), Is.EqualTo("ㅅㅏㄹㅏㅇ"));
            Assert.That(line.Cells.Select(c => c.HoldEnd != null), Is.EqualTo(new[] { false, false, false, true, false }));
            Assert.That(line.Cells[3].HoldStart, Is.EqualTo(hit.Line.Units[0].Objects.Holds[0].StartTime).Within(1e-6));
        }

        [TestCase(BeatmapLanguage.Bulgarian, "na", "на", "ka=rti=ni", "картини")]
        [TestCase(BeatmapLanguage.Russian, "moya", "моя", "lyublyu=", "люблю")]
        [TestCase(BeatmapLanguage.Other, "s", "σ", "agapi=", "αγάπη")]
        [TestCase(BeatmapLanguage.Korean, "ga", "가", "sara=ng", "사랑")]
        [TestCase(BeatmapLanguage.Japanese, "ao", "青", "so=ra=", "そら")]
        [TestCase(BeatmapLanguage.Japanese, "utawan=", "歌わん", "kokoro=", "心")]
        [TestCase(BeatmapLanguage.Japanese, "utawan=", "歌わん", "da=", "だ")]
        [TestCase(BeatmapLanguage.Japanese, "utawan=", "歌わん", "na=", "な")]
        [TestCase(BeatmapLanguage.Japanese, "utawan=", "歌わん", "yo=", "よ")]
        [TestCase(BeatmapLanguage.Japanese, "hon=", "本", "ni=", "に")]
        [TestCase(BeatmapLanguage.Japanese, "shi=", "し", "kyo=", "きょ")]
        public void AutoplayPlaysMarkedHoldsPerfectly(BeatmapLanguage language, string firstTyped, string firstOriginal, string secondTyped, string secondOriginal)
        {
            var (editor, hit) = create(language, (firstTyped, firstOriginal), (secondTyped, secondOriginal));
            TypeBeatEditorOperations.FillOriginalHolds(editor);
            int holds = hit.Line.Units.Sum(u => u.Objects.Holds.Count);
            Assert.That(marks(hit), Has.None.Null, "the premise");

            var map = playable(hit.Line, language);
            var replay = new TypeBeatAutoGenerator(map, authoredSyllablesOnly: true, alignSubdivisionTargets: true).Generate();
            var account = TypeBeatReplayScorer.Score(map, polyglot_mods, replay, TypoRule.Deferred, ComboRestoreRule.OnFix);
            var plain = playable(withoutHolds(hit.Line), language);
            var plainAccount = TypeBeatReplayScorer.Score(plain, polyglot_mods,
                new TypeBeatAutoGenerator(plain, authoredSyllablesOnly: true, alignSubdivisionTargets: true).Generate(), TypoRule.Deferred, ComboRestoreRule.OnFix);

            Assert.Multiple(() =>
            {
                Assert.That(account.Accuracy, Is.EqualTo(1));
                Assert.That(account.Statistics[HitResult.Great], Is.EqualTo(account.MaximumStatistics[HitResult.Great]));
                Assert.That(account.MaxCombo, Is.EqualTo(plainAccount.MaxCombo + holds), "each end counts once");
            });
        }

        [Test]
        public void LettingGoEarlyCostsTheEndOfTheHold()
        {
            var (editor, hit) = create(BeatmapLanguage.Russian, ("mi=", "ми"));
            TypeBeatEditorOperations.FillOriginalHolds(editor);
            var hold = hit.Line.Units[0].Objects.Holds[0];
            var engine = engineFor(hit.Line, BeatmapLanguage.Russian);
            var tails = new List<HoldTailJudgement>();
            engine.HoldTailJudged += t => tails.Add(t);

            engine.Update(1000);
            Assert.That(engine.ProcessKey('м', 1000), Is.True);
            engine.Update(hold.StartTime);
            Assert.That(engine.ProcessKey('и', hold.StartTime), Is.True);
            Assert.That(engine.ActiveHold, Is.Not.Null);
            Assert.That(engine.ProcessRelease(hold.StartTime + 1), Is.True);
            Assert.That(tails.Single().Type, Is.Not.EqualTo(JudgementType.Great));
        }

        /// <summary>A held ん is held on its first n, and the second one the reading allows does not end it or count as a mistake.</summary>
        [TestCase("n")]
        [TestCase("nn")]
        public void AHeldNasalIsHeldOnItsFirstN(string ending)
        {
            var (editor, hit) = create(BeatmapLanguage.Japanese, ("hon=", "ほん"), ("da", "だ"));
            TypeBeatEditorOperations.FillOriginalHolds(editor);
            var engine = engineFor(hit.Line, BeatmapLanguage.Japanese);
            var hold = hit.Line.Units[0].Objects.Holds[0];
            var nasal = engine.Lines[0].Cells[1];

            engine.Update(1000);
            Assert.That(engine.ProcessKey('h', 1000), Is.True);
            Assert.That(engine.ProcessKey('o', 1050), Is.True);
            engine.Update(hold.StartTime);
            engine.ProcessKey('n', hold.StartTime);
            Assert.That(nasal.State, Is.EqualTo(CellState.Correct));
            Assert.That(engine.ActiveHold, Is.Not.Null);

            engine.Update(hold.EndTime);
            engine.ProcessRelease(hold.EndTime);

            if (ending == "nn")
                engine.ProcessKey('n', hold.EndTime + 5);

            engine.Update(3000);
            Assert.That(engine.ProcessKey('d', 3000), Is.True);
            Assert.That(engine.ProcessKey('a', 3050), Is.True);
            Assert.That(engine.BuildResults().Counts.GetValueOrDefault(JudgementType.Miss), Is.Zero);
            Assert.That(engine.Lines[0].Cells.All(c => c.State == CellState.Correct), Is.True);
        }

        [TestCase(BeatmapLanguage.Bulgarian, "kartini=", "картини")]
        [TestCase(BeatmapLanguage.Japanese, "sora=", "空")]
        public void AMarkedHoldIsRated(BeatmapLanguage language, string typed, string original)
        {
            var (map, hit) = create(language, (typed, original), ("na", language == BeatmapLanguage.Japanese ? "な" : "на"));
            double without = rated(hit.Line, language);
            TypeBeatEditorOperations.FillOriginalHolds(map);

            Assert.That(PolyglotDifficulty.LinesFor(new[] { hit.Line }, polyglot_mods, language.ToCanonicalName()).Single().Units.Sum(u => u.Objects.Holds.Count), Is.EqualTo(1));
            Assert.That(rated(hit.Line, language), Is.Not.EqualTo(without));
            Assert.That(LyricDifficulty.Compute(new[] { hit.Line }), Is.EqualTo(LyricDifficulty.Compute(new[] { unmarked(hit.Line) })), "without the mod nothing changes");
        }

        #endregion

        /// <summary>
        /// A line of words two seconds long each, one after another, with a hold wherever the typed text has a '='.
        /// </summary>
        private static (EditorBeatmap Map, TypeBeatHitObject Hit) create(BeatmapLanguage language, params (string Typed, string? Original)[] words)
        {
            var units = words.Select((w, i) => new TimedUnit
            {
                Text = w.Typed.Replace("=", string.Empty), Original = w.Original, StartTime = 1000 + 2000 * i, EndTime = 2900 + 2000 * i, Source = TimingSource.Explicit,
            }).ToArray();
            double end = units[^1].EndTime;

            var map = OriginalTextFormatTest.BuildBeatmap(new[]
            {
                new LyricLine { RawText = string.Join(' ', units.Select(u => u.Text)), Original = string.Join(' ', units.Select(u => u.Original ?? u.Text)), StartTime = 1000, EndTime = end + 2000, SingEndTime = end, Units = units },
            });
            map.Metadata.Language = language;

            var editor = new EditorBeatmap(map);
            var hit = editor.HitObjects.OfType<TypeBeatHitObject>().Single();

            for (int i = 0; i < words.Length; i++)
            {
                int marks = 0;

                for (int c = 0; c < words[i].Typed.Length; c++)
                {
                    if (words[i].Typed[c] == '=')
                        Assert.That(TypeBeatEditorOperations.AddHold(editor, hit, i, c - 1 - marks++, 0), Is.Not.Null, $"no room for the hold in {words[i].Typed}");
                }
            }

            return (editor, hit);
        }

        private static string box(EditorBeatmap map, TypeBeatHitObject hit) => TypeBeatEditorOperations.LineBoxText(map, hit.Line, original: true);

        /// <summary>Commits the box of the original view. Returns whether every mark was taken.</summary>
        private static bool commit(EditorBeatmap map, TypeBeatHitObject hit, string text)
        {
            bool refused = false;
            TypeBeatEditorOperations.SetLineBoxText(map, hit, text, original: true, () => refused = true);
            return !refused;
        }

        private static IEnumerable<int?> marks(TypeBeatHitObject hit) => hit.Line.Units.SelectMany(u => u.Objects.Holds.Select(h => h.OriginalChar)).ToArray();

        private static TypingLine play(LyricLine line, BeatmapLanguage language)
            => TypingLine.ForMods(line, false, true, language.ToCanonicalName(), alignSubdivisionTargets: true, japaneseCharacterTiming: true);

        private static string held(TypingLine line) => string.Concat(line.Cells.Where(c => c.HoldEnd != null).Select(c => c.Expected));

        private static double rated(LyricLine line, BeatmapLanguage language)
            => LyricDifficulty.Compute(PolyglotDifficulty.LinesFor(new[] { line }, polyglot_mods, language.ToCanonicalName()));

        private static LyricLine withObjects(LyricLine line, Func<WordObjects, WordObjects> change)
            => TypeBeatEditorOperations.Timed(line, line.StartTime, line.EndTime, line.SingEndTime, line.Units.Select(u => u.WithObjects(change(u.Objects))).ToArray(), line.BackingVocals);

        private static LyricLine withoutHolds(LyricLine line) => withObjects(line, _ => WordObjects.None);

        private static LyricLine unmarked(LyricLine line) => withObjects(line, o => o.WithoutOriginalMarks());

        private static TypeBeatBeatmap playable(LyricLine line, BeatmapLanguage language)
        {
            var map = new TypeBeatBeatmap();
            map.BeatmapInfo.Metadata.Language = language;
            map.HitObjects.Add(new TypeBeatHitObject { StartTime = line.StartTime, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word });
            new TypeBeatModPolyglot().ApplyToBeatmap(map);

            foreach (var hitObject in map.HitObjects)
                hitObject.ApplyDefaults(new ControlPointInfo(), new BeatmapDifficulty(), CancellationToken.None);

            return map;
        }

        private static TypingEngine engineFor(LyricLine line, BeatmapLanguage language) => new TypingEngine(new LyricBeatmap
        {
            Metadata = new LyricBeatmapMetadata { Artist = "A", Title = "T", FolderPath = string.Empty, AudioFileName = "a.mp3" },
            Lines = new[] { line },
            Granularity = TimingGranularity.Word,
        }, literate: false, polyglot: true, polyglotLanguage: language.ToCanonicalName()) { AllowWrongInput = true };
    }
}

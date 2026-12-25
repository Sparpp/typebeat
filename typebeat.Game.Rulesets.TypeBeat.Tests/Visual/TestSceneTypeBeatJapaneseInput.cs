// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework;
using osu.Framework.Input;
using osu.Framework.Testing;
using osuTK.Graphics;
using osuTK.Input;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Scoring;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public partial class TestSceneTypeBeatJapaneseInput : PlayerTestScene
    {
        protected override bool HasCustomSteps => true;
        protected override Ruleset CreatePlayerRuleset() => new TypeBeatRuleset();
        private TypeBeatPlayfield playfield => (TypeBeatPlayfield)Player.DrawableRuleset.Playfield;
        private TypingEngine engine => playfield.Engine;
        private LyricStage stage => Player.ChildrenOfType<LyricStage>().Single();
        private LyricLineDisplay display => stage.DisplayAt(0)!;
        private LyricLine? testLine;
        private LyricLine? nextTestLine;
        private EmulatedTextInput os => ((KeycapManualInputManager)InputManager).TextInput;
        private TypeBeatRulesetConfigManager config => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;
        /// <summary>The recorded engine frames; the key frames (KEY_DOWN, KEY_UP) record the keyboard and are TestSceneTypeBeatReplayRecording's.</summary>
        private List<TypeBeatReplayFrame> frames => Player.GameplayState.Score.Replay.Frames.OfType<TypeBeatReplayFrame>().Where(f => !f.IsKeyEvent).ToList();
        private OsuSpriteText ruby(string text) => display.ChildrenOfType<OsuSpriteText>().Single(t => t.Text.ToString() == text);

        /// <summary>Whether the romaji guide is centred under the same characters as the furigana <paramref name="reading"/> is over.</summary>
        private bool guideUnder(string reading) => Math.Abs(stage.JapaneseRomajiGuideScreenCentreX - ruby(reading).ScreenSpaceDrawQuad.Centre.X) < 1.5f;

        public override void SetUpSteps()
        {
            AddStep("reset lyric fixture", () => { testLine = null; nextTestLine = null; });
            AddStep("word skipping off", () => config.SetValue(TypeBeatRulesetSetting.SpaceSkipsWord, false));
            AddStep("manual newlines off", () => config.SetValue(TypeBeatRulesetSetting.ManualNewlines, false));
            base.SetUpSteps();
        }

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };
            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Language = BeatmapLanguage.Japanese;
            var line = testLine ?? new LyricLine
            {
                RawText = "tsukitotenshi", Original = "月と天使",
                StartTime = 0, EndTime = 600000, SingEndTime = 300000,
                Units = new[] { new TimedUnit { Text = "tsukitotenshi", Original = "月と天使", StartTime = 0, EndTime = 300000 } },
            };
            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = 0, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word });
            if (nextTestLine != null)
                beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = 0, LineIndex = 1, Line = nextTestLine, Granularity = TimingGranularity.Word });
            return beatmap;
        }

        [TestCase("tuki", "tensi")]
        [TestCase("tsuki", "tennshi")]
        public void TestRomajiTypesJapaneseWithoutImeSubmission(string moon, string angel)
        {
            load();
            AddAssert("Japanese input uses Code with IME disabled", () => os.ActiveProperties,
                () => Is.EqualTo(new TextInputProperties(TextInputType.Code, AllowIme: false)));
            AddAssert("furigana is present", () => ruby("つき").IsLoaded && ruby("てんし").IsLoaded);
            AddUntilStep("the mapper's romaji is shown before the first key", () => stage.JapaneseRomajiGuide == (string.Empty, "tsuki"));
            AddUntilStep("the guide is centred under 月, like its furigana", () => guideUnder("つき"));
            press("t");
            AddUntilStep("typed and remaining romaji are shown apart", () => engine.JapanesePending == "t" && stage.JapaneseRomajiGuide == ("t", "suki"));
            AddUntilStep("it stays centred under 月 while typing", () => guideUnder("つき"));
            press(moon[1..2]);
            AddUntilStep("the guide follows the player's spelling", () => stage.JapaneseRomajiGuide == (moon[..2], moon == "tuki" ? "ki" : "uki"));
            press(moon[2..]);
            AddUntilStep("the next character's romaji is shown", () => stage.JapaneseRomajiGuide == (string.Empty, "to"));
            AddAssert("月 converted without enter", () => engine.CaretIndex == 1 && engine.Lines[0].Cells[0].State == CellState.Correct);
            press("to");
            AddUntilStep("天's romaji is shown", () => stage.JapaneseRomajiGuide, () => Is.EqualTo((string.Empty, "ten")));
            AddUntilStep("the guide moved to sit centred under 天", () => Math.Abs(stage.JapaneseRomajiGuideScreenCentreX - display.CellScreenPosition(2).X) < 1.5f);
            press(angel);
            AddAssert("whole Japanese line typed correctly", () => engine.Lines[0].Cells.All(c => c.State == CellState.Correct) && engine.Mistypes == 0);
            AddAssert("replay enables romaji input", () => frames.Single(f => f.IsConfigExtended).JapaneseRomajiInput);
            AddAssert("the Japanese alignment header precedes the exact romaji typed",
                () => new string(frames.Where(f => !f.IsConfig && !f.IsConfigExtended && !f.IsConfigThird).Select(f => f.Character).ToArray()),
                () => Is.EqualTo(TypeBeatReplayFrame.JAPANESE_ALIGNMENT + moon + "to" + angel));
            AddAssert("legacy replay reproduces the play", reDerivedMatchesLive);
        }

        [Test]
        public void TestRomajiGuideFollowsTheTextColour()
        {
            load();
            AddUntilStep("the guide is shown", () => stage.JapaneseRomajiGuide == (string.Empty, "tsuki"));
            AddAssert("it wears the default lyric colours", () => stage.JapaneseRomajiGuideColours,
                () => Is.EqualTo(guideColoursFor(OsuConfigManager.DEFAULT_GAMEPLAY_TEXT_COLOUR)));
            AddStep("pick an orange text colour", () => LocalConfig.SetValue(OsuSetting.GameplayTextColour, "#ff8000"));
            AddUntilStep("the guide repaints in it at once", () => stage.JapaneseRomajiGuideColours == guideColoursFor("#ff8000"));
            AddStep("restore the text colour", () => LocalConfig.SetValue(OsuSetting.GameplayTextColour, OsuConfigManager.DEFAULT_GAMEPLAY_TEXT_COLOUR));
        }

        private static (Color4 Typed, Color4 Remaining) guideColoursFor(string setting)
        {
            var colours = LyricTextColours.For(OsuConfigManager.ParseGameplayTextColour(setting));
            return (colours.Typed, colours.Untyped);
        }

        [Test]
        public void TestRetypeUpgradesExistingScoreWithoutExtraCombo()
        {
            load();
            AddStep("complete moon with one early input", () =>
            {
                double target = engine.Lines[0].Cells[0].TargetTime;
                engine.ProcessKey('t', target - 400);
                foreach (char key in "uki")
                    engine.ProcessKey(key, target);
            });
            AddAssert("one Meh and three Greats were scored", () => Player.GameplayState.ScoreProcessor.Statistics.GetValueOrDefault(HitResult.Meh) == 1
                && Player.GameplayState.ScoreProcessor.Statistics.GetValueOrDefault(HitResult.Great) == 3);
            AddStep("erase and retype moon in time", () =>
            {
                engine.ProcessBackspace();
                double target = engine.Lines[0].Cells[0].TargetTime;
                foreach (char key in "tuki")
                    engine.ProcessKey(key, target);
            });
            AddAssert("existing score upgraded to four Greats", () => Player.GameplayState.ScoreProcessor.Accuracy.Value == 1
                && Player.GameplayState.ScoreProcessor.Statistics.GetValueOrDefault(HitResult.Meh) == 0
                && Player.GameplayState.ScoreProcessor.Statistics.GetValueOrDefault(HitResult.Great) == 4
                && Player.GameplayState.ScoreProcessor.Combo.Value == 4 && engine.Combo == 4);
            AddStep("erase and retype moon late", () =>
            {
                engine.ProcessBackspace();
                double target = engine.Lines[0].Cells[0].TargetTime;
                foreach (char key in "tuki")
                    engine.ProcessKey(key, target + 1000);
            });
            AddAssert("Greats and combo are retained", () => Player.GameplayState.ScoreProcessor.Accuracy.Value == 1
                && Player.GameplayState.ScoreProcessor.Statistics.GetValueOrDefault(HitResult.Great) == 4
                && Player.GameplayState.ScoreProcessor.Combo.Value == 4);
        }

        /// <summary>
        /// A number read together with a kanji is one cell typed by its reading or as the digit, with one result. It used to get a second
        /// one for the reading's end, which its object does not take: that threw, and the play never finished.
        /// </summary>
        [TestCase("8月", "hachigatsu", "hachigatsu")]
        [TestCase("8月", "hachigatsu", "8gatsu")]
        [TestCase("1番", "ichiban", "ichibann")]
        [TestCase("17才", "juunanasai", "juunanasai")]
        public void TestANumberReadInJapaneseFinishesThePlay(string original, string romaji, string input)
        {
            AddStep($"{original} read as {romaji}", () => testLine = new LyricLine
            {
                RawText = romaji, Original = original, StartTime = 0, EndTime = 9000, SingEndTime = 8000,
                Units = new[] { new TimedUnit { Text = romaji, Original = original, StartTime = 0, EndTime = 8000 } },
            });
            load();
            press(input);
            AddAssert("typed without a mistake", () => engine.Mistypes == 0 && engine.Lines[0].Cells.All(c => c.State == CellState.Correct));
            AddStep("on to the end of the line", () => Player.GameplayClockContainer.Seek(9000));
            AddUntilStep("the play finishes", () => Player.GameplayState.ScoreProcessor.HasCompleted.Value);
            AddAssert("every judgement of the map was given once", () => judged(Player.GameplayState.ScoreProcessor.Statistics),
                () => Is.EqualTo(judged(Player.GameplayState.ScoreProcessor.MaximumStatistics)));
            AddAssert("legacy replay reproduces the play", reDerivedMatchesLive);

            static int judged(IReadOnlyDictionary<HitResult, int> statistics) => statistics.Where(s => s.Key.IsScorable()).Sum(s => s.Value);
        }

        [TestCase("kyou")]
        [TestCase("きょう")]
        public void TestASyllableIsTypedOnOneCharacter(string typed)
        {
            AddStep("今日", () => testLine = new LyricLine
            {
                RawText = "kyou", Original = "今日", StartTime = 0, EndTime = 600000, SingEndTime = 300000,
                Units = new[] { new TimedUnit { Text = "kyou", Original = "今日", StartTime = 0, EndTime = 300000 } },
            });
            load();
            input(typed);
            AddAssert("typed without a mistake", () => engine.Mistypes == 0 && engine.Lines[0].Cells.All(c => c.State == CellState.Correct));
            AddAssert("the replay says how the word was divided", () => frames.Count(f => f.JapaneseWholeSyllables) == 1);
            AddAssert("legacy replay reproduces the play", reDerivedMatchesLive);
        }

        [TestCase("tuki", 4)]
        [TestCase("tsuki", 5)]
        public void TestCompletedCharacterCommitsInputGradesAndMinimumComboTogether(string input, int grades)
        {
            AddStep("use a single kanji", () => testLine = new LyricLine
            {
                RawText = "tsuki", Original = "月", StartTime = 0, EndTime = 600000, SingEndTime = 300000,
                Units = new[] { new TimedUnit { Text = "tsuki", Original = "月", StartTime = 0, EndTime = 300000 } },
            });
            load();
            AddAssert("map maximum uses the minimum romaji", () => Player.GameplayState.ScoreProcessor.MaximumCombo == 4);
            press(input[..^1]);
            AddAssert("pending keys have no grades or combo", () => engine.Combo == 0
                && Player.GameplayState.ScoreProcessor.Combo.Value == 0
                && Player.GameplayState.ScoreProcessor.Statistics.Where(p => p.Key.AffectsAccuracy()).Sum(p => p.Value) == 0);
            press(input[^1..]);
            AddAssert("completion commits every input grade with fixed combo", () => engine.Combo == 4
                && Player.GameplayState.ScoreProcessor.Combo.Value == 4
                && Player.GameplayState.ScoreProcessor.Statistics.Where(p => p.Key.AffectsAccuracy()).Sum(p => p.Value) == grades);
            AddAssert("new scoring is recorded and replays exactly", () => frames.Single(f => f.IsConfigExtended).JapaneseInputScoring && reDerivedMatchesLive());
        }

        [Test]
        public void TestKanaLayoutCommitsOneGradeWithMinimumRomajiCombo()
        {
            AddStep("use kana with a two-key romaji reading", () => testLine = new LyricLine
            {
                RawText = "shi", Original = "し", StartTime = 0, EndTime = 600000, SingEndTime = 300000,
                Units = new[] { new TimedUnit { Text = "shi", Original = "し", StartTime = 0, EndTime = 300000 } },
            });
            load();
            AddStep("type the kana layout's character", () =>
            {
                os.CommitOnNextPress("し");
                InputManager.Key(Key.D);
            });
            AddUntilStep("kana has one grade and two combo", () => engine.Combo == 2
                && Player.GameplayState.ScoreProcessor.Combo.Value == 2
                && Player.GameplayState.ScoreProcessor.Statistics.Where(p => p.Key.AffectsAccuracy()).Sum(p => p.Value) == 1);
            AddAssert("direct kana replays exactly", reDerivedMatchesLive);
        }

        [TestCase("つ", "き")]
        [TestCase("tu", "ki")]
        public void TestFuriganaHighlightsEachCompletedKana(string first, string rest)
        {
            load();
            AddAssert("reading starts dim", () => ruby("つき").Colour == TypeBeatStyle.UntypedChar);
            input(first);
            AddUntilStep("only the first kana is bright", () => engine.JapanesePendingKanaCount == 1
                && display.ChildrenOfType<OsuSpriteText>().Any(t => t.Text.ToString() == "つ" && t.Colour == TypeBeatStyle.TypedChar)
                && ruby("つき").Colour == TypeBeatStyle.UntypedChar);
            AddAssert("partial reading has no score or combo", () => engine.Combo == 0
                && Player.GameplayState.ScoreProcessor.Statistics.Where(p => p.Key.AffectsAccuracy()).Sum(p => p.Value) == 0);
            AddStep("erase pending input", () => InputManager.Key(Key.BackSpace));
            AddUntilStep("erased kana is dim again", () => engine.JapanesePendingKanaCount == 0
                && !display.ChildrenOfType<OsuSpriteText>().Any(t => t.Text.ToString() == "つ"));
            input(first.Length == 1 ? first : "u");
            input(rest);
            AddUntilStep("completed kanji and reading are bright", () => engine.CaretIndex == 1
                && ruby("つき").Colour == TypeBeatStyle.TypedChar);
            AddAssert("completion awards the fixed romaji combo", () => engine.Combo == 4);
            AddAssert("kana progress and completion replay exactly", () => frames.Single(f => f.IsConfigExtended).JapaneseKanaInput && reDerivedMatchesLive());
        }

        private void input(string text)
        {
            foreach (char c in text)
            {
                if (c <= 127)
                    press(c.ToString());
                else
                    AddStep($"type kana {c}", () =>
                    {
                        os.CommitOnNextPress(c.ToString());
                        InputManager.Key(Key.A);
                    });
            }
        }

        [Test]
        public void TestJapaneseCharactersUseMatchingRomanisedSubdivisions()
        {
            AddStep("use a subdivided kana word", () => testLine = new LyricLine
            {
                RawText = "konnichiha", Original = "こんにちは", StartTime = 0, EndTime = 600000, SingEndTime = 300000,
                Units = new[]
                {
                    new TimedUnit
                    {
                        Text = "konnichiha", Original = "こんにちは", StartTime = 0, EndTime = 300000,
                        SyllableBoundaries = new[] { 100.0, 200, 300 }, SyllableSplits = new[] { 3, 5, 8 },
                    },
                },
            });
            load();
            AddAssert("matching subdivisions anchor Japanese characters", () => engine.Lines[0].Cells.Select(c => c.TargetTime).SequenceEqual(new[] { 0d, 50, 100, 200, 300 }));
            press("konnichiha");
            AddAssert("all kana typed correctly", () => engine.Lines[0].Cells.All(c => c.State == CellState.Correct) && engine.Mistypes == 0);
            AddAssert("the recorder stores the word timing rule", () => frames.Single(f => f.IsConfigExtended).JapaneseCharacterTiming);
            AddAssert("the recorded timing and score replay exactly", reDerivedMatchesLive);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestKanaAndWordSeamsThroughGameplayAndReplay(bool originalSpaces)
        {
            AddStep("use mixed kanji and kana word originals", () => testLine = new LyricLine
            {
                RawText = "tsuki to tenshi", Original = originalSpaces ? "月 と テンシ" : null,
                StartTime = 0, EndTime = 600000, SingEndTime = 300000,
                Units = new[]
                {
                    new TimedUnit { Text = "tsuki", Original = "月", StartTime = 0, EndTime = 100000 },
                    new TimedUnit { Text = "to", Original = "と", StartTime = 100000, EndTime = 200000 },
                    new TimedUnit { Text = "tenshi", Original = "テンシ", StartTime = 200000, EndTime = 300000 },
                },
            });
            load();
            AddAssert("original spaces are joined too", () => engine.Lines[0].DisplayText == "月とテンシ");
            AddAssert("scoring objects use the same cell stream", () => Player.GameplayState.Beatmap.HitObjects.OfType<TypeBeatHitObject>().Single().NestedHitObjects.OfType<TypeBeatCharObject>().Count()
                == engine.Lines[0].Cells.Sum(c => c.IsTypeable ? c.EndTargetTime.HasValue ? 2 : 1 : 0));
            press("tuki");
            press("to");
            press("tennshi");
            AddAssert("kanji, hiragana and katakana are correct", () => engine.Lines[0].Cells.All(c => c.State == CellState.Correct) && engine.Mistypes == 0);
            AddAssert("spaced or unspaced originals replay exactly", reDerivedMatchesLive);
        }

        [TestCase("typing")]
        [TestCase("space")]
        [TestCase("enter")]
        public void TestRepeatedTenWithManualNewlinesAndWordSkipping(string confirmation)
        {
            AddStep("manual newlines and word skipping on", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.ManualNewlines, true);
                config.SetValue(TypeBeatRulesetSetting.SpaceSkipsWord, true);
                testLine = nextTestLine = new LyricLine
                {
                    RawText = "ten", Original = "天", StartTime = 0, EndTime = 600000, SingEndTime = 300000,
                    Units = new[] { new TimedUnit { Text = "ten", Original = "天", StartTime = 0, EndTime = 300000 } },
                };
            });
            load();
            press("ten");
            AddAssert("single final n is pending confirmation", () => engine.JapanesePending == "ten");
            if (confirmation == "typing")
                press("t");
            else
                AddStep("confirm and move to the next line", () => InputManager.Key(confirmation == "space" ? Key.Space : Key.Enter));
            AddAssert("first 天 is correct and next line is not skipped", () => engine.Lines[0].Cells.Single().State == CellState.Correct
                && engine.ActiveLineIndex == 1 && engine.CaretIndex == 0 && engine.Lines[1].Cells.Single().State == CellState.Untyped && engine.Mistypes == 0);
            press(confirmation == "typing" ? "enn" : "tenn");
            AddAssert("both 天 are correct", () => engine.Lines.SelectMany(l => l.Cells).All(c => c.State == CellState.Correct) && engine.LiveAccuracy == 1);
            AddAssert("confirmation and typed newline replay exactly", reDerivedMatchesLive);
        }

        [Test]
        public void TestExtraSpacesDoNotSkipJapaneseWithWordSkippingEnabled()
        {
            AddStep("word skipping on", () => config.SetValue(TypeBeatRulesetSetting.SpaceSkipsWord, true));
            load();
            press("tuki");
            AddStep("extra space between Japanese characters", () => InputManager.Key(Key.Space));
            AddAssert("next character stays untyped", () => engine.CaretIndex == 1 && engine.Lines[0].Cells[1].State == CellState.Untyped && engine.Mistypes == 0);
            press("totenshi");
            AddAssert("all Japanese remains correct", () => engine.Lines[0].Cells.All(c => c.State == CellState.Correct) && engine.LiveAccuracy == 1);
            AddAssert("denied spaces cannot desync the replay", reDerivedMatchesLive);
        }

        [Test]
        public void TestSpaceSkipsTheRestOfAnAuthoredJapaneseWord()
        {
            AddStep("word skipping on, three mapper words", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.SpaceSkipsWord, true);
                testLine = new LyricLine
                {
                    RawText = "tsuki to tenshi", Original = "月と天使", StartTime = 0, EndTime = 600000, SingEndTime = 300000,
                    Units = new[]
                    {
                        new TimedUnit { Text = "tsuki", Original = "月", StartTime = 0, EndTime = 100000 },
                        new TimedUnit { Text = "to", Original = "と", StartTime = 100000, EndTime = 200000 },
                        new TimedUnit { Text = "tenshi", Original = "天使", StartTime = 200000, EndTime = 300000 },
                    },
                };
            });
            load();
            press("t");
            AddStep("skip the unfinished moon", () => InputManager.Key(Key.Space));
            AddAssert("月 was skipped as a word", () => engine.CaretIndex == 1 && engine.JapanesePending.Length == 0
                && engine.Lines[0].Cells[0].State == CellState.Abandoned
                && engine.Lines[0].Cells.Skip(1).All(c => c.State == CellState.Untyped));
            press("to");
            AddStep("confirmation space after と", () => InputManager.Key(Key.Space));
            AddAssert("天 stays untyped", () => engine.CaretIndex == 2 && engine.Lines[0].Cells[2].State == CellState.Untyped);
            press("t");
            AddStep("skip 天使 from inside its conversion group", () => InputManager.Key(Key.Space));
            AddAssert("the whole of 天使 was skipped", () => engine.CaretIndex == 4
                && engine.Lines[0].Cells.Skip(2).All(c => c.State == CellState.Abandoned) && engine.Mistypes == 0);
            AddAssert("the recorder stores the word skip era", () => frames.Single(f => f.IsConfigExtended).JapaneseInputEra3);
            AddAssert("word skips replay exactly", reDerivedMatchesLive);
        }

        /// <summary>A replay recorded before extended bit 8 skips one character at a time.</summary>
        [Test]
        public void TestLegacySpaceSkipsOnlyAnIncompleteJapaneseCharacter()
        {
            AddStep("word skipping on", () => config.SetValue(TypeBeatRulesetSetting.SpaceSkipsWord, true));
            load();
            AddStep("legacy single-character skip rule", () => engine.JapaneseInputEra3 = false);
            press("t");
            AddStep("skip the unfinished moon", () => InputManager.Key(Key.Space));
            AddAssert("only 月 was skipped", () => engine.CaretIndex == 1 && engine.JapanesePending.Length == 0
                && engine.Lines[0].Cells[0].State == CellState.Abandoned
                && engine.Lines[0].Cells.Skip(1).All(c => c.State == CellState.Untyped));
            press("to");
            AddStep("confirmation space after と", () => InputManager.Key(Key.Space));
            AddAssert("天 stays untyped", () => engine.CaretIndex == 2 && engine.Lines[0].Cells[2].State == CellState.Untyped);
            press("t");
            AddStep("skip 天 inside its conversion group", () => InputManager.Key(Key.Space));
            AddAssert("使 remains available", () => engine.CaretIndex == 3 && engine.Lines[0].Cells[3].State == CellState.Untyped);
            press("shi");
            AddAssert("the remaining character accepts its own reading", () => engine.Lines[0].Cells[3].State == CellState.Correct && engine.Mistypes == 0);
            AddAssert("the recorder stores the legacy era", () => frames.Single(f => f.IsConfigExtended) is { JapaneseInputEra2: true, JapaneseInputEra3: false });
            AddAssert("skips and remaining readings replay exactly", reDerivedMatchesLive);
        }

        [TestCase("waoe")]
        public void TestParticlePronunciationsThroughGameplayAndReplay(string input)
        {
            AddStep("Japanese particles fixture", () => testLine = new LyricLine
            {
                RawText = "hawohe", Original = "はをへ", StartTime = 0, EndTime = 600000, SingEndTime = 300000,
                Units = new[] { new TimedUnit { Text = "hawohe", Original = "はをへ", StartTime = 0, EndTime = 300000 } },
            });
            load();
            press(input);
            AddAssert("phonetic or literal kana readings are accepted", () => engine.Lines[0].Cells.All(c => c.State == CellState.Correct) && engine.Mistypes == 0);
            AddAssert("kana pronunciations replay exactly", reDerivedMatchesLive);
        }

        [TestCase("きぃてゃてぃでぇふゅ", "kyithat'idhehwyu")]
        [TestCase("っやっちゃ", "yyatcha")]
        [TestCase("とぁどぉぐぅすぇずぉ", "twadwogwuswezwo")]
        public void TestExtendedWapuroSpellingsThroughGameplayAndReplay(string kana, string input)
        {
            AddStep("extended wapuro fixture", () => testLine = new LyricLine
            {
                RawText = input, Original = kana, StartTime = 0, EndTime = 600000, SingEndTime = 300000,
                Units = new[] { new TimedUnit { Text = input, Original = kana, StartTime = 0, EndTime = 300000 } },
            });
            load();
            press(input);
            AddAssert("extended spellings type every kana", () => engine.Lines[0].Cells.All(c => c.State == CellState.Correct) && engine.Mistypes == 0);
            AddAssert("extended spellings replay exactly", reDerivedMatchesLive);
        }

        [Test]
        public void TestPendingBackspaceAndFuriganaLayout()
        {
            load();
            press("ts");
            AddStep("backspace the pending s", () => InputManager.Key(Key.BackSpace));
            AddUntilStep("only t remains", () => engine.JapanesePending == "t");
            press("uki");
            AddAssert("the pending erase is recorded", () => frames.Count(f => f.IsBackspace) == 1);
            AddAssert("ruby is above the kanji", () =>
                ruby("つき").ScreenSpaceDrawQuad.BottomLeft.Y < display.CellScreenPosition(0).Y - display.LineHeight * 0.25f);
            AddAssert("the erase replays exactly", reDerivedMatchesLive);
        }

        [Test]
        public void TestRetypeSelectionErasesPendingRomajiAndTheSelectedJapanese()
        {
            load();
            press("zt");
            AddAssert("next reading has a pending t", () => engine.CaretIndex == 1 && engine.JapanesePending == "t");
            AddStep("select back with the recovery shortcut", () =>
            {
                Key modifier = RuntimeInfo.OS == RuntimeInfo.Platform.macOS ? Key.LWin : Key.ControlLeft;
                InputManager.PressKey(modifier);
                InputManager.Key(Key.A);
                InputManager.ReleaseKey(modifier);
            });
            AddAssert("the first Japanese character is selected", () => playfield.CurrentRetypeSelection is TypeBeatPlayfield.RetypeSelection { StartCell: 0, EndCell: 1 });
            press("t");
            AddAssert("typing restarted at the selection anchor", () => engine.CaretIndex == 0 && engine.JapanesePending == "t" && playfield.CurrentRetypeSelection == null);
            press("uki");
            AddAssert("the pending letter and the selected character were both erased", () => frames.Count(f => f.IsBackspace) == 2);
            AddAssert("the recovery replays exactly", reDerivedMatchesLive);
        }

        [Test]
        public void TestReciteAndFlashlightAlsoHideFurigana()
        {
            load(recite: true);
            AddUntilStep("untyped kanji and ruby are hidden", () => display.CellAlpha(0) == 0 && ruby("つき").Alpha == 0 && ruby("てんし").Alpha == 0);
            press("tuki");
            AddUntilStep("the typed kanji reading is revealed", () => ruby("つき").Alpha > 0.8f);
            AddAssert("the unread compound remains hidden", () => ruby("てんし").Alpha == 0);
            AddStep("hide the line for Flashlight", () => display.HideForFlashlight());
            AddUntilStep("ruby hides with its kanji", () => ruby("つき").Alpha == 0);
        }

        private void load(bool recite = false)
        {
            AddStep("load Japanese Polyglot", () => LoadPlayer(recite
                ? new Rulesets.Mods.Mod[] { new TypeBeatModPolyglot(), new TypeBeatModRecite() }
                : new Rulesets.Mods.Mod[] { new TypeBeatModPolyglot() }));
            AddUntilStep("player and line loaded", () => Player.IsLoaded && Player.Alpha == 1 && engine.ActiveLineIndex == 0);
        }

        private void press(string text)
        {
            foreach (char c in text)
                AddStep($"press {c}", () => InputManager.Key(c switch
                {
                    '\'' => Key.Quote,
                    '-' => Key.Minus,
                    ' ' => Key.Space,
                    >= '0' and <= '9' => Key.Number0 + (c - '0'),
                    _ => Enum.Parse<Key>(char.ToUpperInvariant(c).ToString()),
                }));
        }

        private bool reDerivedMatchesLive()
        {
            var map = Player.GameplayState.Beatmap;
            var replayed = TypeBeatReplayScorer.CreateEngine(map, map.HitObjects.OfType<TypeBeatHitObject>().ToList(), Player.GameplayState.Mods, RateWindowRule.ScaledByRate);
            var dummy = new Beatmap();
            foreach (var frame in frames)
            {
                var legacy = frame.ToLegacy(dummy);
                var decoded = new TypeBeatReplayFrame();
                decoded.FromLegacy(new LegacyReplayFrame(legacy.Time, legacy.MouseX, legacy.MouseY, legacy.ButtonState), dummy);
                decoded.Time = legacy.Time;
                ReplayEngineFeed.Apply(replayed, decoded);
            }
            return engine.Lines.SelectMany(l => l.Cells).Select(c => (c.State, c.TypedChar, c.JudgedDelta))
                         .SequenceEqual(replayed.Lines.SelectMany(l => l.Cells).Select(c => (c.State, c.TypedChar, c.JudgedDelta)))
                   && engine.Mistypes == replayed.Mistypes && engine.Combo == replayed.Combo;
        }
    }
}

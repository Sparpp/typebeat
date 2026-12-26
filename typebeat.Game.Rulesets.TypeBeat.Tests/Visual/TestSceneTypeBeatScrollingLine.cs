// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using osu.Framework.Timing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>The "Scrolling line" setting: the typing caret holds the stage's centre and the line slides under it.</summary>
    public partial class TestSceneTypeBeatScrollingLine : OsuTestScene
    {
        private const string long_text =
            "every single word of this line keeps on running far past where any sane lyric would stop and still goes on";

        private DrawableTypeBeatRuleset drawableRuleset = null!;
        private ManualClock manualClock = null!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        private TypingEngine engine => ((TypeBeatPlayfield)drawableRuleset.Playfield).Engine;
        private LyricStage stage => drawableRuleset.ChildrenOfType<LyricStage>().Single();
        private TypeBeatRulesetConfigManager config => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        private float centre => stage.ScreenSpaceDrawQuad.Centre.X;

        private float cellLeft(int line, int cell) => stage.DisplayAt(line)!.CellScreenQuad(cell).TopLeft.X;

        [TearDownSteps]
        public void TearDownSteps() => AddStep("restore the defaults", () =>
        {
            foreach (var setting in new[] { TypeBeatRulesetSetting.ScrollingLine, TypeBeatRulesetSetting.TextPopIn })
                config.GetBindable<bool>(setting).SetDefault();

            config.GetBindable<CaretStyle>(TypeBeatRulesetSetting.SungCaretStyle).SetDefault();
            config.GetBindable<float>(TypeBeatRulesetSetting.CaretSmoothing).SetDefault();
        });

        private void load(bool scrolling, double time, float smoothing = 20)
        {
            AddStep($"load at {time}, scrolling {scrolling}", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.ScrollingLine, scrolling);
                config.SetValue(TypeBeatRulesetSetting.CaretSmoothing, smoothing);
                config.SetValue(TypeBeatRulesetSetting.TextPopIn, false);
                config.SetValue(TypeBeatRulesetSetting.SungCaretStyle, CaretStyle.Line);

                var ruleset = new TypeBeatRuleset();
                var lines = new[] { line("banana cake", 0), line("cherry pie", 10000), line(long_text, 20000) };
                var beatmap = new Beatmap
                {
                    HitObjects = lines.Select((l, i) => (Rulesets.Objects.HitObject)new TypeBeatHitObject
                    {
                        StartTime = l.StartTime,
                        LineIndex = i,
                        Line = l,
                        Granularity = TimingGranularity.Word,
                    }).ToList(),
                };
                beatmap.BeatmapInfo.Ruleset = ruleset.RulesetInfo;

                manualClock = new ManualClock { CurrentTime = time };
                Child = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Clock = new FramedClock(manualClock),
                    Child = drawableRuleset = (DrawableTypeBeatRuleset)ruleset.CreateDrawableRulesetWith(
                        CreateWorkingBeatmap(beatmap).GetPlayableBeatmap(ruleset.RulesetInfo, Array.Empty<Mod>())),
                };
            });

            AddUntilStep("stage loaded", () => drawableRuleset.IsLoaded && stage.IsLoaded);
            settle(time);
        }

        private static LyricLine line(string text, double start)
        {
            string[] words = text.Split(' ');
            const double word_length = 300;

            return new LyricLine
            {
                RawText = text,
                StartTime = start,
                EndTime = start + 9000,
                SingEndTime = start + 2000 + words.Length * word_length,
                Units = words.Select((w, i) => new TimedUnit
                {
                    Text = w,
                    StartTime = start + 2000 + i * word_length,
                    EndTime = start + 2000 + (i + 1) * word_length,
                }).ToArray(),
                BackingVocals = new[] { new BackingVocal("ooh", start + 2000, start + 2300, 0.2) },
            };
        }

        private void settle(double time)
        {
            AddStep($"go to {time}", () => manualClock.CurrentTime = time);
            AddUntilStep("clock settled", () => Math.Abs(stage.Clock.CurrentTime - time) < 1);
            AddWaitStep("draw", 3);
        }

        private void type(string text) => AddStep($"type \"{text}\"", () =>
        {
            foreach (char c in text)
                engine.ProcessKey(c, stage.Clock.CurrentTime);
        });

        private void assertCaretCentredOn(int line, int cell)
        {
            AddAssert($"line {line} is at cell {cell}", () => (engine.ActiveLineIndex, engine.CaretIndex), () => Is.EqualTo((line, cell)));
            AddAssert("the caret is at the centre", () => stage.PlayerCaretScreenPosition.X, () => Is.EqualTo(centre).Within(0.5f));
            AddAssert("and so is its letter", () => cellLeft(line, cell), () => Is.EqualTo(centre).Within(0.5f));
        }

        [TestCase(20)]
        [TestCase(0)]
        public void TestTheLineSlidesUnderAStillCaret(float smoothing)
        {
            load(true, 2000, smoothing);
            assertCaretCentredOn(0, 0);

            type("bana");
            AddWaitStep("draw", 1);
            AddAssert("the caret has not moved", () => stage.PlayerCaretScreenPosition.X, () => Is.EqualTo(centre).Within(0.5f));
            settle(2300);
            assertCaretCentredOn(0, 4);

            AddStep("backspace", () => engine.ProcessBackspace());
            settle(2600);
            assertCaretCentredOn(0, 3);
        }

        [Test]
        public void TestThePlayheadStaysOnItsLetter()
        {
            // Before the first word the song stands still, so any distance comes from the slide.
            load(true, 1000);
            settle(1200);
            type("ba");
            AddStep("a short frame", () => manualClock.CurrentTime = 1210);
            AddUntilStep("mid slide", () => Math.Abs(stage.Clock.CurrentTime - 1210) < 1);
            AddWaitStep("draw", 2);
            AddAssert("the line is still sliding", () => cellLeft(0, 2), () => Is.GreaterThan(centre + 5));
            AddAssert("the playhead is still on the first letter", () => stage.SungCaretScreenQuad.Centre.X, () => Is.EqualTo(cellLeft(0, 0)).Within(1));
        }

        [Test]
        public void TestThePlayheadFollowsATogglePaused()
        {
            load(false, 1000);
            type("bana");
            settle(1500);
            assertPlayheadOnFirstLetter();

            foreach (bool on in new[] { true, false })
            {
                AddStep($"scrolling {on}", () => config.SetValue(TypeBeatRulesetSetting.ScrollingLine, on));
                AddWaitStep("draw, with the clock still paused", 3);
                assertPlayheadOnFirstLetter();
            }

            void assertPlayheadOnFirstLetter() =>
                AddAssert("the playhead is on the first letter", () => stage.SungCaretScreenQuad.Centre.X, () => Is.EqualTo(cellLeft(0, 0)).Within(1));
        }

        [Test]
        public void TestTheCaretIsSolidWhileTheLineSlides()
        {
            load(true, 2000);
            type("bana");
            settle(2500);
            AddUntilStep("idle until it blinks out", () =>
            {
                manualClock.CurrentTime += 10;
                return caretAlpha() < 0.1f;
            });

            AddStep("backspace, a short frame", () =>
            {
                engine.ProcessBackspace();
                manualClock.CurrentTime += 10;
            });
            AddWaitStep("draw", 3);
            AddAssert("solid", caretAlpha, () => Is.EqualTo(1f));

            float caretAlpha() => stage.ChildrenOfType<Caret>().Last().ChildrenOfType<Container>().First().Alpha;
        }

        [Test]
        public void TestRowsHandOverWithoutASidewaysJump()
        {
            load(true, 2000);
            AddAssert("the next line waits under the caret", () => cellLeft(1, 0), () => Is.EqualTo(centre).Within(0.5f));

            settle(9500);
            settle(12000);
            AddUntilStep("the next line is active", () => engine.ActiveLineIndex == 1);
            settle(12100);
            assertCaretCentredOn(1, 0);

            type("cherry");
            settle(12500);
            assertCaretCentredOn(1, 6);

            settle(2000);
            AddStep("rewind the typing with it", () => engine.Rebuild(e => e.Update(manualClock.CurrentTime)));
            AddWaitStep("draw", 3);
            assertCaretCentredOn(0, 0);
        }

        [Test]
        public void TestALongLineKeepsItsSize()
        {
            load(true, 22000);
            assertCaretCentredOn(2, 0);
            AddAssert("it is not shrunk", () => stage.DisplayAt(2)!.FullOnScreenWidth, () => Is.EqualTo(stage.DisplayAt(2)!.FullSweepWidth));
            AddAssert("it runs off the screen", () => cellLeft(2, long_text.Length - 1), () => Is.GreaterThan(stage.ScreenSpaceDrawQuad.TopRight.X));

            type("every single word");
            settle(22500);
            assertCaretCentredOn(2, "every single word".Length);
        }

        [Test]
        public void TestTheForcedLineChangeWarningStaysOnScreen()
        {
            load(true, 22000);
            AddStep("go to just before the push", () => manualClock.CurrentTime = engine.DragCutoffAt!.Value - 700);
            AddUntilStep("the warning shows", () => stage.PushWarningVisible);
            AddAssert("on screen", () => stage.PushWarningScreenRightEdge.X, () => Is.LessThanOrEqualTo(stage.ScreenSpaceDrawQuad.TopRight.X));
        }

        [Test]
        public void TestBackingVocalsKeepTheirPlaceOnTheStage()
        {
            float before = 0;

            load(true, 2000);
            settle(2600);
            AddStep("note where the word is", () => before = backingX());
            AddAssert("on its anchor", () => (before - stage.ScreenSpaceDrawQuad.TopLeft.X) / stage.ScreenSpaceDrawQuad.Width, () => Is.EqualTo(0.2f).Within(0.01f));
            type("banana");
            settle(2900);
            AddAssert("it did not slide with the line", backingX, () => Is.EqualTo(before).Within(0.5f));

            float backingX() => stage.DisplayAt(0)!.BackingVocalText(0).ScreenSpaceDrawQuad.Centre.X;
        }

        [Test]
        public void TestTheSettingAppliesDuringPlay()
        {
            load(false, 22000);
            type("every");
            settle(22300);
            AddAssert("off: the line is centred, shrunk to fit", () => stage.DisplayAt(2)!.ScreenSpaceDrawQuad.Centre.X, () => Is.EqualTo(centre).Within(0.5f));
            AddAssert("off: the caret is where the typing is", () => stage.PlayerCaretScreenPosition.X, () => Is.LessThan(centre - 100));

            AddStep("turn it on", () => config.SetValue(TypeBeatRulesetSetting.ScrollingLine, true));
            AddWaitStep("draw, with the clock still paused", 3);
            assertCaretCentredOn(2, 5);

            AddStep("turn it off", () => config.SetValue(TypeBeatRulesetSetting.ScrollingLine, false));
            AddWaitStep("draw, with the clock still paused", 3);
            AddAssert("the line is centred again", () => stage.DisplayAt(2)!.ScreenSpaceDrawQuad.Centre.X, () => Is.EqualTo(centre).Within(0.5f));
            AddAssert("the caret is back on its letter", () => stage.PlayerCaretScreenPosition.X, () => Is.EqualTo(cellLeft(2, 5)).Within(1));
            AddAssert("and shrunk again", () => stage.DisplayAt(2)!.FullOnScreenWidth, () => Is.LessThan(stage.DisplayAt(2)!.FullSweepWidth));
        }
    }
}

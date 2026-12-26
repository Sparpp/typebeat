// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using typebeat.Game.Beatmaps;
using typebeat.Game.Input;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Typing on a phone's own keyboard, through the real playfield: each edit it makes arrives as the
    /// keys of its ASCII characters, down and straight up again, and then one commit with all of its text
    /// (<see cref="typeOnScreen"/>). A keyboard connected to the phone still types as on a computer.
    /// </summary>
    public partial class TestSceneTypeBeatOnScreenKeys : PlayerTestScene
    {
        protected override Ruleset CreatePlayerRuleset() => new TypeBeatRuleset();

        protected override TestPlayer CreatePlayer(Ruleset ruleset) => new TestPlayer(allowPause: true);

        protected override bool HasCustomSteps => true;

        private TypeBeatRulesetConfigManager config => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        private EmulatedTextInput os => ((KeycapManualInputManager)InputManager).TextInput;

        private TypeBeatPlayfield playfield => (TypeBeatPlayfield)Player.DrawableRuleset.Playfield;

        private TypingEngine engine => playfield.Engine;

        private string recorded => string.Concat(Player.GameplayState.Score.Replay.Frames.OfType<TypeBeatReplayFrame>()
                                                       .Where(f => !f.IsKeyEvent && !f.IsConfig && !f.IsConfigExtended && !f.IsConfigThird)
                                                       .Select(f => f.IsBackspace ? '<' : f.IsRelease ? '|' : f.Character));

        [Cached(typeof(IOnScreenKeyboard))]
        private readonly ManualOnScreenKeyboard keyboard = new ManualOnScreenKeyboard();

        [Resolved]
        private OsuGameBase game { get; set; } = null!;

        private string lyric = null!;

        public override void SetUpSteps()
        {
            AddStep("word skipping off", () => config.SetValue(TypeBeatRulesetSetting.SpaceSkipsWord, false));
            AddStep("manual newlines off", () => config.SetValue(TypeBeatRulesetSetting.ManualNewlines, false));
            AddStep("keyboard closed", () => keyboard.CoveredHeight.Value = 0);
            AddStep("no key left down by an earlier test", () =>
            {
                InputManager.ReleaseKey(Key.H);
                InputManager.ReleaseKey(Key.O);
            });
            base.SetUpSteps();
        }

        /// <summary><see cref="lyric"/> as one long line, its first 'o' held through most of it.</summary>
        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };
            beatmap.BeatmapInfo.Ruleset = ruleset;

            string[] words = lyric.Split(' ');
            double length = 600000d / words.Length;

            var line = new LyricLine
            {
                RawText = lyric,
                StartTime = 0,
                EndTime = 700000,
                SingEndTime = 600000,
                Units = words.Select((word, i) => new TimedUnit
                {
                    Text = word,
                    StartTime = i * length,
                    EndTime = (i + 1) * length,
                    Source = TimingSource.Explicit,
                    Objects = word.Contains('o') ? new WordObjects { Holds = new[] { new WordHold(word.IndexOf('o'), (i + 0.1) * length, (i + 0.9) * length) } } : new WordObjects(),
                }).ToArray(),
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = line.StartTime, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word });
            return beatmap;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestAWholeWordInOneCommit(bool textComesLate)
        {
            load("ab ess");

            typeOnScreen("ab ", textComesLate: textComesLate);
            AddUntilStep("three characters, once each", () => recorded, () => Is.EqualTo("ab "));

            typeOnScreen("ess", textComesLate: textComesLate);
            AddUntilStep("the rest", () => recorded, () => Is.EqualTo("ab ess"));

            waitOutThePairing();
            AddAssert("nothing more was typed", () => recorded, () => Is.EqualTo("ab ess"));
            AddAssert("all correct", () => engine.Lines[0].Cells.All(c => c.State == CellState.Correct));
        }

        [Test]
        public void TestACharacterWithNoKey()
        {
            load("ete es");

            typeOnScreen("é");
            AddUntilStep("typed on its own", () => recorded, () => Is.EqualTo("e"));

            typeOnScreen("té ");
            AddUntilStep("typed between two that have keys", () => recorded, () => Is.EqualTo("ete "));
            AddAssert("in its place", () => engine.Lines[0].Cells.Take(4).All(c => c.State == CellState.Correct));

            AddStep("one that types nothing", () => os.Text("\ud83d\ude42"));
            typeOnScreen("es");
            AddUntilStep("does not hold up the next", () => recorded, () => Is.EqualTo("ete es"));
        }

        [Test]
        public void TestACorrectionErasesFirst()
        {
            load("abess");

            typeOnScreen("an");
            typeOnScreen("be", erased: 1);
            AddUntilStep("erased, then typed", () => recorded, () => Is.EqualTo("an<be"));

            typeOnScreen("t");
            typeOnScreen("ß", erased: 1);
            AddUntilStep("a character with no key too", () => recorded, () => Is.EqualTo("an<bet<ss"));
            AddAssert("all correct", () => engine.Lines[0].Cells.All(c => c.State == CellState.Correct));
        }

        [Test]
        public void TestAMarkIsNotTheDigitOnItsKey()
        {
            load("a1b");

            typeOnScreen("a!");
            typeOnScreen("1b");
            AddUntilStep("the mark typed nothing", () => recorded, () => Is.EqualTo("a1b"));
        }

        [Test]
        public void TestAHoldRunsUntilTheNextKey()
        {
            load("hoo");

            typeOnScreen("h");
            typeOnScreen("o");
            AddUntilStep("the hold is down", () => engine.ActiveHold != null);
            waitOutThePairing();
            AddAssert("and stays down", () => engine.ActiveHold != null && recorded == "ho");

            typeOnScreen("o");
            AddUntilStep("the same letter again ends it", () => engine.ActiveHold == null);
            AddUntilStep("released, then typed", () => recorded, () => Is.EqualTo("ho|o"));
        }

        [Test]
        public void TestAHoldOutlivesItsKeyComingUp()
        {
            load("hoo");

            typeOnScreen("h");
            AddStep("o goes down", () =>
            {
                playfield.FreezePairingClock(true);
                os.CommitOnNextPress("o");
                InputManager.PressKey(Key.O);
            });
            AddUntilStep("the hold is down", () => engine.ActiveHold != null);
            AddStep("o comes up", () => InputManager.ReleaseKey(Key.O));
            AddWaitStep("wait", 2);
            AddAssert("the hold is still down", () => engine.ActiveHold != null && recorded == "ho");
            AddStep("unfreeze", () => playfield.FreezePairingClock(false));
        }

        [Test]
        public void TestAConnectedKeyboard()
        {
            Stopwatch held = null!;

            load("hoo");

            AddStep("press h", () => InputManager.PressKey(Key.H));
            AddStep("it repeats", () => os.Text("h"));
            AddStep("press o, then let go of h", () =>
            {
                InputManager.PressKey(Key.O);
                InputManager.ReleaseKey(Key.H);
                held = Stopwatch.StartNew();
            });
            AddUntilStep("the hold is down", () => engine.ActiveHold != null);
            AddStep("it repeats", () => os.Text("o"));
            AddUntilStep("held for a while", () => held.ElapsedMilliseconds > 2 * TypeBeatPlayfield.PAIRING_GRACE_MS);
            AddAssert("one press each, still held", () => engine.ActiveHold != null && recorded == "ho");

            AddStep("let go of o", () => InputManager.ReleaseKey(Key.O));
            AddUntilStep("which ends the hold", () => engine.ActiveHold == null && recorded == "ho|");
        }

        [Test]
        public void TestThePlayKeepsClearOfTheKeyboard()
        {
            load("ab");

            AddStep("open the keyboard", () => keyboard.CoveredHeight.Value = 0.6f);
            AddUntilStep("the play fills the rest", () => bottomOf(playfield), () => Is.EqualTo(0.4f).Within(0.002f));
            AddAssert("and so does its HUD", () => bottomOf(Player.HUDOverlay), () => Is.EqualTo(0.4f).Within(0.002f));

            // Under half a second after it started a play cannot pause, so the closed keyboard would leave it running and growing.
            AddUntilStep("the play can be paused", () => Player.Pause());
            AddStep("the keyboard closes with it", () => keyboard.CoveredHeight.Value = 0);
            AddWaitStep("wait", 5);
            AddAssert("the paused play stays as it was", () => bottomOf(playfield), () => Is.EqualTo(0.4f).Within(0.002f));

            AddStep("resume, where no keyboard comes", () => Player.Resume());
            AddUntilStep("the play fills the screen", () => bottomOf(playfield), () => Is.EqualTo(1).Within(0.002f));

            float bottomOf(Drawable drawable) => drawable.ScreenSpaceDrawQuad.AABBFloat.Bottom / game.ScreenSpaceDrawQuad.AABBFloat.Bottom;
        }

        [Test]
        public void TestATapOpensTheKeyboard()
        {
            Stopwatch waited = null!;
            int asked = 0;

            load("ab");

            AddStep("wait for a keyboard that does not come", () => waited = Stopwatch.StartNew());
            AddUntilStep("waited", () => waited.ElapsedMilliseconds > 1100);

            // Both taps in one step: two steps can be further apart than the wait for the keyboard.
            AddStep("tap the play twice", () =>
            {
                asked = os.ActivationQueue.Count;
                InputManager.MoveMouseTo(playfield);
                InputManager.Click(MouseButton.Left);
                InputManager.Click(MouseButton.Left);
            });
            AddAssert("asked for anew, once", () => os.ActivationQueue.Count, () => Is.EqualTo(asked + 1));
        }

        [Test]
        public void TestTheKeyboardClosesWithThePlay()
        {
            load("ab");
            AddAssert("open", () => os.IsActive);
            AddStep("the play is over", () => Player.GameplayState.HasPassed = true);
            AddUntilStep("closed", () => !os.IsActive);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TestClosingTheKeyboardPauses(bool comesBack)
        {
            load("ab");

            AddStep("open the keyboard", () => keyboard.CoveredHeight.Value = 0.4f);
            AddAssert("playing", () => !Player.GameplayClockContainer.IsPaused.Value);

            AddStep("close it", () => keyboard.CoveredHeight.Value = 0);
            AddUntilStep("paused", () => Player.GameplayClockContainer.IsPaused.Value);

            AddStep("resume", () => Player.Resume());
            AddAssert("waits for the keyboard", () => Player.IsResuming && Player.GameplayClockContainer.IsPaused.Value);

            if (comesBack)
                AddStep("it opens", () => keyboard.CoveredHeight.Value = 0.4f);

            AddUntilStep("playing again", () => !Player.IsResuming && !Player.GameplayClockContainer.IsPaused.Value);

            typeOnScreen("ab");
            AddUntilStep("and typing", () => recorded, () => Is.EqualTo("ab"));
        }

        [Test]
        public void TestThePlayIsMarkedMobile()
        {
            load("ab");
            AddAssert("with one MB", () => Player.Score.ScoreInfo.Mods.Count(m => m is TypeBeatModMobile), () => Is.EqualTo(1));
            AddAssert("which the play itself does not run with", () => !Player.GameplayState.Mods.Any(m => m is TypeBeatModMobile));
        }

        private void load(string text)
        {
            AddStep($"load \"{text}\"", () =>
            {
                lyric = text;
                LoadPlayer();
            });
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
            AddUntilStep("line active", () => engine.ActiveLineIndex == 0);
        }

        /// <summary>One edit by the phone's keyboard.</summary>
        /// <param name="text">What it adds.</param>
        /// <param name="erased">How many characters it takes away first.</param>
        /// <param name="textComesLate">Whether the commit is seen a frame after its keys.</param>
        private void typeOnScreen(string text, int erased = 0, bool textComesLate = false) => AddStep($"\"{text}\" on screen", () =>
        {
            for (int i = 0; i < erased; i++)
                InputManager.Key(Key.BackSpace);

            var keys = text.Where(char.IsAscii).Select(keyFor).ToList();

            if (keys.Count == 0)
                os.Text(text);
            else if (textComesLate)
                os.CommitLateOnNextPress(text);

            for (int i = textComesLate ? 1 : 0; i < keys.Count; i++)
                os.CommitOnNextPress(i == keys.Count - 1 && !textComesLate ? text : null);

            foreach (var (key, shift) in keys)
            {
                if (shift)
                    InputManager.PressKey(Key.LShift);

                InputManager.Key(key);

                if (shift)
                    InputManager.ReleaseKey(Key.LShift);
            }
        });

        private static (Key key, bool shift) keyFor(char character)
            => Enum.GetValues<Key>().Where(k => !k.ToString().StartsWith("Keypad", StringComparison.Ordinal))
                   .SelectMany(k => new[] { (k, false), (k, true) })
                   .First(p => EmulatedTextInput.UsCommit(p.Item1, p.Item2, false) == character.ToString());

        private class ManualOnScreenKeyboard : IOnScreenKeyboard
        {
            public readonly Bindable<float> CoveredHeight = new Bindable<float>();

            IBindable<float> IOnScreenKeyboard.CoveredHeight => CoveredHeight;
        }

        private void waitOutThePairing()
        {
            Stopwatch waited = null!;

            AddStep("wait out the pairing", () => waited = Stopwatch.StartNew());
            AddUntilStep("waited", () => waited.ElapsedMilliseconds > 2 * TypeBeatPlayfield.PAIRING_GRACE_MS);
        }
    }
}

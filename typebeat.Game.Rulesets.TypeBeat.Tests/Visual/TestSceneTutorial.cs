// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Tutorial;
using typebeat.Game.Screens;
using typebeat.Game.Tests.Beatmaps;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The tutorial has the player play a line for each thing it teaches, over and over until they get it right.
    /// </summary>
    public partial class TestSceneTutorial : OsuManualInputManagerTestScene
    {
        public enum Player
        {
            GetsItRight,
            TypesNothing,
            IsLate,
            LeavesATypo,
            LetsGoEarly,
        }

        private readonly TypeBeatRuleset ruleset = new TypeBeatRuleset();

        private TutorialRun run = null!;

        // What the player is about to do on the keyboard, and in which play.
        private readonly Queue<(double Time, Key Key, bool Down)> keys = new Queue<(double, Key, bool)>();
        private TutorialRun? played;

        [SetUpSteps]
        public void SetUpSteps() => AddStep("stop typing", stopTyping);

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void TestTheGameShowsHowItIsDone(int section)
        {
            AddStep("let the game play", () => Child = run = new TutorialRun(ruleset, TutorialScript.Sections[section].Practice!, true));
            AddUntilStep("got it right", () => run.Passed, () => Is.True);
        }

        [TestCase(0, Player.GetsItRight, true)]
        [TestCase(1, Player.GetsItRight, true)]
        [TestCase(2, Player.GetsItRight, true)]
        [TestCase(3, Player.GetsItRight, true)]
        [TestCase(0, Player.TypesNothing, false)]
        [TestCase(0, Player.IsLate, false)]
        [TestCase(0, Player.LeavesATypo, false)]
        [TestCase(1, Player.LetsGoEarly, false)]
        [TestCase(2, Player.TypesNothing, false)]
        [TestCase(3, Player.TypesNothing, false)]
        public void TestThePlayerPlays(int section, Player player, bool right)
        {
            AddStep("let the player play", () => Child = run = new TutorialRun(ruleset, TutorialScript.Sections[section].Practice!, false));
            AddUntilStep("loaded", () => run.IsLoaded);
            AddStep("play", () => type(run, player));
            AddUntilStep("over", () => run.Passed, () => Is.EqualTo(right));
        }

        [Test]
        public void TestFromStartToEnd()
        {
            TutorialScreen screen = null!;
            List<string> shown = new List<string>();
            int tries = 0;

            AddStep("open the tutorial", () =>
            {
                shown.Clear();
                tries = 0;

                var stack = new OsuScreenStack { RelativeSizeAxes = Axes.Both };
                Child = stack;
                stack.Push(screen = new TutorialScreen(ruleset));

                screen.OnUpdate += _ =>
                {
                    if (!screen.IsLoaded)
                        return;

                    string text = screen.ChildrenOfType<TutorialCaptionDisplay>().Single().Text;

                    if (text.Length > 0 && text != shown.LastOrDefault())
                        shown.Add(text);

                    // Gets the first line wrong the first time.
                    if (screen.ChildrenOfType<TutorialRun>().LastOrDefault() is { ByTheGame: false, IsLoaded: true } current && current != played)
                        type(current, tries++ == 0 ? Player.TypesNothing : Player.GetsItRight);
                };
            });

            foreach (var section in TutorialScript.Sections)
            {
                foreach (var caption in section.Captions)
                {
                    AddUntilStep($"\"{caption.Text}\"", () => shown.LastOrDefault() == caption.Text);

                    if (section.Practice != null)
                        AddRepeatStep("move on", () => InputManager.Key(Key.Enter), 1);
                }
            }

            AddAssert("the game can ask about the link", () => screen.OverlayActivationMode.Value, () => Is.Not.EqualTo(OverlayActivation.Disabled));
        }

        /// <summary>
        /// Has the player type a line, as the game would have but for what they get wrong.
        /// </summary>
        private void type(TutorialRun by, Player player)
        {
            stopTyping();
            played = by;

            if (player == Player.TypesNothing)
                return;

            var playable = new TestWorkingBeatmap(by.Practice.CreateBeatmap(ruleset.RulesetInfo)).GetPlayableBeatmap(ruleset.RulesetInfo);
            var presses = by.Practice.CreateDemo(ruleset, playable).Replay.Frames.Cast<TypeBeatReplayFrame>()
                            .Where(f => f.Character == TypeBeatReplayFrame.BACKSPACE || f.Character >= ' ').ToList();

            // The game does the start of it.
            if (by.Practice.Typo is var (_, typo))
                presses = presses.SkipWhile(f => f.Character != typo).Skip(1).ToList();

            for (int i = 0; i < presses.Count; i++)
            {
                char character = presses[i].Character;
                double down = presses[i].Time + (player == Player.IsLate ? 250 : 0);
                double up = Math.Min(down + 80, i + 1 < presses.Count ? presses[i + 1].Time : double.PositiveInfinity);

                if (player == Player.LeavesATypo && i == 5)
                    character = 'q';

                foreach (WordHold hold in by.Practice.Words.SelectMany(w => w.Objects.Holds).Where(h => Math.Abs(h.StartTime - down) < 1))
                    up = player == Player.LetsGoEarly ? (hold.StartTime + hold.EndTime) / 2 : hold.EndTime;

                var key = character switch
                {
                    ' ' => Key.Space,
                    TypeBeatReplayFrame.BACKSPACE => Key.BackSpace,
                    _ => Key.A + (character - 'a')
                };

                keys.Enqueue((down, key, true));
                keys.Enqueue((up, key, false));
            }
        }

        private void stopTyping()
        {
            keys.Clear();
            played = null;

            foreach (var key in InputManager.CurrentState.Keyboard.Keys.ToArray())
                InputManager.ReleaseKey(key);
        }

        protected override void Update()
        {
            base.Update();

            while (played != null && keys.TryPeek(out var next) && next.Time <= played.CurrentTime)
            {
                keys.Dequeue();

                if (next.Down)
                    InputManager.PressKey(next.Key);
                else
                    InputManager.ReleaseKey(next.Key);
            }
        }
    }
}

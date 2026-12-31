// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Testing.Input;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.Tutorial;
using typebeat.Game.Tests.Beatmaps;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public enum TutorialPlayer
    {
        GetsItRight,
        TypesNothing,
        IsLate,
        LeavesATypo,
        LetsGoEarly,
    }

    /// <summary>
    /// Plays the tutorial's lines on the keyboard.
    /// </summary>
    internal class TutorialTypist
    {
        /// <summary>
        /// The line being typed, or typed last.
        /// </summary>
        public TutorialRun? Played { get; private set; }

        private readonly ManualInputManager input;
        private readonly TypeBeatRuleset ruleset;

        // What there is left to do.
        private readonly Queue<(double Time, Key Key, bool Down)> keys = new Queue<(double, Key, bool)>();

        public TutorialTypist(ManualInputManager input, TypeBeatRuleset ruleset)
        {
            this.input = input;
            this.ruleset = ruleset;
        }

        /// <summary>
        /// Has the player type a line, as the game would have but for what they get wrong.
        /// </summary>
        public void Type(TutorialRun by, TutorialPlayer player)
        {
            Stop();
            Played = by;

            if (player == TutorialPlayer.TypesNothing)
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
                double down = presses[i].Time + (player == TutorialPlayer.IsLate ? 250 : 0);
                double up = Math.Min(down + 80, i + 1 < presses.Count ? presses[i + 1].Time : double.PositiveInfinity);

                if (player == TutorialPlayer.LeavesATypo && i == 5)
                    character = 'q';

                foreach (WordHold hold in by.Practice.Words.SelectMany(w => w.Objects.Holds).Where(h => Math.Abs(h.StartTime - down) < 1))
                    up = player == TutorialPlayer.LetsGoEarly ? (hold.StartTime + hold.EndTime) / 2 : hold.EndTime;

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

        /// <summary>
        /// Lets go of everything.
        /// </summary>
        public void Stop()
        {
            keys.Clear();
            Played = null;

            foreach (var key in input.CurrentState.Keyboard.Keys.ToArray())
                input.ReleaseKey(key);
        }

        /// <summary>
        /// To be called every frame.
        /// </summary>
        public void Update()
        {
            while (Played != null && keys.TryPeek(out var next) && next.Time <= Played.CurrentTime)
            {
                keys.Dequeue();

                if (next.Down)
                    input.PressKey(next.Key);
                else
                    input.ReleaseKey(next.Key);
            }
        }
    }
}

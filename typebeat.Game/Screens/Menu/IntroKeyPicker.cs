// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// Picks which keycap of the <see cref="IntroKeyboard"/> lights up next, at random.
    /// </summary>
    /// <remarks>
    /// The randomness is balanced. None that is still lit is picked, nor one next to those while there is another, so they only
    /// clump together once too many are lit to avoid it. Of the rest it is one that has come up the fewest times, and one of the
    /// three that best centre the last few on the middle of the keyboard, with a lean towards keys far from the last one. So the
    /// light keeps moving about and never drifts to one side.
    /// </remarks>
    public class IntroKeyPicker
    {
        private readonly Func<int, int> random;
        private readonly int[] timesPicked = new int[IntroKeyboard.KeyPositions.Count];
        private readonly List<Vector2> recent = new List<Vector2>();

        /// <param name="random">Gives a random number from 0 up to, but not including, the number it is given.</param>
        public IntroKeyPicker(Func<int, int> random)
        {
            this.random = random;
        }

        /// <summary>
        /// The next key to light up, as its place in <see cref="IntroKeyboard.KeyPositions"/>.
        /// </summary>
        /// <param name="lit">The keys still lit.</param>
        public int Pick(IReadOnlyCollection<int> lit)
        {
            var keys = IntroKeyboard.KeyPositions;

            var candidates = Enumerable.Range(0, keys.Count).Where(k => !lit.Contains(k)).ToList();
            candidates = fewest(candidates, k => lit.Count(other => IntroKeyboard.KeysTouch(k, other)));
            candidates = fewest(candidates, k => timesPicked[k]);

            int pick;

            if (recent.Count == 0)
                pick = candidates[random(candidates.Count)];
            else
            {
                var sum = recent.Aggregate(Vector2.Zero, (total, position) => total + position);
                var ordered = candidates.OrderBy(k => (sum + keys[k]).Length - 0.35f * (keys[k] - recent[^1]).Length).ThenBy(k => k).ToList();
                pick = ordered[random(Math.Min(3, ordered.Count))];
            }

            timesPicked[pick]++;
            recent.Add(keys[pick]);
            if (recent.Count > 3)
                recent.RemoveAt(0);

            return pick;
        }

        /// <summary>
        /// The keys with the lowest count.
        /// </summary>
        private static List<int> fewest(List<int> keys, Func<int, int> count)
        {
            var counted = keys.Select(k => (key: k, count: count(k))).ToList();
            int lowest = counted.Min(k => k.count);
            return counted.Where(k => k.count == lowest).Select(k => k.key).ToList();
        }
    }
}

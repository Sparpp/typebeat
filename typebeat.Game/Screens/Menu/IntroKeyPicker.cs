// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// Picks the keycap of the <see cref="IntroKeyboard"/> that lights up for each character the intro types: a random letter key
    /// on the half of the keyboard the character is typed on, and the space bar for a space.
    /// </summary>
    /// <remarks>
    /// The randomness is balanced: within a half no key comes up again before every other has, none that is still lit is picked,
    /// and each is one of the three that best centre the half's last few keys on its middle, with a lean towards keys far from
    /// the last one. So the light keeps moving about the half and never drifts to one side of it.
    /// </remarks>
    public class IntroKeyPicker
    {
        /// <summary>
        /// What is typed with the left hand on a full keyboard, whose number row this one lacks.
        /// </summary>
        private const string left_characters = "QWERTASDFGZXCVB12345`~!@#$%";

        private readonly Half left;
        private readonly Half right;
        private readonly int space;

        /// <param name="random">Gives a random number from 0 up to, but not including, the number it is given.</param>
        public IntroKeyPicker(Func<int, int> random)
        {
            var keys = IntroKeyboard.Keys.Select((key, index) => (key.Name, key.Position, Index: index)).ToList();
            var letters = keys.Where(k => k.Name.Length == 1 || k.Name == "Comma" || k.Name == "Period").ToList();

            left = new Half(letters.Where(k => left_characters.Contains(k.Name)).Select(k => (k.Index, k.Position)), random);
            right = new Half(letters.Where(k => !left_characters.Contains(k.Name)).Select(k => (k.Index, k.Position)), random);
            space = keys.Single(k => k.Name == "Space").Index;
        }

        /// <summary>
        /// The key that lights up for <paramref name="character"/>, as its place in <see cref="IntroKeyboard.Keys"/>.
        /// </summary>
        /// <param name="character">The character typed.</param>
        /// <param name="lit">The keys still lit.</param>
        public int Pick(char character, IReadOnlyCollection<int> lit)
        {
            if (character == ' ')
                return space;

            // An accented letter counts as its plain one.
            char plain = char.IsSurrogate(character) ? character : character.ToString().Normalize(NormalizationForm.FormD)[0];
            return (left_characters.Contains(char.ToUpperInvariant(plain)) ? left : right).Pick(lit);
        }

        private class Half
        {
            private readonly List<(int Index, Vector2 Offset)> keys;
            private readonly Func<int, int> random;
            private readonly List<(int Index, Vector2 Offset)> bag = new List<(int Index, Vector2 Offset)>();
            private readonly List<Vector2> recent = new List<Vector2>();

            public Half(IEnumerable<(int Index, Vector2 Position)> keys, Func<int, int> random)
            {
                var all = keys.ToList();
                var middle = all.Aggregate(Vector2.Zero, (sum, k) => sum + k.Position) / all.Count;

                this.keys = all.Select(k => (k.Index, k.Position - middle)).ToList();
                this.random = random;
            }

            public int Pick(IReadOnlyCollection<int> lit)
            {
                if (bag.Count == 0)
                    bag.AddRange(keys);

                var candidates = bag.Where(k => !lit.Contains(k.Index)).ToList();
                if (candidates.Count == 0)
                    candidates = keys.Where(k => !lit.Contains(k.Index)).ToList();
                if (candidates.Count == 0)
                    candidates = keys;

                (int Index, Vector2 Offset) pick;

                if (recent.Count == 0)
                    pick = candidates[random(candidates.Count)];
                else
                {
                    var sum = recent.Aggregate(Vector2.Zero, (total, offset) => total + offset);
                    var ordered = candidates.OrderBy(k => (sum + k.Offset).Length - 0.35f * (k.Offset - recent[^1]).Length).ThenBy(k => k.Index).ToList();
                    pick = ordered[random(Math.Min(3, ordered.Count))];
                }

                bag.Remove(pick);
                recent.Add(pick.Offset);
                if (recent.Count > 3)
                    recent.RemoveAt(0);

                return pick.Index;
            }
        }
    }
}

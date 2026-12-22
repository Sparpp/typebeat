// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The romaji guide under a Japanese Polyglot lyric: the romaji of the character the caret is on, the typed
    /// letters apart from the rest. It used to show only the letters typed so far, which vanished as each
    /// character completed, so a one-letter character never showed anything.
    /// </summary>
    [TestFixture]
    public class JapaneseRomajiGuideTest
    {
        /// <summary>With no mapper romaji, the guide spells the familiar way: Hepburn, whole syllables, n for a final ん.</summary>
        [TestCase("し", "shi")]
        [TestCase("ち", "chi")]
        [TestCase("つ", "tsu")]
        [TestCase("ふ", "fu")]
        [TestCase("じ", "ji")]
        [TestCase("しゃ", "sha")]
        [TestCase("ちょ", "cho")]
        [TestCase("か", "ka")]
        [TestCase("ー", "-")]
        [TestCase("は", "ha")]
        [TestCase("っか", "kka")]
        [TestCase("っち", "tchi")]
        [TestCase("ん", "n")]
        [TestCase("んな", "nna")]
        [TestCase("かんじ", "kanji")]
        [TestCase("ちから", "chikara")]
        public void TheGuideSpellsTheFamiliarWay(string kana, string spelling)
            => Assert.That(JapaneseRomaji.GuideInput(kana, string.Empty), Is.EqualTo(spelling));

        [Test]
        public void ANasalBeforeAVowelNeedsItsSecondN()
            => Assert.That(JapaneseRomaji.GuideInput("ん", string.Empty, "あ"), Is.EqualTo("nn"));

        /// <summary>The player's own spelling takes over from its first letter that differs.</summary>
        [TestCase("し", "s", "shi")]
        [TestCase("し", "si", "si")]
        [TestCase("ち", "t", "ti")]
        [TestCase("ち", "c", "chi")]
        [TestCase("つ", "tu", "tu")]
        [TestCase("ふ", "h", "hu")]
        [TestCase("しゃ", "sy", "sya")]
        [TestCase("ちから", "ti", "tikara")]
        [TestCase("ん", "nn", "nn")]
        public void TheGuideFollowsThePlayersSpelling(string kana, string typed, string spelling)
            => Assert.That(JapaneseRomaji.GuideInput(kana, typed), Is.EqualTo(spelling));

        /// <summary>The mapper's romaji is shown first, and kept for whatever the player has not typed yet.</summary>
        [TestCase("つき", "", "tuki", "tuki")]
        [TestCase("ちから", "", "tikara", "tikara")]
        [TestCase("ちから", "c", "tikara", "chikara")]
        [TestCase("ちから", "chi", "tikara", "chikara")]
        [TestCase("ちから", "ti", "chikara", "tikara")]
        [TestCase("は", "", "wa", "wa")]
        [TestCase("を", "", "o", "o")]
        public void TheMappersSpellingComesFirst(string kana, string typed, string preferred, string spelling)
            => Assert.That(JapaneseRomaji.GuideInput(kana, typed, preferred: preferred), Is.EqualTo(spelling));

        [Test]
        public void AnInvalidPrefixHasNoSpelling()
            => Assert.That(JapaneseRomaji.GuideInput("か", "x"), Is.Null);

        /// <summary>The mapper's word romaji is cut to the character the caret is on.</summary>
        [Test]
        public void EachCharacterTakesItsPartOfTheMappersWord()
        {
            var plan = planFor("力 持ち", "chikara moti");

            Assert.Multiple(() =>
            {
                Assert.That(plan.RomajiGuide(0, string.Empty), Is.EqualTo((string.Empty, "chikara")));
                Assert.That(plan.RomajiGuide(1, string.Empty), Is.EqualTo((string.Empty, "mo")));
                Assert.That(plan.RomajiGuide(2, string.Empty), Is.EqualTo((string.Empty, "ti")), "the mapper wrote ti, not chi");
                Assert.That(plan.RomajiGuide(2, "c"), Is.EqualTo(("c", "hi")), "and the player's c switches it to chi");
            });
        }

        [Test]
        public void AParticleKeepsTheMappersPronunciation()
        {
            var plan = planFor("君 は", "kimi wa");

            Assert.That(plan.RomajiGuide(1, string.Empty), Is.EqualTo((string.Empty, "wa")));
        }

        [Test]
        public void ACharacterWithoutAMapperSpellingIsSpelledTheFamiliarWay()
        {
            var plan = planFor("顔 出して", "kao dasite");

            Assert.Multiple(() =>
            {
                Assert.That(plan.RomajiGuide(2, string.Empty), Is.EqualTo((string.Empty, "si")), "the mapper's si");
                Assert.That(JapaneseInputPlan.Create("出して").RomajiGuide(1, string.Empty), Is.EqualTo((string.Empty, "shi")), "no mapper romaji");
            });
        }

        [Test]
        public void TheGuideIsHiddenOffAJapaneseCharacter()
            => Assert.That(JapaneseInputPlan.Create("月、と").RomajiGuide(1, string.Empty), Is.Null);

        private static JapaneseInputPlan planFor(string original, string romaji)
        {
            string[] words = romaji.Split(' ');
            string[] originals = original.Split(' ');
            var line = new LyricLine
            {
                RawText = romaji, Original = string.Concat(originals), StartTime = 0, EndTime = 1000 + 2000 * words.Length, SingEndTime = 800 + 2000 * words.Length,
                Units = words.Select((word, i) => new TimedUnit { Text = word, Original = originals[i], StartTime = 1000 + 2000 * i, EndTime = 2800 + 2000 * i }).ToArray(),
            };
            return JapaneseInputPlan.Create(string.Concat(originals), line, characterTiming: true);
        }
    }
}

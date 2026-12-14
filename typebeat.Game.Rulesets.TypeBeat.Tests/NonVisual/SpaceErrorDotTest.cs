// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using NUnit.Framework;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The space error dot marks a wrong character typed into a space between words.
    /// <see cref="LyricLineDisplay.ComputeSpaceErrorDots"/> is the rule the renderer uses.
    ///
    /// <para>Cells are hand-built rather than played out of an engine on purpose: the rule reads
    /// exactly four properties (expected char, typeable, state, typed char) and the cases that matter are
    /// combinations no single play produces on one line. Pinning the function over those directly
    /// keeps this a test of the rule rather than a second test of the engine.</para>
    /// </summary>
    [TestFixture]
    public class SpaceErrorDotTest
    {
        private static TypingCell cell(char expected, bool typeable, CellState state)
        {
            var c = new TypingCell(expected, typeable, 0);
            c.State = state;
            return c;
        }

        /// <summary>An ordinary lyric character.</summary>
        private static TypingCell letter(char expected, CellState state) => cell(expected, true, state);

        /// <summary>The inter-word gap: a TYPEABLE space cell, which is what makes it a boundary.</summary>
        private static TypingCell gap(CellState state) => cell(' ', true, state);

        /// <summary>Punctuation the default stream keeps: not typeable, so it rides inside its word
        /// and is never a boundary. The engine leaves these <see cref="CellState.AutoSkipped"/>.</summary>
        private static TypingCell mark(char expected) => cell(expected, false, CellState.AutoSkipped);

        private static void assertDots(IReadOnlyList<TypingCell> cells, params bool[] expected)
        {
            bool[] actual = LyricLineDisplay.ComputeSpaceErrorDots(cells);

            Assert.That(actual.Length, Is.EqualTo(cells.Count), "one flag per cell");

            for (int i = 0; i < expected.Length; i++)
                Assert.That(actual[i], Is.EqualTo(expected[i]), $"cell {i}");
        }

        /// <summary>
        /// An untyped, missed, or abandoned gap has no typed wrong character to mark.
        /// </summary>
        [TestCase(CellState.Untyped)]
        [TestCase(CellState.Missed)]
        [TestCase(CellState.Abandoned)]
        public void TestAnUnacceptedGapNeverEarnsADot(CellState gapState)
        {
            assertDots(new[]
                {
                    letter('a', CellState.Wrong),
                    letter('b', CellState.Missed),
                    gap(gapState),
                    letter('c', CellState.Untyped),
                },
                false, false, false, false);
        }

        /// <summary>
        /// A MASHED SPACE EARNS ITS OWN DOT, with every word around it clean. Under Space to Skip a
        /// wrong letter on a word gap parks the caret there and the error lives in the SPACE, not in
        /// the word behind it - so the marker has to come from the gap's own TypedChar. Requiring a
        /// flawed word first meant a player who mistyped straight onto the gap saw no dot at all and
        /// only the red character (which the dot setting is supposed to replace).
        /// </summary>
        [Test]
        public void TestAMistypedGapEarnsItsOwnDotFromACleanWord()
        {
            var cells = new[]
            {
                letter('a', CellState.Correct),
                letter('b', CellState.Correct),
                gap(CellState.Wrong),
                letter('c', CellState.Untyped),
            };

            cells[2].TypedChar = 'q';

            assertDots(cells, false, false, true, false);
        }

        /// <summary>
        /// A CLEANLY PASSED WORD EARNS NOTHING - including when the space itself was typed. A correct
        /// space press records its character on the cell exactly as a wrong one does (the engine keeps
        /// <see cref="TypingCell.TypedChar"/> through every resolution), so a rule that read "the gap
        /// holds a character" dotted every word a player simply spaced past. Only the STATE says the
        /// gap holds a mistake.
        /// </summary>
        [Test]
        public void TestAWordSpacedPastCleanlyEarnsNoDot()
        {
            var cells = new[]
            {
                letter('a', CellState.Correct),
                letter('b', CellState.Correct),
                gap(CellState.Correct),
                letter('c', CellState.Correct),
            };

            cells[2].TypedChar = ' ';

            assertDots(cells, false, false, false, false);
        }

        /// <summary>A resolved gap has no current typo, even if it remembers an earlier character.</summary>
        [Test]
        public void TestPayingTheSpaceClearsTheDot()
        {
            var cells = new[]
            {
                letter('a', CellState.Wrong),
                letter('b', CellState.Correct),
                gap(CellState.Correct),
                letter('c', CellState.Correct),
            };

            cells[2].TypedChar = 'x';

            assertDots(cells, false, false, false, false);
        }

        /// <summary>
        /// The gap draws the dot instead of its wrong character. With the marker on the dot is the
        /// whole mark and the gap goes blank; with the marker off the character is the only thing that can show a
        /// typo in a space at all, so it comes back and is replaced by each further press (the engine
        /// keeps one character on the cell, so one backspace erases it and one cell carries the miss).
        /// </summary>
        [Test]
        public void TestTheDotReplacesTheCharacterRatherThanStackingOnIt()
        {
            var flawedGap = gap(CellState.Wrong);
            flawedGap.TypedChar = 'x';

            // Marker on, gap dotted: blank. If no dot is drawn, the typed character
            // remains visible so an undotted gap typo can still be seen.
            Assert.That(LyricLineDisplay.GapGlyph(spaceErrorDotsEnabled: true, dotted: true, ' ', CellState.Wrong, 'x'),
                Is.EqualTo(' '), "the dot is the whole mark");
            Assert.That(LyricLineDisplay.GapGlyph(spaceErrorDotsEnabled: true, dotted: false, ' ', CellState.Wrong, 'x'),
                Is.EqualTo('x'), "an undotted gap still shows its typo");

            // Marker off: the typed character, replaced as further presses arrive.
            Assert.That(LyricLineDisplay.GapGlyph(spaceErrorDotsEnabled: false, dotted: false, ' ', CellState.Wrong, 'x'),
                Is.EqualTo('x'));
            flawedGap.TypedChar = 'y';
            Assert.That(LyricLineDisplay.GapGlyph(spaceErrorDotsEnabled: false, dotted: true, ' ', CellState.Wrong, 'y'),
                Is.EqualTo('y'), "the latest press replaces the character; it never accumulates");

            // A gap in any other state, and a letter, are untouched by the setting.
            Assert.That(LyricLineDisplay.GapGlyph(spaceErrorDotsEnabled: true, dotted: true, ' ', CellState.Correct, 'x'),
                Is.EqualTo(' '), "a resolved gap with no typo has no character to show");
            Assert.That(LyricLineDisplay.GapGlyph(spaceErrorDotsEnabled: true, dotted: true, 'a', CellState.Wrong, 'a'),
                Is.EqualTo('a'), "lyric cells never route through the gap rule");
        }

        /// <summary>
        /// A word's state never dots a correctly typed following space.
        /// </summary>
        [TestCase(CellState.Wrong)]
        [TestCase(CellState.Missed)]
        [TestCase(CellState.Abandoned)]
        [TestCase(CellState.Untyped)]
        public void TestWordStatesDoNotDotAnAcceptedGap(CellState state)
        {
            assertDots(new[]
                {
                    letter('a', CellState.Correct),
                    letter('b', state),
                    gap(CellState.Correct),
                    letter('c', CellState.Correct),
                },
                false, false, false, false);
        }

        /// <summary>
        /// A typo inside a word does not mark either surrounding space.
        /// </summary>
        [Test]
        public void TestAWordTypoDoesNotMarkSurroundingSpaces()
        {
            assertDots(new[]
                {
                    letter('a', CellState.Correct),
                    letter('b', CellState.Correct),
                    gap(CellState.Correct),
                    letter('c', CellState.Correct),
                    letter('d', CellState.Wrong),
                    gap(CellState.Correct),
                    letter('e', CellState.Correct),
                    letter('f', CellState.Correct),
                },
                false, false, false, false, false, false, false, false);
        }

        /// <summary>
        /// A gap's own state is charged to the boundary and never to the word after it: a spoiled
        /// boundary carries its OWN dot (the mistake is the space) while the cleanly typed word after
        /// it leaves that word's gap undotted.
        /// </summary>
        [Test]
        public void TestASpoiledGapDoesNotFlawTheNextWord()
        {
            var cells = new[]
                {
                    letter('a', CellState.Wrong),
                    gap(CellState.Wrong),
                    letter('b', CellState.Correct),
                    gap(CellState.Correct),
                    letter('c', CellState.Correct),
                };
            cells[1].TypedChar = 'x';
            assertDots(cells, false, true, false, false, false);
        }

        /// <summary>
        /// Neither a lyric typo nor punctuation marks an accepted space.
        /// </summary>
        [Test]
        public void TestPunctuationIsNeitherABoundaryNorAFlaw()
        {
            // "a, b": the lyric typo does not mark the gap.
            assertDots(new[]
                {
                    letter('a', CellState.Wrong),
                    mark(','),
                    gap(CellState.Correct),
                    letter('b', CellState.Correct),
                },
                false, false, false, false);
        }

        /// <summary>A one-word line has no gap to draw in, however badly it went, and an empty line
        /// returns an empty result rather than throwing.</summary>
        [Test]
        public void TestALineWithNoGapsHasNoDots()
        {
            assertDots(new[]
                {
                    letter('a', CellState.Wrong),
                    letter('b', CellState.Missed),
                },
                false, false);

            Assert.That(LyricLineDisplay.ComputeSpaceErrorDots(System.Array.Empty<TypingCell>()), Is.Empty);
        }
    }
}

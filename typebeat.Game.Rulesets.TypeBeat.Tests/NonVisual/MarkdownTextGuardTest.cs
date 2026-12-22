// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using Markdig.Extensions.Tables;
using NUnit.Framework;
using typebeat.Game.Graphics.Containers.Markdown;
using typebeat.Game.Overlays.Comments;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The framework's markdown container parses its text in load and in Update with nothing around the
    /// parse, and Markdig throws on text nested past its depth limit. A comment is another player's
    /// text, so the game's container must not hand the framework text that throws.
    /// </summary>
    [TestFixture]
    public class MarkdownTextGuardTest
    {
        [TestCase("> ", 300)] // nested quotes
        [TestCase("- ", 300)] // nested lists
        [TestCase(">", 2000)]
        public void TextNestedPastTheParsersLimitIsNotShown(string nesting, int depth)
        {
            var comment = new CommentMarkdownContainer { Text = string.Concat(Enumerable.Repeat(nesting, depth)) + "x" };

            Assert.That(comment.Text, Is.Empty);
        }

        /// <summary>The framework's table throws on a cell without a column definition, or without a header cell above it.</summary>
        [TestCase("-|:\n-|")]
        [TestCase("a|b\n-|-\nc|d|e|f|g|h")]
        public void EveryTableCellHasAColumn(string text)
        {
            var table = Markdig.Markdown.Parse(text, new OsuMarkdownContainerOptions().BuildPipeline()).OfType<Table>().Single();

            _ = new OsuMarkdownTable(table);

            int columns = ((TableRow)table[0]).Count;
            Assert.That(table.Cast<TableRow>().Select(row => row.Count), Is.All.EqualTo(columns));
            Assert.That(table.ColumnDefinitions, Has.Count.GreaterThanOrEqualTo(columns));
        }

        [Test]
        public void ATableIsNotFilledUpToMoreCellsThanCanBeDrawn()
        {
            string text = string.Concat(Enumerable.Repeat("a|", 250)) + "\n" + string.Concat(Enumerable.Repeat("-|", 250)) + "\n" + string.Concat(Enumerable.Repeat("|\n", 480));
            var table = Markdig.Markdown.Parse(text, new OsuMarkdownContainerOptions().BuildPipeline()).OfType<Table>().Single();

            _ = new OsuMarkdownTable(table);

            Assert.That(table.Cast<TableRow>().Sum(row => row.Count), Is.InRange(250, text.Length));
        }

        [TestCase("")]
        [TestCase("an ordinary comment, with a [link](https://typebeat.sh) and **bold**")]
        [TestCase("> > > a quote of a quote of a quote\n\n- a list\n  - in a list")]
        public void OrdinaryTextIsKeptAsWritten(string text)
            => Assert.That(new CommentMarkdownContainer { Text = text }.Text, Is.EqualTo(text));
    }
}

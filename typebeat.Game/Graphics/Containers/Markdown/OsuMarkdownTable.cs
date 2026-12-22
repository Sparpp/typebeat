// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using Markdig.Extensions.Tables;
using osu.Framework.Graphics.Containers.Markdown;

namespace typebeat.Game.Graphics.Containers.Markdown
{
    public partial class OsuMarkdownTable : MarkdownTable
    {
        public OsuMarkdownTable(Table table)
            : base(table)
        {
            // The framework looks up a column definition and a header cell for every cell, and throws in load or
            // Update where there is none. Markdig can leave a table short of both ("-|:\n-|" is one).
            int columns = (table.FirstOrDefault() as TableRow)?.Count ?? 0;

            // Every row is filled up to the header's width, so a comment of 2,000 characters could ask for 100,000 cells
            // and stop the game for seconds. A written cell takes a character: keep no more cells than the table has text.
            while (table.Count > (columns == 0 ? 0 : Math.Max(1, table.Span.Length / columns)))
                table.RemoveAt(table.Count - 1);

            foreach (var row in table.OfType<TableRow>())
            {
                while (row.Count > columns)
                    row.RemoveAt(row.Count - 1);
            }

            while (table.ColumnDefinitions.Count < columns)
                table.ColumnDefinitions.Add(new TableColumnDefinition());
        }

        protected override MarkdownTableCell CreateTableCell(TableCell cell, TableColumnDefinition definition, bool isHeading) => new OsuMarkdownTableCell(cell, definition, isHeading);
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Shapes;
using osuTK;
using typebeat.Game.Graphics.Sprites;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    public partial class LyricLineDisplay
    {
        /// <summary>
        /// Spare drawables shared by every line of one <see cref="LyricStage"/>: the letters, and
        /// the glyph fills, flat approach bars and judgement bars. The stage mounts only the rows
        /// around the focused line and evicts the rest, so without this every line transition built
        /// a row of new sprites (and their draw nodes) and threw an old one away. An evicted line
        /// hands everything here (<see cref="ReturnDrawablesToPool"/>) and a line being built takes
        /// from here before making anything new.
        ///
        /// <para>A spare carries nothing over. A letter is set back to exactly what a new one
        /// starts as (its transforms cleared and every property the line writes rewritten), and an
        /// indicator drawable is repainted in full by the line it is lent to, every frame it shows.
        /// None of them is a container of anything a line adds, every line of a stage shares the
        /// stage's clock, and spares belong to no parent. The pool holds at most
        /// <see cref="CAPACITY"/> of each kind, disposing any more, and disposes what it still
        /// holds with the stage.</para>
        /// </summary>
        internal sealed class SharedDrawablePool : IDisposable
        {
            /// <summary>More than the rows a stage ever mounts at once hold.</summary>
            internal const int CAPACITY = 1024;

            internal readonly Stack<OsuSpriteText> Cells = new Stack<OsuSpriteText>();
            internal readonly Stack<GlyphColourFill> GlyphColourFills = new Stack<GlyphColourFill>();
            internal readonly Stack<Box> FlatApproachBars = new Stack<Box>();
            internal readonly Stack<JudgementColourBar> JudgementColourBars = new Stack<JudgementColourBar>();

            internal static void Keep<T>(Stack<T> spares, T drawable)
                where T : Drawable
            {
                if (spares.Count < CAPACITY)
                    spares.Push(drawable);
                else
                    drawable.Dispose();
            }

            public void Dispose()
            {
                disposeAll(Cells);
                disposeAll(GlyphColourFills);
                disposeAll(FlatApproachBars);
                disposeAll(JudgementColourBars);
            }

            private static void disposeAll<T>(Stack<T> spares)
                where T : Drawable
            {
                while (spares.TryPop(out var drawable))
                    drawable.Dispose();
            }
        }

        private SharedDrawablePool? sharedPool;
        private bool ownsSharedPool;

        private SharedDrawablePool pool
        {
            get
            {
                if (sharedPool == null)
                {
                    sharedPool = new SharedDrawablePool();
                    ownsSharedPool = true;
                }

                return sharedPool;
            }
        }

        /// <summary>Take spare drawables from (and return them to) <paramref name="shared"/> rather
        /// than a pool of this line's own. Set before the line is loaded.</summary>
        internal void UseSharedPool(SharedDrawablePool shared)
        {
            if (sharedPool != null)
                throw new InvalidOperationException("The pool must be shared before the line uses one.");

            sharedPool = shared;
            ownsSharedPool = false;
        }

        /// <summary>A letter for this line: a spare when the pool has one, as a new one starts.</summary>
        private OsuSpriteText rentCell()
        {
            if (!pool.Cells.TryPop(out var cell))
                return new OsuSpriteText();

            // What the constructor leaves and the line may have changed while it was lent out (its
            // transforms were cleared when it came back). Load writes everything else it sets.
            cell.Shadow = true;
            cell.Alpha = 1;
            cell.Scale = Vector2.One;
            cell.Position = Vector2.Zero;
            cell.Rotation = 0;
            return cell;
        }

        /// <summary>
        /// Hand this line's letters and every indicator drawable it holds back to the pool, for a
        /// line the stage is about to dispose. The line draws no letters afterwards.
        /// </summary>
        internal void ReturnDrawablesToPool()
        {
            // Built is enough: a row can be evicted before it has updated once (the rows mounted
            // for the song's start, when play begins further in), and its letters are all there.
            if (LoadState < LoadState.Ready)
                return;

            for (int i = 0; i < glyphColourFills.Length; i++)
            {
                if (glyphColourFills[i] is { } fill)
                    reclaimGlyphColourFill(i, fill);
            }

            while (idleGlyphColourFills.TryPop(out var fill))
            {
                content.Remove(fill, false);
                SharedDrawablePool.Keep(pool.GlyphColourFills, fill);
            }

            for (int i = 0; i < flatApproachBars.Length; i++)
            {
                if (flatApproachBars[i] is { } bar)
                    reclaimFlatApproachBar(i, bar);
            }

            while (idleFlatApproachBars.TryPop(out var bar))
            {
                content.Remove(bar, false);
                SharedDrawablePool.Keep(pool.FlatApproachBars, bar);
            }

            for (int i = 0; i < judgementColourBars.Length; i++)
            {
                if (judgementColourBars[i] is not { } judgementBar)
                    continue;

                judgementBar.Alpha = 0;
                content.Remove(judgementBar, false);
                SharedDrawablePool.Keep(pool.JudgementColourBars, judgementBar);
            }

            judgementColourBars = Array.Empty<JudgementColourBar?>();

            foreach (var cell in cells)
            {
                content.Remove(cell, false);
                cell.ClearTransforms();
                SharedDrawablePool.Keep(pool.Cells, cell);
            }

            // Nothing of this line may reach a letter that now belongs to another.
            cells = Array.Empty<OsuSpriteText>();
        }

        protected override void Dispose(bool isDisposing)
        {
            base.Dispose(isDisposing);

            if (ownsSharedPool)
                sharedPool?.Dispose();
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osuTK;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Rulesets.TypeBeat.Edit.Review
{
    /// <summary>
    /// A row of <see cref="ReviewFlagMarker"/>s, one per flag. Past <see cref="SPREAD_LIMIT"/> marks the spacing
    /// tightens until they overlap, so the row never grows wider than that many while every flag keeps its own mark.
    /// Marks are kept and reused between updates; the unused ones are hidden.
    /// </summary>
    public partial class ReviewMarkerFlow : FillFlowContainer<ReviewFlagMarker>
    {
        public const int SPREAD_LIMIT = 8;

        private const float spacing = 3;

        /// <summary>Called when one of the marks is clicked.</summary>
        public Action<ReviewFlagMarker>? MarkerClicked;

        /// <summary>How many marks are showing.</summary>
        public int Shown { get; private set; }

        public ReviewMarkerFlow()
        {
            AutoSizeAxes = Axes.Both;
            Direction = FillDirection.Horizontal;
            Spacing = new Vector2(spacing, 0);
            LayoutDuration = 0;
        }

        public void Set(IReadOnlyList<ReviewFlagEntry> entries)
        {
            begin(entries.Count);

            for (int i = 0; i < entries.Count; i++)
                Children[i].Set(entries[i].Flag);
        }

        public void Set(IReadOnlyList<APIMapReviewFlag> flags)
        {
            begin(flags.Count);

            for (int i = 0; i < flags.Count; i++)
                Children[i].Set(flags[i]);
        }

        /// <summary>The showing mark of the flag with <paramref name="key"/>, or null.</summary>
        public ReviewFlagMarker? MarkerFor(long key)
        {
            for (int i = 0; i < Shown; i++)
            {
                if (Children[i].Key == key)
                    return Children[i];
            }

            return null;
        }

        private void begin(int count)
        {
            while (Count < count)
                Add(new ReviewFlagMarker { Clicked = m => MarkerClicked?.Invoke(m) });

            for (int i = 0; i < Count; i++)
                Children[i].Alpha = i < count ? 1 : 0;

            Shown = count;

            // An empty row takes no room at all: a present flow would still count its margin in a parent's auto size.
            Alpha = count > 0 ? 1 : 0;

            // Overlapping past the limit: the marks span what SPREAD_LIMIT of them would.
            float gap = count <= SPREAD_LIMIT
                ? spacing
                : (SPREAD_LIMIT * (ReviewFlagMarker.WIDTH + spacing) - spacing - count * ReviewFlagMarker.WIDTH) / (count - 1);

            Spacing = new Vector2(gap, 0);
        }
    }
}

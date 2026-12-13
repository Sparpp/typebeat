// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// A ruleset's layer over the editor's screens for map reviews (see <see cref="Rulesets.Ruleset.CreateEditorReviewLayer"/>).
    /// It draws a review's flags on the fields of the setup and timing screens and on their tabs, and while flags are being
    /// placed it keeps those two screens read-only: it takes every press on them, and picks what was pressed to be flagged.
    /// </summary>
    /// <remarks>
    /// The editor puts it over the screens and under the top bar, so the top bar's menus stay above it, and puts
    /// <see cref="CreateTabProxy"/> over the top bar. The layer finds its way around the editor through
    /// <see cref="IEditorReviewSurface"/>. The keyboard is the editor's to keep away from those screens while placing: no key
    /// reaches them and nothing on them keeps focus.
    /// </remarks>
    public abstract partial class EditorReviewLayer : CompositeDrawable
    {
        protected EditorReviewLayer()
        {
            RelativeSizeAxes = Axes.Both;
        }

        /// <summary>
        /// What the layer draws on the screen tabs, as a proxy for the editor to put over the top bar. It takes no input.
        /// </summary>
        public abstract Drawable CreateTabProxy();
    }
}

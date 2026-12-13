// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using osu.Framework.Bindables;
using osu.Framework.Graphics;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// What a ruleset's <see cref="EditorReviewLayer"/> sees of the editor it sits in: which screen is shown, where the
    /// screens are drawn and where the screen tabs are. The editor caches itself as this for the layer.
    /// </summary>
    public interface IEditorReviewSurface
    {
        /// <summary>The screen the editor is switched to.</summary>
        IBindable<EditorScreenMode> Mode { get; }

        /// <summary>The screen shown for <see cref="Mode"/>, once one has been made. It may still be loading.</summary>
        EditorScreen? CurrentScreen { get; }

        /// <summary>The area the screens are drawn in, between the top bar and the bottom bar.</summary>
        Drawable ScreenArea { get; }

        /// <summary>The text of the tab that switches to <paramref name="mode"/>, or null when there is no such tab.</summary>
        Drawable? TabLabelFor(EditorScreenMode mode);
    }
}

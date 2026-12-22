// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using Android.Runtime;
using Android.Text;
using Android.Views;
using AndroidX.Core.View;
using osu.Framework.Bindables;
using typebeat.Game.Input;

namespace typebeat.Android
{
    /// <summary>
    /// Android's own keyboard: how much of the game it covers, and plain keys on it for typing lyrics.
    /// </summary>
    public class AndroidOnScreenKeyboard : IOnScreenKeyboard
    {
        /// <summary>
        /// Keys that each type their own character at once: no suggestions, corrections or swiping. Keyboards only
        /// agree on dropping all of those for a password that is shown.
        /// </summary>
        private const InputTypes plain_keys = InputTypes.TextVariationVisiblePassword | InputTypes.TextFlagNoSuggestions;

        private readonly Bindable<float> coveredHeight = new Bindable<float>();

        public IBindable<float> CoveredHeight => coveredHeight;

        private readonly Action<Action> schedule;

        /// <param name="schedule">Runs an action on the game's update thread. Android tells all of this on its own.</param>
        public AndroidOnScreenKeyboard(Action<Action> schedule)
        {
            this.schedule = schedule;
        }

        /// <param name="layout">SDL's layout, which holds the game's surface and the text field the keyboard types into.</param>
        public void Attach(ViewGroup layout)
        {
            layout.ViewTreeObserver!.GlobalFocusChange += (_, e) => usePlainKeys(e.NewFocus);

            // Insets are only passed on for the keyboard from Android 11. Before that it causes a layout.
            layout.ViewTreeObserver!.GlobalLayout += (_, _) => updateCoveredHeight(layout, ViewCompat.GetRootWindowInsets(layout));
            ViewCompat.SetOnApplyWindowInsetsListener(layout, new InsetsListener(insets => updateCoveredHeight(layout, insets)));
        }

        private void updateCoveredHeight(View layout, WindowInsetsCompat? insets)
        {
            if (insets == null || layout.Height == 0)
                return;

            float covered = (float)insets.GetInsets(WindowInsetsCompat.Type.Ime())!.Bottom / layout.Height;
            schedule(() => coveredHeight.Value = covered);
        }

        /// <summary>
        /// SDL focuses its text field right before it opens the keyboard, which asks the field for its type next. SDL
        /// only marks text that wants plain keys as not to be corrected, which most keyboards still show suggestions for.
        /// </summary>
        private static void usePlainKeys(View? view)
        {
            if (view?.Class.SimpleName != "SDLDummyEdit")
                return;

            IntPtr field = JNIEnv.GetFieldID(view.Class.Handle, "input_type", "I");
            var type = (InputTypes)JNIEnv.GetIntField(view.Handle, field);

            if ((type & (InputTypes.MaskClass | InputTypes.MaskVariation | InputTypes.TextFlagAutoCorrect)) == InputTypes.ClassText)
                JNIEnv.SetField(view.Handle, field, (int)(type | plain_keys));
        }

        private class InsetsListener : Java.Lang.Object, IOnApplyWindowInsetsListener
        {
            private readonly Action<WindowInsetsCompat> onInsets;

            public InsetsListener(Action<WindowInsetsCompat> onInsets)
            {
                this.onInsets = onInsets;
            }

            public WindowInsetsCompat OnApplyWindowInsets(View? v, WindowInsetsCompat? insets)
            {
                onInsets(insets!);
                return ViewCompat.OnApplyWindowInsets(v!, insets!)!;
            }
        }
    }
}

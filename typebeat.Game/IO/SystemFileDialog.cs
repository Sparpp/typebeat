// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using osu.Framework;
using osu.Framework.Logging;
using osu.Framework.Platform;
using SDL;

namespace typebeat.Game.IO
{
    /// <summary>
    /// The operating system's own "open file" dialog (File Explorer's on Windows), through SDL3. The framework's
    /// <see cref="GameHost.CreateSystemFileSelector"/> has none on desktop.
    /// </summary>
    public static unsafe class SystemFileDialog
    {
        /// <summary>
        /// Opens the dialog for one file, if this build can. The game keeps running behind it.
        /// </summary>
        /// <param name="host">The running host.</param>
        /// <param name="filterName">What the dialog calls the kind of file it lists.</param>
        /// <param name="extensions">The extensions it lists, with their leading dot.</param>
        /// <param name="closed">
        /// Called once, on any thread, with the chosen file, or with <c>null</c> when the player cancelled.
        /// </param>
        /// <param name="failed">Called once instead of <paramref name="closed"/>, on any thread, when the system could not show the dialog.</param>
        /// <returns>Whether the dialog was asked for. Neither callback is called otherwise.</returns>
        public static bool Open(GameHost host, string filterName, IEnumerable<string> extensions, Action<string?> closed, Action failed)
        {
            // Headless, or a window that is not SDL3's (macOS). Tablets have the framework's, which the game's own file browser shows:
            // SDL's answers with an address there, not with a file.
            if (host.Window == null || !FrameworkEnvironment.UseSDL3 || RuntimeInfo.IsMobile)
                return false;

            var request = new Request(filterName, string.Join(';', extensions.Select(e => e.TrimStart('.'))), closed, failed);

            // SDL shows dialogs from the main thread only, which is the one that runs input.
            host.InputThread.Scheduler.Add(() => show(request));
            return true;
        }

        private static void show(Request request)
        {
            SDL_Window* window = SDL3.SDL_GetKeyboardFocus();

            // The dialog belongs to the game's window, so it stays above it. A window in exclusive fullscreen minimises when
            // it loses the focus to the dialog, and would take a dialog of its own down with it.
            if (window != null
                && (SDL3.SDL_GetWindowFlags(window) & SDL_WindowFlags.SDL_WINDOW_FULLSCREEN) != 0
                && SDL3.SDL_GetWindowFullscreenMode(window) != null)
                window = null;

            SDL3.SDL_ShowOpenFileDialog(&onClosed, GCHandle.ToIntPtr(GCHandle.Alloc(request)), window, request.Filter, 1, (byte*)null, false);
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static void onClosed(IntPtr userdata, byte** files, int filter)
        {
            var handle = GCHandle.FromIntPtr(userdata);
            var request = (Request)handle.Target!;

            handle.Free();

            // An exception must not reach the native caller.
            try
            {
                request.FreeFilter();

                if (files == null)
                {
                    Logger.Log($"The system file dialog could not be shown: {SDL3.SDL_GetError()}");
                    request.Failed();
                }
                else
                    request.Closed(Marshal.PtrToStringUTF8((IntPtr)files[0]));
            }
            catch (Exception e)
            {
                Logger.Error(e, "Handling the system file dialog's answer failed");
            }
        }

        /// <summary>One dialog: who to tell, and the filter, which SDL reads for as long as the dialog is open.</summary>
        private class Request
        {
            public readonly Action<string?> Closed;
            public readonly Action Failed;
            public readonly SDL_DialogFileFilter* Filter;

            public Request(string filterName, string pattern, Action<string?> closed, Action failed)
            {
                Closed = closed;
                Failed = failed;

                Filter = (SDL_DialogFileFilter*)NativeMemory.Alloc((nuint)sizeof(SDL_DialogFileFilter));
                Filter->name = (byte*)Marshal.StringToCoTaskMemUTF8(filterName);
                Filter->pattern = (byte*)Marshal.StringToCoTaskMemUTF8(pattern);
            }

            public void FreeFilter()
            {
                Marshal.FreeCoTaskMem((IntPtr)Filter->name);
                Marshal.FreeCoTaskMem((IntPtr)Filter->pattern);
                NativeMemory.Free(Filter);
            }
        }
    }
}

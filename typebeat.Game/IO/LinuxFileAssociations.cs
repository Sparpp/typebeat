// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using osu.Framework.Logging;

namespace typebeat.Game.IO
{
    /// <summary>
    /// Makes map, replay and skin files open the game on Linux, as WindowsAssociationManager does on Windows. The AppImage is not installed
    /// by anything, so the game registers itself for the user as it starts. Everything written is the user's own (under XDG_DATA_HOME), and
    /// written again only when it differs, as after the AppImage was moved.
    /// </summary>
    public static class LinuxFileAssociations
    {
        public const string DESKTOP_FILE = @"typebeat-files.desktop";

        private const string mime_file = @"typebeat.xml";
        private const string icon_name = @"typebeat";

        private record FileType(string Extension, string MimeType, string Description);

        private static readonly FileType[] own_types =
        {
            new FileType(@".typb", @"application/x-typebeat-beatmap", @"type!beat Beatmap"),
            new FileType(TypeBeatFileExtensions.REPLAY, @"application/x-typebeat-replay", @"type!beat Replay"),
            new FileType(TypeBeatFileExtensions.SKIN, @"application/x-typebeat-skin", @"type!beat Skin"),
        };

        /// <summary>
        /// The ones osu! has too, by the names its packages give them. Whoever opens them already keeps them.
        /// </summary>
        private static readonly FileType[] shared_types =
        {
            new FileType(@".osz", @"application/x-osu-beatmap-archive", @"type!beat Beatmap"),
            new FileType(TypeBeatFileExtensions.OSU_REPLAY, @"application/x-osu-replay", @"type!beat Replay"),
            new FileType(TypeBeatFileExtensions.OSU_SKIN, @"application/x-osu-skin-archive", @"type!beat Skin"),
        };

        /// <summary>
        /// Registers the AppImage this process runs from, if it does run from one.
        /// </summary>
        public static void InstallForAppImage()
        {
            try
            {
                string? appImage = Environment.GetEnvironmentVariable(@"APPIMAGE");
                string? appDirectory = Environment.GetEnvironmentVariable(@"APPDIR");

                // Both are also set for a program that another AppImage started.
                if (string.IsNullOrEmpty(appImage) || string.IsNullOrEmpty(appDirectory)
                                                   || !AppContext.BaseDirectory.StartsWith(appDirectory.TrimEnd('/') + '/', StringComparison.Ordinal))
                    return;

                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                string dataHome = directoryFrom(@"XDG_DATA_HOME", Path.Combine(home, @".local", @"share"));
                string[] others = directoryFrom(@"XDG_DATA_DIRS", @"/usr/local/share:/usr/share").Split(':', StringSplitOptions.RemoveEmptyEntries);

                if (Install(appImage, Path.Combine(appDirectory, @"typebeat.png"), dataHome, others))
                {
                    run(@"update-mime-database", Path.Combine(dataHome, @"mime"));
                    run(@"update-desktop-database", Path.Combine(dataHome, @"applications"));
                }
            }
            catch (Exception e)
            {
                // Never in the way of the game.
                Logger.Log($@"Could not register the file types: {e.Message}");
            }

            static string directoryFrom(string variable, string fallback) => Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value ? value : fallback;
        }

        /// <summary>
        /// Writes the file types and what opens them under <paramref name="dataHome"/>.
        /// </summary>
        /// <param name="executable">What to open the files with.</param>
        /// <param name="icon">The icon to give them, a PNG file 256 pixels wide.</param>
        /// <param name="dataHome">The user's data directory.</param>
        /// <param name="otherDataDirectories">Where else programs say which types they open.</param>
        /// <returns>Whether anything has changed.</returns>
        public static bool Install(string executable, string icon, string dataHome, IEnumerable<string> otherDataDirectories)
        {
            var handled = otherDataDirectories.Prepend(dataHome).SelectMany(typesOpenedByOthers).ToHashSet();
            var types = own_types.Concat(shared_types.Where(t => !handled.Contains(t.MimeType))).ToArray();

            bool changed = write(Path.Combine(dataHome, @"mime", @"packages", mime_file), mimePackage(types));
            changed |= write(Path.Combine(dataHome, @"applications", DESKTOP_FILE), desktopEntry(executable, types));

            string iconTarget = Path.Combine(dataHome, @"icons", @"hicolor", @"256x256", @"apps", $@"{icon_name}.png");

            if (File.Exists(icon) && !File.Exists(iconTarget))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(iconTarget)!);
                File.Copy(icon, iconTarget);
                changed = true;
            }

            return changed;
        }

        private static IEnumerable<string> typesOpenedByOthers(string dataDirectory)
        {
            string cache = Path.Combine(dataDirectory, @"applications", @"mimeinfo.cache");

            if (!File.Exists(cache))
                yield break;

            foreach (string line in File.ReadLines(cache))
            {
                int separator = line.IndexOf('=');

                if (separator > 0 && line[(separator + 1)..].Split(';', StringSplitOptions.RemoveEmptyEntries).Any(program => program != DESKTOP_FILE))
                    yield return line[..separator];
            }
        }

        private static string mimePackage(IEnumerable<FileType> types)
            => "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n"
               + "<mime-info xmlns=\"http://www.freedesktop.org/standards/shared-mime-info\">\n"
               + string.Concat(types.Select(t => $"  <mime-type type=\"{t.MimeType}\">\n"
                                                 + $"    <comment>{t.Description}</comment>\n"
                                                 + $"    <icon name=\"{icon_name}\"/>\n"
                                                 + $"    <glob pattern=\"*{t.Extension}\"/>\n"
                                                 + "  </mime-type>\n"))
               + "</mime-info>\n";

        // Not in the menus: whoever wants the game there has put it there, and a second one would be in the way.
        private static string desktopEntry(string executable, IEnumerable<FileType> types)
            => "[Desktop Entry]\n"
               + "Type=Application\n"
               + "Name=type!beat\n"
               + $"Icon={icon_name}\n"
               // Without the AppImage, as when it was deleted, all of this counts for nothing.
               + $"TryExec={escape(executable)}\n"
               + $"Exec={escape(quote(executable))} %f\n"
               + "NoDisplay=true\n"
               + $"MimeType={string.Concat(types.Select(t => $"{t.MimeType};"))}\n";

        // https://specifications.freedesktop.org/desktop-entry-spec/latest/exec-variables.html
        private static string quote(string argument)
            => '"' + string.Concat(argument.Select(c => c is '"' or '`' or '$' or '\\' ? $@"\{c}" : c.ToString())).Replace(@"%", @"%%") + '"';

        // What every text in such a file needs, on top of the above.
        private static string escape(string value) => value.Replace(@"\", @"\\");

        private static bool write(string path, string content)
        {
            if (File.Exists(path) && File.ReadAllText(path) == content)
                return false;

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return true;
        }

        private static void run(string program, string directory)
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(program)
                {
                    ArgumentList = { directory },
                    UseShellExecute = false,
                });
                process?.WaitForExit(30000);
            }
            catch (Exception e)
            {
                // Not every desktop has it, or needs it.
                Logger.Log($@"Could not run {program}: {e.Message}");
            }
        }
    }
}

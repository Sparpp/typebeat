// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using typebeat.Desktop.Windows;
using osu.Framework;
using osu.Framework.Configuration;
using osu.Framework.Development;
using osu.Framework.Logging;
using osu.Framework.Platform;
using typebeat.Game;
using typebeat.Game.Input;
using typebeat.Game.IO;
using typebeat.Game.IPC;
using typebeat.Game.Utils;
using SDL;
using Velopack;

namespace typebeat.Desktop
{
    public static class Program
    {
#if DEBUG
        private const string base_game_name = @"typebeat-development";
#else
        private const string base_game_name = @"typebeat";
#endif

        private static bool isFirstRun;

        [STAThread]
        public static void Main(string[] args)
        {
            // Before anything looks a program or a library up by name (NVAPI below is the first).
            string cwd = GameRelaunch.LeaveLaunchDirectory();

            if (OsuSchemeLinkIPCChannel.IsLinkCommandLine(args))
                args = args[..1];

            // A restart the game started itself (see OsuGameDesktop.RestartAppWhenExited) hands us the id of
            // the process being replaced. NOTHING may touch the data directory until that one is gone: it
            // still holds realm and the storage lock, and in a debug build a second instance is not even
            // refused, so overlapping the two would leave them fighting over the same files. Hence this runs
            // first, ahead of velopack setup and the host, and hands the rest of startup a command line with
            // the argument taken back out (everything below reads args for its own purposes).
            args = GameRelaunch.TakeWaitTarget(args, out int replacingProcessId);
            GameRelaunch.WaitForProcessExit(replacingProcessId);

            // IMPORTANT DON'T IGNORE: For general sanity, velopack's setup needs to run before anything else.
            // This has bitten us in the rear before (bricked updater), and although the underlying issue from
            // last time has been fixed, let's not tempt fate.
            setupVelopack(args);

            if (OperatingSystem.IsWindows())
            {
                var windowsVersion = Environment.OSVersion.Version;

                // While .NET 8 only supports Windows 10 and above, running on Windows 7/8.1 may still work. We are limited by realm currently, as they choose to only support 8.1 and higher.
                // See https://www.mongodb.com/docs/realm/sdk/dotnet/compatibility/
                if (windowsVersion.Major < 6 || (windowsVersion.Major == 6 && windowsVersion.Minor <= 2))
                {
                    unsafe
                    {
                        // If users running in compatibility mode becomes more of a common thing, we may want to provide better guidance or even consider
                        // disabling it ourselves.
                        // We could also better detect compatibility mode if required:
                        // https://stackoverflow.com/questions/10744651/how-i-can-detect-if-my-application-is-running-under-compatibility-mode#comment58183249_10744730
                        SDL3.SDL_ShowSimpleMessageBox(SDL_MessageBoxFlags.SDL_MESSAGEBOX_ERROR,
                            "Your operating system is too old to run type!beat"u8,
                            "This version of type!beat requires at least Windows 8.1 to run.\n"u8
                            + "Please upgrade your operating system or consider using an older version of type!beat.\n\n"u8
                            + "If you are running a newer version of windows, please check you don't have \"Compatibility mode\" turned on for type!beat"u8, null);
                        return;
                    }
                }
            }

            // NVIDIA profiles are based on the executable name of a process.
            // Lazer and stable share the same executable name.
            // Stable sets this setting to "Off", which may not be what we want, so let's force it back to the default "Auto" on startup.
            if (OperatingSystem.IsWindows())
                NVAPI.ThreadedOptimisations = NvThreadControlSetting.OGL_THREAD_CONTROL_DEFAULT;

            // type!beat ships as a plain zip (no Velopack install step), so the OnFirstRun
            // association hook never fires. Registering here instead keeps .typb/.osz icons and
            // open-with entries fresh on every launch; all writes are per-user (HKCU),
            // idempotent, and cheap. Skipped when a package manager owns installation.
            if (OperatingSystem.IsWindows() && !OsuGameDesktop.IsPackageManaged)
            {
                try
                {
                    WindowsAssociationManager.InstallAssociations();
                }
                catch
                {
                    // Icon/association registration is cosmetic; never block the game on it.
                }
            }

            // Nor is the Linux AppImage installed by anything (see LinuxFileAssociations). A package manager's own files say which types it opens.
            if (OperatingSystem.IsLinux() && !OsuGameDesktop.IsPackageManaged)
                Task.Run(LinuxFileAssociations.InstallForAppImage);

            // This is a safe default. Localised usages should specify lower values as required.
            AppDomain.CurrentDomain.SetData("REGEX_DEFAULT_MATCH_TIMEOUT", TimeSpan.FromMilliseconds(1000));

            string gameName = base_game_name;

            foreach (string arg in args)
            {
                string[] split = arg.Split('=');

                string key = split[0];
                string val = split.Length > 1 ? split[1] : string.Empty;

                switch (key)
                {
                    case "--debug-client-id":
                        if (!DebugUtils.IsDebugBuild)
                            throw new InvalidOperationException("Cannot use this argument in a non-debug build.");

                        if (!int.TryParse(val, out int clientID))
                            throw new ArgumentException("Provided client ID must be an integer.");

                        gameName = $"{base_game_name}-{clientID}";
                        break;
                }
            }

            // The raw keyboard fallback setting has to reach SDL as an environment variable before SDL's
            // first call (it snapshots the environment then), which is inside host.Run, so it is read here
            // straight from game.ini. Nothing above this touches SDL on a supported Windows version.
            if (OperatingSystem.IsWindows())
            {
                string defaultStoragePath = RawKeyboardFallback.DefaultStoragePath(RuntimeInfo.StartupDirectory,
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), gameName);

                if (RawKeyboardFallback.Apply(defaultStoragePath))
                    Logger.Log(@"Raw keyboard input is disabled by the input settings.");
            }

            var hostOptions = new HostOptions
            {
                IPCPipeName = OsuGame.IPC_PIPE_NAME,
                FriendlyGameName = OsuGameBase.GAME_NAME,
            };

            using (DesktopGameHost host = Host.GetSuitableDesktopHost(gameName, hostOptions))
            {
                if (!host.IsPrimaryInstance)
                {
                    if (trySendIPCMessage(host, cwd, args))
                        return;

                    // we want to allow multiple instances to be started when in debug.
                    if (!DebugUtils.IsDebugBuild)
                    {
                        Logger.Log(@"type!beat does not support multiple running instances.", LoggingTarget.Runtime, LogLevel.Error);
                        return;
                    }
                }

                applyPlatformRendererDefault(gameName, host);

                host.Run(new OsuGameDesktop(args.Select(a => GameRelaunch.AgainstLaunchDirectory(a, cwd)).ToArray())
                {
                    IsFirstRun = isFirstRun,
                    EnableWebSocketServer = Environment.GetEnvironmentVariable("OSU_WEBSOCKET_SERVER") == "1",
                });
            }
        }

        /// <summary>
        /// macOS starts on OpenGL rather than on whatever the framework's own preference order puts
        /// first, which there is Metal.
        ///
        /// <para>"Automatic" is the framework's pick from <c>GetPreferredRenderersForCurrentPlatform</c>,
        /// and on macOS that list leads with Metal - a backend this game does not want to hand a fresh
        /// install. So a configuration still sitting on Automatic is re-based to OpenGL before the host
        /// reads it, through the framework's OWN config manager: the same file, the same format and the
        /// same value the graphics settings show, so the setting reads as a deliberate choice rather
        /// than as a hidden override. An EXPLICIT renderer is never touched - anyone who selects Metal
        /// or Vulkan keeps it - and nothing happens on any other platform.</para>
        /// </summary>
        private static void applyPlatformRendererDefault(string gameName, DesktopGameHost host)
        {
            if (!OperatingSystem.IsMacOS())
                return;

            // The host builds its own storage during Run, and framework.ini is written into it then;
            // this constructs the same storage up front so the value is in place before the renderer is
            // chosen. .NET resolves ApplicationData to ~/Library/Application Support on macOS, which is
            // where every one of the game's other files already live.
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), gameName);

            var storage = new DesktopStorage(path, host);

            using (var config = new FrameworkConfigManager(storage))
            {
                var renderer = config.GetBindable<RendererType>(FrameworkSetting.Renderer);

                if (renderer.Value != RendererType.Automatic)
                    return;

                renderer.Value = RendererType.OpenGL;
                config.Save();

                Logger.Log(@"No renderer chosen, so macOS is defaulting to OpenGL rather than Metal.", LoggingTarget.Runtime, LogLevel.Verbose);
            }
        }

        private static bool trySendIPCMessage(IIpcHost host, string cwd, string[] args)
        {
            if (OsuSchemeLinkIPCChannel.IsLinkCommandLine(args))
            {
                var osuSchemeLinkHandler = new OsuSchemeLinkIPCChannel(host);
                if (!osuSchemeLinkHandler.HandleLinkAsync(args[0]).Wait(3000))
                    throw new IPCTimeoutException(osuSchemeLinkHandler.GetType());

                return true;
            }

            if (args.Length > 0 && args[0].Contains('.')) // easy way to check for a file import in args
            {
                var importer = new ArchiveImportIPCChannel(host);

                foreach (string file in args)
                {
                    Console.WriteLine(@"Importing {0}", file);
                    if (!importer.ImportAsync(Path.GetFullPath(file, cwd)).Wait(3000))
                        throw new IPCTimeoutException(importer.GetType());
                }

                return true;
            }

            return false;
        }

        private static void setupVelopack(string[] args)
        {
            // Arguments being present indicate the user is either starting the game in a special (aka tournament) mode,
            // or is running with pending imports via file association or otherwise.
            //
            // In both these scenarios, an update that is already downloaded must not be applied now. Checking for updates still works
            // in such a session (see VelopackUpdateManager.FindInstall).
            //
            // Special consideration for velopack startup arguments, which must be handled during update.
            // See https://docs.velopack.io/integrating/hooks#command-line-hooks.
            if (args.Length > 0 && !args[0].StartsWith("--velo", StringComparison.Ordinal))
            {
                Logger.Log("Handling arguments, skipping velopack setup.");
                return;
            }

            if (OsuGameDesktop.IsPackageManaged)
            {
                Logger.Log("Updates are being managed by an external provider. Skipping Velopack setup.");
                return;
            }

            var app = VelopackApp.Build();

            app.OnFirstRun(_ => isFirstRun = true);

            if (OperatingSystem.IsWindows())
            {
                configureWindows(app);

                // A start applies an update that is waiting, and for that ends everything that runs from the game's folder. A game that is
                // open already keeps going: this start is one too many, and the update waits for the next one.
                app.SetAutoApplyOnStartup(!GameRelaunch.IsRunningElsewhere(Environment.ProcessPath));
            }

            app.Run();
        }

        [SupportedOSPlatform("windows")]
        private static void configureWindows(VelopackApp app)
        {
            app.OnFirstRun(_ => WindowsAssociationManager.InstallAssociations());
            app.OnAfterUpdateFastCallback(_ => WindowsAssociationManager.UpdateAssociations());
            app.OnBeforeUninstallFastCallback(_ => WindowsAssociationManager.UninstallAssociations());
        }
    }
}

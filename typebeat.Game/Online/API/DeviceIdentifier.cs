// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using osu.Framework.Logging;

namespace typebeat.Game.Online.API
{
    /// <summary>
    /// An id for the computer or phone the game runs on, sent with API requests for account security and described
    /// in the website's privacy policy. It comes from the id the operating system gives itself when it is installed,
    /// or the one Android gives this app, so it stays the same when the game is reinstalled or its data is deleted.
    /// An iPhone has no such id.
    ///
    /// <para>
    /// The system's own id never leaves the device: what is sent is a one-way hash of it that is particular to
    /// this game (<see cref="Derive"/>), so it cannot be turned back or matched against another program's.
    /// </para>
    /// </summary>
    public static class DeviceIdentifier
    {
        private const string hash_prefix = @"typebeat-device:";

        private static readonly Lazy<string> current = new Lazy<string>(read);

        /// <summary>Set by the Android app, as only it can ask for the system's id.</summary>
        public static Func<string?>? ReadAndroid { get; set; }

        /// <summary>This device's id (32 hexadecimal characters), or an empty string if the system has none to read.</summary>
        public static string Current => current.Value;

        private static string read()
        {
            try
            {
                string? systemId = null;

                if (OperatingSystem.IsWindows())
                    systemId = readWindows();
                else if (OperatingSystem.IsLinux())
                    systemId = readLinux();
                else if (OperatingSystem.IsMacOS())
                    systemId = readMacOS();
                else if (OperatingSystem.IsAndroid())
                    systemId = ReadAndroid?.Invoke();

                return Derive(systemId);
            }
            catch (Exception e)
            {
                // Only the type: a message could carry a path or a value.
                Logger.Log($@"No device id available ({e.GetType().Name}).", LoggingTarget.Network);
                return string.Empty;
            }
        }

        /// <summary>
        /// The id sent for a device whose system id is <paramref name="systemId"/>. Empty for a missing system id
        /// or a placeholder one (a system that has not been given its own yet), which would be shared by many devices.
        /// </summary>
        public static string Derive(string? systemId)
        {
            // Android's has 16 digits, half of a computer's.
            string normalised = (systemId ?? string.Empty).Trim().Replace(@"-", string.Empty).ToLowerInvariant().PadLeft(32, '0');

            if (!Guid.TryParseExact(normalised, @"N", out var id) || id == Guid.Empty)
                return string.Empty;

            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hash_prefix + normalised)), 0, 16).ToLowerInvariant();
        }

        [SupportedOSPlatform("windows")]
        private static string? readWindows()
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            return key?.GetValue(@"MachineGuid") as string;
        }

        private static string? readLinux()
        {
            foreach (string path in new[] { @"/etc/machine-id", @"/var/lib/dbus/machine-id" })
            {
                if (File.Exists(path))
                    return File.ReadAllText(path);
            }

            return null;
        }

        private static string? readMacOS()
        {
            byte[] id = new byte[16];
            var wait = new TimeSpec { Seconds = 1 };

            return gethostuuid(id, ref wait) == 0 ? Convert.ToHexString(id) : null;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TimeSpec
        {
            public nint Seconds;
            public nint Nanoseconds;
        }

        [DllImport("libc", EntryPoint = "gethostuuid")]
        private static extern int gethostuuid([Out] byte[] id, ref TimeSpec wait);
    }
}

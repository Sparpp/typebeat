// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.IO;
using Android.App;
using osu.Framework.Extensions.ObjectExtensions;

namespace typebeat.Android
{
    /// <summary>
    /// Copies the Japanese dictionary out of the app, whose own files only Android can open, to a folder its readers can use.
    /// </summary>
    internal static class AndroidJapaneseDictionary
    {
        private const string folder = "IpaDic";

        public static string Unpack()
        {
            var context = Application.Context;
            var assets = context.Assets.AsNonNull();

            // Private to the app, and left out of the phone's backups.
            string root = context.NoBackupFilesDir.AsNonNull().AbsolutePath;
            string directory = Path.Combine(root, $"{folder}-{context.PackageManager!.GetPackageInfo(context.PackageName!, 0)!.LastUpdateTime}");

            if (Directory.Exists(directory))
                return directory;

            // Of the version before an update, or of a copy that was cut short.
            foreach (string old in Directory.GetDirectories(root, $"{folder}*"))
                Directory.Delete(old, true);

            string copy = Path.Combine(root, $"{folder}.tmp");
            Directory.CreateDirectory(copy);

            foreach (string name in assets.List(folder).AsNonNull())
            {
                using (var packed = assets.Open($"{folder}/{name}"))
                using (var file = File.Create(Path.Combine(copy, name)))
                    packed.CopyTo(file);
            }

            Directory.Move(copy, directory);
            return directory;
        }
    }
}

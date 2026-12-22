// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Linq;
using Android.App;
using Android.Content.PM;
using Microsoft.Maui.Devices;
using osu.Framework.Allocation;
using osu.Framework.Development;
using osu.Framework.Extensions.ObjectExtensions;
using osu.Framework.Platform;
using typebeat.Game;
using typebeat.Game.Input;
using typebeat.Game.Online.API;
using typebeat.Game.Performance;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Import;
using typebeat.Game.Screens;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Updater;
using typebeat.Game.Utils;
using osuTK;
using AndroidSettings = Android.Provider.Settings.Secure;

namespace typebeat.Android
{
    public partial class OsuGameAndroid : OsuGame
    {
        [Cached]
        private readonly OsuGameActivity gameActivity;

        [Cached(typeof(IHighPerformanceSessionManager))]
        private readonly HighPerformanceSessionManager highPerformanceSessionManager = new HighPerformanceSessionManager();

        // For tablets, whose menu has the import button.
        [Cached(typeof(ILyricMapImporter))]
        private readonly LyricMapImportService lyricMapImporter = new LyricMapImportService();

        private readonly PackageInfo packageInfo;

        /// <summary>Given Android's views by <see cref="OsuGameActivity"/> as soon as there are any.</summary>
        [Cached(typeof(IOnScreenKeyboard))]
        public readonly AndroidOnScreenKeyboard OnScreenKeyboard;

        public override Vector2 ScalingContainerTargetDrawSize => MobileUtils.GetTargetDrawSize(DrawSize, gameActivity.IsTablet);

        public override bool AllowEditing => gameActivity.IsTablet;

        public OsuGameAndroid(OsuGameActivity activity)
            : base(null)
        {
            gameActivity = activity;
            OnScreenKeyboard = new AndroidOnScreenKeyboard(action => Scheduler.Add(action));
            JapaneseDictionary.Unpack = AndroidJapaneseDictionary.Unpack;
            DeviceIdentifier.ReadAndroid = () => AndroidSettings.GetString(Application.Context.ContentResolver, AndroidSettings.AndroidId);
            packageInfo = Application.Context.ApplicationContext!.PackageManager!.GetPackageInfo(Application.Context.ApplicationContext.PackageName!, 0).AsNonNull();
        }

        public override string Version
        {
            get
            {
                if (!IsDeployedBuild)
                    return @"local " + (DebugUtils.IsDebugBuild ? @"debug" : @"release");

                return packageInfo.VersionName.AsNonNull();
            }
        }

        public override Version AssemblyVersion => new Version(packageInfo.VersionName.AsNonNull().Split('-').First());

        protected override void LoadComplete()
        {
            base.LoadComplete();
            Add(lyricMapImporter);
        }

        protected override void ScreenChanged(IOsuScreen? current, IOsuScreen? newScreen)
        {
            base.ScreenChanged(current, newScreen);

            if (newScreen != null)
                updateOrientation();
        }

        private void updateOrientation()
        {
            switch (MobileUtils.GetOrientation((IOsuScreen)ScreenStack.CurrentScreen, gameActivity.IsTablet))
            {
                case MobileUtils.Orientation.Locked:
                    gameActivity.RequestedOrientation = ScreenOrientation.Locked;
                    break;

                case MobileUtils.Orientation.Portrait:
                    gameActivity.RequestedOrientation = ScreenOrientation.Portrait;
                    break;

                case MobileUtils.Orientation.Free:
                    gameActivity.RequestedOrientation = ScreenOrientation.Sensor;
                    break;

                case MobileUtils.Orientation.Default:
                    gameActivity.RequestedOrientation = gameActivity.DefaultOrientation;
                    break;
            }
        }

        public override void SetHost(GameHost host)
        {
            base.SetHost(host);
            host.Window.CursorState |= CursorState.Hidden;
        }

        protected override UpdateManager CreateUpdateManager() => new MobileUpdateNotifier();

        protected override BatteryInfo CreateBatteryInfo() => new AndroidBatteryInfo();

        private class AndroidBatteryInfo : BatteryInfo
        {
            public override double? ChargeLevel => Battery.ChargeLevel;

            public override bool OnBattery => Battery.PowerSource == BatteryPowerSource.Battery;
        }
    }
}

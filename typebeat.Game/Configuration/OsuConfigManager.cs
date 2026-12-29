// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using osu.Framework;
using osu.Framework.Bindables;
using osu.Framework.Configuration;
using osu.Framework.Configuration.Tracking;
using osu.Framework.Extensions;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics;
using osu.Framework.Localisation;
using osu.Framework.Platform;
using typebeat.Game.Beatmaps.Drawables.Cards;
using typebeat.Game.Extensions;
using typebeat.Game.Input;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Localisation;
using typebeat.Game.Online.Leaderboards;
using typebeat.Game.Overlays.Mods.Input;
using typebeat.Game.Screens.Select;
using typebeat.Game.Screens.Select.Filter;
using typebeat.Game.Skinning;

namespace typebeat.Game.Configuration
{
    public class OsuConfigManager : IniConfigManager<OsuSetting>, IGameplaySettings, INamedSettingSource
    {
        private readonly Storage storage;

        public OsuConfigManager(Storage storage)
            : base(storage)
        {
            this.storage = storage;
        }

        /// <summary>
        /// Writes what the framework's own save writes, but keeps the old file when the new one cannot be written (a full disk).
        /// </summary>
        protected override bool PerformSave()
        {
            var text = new StringBuilder();

            foreach (var p in ConfigStore)
                text.AppendLine($"{p.Key} = {p.Value.ToString(CultureInfo.InvariantCulture)?.Replace("\n", "").Replace("\r", "")}");

            try
            {
                storage.WriteAllTextSafely(Filename, text.ToString());
            }
            catch
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// The stored default of <see cref="OsuSetting.BackgroundFillColour"/>: the flat grey gameplay has always
        /// used when there is no background to show (the ruleset's <c>TypeBeatStyle.Background</c>, #323437).
        /// </summary>
        public const string DEFAULT_BACKGROUND_FILL_COLOUR = "#323437";

        /// <summary>
        /// A stored <see cref="OsuSetting.BackgroundFillColour"/> as an opaque colour, or the default grey when
        /// <paramref name="value"/> is not a hex colour, so a hand-edited or corrupted line degrades to the
        /// original look rather than to black.
        /// </summary>
        public static Colour4 ParseBackgroundFillColour(string? value) => parseOpaqueColour(value, DEFAULT_BACKGROUND_FILL_COLOUR);

        /// <summary>
        /// The stored default of <see cref="OsuSetting.GameplayTextColour"/>: the off-white typed lyrics have always
        /// worn (the ruleset's <c>TypeBeatStyle.TypedChar</c>, #d1d0c5).
        /// </summary>
        public const string DEFAULT_GAMEPLAY_TEXT_COLOUR = "#d1d0c5";

        /// <summary>
        /// A stored <see cref="OsuSetting.GameplayTextColour"/> as an opaque colour, or the default off-white when
        /// <paramref name="value"/> is not a hex colour.
        /// </summary>
        public static Colour4 ParseGameplayTextColour(string? value) => parseOpaqueColour(value, DEFAULT_GAMEPLAY_TEXT_COLOUR);

        private static Colour4 parseOpaqueColour(string? value, string fallback)
        {
            if (string.IsNullOrEmpty(value) || !Colour4.TryParseHex(value, out var colour))
                colour = Colour4.FromHex(fallback);

            // 1f, not 1: Colour4.Opacity has a byte overload, and Opacity(1) is an alpha of 1/255.
            return colour.Opacity(1f);
        }

        /// <summary>
        /// The stored spelling of a colour setting (<see cref="OsuSetting.BackgroundFillColour"/>,
        /// <see cref="OsuSetting.GameplayTextColour"/>): opaque <c>#rrggbb</c>.
        /// </summary>
        public static string FormatOpaqueColour(Colour4 colour) => colour.Opacity(1f).ToHex().ToLowerInvariant();

        /// <summary>
        /// Starts the hitsound volume from the volume gameplay samples played at before it existed, the
        /// effect volume, so that the update which splits the two changes nobody's loudness. Once: after
        /// that the two are the player's to set apart.
        /// </summary>
        /// <remarks>
        /// Upstream does this for installs older than the osu! release that added the setting. type!beat
        /// has no version to name until the change has shipped, and an install on a build between the two
        /// would be skipped, so a stored flag says whether it has happened. On a new install it copies a
        /// default onto the same default.
        /// </remarks>
        /// <param name="effectVolume">The effect volume, as the framework's configuration holds it.</param>
        public void SeedHitsoundVolume(double effectVolume)
        {
            if (Get<bool>(OsuSetting.HitsoundVolumeSeeded))
                return;

            SetValue(OsuSetting.HitsoundVolume, effectVolume);
            SetValue(OsuSetting.HitsoundVolumeSeeded, true);
        }

        protected override void InitialiseDefaults()
        {
            // UI/selection defaults
            SetDefault(OsuSetting.Ruleset, string.Empty);
            SetDefault(OsuSetting.Skin, SkinInfo.ARGON_SKIN.ToString());

            SetDefault(OsuSetting.BeatmapDetailTab, BeatmapDetailTab.Local);
            // The classic song select's leaderboard controls (see ClassicSongSelect).
            SetDefault(OsuSetting.BeatmapLeaderboardSortMode, LeaderboardSortMode.Score);
            SetDefault(OsuSetting.BeatmapDetailModsFilter, false);

            SetDefault(OsuSetting.SeparateAllDifficulties, false);
            SetDefault(OsuSetting.DisplayStarsMinimum, 0.0, 0, 10, 0.1);
            SetDefault(OsuSetting.DisplayStarsMaximum, 10.1, 0, 10.1, 0.1);

            SetDefault(OsuSetting.SongSelectGroupMode, GroupMode.None);
            SetDefault(OsuSetting.SongSelectSortingMode, SortMode.Title);
            SetDefault(OsuSetting.SongSelectCollectionFilter, string.Empty);

            SetDefault(OsuSetting.RandomSelectAlgorithm, RandomSelectAlgorithm.RandomPermutation);
            SetDefault(OsuSetting.ModSelectHotkeyStyle, ModSelectHotkeyStyle.Sequential);

            SetDefault(OsuSetting.ModSelectTextSearchStartsActive, true);

            SetDefault(OsuSetting.BeatmapListingCardSize, BeatmapCardSize.Normal);

            SetDefault(OsuSetting.ProfileCoverExpanded, true);

            SetDefault(OsuSetting.ToolbarClockDisplayMode, ToolbarClockDisplayMode.Full);

            SetDefault(OsuSetting.SongSelectBackgroundBlur, false);
            SetDefault(OsuSetting.SongSelectMetadataExpanded, true);
            SetDefault(OsuSetting.ClassicSongSelect, false);
            SetDefault(OsuSetting.SongSelectRing, false);

            // Online settings
            SetDefault(OsuSetting.Username, string.Empty);
            SetDefault(OsuSetting.Token, string.Empty);
            SetDefault(OsuSetting.ClientInstance, string.Empty);

            SetDefault(OsuSetting.AutomaticallyDownloadMissingBeatmaps, true);

            SetDefault(OsuSetting.SavePassword, true).ValueChanged += enabled =>
            {
                if (enabled.NewValue)
                    SetValue(OsuSetting.SaveUsername, true);
                else
                    GetBindable<string>(OsuSetting.Token).SetDefault();
            };

            SetDefault(OsuSetting.SaveUsername, true).ValueChanged += enabled =>
            {
                if (!enabled.NewValue)
                {
                    GetBindable<string>(OsuSetting.Username).SetDefault();
                    SetValue(OsuSetting.SavePassword, false);
                }
            };

            SetDefault(OsuSetting.ExternalLinkWarning, true);
            SetDefault(OsuSetting.PreferNoVideo, false);

            SetDefault(OsuSetting.ShowOnlineExplicitContent, false);

            // Audio
            SetDefault(OsuSetting.VolumeInactive, 0.25, 0, 1, 0.01);

            SetDefault(OsuSetting.HitsoundVolume, 0.6, 0, 1, 0.01);
            SetDefault(OsuSetting.HitsoundVolumeSeeded, false);

            SetDefault(OsuSetting.MenuMusic, true);
            SetDefault(OsuSetting.MenuTips, true);

            SetDefault(OsuSetting.AudioOffset, 0, -500.0, 500.0, 1);

            SetDefault(OsuSetting.AutomaticallyAdjustBeatmapOffset, false);

            // Input
            SetDefault(OsuSetting.MenuCursorSize, 1.0f, 0.5f, 2f, 0.01f);

            SetDefault(OsuSetting.MouseDisableButtons, false);
            SetDefault(OsuSetting.MouseDisableWheel, false);
            SetDefault(OsuSetting.ConfineMouseMode, OsuConfineMouseMode.DuringGameplay);

            // Graphics
            SetDefault(OsuSetting.ShowFpsDisplay, false);

            SetDefault(OsuSetting.ShowStoryboard, true);
            SetDefault(OsuSetting.BeatmapSkins, true);
            SetDefault(OsuSetting.BeatmapColours, true);
            SetDefault(OsuSetting.BeatmapHitsounds, true);

            SetDefault(OsuSetting.CursorRotation, true);

            SetDefault(OsuSetting.MenuParallaxScale, 1.0f, 0.0f, 2.0f, 0.1f);

            // Gameplay
            // type!beat ships with a 40% gameplay background dim by default so the beatmap
            // background image/video stays partly veiled. (Only affects fresh installs: an existing
            // install persists DimLevel to game.ini and reloads its stored value over this default,
            // so changing it never rewrites a player's own setting.)
            SetDefault(OsuSetting.DimLevel, 0.4, 0, 1, 0.01);
            SetDefault(OsuSetting.BlurLevel, 0, 0, 1, 0.01);
            SetDefault(OsuSetting.LightenDuringBreaks, true);
            SetDefault(OsuSetting.BackgroundFillColour, DEFAULT_BACKGROUND_FILL_COLOUR);
            SetDefault(OsuSetting.GameplayTextColour, DEFAULT_GAMEPLAY_TEXT_COLOUR);

            SetDefault(OsuSetting.StarFountains, true);

            SetDefault(OsuSetting.HUDVisibilityMode, HUDVisibilityMode.Always);
            SetDefault(OsuSetting.ShowHealthDisplayWhenCantFail, true);
            SetDefault(OsuSetting.ReplaySettingsOverlay, true);
            SetDefault(OsuSetting.ReplayPlaybackControlsExpanded, true);
            SetDefault(OsuSetting.GameplayLeaderboard, true);

            SetDefault(OsuSetting.GameplayDisableWinKey, true);

            // Applied before the window exists by Input.RawKeyboardFallback, which reads game.ini itself.
            SetDefault(OsuSetting.DisableRawKeyboard, false);

            SetDefault(OsuSetting.UpdateStream, ReleaseStream.Linear);

            SetDefault(OsuSetting.Version, string.Empty);

            SetDefault(OsuSetting.ShowFirstRunSetup, true);
            SetDefault(OsuSetting.ShowMobileDisclaimer, RuntimeInfo.IsMobile);

            // The beatmap change feed's queue position (backlog 560); -1 is none yet.
            SetDefault(OsuSetting.BeatmapUpdateQueuePosition, -1);

            SetDefault(OsuSetting.ScreenshotFormat, ScreenshotFormat.Jpg);
            SetDefault(OsuSetting.ScreenshotCaptureMenuCursor, false);

            SetDefault(OsuSetting.Scaling, ScalingMode.Off);
            SetDefault(OsuSetting.SafeAreaConsiderations, true);
            SetDefault(OsuSetting.ScalingBackgroundDim, 0.9f, 0.5f, 1f, 0.01f);

            SetDefault(OsuSetting.ScalingSizeX, 0.8f, 0.2f, 1f, 0.01f);
            SetDefault(OsuSetting.ScalingSizeY, 0.8f, 0.2f, 1f, 0.01f);

            SetDefault(OsuSetting.ScalingPositionX, 0.5f, 0f, 1f, 0.01f);
            SetDefault(OsuSetting.ScalingPositionY, 0.5f, 0f, 1f, 0.01f);

            if (RuntimeInfo.IsMobile)
                SetDefault(OsuSetting.UIScale, 1f, 0.2f, 1.1f, 0.01f);
            else
                SetDefault(OsuSetting.UIScale, 1f, 0.2f, 1.6f, 0.01f);

            SetDefault(OsuSetting.UIHoldActivationDelay, 200.0, 0.0, 500.0, 50.0);

            SetDefault(OsuSetting.DiscordRichPresence, DiscordRichPresenceMode.Full);

            SetDefault(OsuSetting.EditorDim, 0.25f, 0f, 1f, 0.25f);
            SetDefault(OsuSetting.EditorWaveformOpacity, 0.25f, 0f, 1f, 0.25f);

            SetDefault(OsuSetting.HideCountryFlags, false);

            // On by default (backlog 556): a map owner hears when their pending map is reviewed.
            SetDefault(OsuSetting.NotifyOnMapReview, true);

            // On by default (backlog 572): a reviewer hears when the map's owner answers their review.
            SetDefault(OsuSetting.NotifyOnMapReviewAnswer, true);

            SetDefault(OsuSetting.NotifyOnFollowedPresence, true);
            // On by default: an owner or collaborator hears when somebody else uploads their map.
            SetDefault(OsuSetting.NotifyOnMapUpload, true);

            // On by default: a chat message that names the player, and a direct message, each post a notification.
            SetDefault(OsuSetting.NotifyOnChatMention, true);
            SetDefault(OsuSetting.NotifyOnDirectMessage, true);

            // Off by default. The server holds the real value and it is synced both ways (LocalUserState).
            SetDefault(OsuSetting.DirectMessagesFromFollowedOnly, false);

            SetDefault(OsuSetting.ComboColourNormalisationAmount, 0.2f, 0f, 1f, 0.01f);

            SetDefault(OsuSetting.EditorTimelineShowTimingChanges, true);

            SetDefault(OsuSetting.AlwaysShowHoldForMenuButton, false);
            SetDefault(OsuSetting.AlwaysRequireHoldingForPause, false);
            SetDefault(OsuSetting.EditorShowStoryboard, true);
            SetDefault(OsuSetting.EditorAutosave, false);

            SetDefault(OsuSetting.EditorSubmissionLoadInBrowserAfterSubmission, true);

            // The editor's Timing menu toggles (backlog 507): the mapper's own habits, so they carry
            // over to every map and every session. The grid SUBDIVISION, whole and half notes included,
            // is the map's own (BeatmapInfo.BeatDivisor) and is not here.
            SetDefault(OsuSetting.EditorShowGrid, false);
            SetDefault(OsuSetting.EditorSnapToGrid, false);
            SetDefault(OsuSetting.EditorSnapToCaret, true);
            SetDefault(OsuSetting.EditorMetronome, false);

            // Likewise the editor's two zooms: how much of a song a mapper likes to see at once, whatever the song.
            SetDefault(OsuSetting.EditorTimelineZoom, 1f, 0.6f, 12f);
            SetDefault(OsuSetting.EditorLyricStripRange, 6000d, 400, 120000);

            // And what the Freestyle button makes of a word.
            SetDefault(OsuSetting.EditorFreestylePerSyllable, false);
        }

        /// <summary>
        /// Puts every game setting back on its default (Maintenance, "Reset all settings to defaults")
        /// and saves, except the ones in <see cref="KeepOnReset"/>. Key bindings, the framework's own
        /// settings (display, renderer, audio device, volume) and ruleset settings live elsewhere and
        /// are not touched here.
        /// </summary>
        public int ResetToDefaults()
        {
            int reset = ConfigDefaults.Reset(ConfigStore, KeepOnReset);
            Save();
            return reset;
        }

        /// <summary>
        /// Settings a reset leaves alone: they are not preferences the player tunes but identity or
        /// bookkeeping, and resetting them would sign the player out, re-run first-run setup, replay the
        /// changelog or move the install to another release stream.
        /// </summary>
        public static bool KeepOnReset(OsuSetting lookup)
        {
            switch (lookup)
            {
                // Login.
                case OsuSetting.Token:
                case OsuSetting.Username:
                case OsuSetting.SaveUsername:
                case OsuSetting.SavePassword:
                case OsuSetting.ClientInstance:
                // Bookkeeping and one-time flows.
                case OsuSetting.Version:
                case OsuSetting.UpdateStream:
                case OsuSetting.ShowFirstRunSetup:
                case OsuSetting.BeatmapUpdateQueuePosition:
                case OsuSetting.ShowMobileDisclaimer:
                case OsuSetting.Ruleset:
                case OsuSetting.HitsoundVolumeSeeded:
                    return true;
            }

            return false;
        }

        protected override bool CheckLookupContainsPrivateInformation(OsuSetting lookup)
        {
            switch (lookup)
            {
                case OsuSetting.Token:
                case OsuSetting.ClientInstance:
                    return true;
            }

            return false;
        }

        public override TrackedSettings CreateTrackedSettings()
        {
            return new TrackedSettings
            {
                new TrackedSetting<bool>(OsuSetting.ShowFpsDisplay, state => new SettingDescription(
                    rawValue: state,
                    name: GlobalActionKeyBindingStrings.ToggleFPSCounter,
                    value: state ? CommonStrings.Enabled.ToLower() : CommonStrings.Disabled.ToLower(),
                    shortcut: LookupKeyBindings(GlobalAction.ToggleFPSDisplay))
                ),
                new TrackedSetting<bool>(OsuSetting.MouseDisableButtons, disabledState => new SettingDescription(
                    rawValue: !disabledState,
                    name: GlobalActionKeyBindingStrings.ToggleGameplayMouseButtons,
                    value: disabledState ? CommonStrings.Disabled.ToLower() : CommonStrings.Enabled.ToLower(),
                    shortcut: LookupKeyBindings(GlobalAction.ToggleGameplayMouseButtons))
                ),
                new TrackedSetting<bool>(OsuSetting.GameplayLeaderboard, state => new SettingDescription(
                    rawValue: state,
                    name: GlobalActionKeyBindingStrings.ToggleInGameLeaderboard,
                    value: state ? CommonStrings.Enabled.ToLower() : CommonStrings.Disabled.ToLower(),
                    shortcut: LookupKeyBindings(GlobalAction.ToggleInGameLeaderboard))
                ),
                new TrackedSetting<HUDVisibilityMode>(OsuSetting.HUDVisibilityMode, visibilityMode => new SettingDescription(
                    rawValue: visibilityMode,
                    name: GameplaySettingsStrings.HUDVisibilityMode,
                    value: visibilityMode.GetLocalisableDescription(),
                    shortcut: new TranslatableString(@"_", @"{0}: {1} {2}: {3}",
                        GlobalActionKeyBindingStrings.ToggleInGameInterface,
                        LookupKeyBindings(GlobalAction.ToggleInGameInterface),
                        GlobalActionKeyBindingStrings.HoldForHUD,
                        LookupKeyBindings(GlobalAction.HoldForHUD)))
                ),
                new TrackedSetting<ScalingMode>(OsuSetting.Scaling, scalingMode => new SettingDescription(
                        rawValue: scalingMode,
                        name: GraphicsSettingsStrings.ScreenScaling,
                        value: scalingMode.GetLocalisableDescription()
                    )
                ),
                new TrackedSetting<string>(OsuSetting.Skin, skin =>
                {
                    string skinName = string.Empty;

                    if (Guid.TryParse(skin, out var id))
                        skinName = LookupSkinName(id);

                    return new SettingDescription(
                        rawValue: skinName,
                        name: SkinSettingsStrings.SkinSectionHeader,
                        value: skinName,
                        shortcut: new TranslatableString(@"_", @"{0}: {1}",
                            GlobalActionKeyBindingStrings.RandomSkin,
                            LookupKeyBindings(GlobalAction.RandomSkin))
                    );
                }),
                new TrackedSetting<float>(OsuSetting.UIScale, scale => new SettingDescription(
                        rawValue: scale,
                        name: GraphicsSettingsStrings.UIScaling,
                        value: $"{scale:N2}x"
                        // TODO: implement lookup for framework platform key bindings
                    )
                ),
            };
        }

        public Func<Guid, string> LookupSkinName { private get; set; } = _ => @"unknown";
        public Func<GlobalAction, LocalisableString> LookupKeyBindings { private get; set; } = _ => @"unknown";

        IBindable<float> IGameplaySettings.ComboColourNormalisationAmount => GetOriginalBindable<float>(OsuSetting.ComboColourNormalisationAmount);

        public IEnumerable<string> SettingNames => NamedSettings.NamesIn(ConfigStore);

        public IBindable? FindSetting(string name) => NamedSettings.Find(ConfigStore, name);
    }

    // IMPORTANT: These are used in user configuration files.
    // The naming of these keys should not be changed once they are deployed in a release, unless migration logic is also added.
    public enum OsuSetting
    {
        Ruleset,
        Token,
        MenuCursorSize,
        DimLevel,
        BlurLevel,
        EditorDim,
        LightenDuringBreaks,
        ShowStoryboard,
        GameplayLeaderboard,
        HUDVisibilityMode,

        ShowHealthDisplayWhenCantFail,

        /// <summary>
        /// Disables mouse buttons clicks during gameplay.
        /// </summary>
        MouseDisableButtons,
        MouseDisableWheel,
        ConfineMouseMode,

        /// <summary>
        /// Globally applied audio offset.
        /// This is added to the audio track's current time. Higher values will cause gameplay to occur earlier, relative to the audio track.
        /// </summary>
        AudioOffset,

        VolumeInactive,
        MenuMusic,
        MenuTips,
        CursorRotation,

        MenuParallaxScale,

        // NOTE (backlog 468): there used to be a Prefer24HourTime member here, defaulted from the
        // system culture's short time pattern. Every clock and timestamp now always shows 24-hour
        // time, so it was retired. A stored "Prefer24HourTime = ..." line in game.ini needs no
        // migration: the ini loader skips a key it cannot parse into this enum, and the next save
        // writes the file without it. Do not reuse the name for something else.

        BeatmapDetailTab,
        BeatmapLeaderboardSortMode,
        BeatmapDetailModsFilter,
        Username,
        SavePassword,
        SaveUsername,
        DisplayStarsMinimum,
        DisplayStarsMaximum,
        SongSelectGroupMode,
        SongSelectSortingMode,
        SongSelectCollectionFilter,
        RandomSelectAlgorithm,
        ModSelectHotkeyStyle,
        ShowFpsDisplay,
        BeatmapListingCardSize,
        ToolbarClockDisplayMode,
        SongSelectBackgroundBlur,
        Version,
        ShowFirstRunSetup,
        Skin,
        ScreenshotFormat,
        ScreenshotCaptureMenuCursor,
        BeatmapSkins,
        BeatmapColours,
        BeatmapHitsounds,
        ExternalLinkWarning,
        PreferNoVideo,
        Scaling,
        ScalingPositionX,
        ScalingPositionY,
        ScalingSizeX,
        ScalingSizeY,
        ScalingBackgroundDim,
        UIScale,
        // NOTE (2026-10-25): IntroSequence was retired; the intro is always Triangles (Screens.Loader). A
        // stored "IntroSequence = ..." line in game.ini needs no migration (the ini loader skips a key it
        // cannot parse into this enum). Do not reuse the name.
        UIHoldActivationDelay,
        StarFountains,
        GameplayDisableWinKey,
        EditorWaveformOpacity,
        DiscordRichPresence,

        ShowOnlineExplicitContent,
        SafeAreaConsiderations,
        ComboColourNormalisationAmount,
        ProfileCoverExpanded,
        ReplaySettingsOverlay,
        ReplayPlaybackControlsExpanded,
        AutomaticallyDownloadMissingBeatmaps,
        ModSelectTextSearchStartsActive,

        HideCountryFlags,
        NotifyOnMapReview,
        NotifyOnMapReviewAnswer,
        NotifyOnFollowedPresence,
        NotifyOnMapUpload,
        EditorTimelineShowTimingChanges,
        AlwaysShowHoldForMenuButton,
        AlwaysRequireHoldingForPause,
        ShowMobileDisclaimer,
        EditorShowStoryboard,
        EditorAutosave,
        EditorSubmissionLoadInBrowserAfterSubmission,

        AutomaticallyAdjustBeatmapOffset,

        SeparateAllDifficulties,

        // NOTE (backlog 383): there used to be a KeyboardLayout member here, the layout the player's
        // keycaps follow. Gameplay typing reads the OS's committed text since 383, and the shortcuts
        // it still steered follow the OS's own keyboard map now (Input.OsKeyboardLayout), so it was
        // retired rather than renamed. A stored "KeyboardLayout = ..." line in game.ini needs no
        // migration: the ini loader skips a key it cannot parse into this enum, and the next save
        // writes the file without it. Do not reuse the name for something else.

        /// <summary>
        /// Windows only: turns SDL's raw keyboard input off, a fallback should it drop or double keys in
        /// gameplay typing. It has to be applied before the window is created, so it is read straight from
        /// game.ini at startup by <see cref="Input.RawKeyboardFallback"/> (by this member's name, like
        /// every ini key), and a change takes effect on the next start.
        /// </summary>
        DisableRawKeyboard,

        /// <summary>
        /// A random id this install creates once and sends with API requests (<see cref="Online.API.APIAccess.ClientInstance"/>).
        /// </summary>
        ClientInstance,

        /// <summary>The editor's Overlay grid toggle (backlog 507).</summary>
        EditorShowGrid,

        /// <summary>The editor's Snap to grid toggle (backlog 507).</summary>
        EditorSnapToGrid,

        /// <summary>The editor's Snap to caret toggle (backlog 507).</summary>
        EditorSnapToCaret,

        /// <summary>The editor's Metronome toggle (backlog 507).</summary>
        EditorMetronome,

        /// <summary>The zoom of the editor's waveform timeline: 1 shows six seconds, 2 shows three.</summary>
        EditorTimelineZoom,

        /// <summary>How much of the song the editor's lyric strip shows across its width, in milliseconds.</summary>
        EditorLyricStripRange,

        /// <summary>Whether the editor's Freestyle button leaves one character per syllable, rather than one for each the word is typed with.</summary>
        EditorFreestylePerSyllable,

        /// <summary>
        /// The solid colour gameplay fills the screen with when there is no background image or video to
        /// show (or background dim is at 100%). Stored as <c>#rrggbb</c>; read it through
        /// <see cref="OsuConfigManager.ParseBackgroundFillColour"/>.
        /// </summary>
        BackgroundFillColour,

        /// <summary>
        /// The colour gameplay lyrics are typed in, stored as <c>#rrggbb</c> and read through
        /// <see cref="OsuConfigManager.ParseGameplayTextColour"/>. The ruleset derives the rest of the lyric text
        /// from it (letters still to type, the sung highlight); mistakes, freestyle letters and the caret keep
        /// their own colours.
        /// </summary>
        GameplayTextColour,

        /// <summary>
        /// The beatmap change feed's queue position this install has caught up to (backlog 560): on every
        /// connect the server's metadata hub is asked for the sets changed since it, so a map re-uploaded while
        /// the game was closed is still looked up again (<see cref="Online.Metadata.OnlineMetadataClient"/>). -1
        /// is no position yet, which asks the server for its head. Bookkeeping, not a setting: no control shows
        /// it, and a reset keeps it. A new name rather than osu!'s <c>LastProcessedMetadataId</c>, which backlog
        /// 483 retired (see the note below).
        /// </summary>
        BeatmapUpdateQueuePosition,

        HitsoundVolume,

        /// <summary>
        /// Whether <see cref="HitsoundVolume"/> has been started from the effect volume
        /// (<see cref="OsuConfigManager.SeedHitsoundVolume"/>). Bookkeeping, not a setting: no control shows it.
        /// </summary>
        HitsoundVolumeSeeded,

        /// <summary>
        /// Whether song select's left panel has its dropdown (mapper tags and typing pace) open. Open on a first visit;
        /// after that it stays as the player last left it.
        /// </summary>
        SongSelectMetadataExpanded,

        /// <summary>
        /// Whether the game opens the classic song select, as it was before the song select rework, in place of the current one
        /// (an experimental setting, see <see cref="Screens.Select.SongSelectChoice"/>).
        /// </summary>
        ClassicSongSelect,

        /// <summary>
        /// Experimental: song select's cards stand in a ring seen from the front, the selected one in the middle and the rest going
        /// round behind it, instead of in a straight row. See <see cref="Screens.Select.HandGeometry.Ring"/>.
        /// </summary>
        SongSelectRing,

        /// <summary>
        /// The <see cref="ReleaseStream"/> this install follows. Named apart from the retired ReleaseStream below, whose stored line means nothing here.
        /// </summary>
        UpdateStream,

        /// <summary>
        /// Whether a chat message that names the player posts a notification. Named apart from the retired NotifyOnUsernameMentioned below.
        /// </summary>
        NotifyOnChatMention,

        /// <summary>
        /// Whether a direct message posts a notification. Named apart from the retired NotifyOnPrivateMessage below.
        /// </summary>
        NotifyOnDirectMessage,

        /// <summary>
        /// Whether only players this player follows can start a direct message with them. The server holds it
        /// (<c>pm_friends_only</c>); this is the local copy, synced both ways. Named apart from the retired PMFriendsOnly below.
        /// </summary>
        DirectMessagesFromFollowedOnly,

        // NOTE: the legacy osu! settings below were retired after an audit found they did
        // nothing in type!beat or misled the player. Their readers now use what the setting defaulted
        // to (or what a non-supporter always got), so nobody on the defaults sees a change; anyone who
        // had moved one sees the default again. A stored line for any of them in game.ini needs no
        // migration: the ini loader skips a key it cannot parse into this enum, and the next save writes
        // the file without it (ConfigDefaultsTest pins that). Do not reuse any of these names:
        //
        //  Had a settings control: ScoreDisplayMode (scores always show Standardised),
        //  FadePlayfieldWhenHealthLow (the fail flash always plays), MenuVoice (no intro or exit voice,
        //  ever), MenuBackgroundSource (the default menu background rotation), ShowConvertedBeatmaps,
        //  TouchDisableGameplayTaps, EditorSubmissionNotifyOnDiscussionReplies, UserOnlineStatus
        //  (always Online).
        //
        //  Read by nothing reachable, or only by code that was never instantiated: HitLighting,
        //  AlwaysPlayFirstComboBreak, FloatingComments, PositionalHitsoundsLevel (balance stays
        //  centred), MenuParallax, SeasonalBackgroundMode, KeyOverlay (the key counter shows in
        //  replays only), ChatDisplayHeight, NotifyOnUsernameMentioned (its switch is back as NotifyOnChatMention),
        //  NotifyOnPrivateMessage (its switch is back as NotifyOnDirectMessage),
        //  NotifyOnFriendPresenceChange (its switch is back as NotifyOnFollowedPresence), DashboardSortMode, DashboardDisplayStyle,
        //  MultiplayerRoomFilter, MultiplayerShowInProgressFilter, MultiplayerShowFullFilter,
        //  BeatmapListingFeaturedArtistFilter, EditorShowHitMarkers, EditorAutoSeekOnPlacement,
        //  EditorLimitedDistanceSnap, EditorShowSpeedChanges, EditorScaleOrigin, EditorRotationOrigin,
        //  EditorAdjustExistingObjectsOnTimingChanges, EditorTimelineShowTicks,
        //  EditorTimelineShowBreaks, EditorContractSidebars, LastProcessedMetadataId,
        //  LastOnlineTagsPopulation, ReleaseStream (always Lazer), PMFriendsOnly (its switch is back as
        //  DirectMessagesFromFollowedOnly), WasSupporter.
    }
}

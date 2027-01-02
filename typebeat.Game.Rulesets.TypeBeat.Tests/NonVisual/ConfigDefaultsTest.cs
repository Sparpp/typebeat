// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Platform;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics;
using typebeat.Game.Rulesets.Scoring;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.UI;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Change defaults only, never touch stored user settings: existing installs persist every key to
    /// game.ini and reload their stored value over the defaults, so only fresh installs pick up new ones.
    /// </summary>
    [TestFixture]
    public class ConfigDefaultsTest
    {
        private string tempPath = null!;
        private OsuConfigManager config = null!;

        [SetUp]
        public void SetUp()
        {
            tempPath = Path.Combine(Path.GetTempPath(), $"typebeat-config-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempPath);
            config = new OsuConfigManager(new NativeStorage(tempPath));
        }

        [TearDown]
        public void TearDown()
        {
            config.Dispose();

            try
            {
                Directory.Delete(tempPath, true);
            }
            catch
            {
                // best-effort cleanup of the temporary config storage.
            }
        }

        [TestCase(0)]
        [TestCase(0.2)]
        [TestCase(1)]
        public void StoredDimIsNeverTouchedByTheNewDefault(double stored)
        {
            // The 40% default is for NEW installs only. A stored value is whatever the player last
            // chose, and it must survive untouched at every level - including under 40%, which is
            // the whole point of not running a migration.
            config.Dispose();
            File.WriteAllText(Path.Combine(tempPath, "game.ini"), $"DimLevel = {stored.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n");
            config = new OsuConfigManager(new NativeStorage(tempPath));

            Assert.That(config.Get<double>(OsuSetting.DimLevel), Is.EqualTo(stored), "a stored dim survives the new default");
        }

        [TestCase(OsuSetting.CyclePassingRanks)]
        [TestCase(OsuSetting.ShowJusticeJudgement)]
        [TestCase(OsuSetting.ShowGoodJudgement)]
        [TestCase(OsuSetting.ShowBadJudgement)]
        public void CosmeticSettingIsOptInAndPersists(OsuSetting setting)
        {
            Assert.That(config.Get<bool>(setting), Is.False);
            config.SetValue(setting, true);
            config.Save();
            config.Dispose();
            config = new OsuConfigManager(new NativeStorage(tempPath));

            Assert.That(config.Get<bool>(setting), Is.True);
            Assert.That(config.Get<bool>(OsuSetting.SSSTakeover), Is.False);
        }

        [Test]
        public void JudgementLabelsAreIndependent([Values] bool justice, [Values] bool good, [Values] bool bad)
        {
            var palette = new OsuColour(config);
            var original = new OsuColour();
            config.SetValue(OsuSetting.ShowJusticeJudgement, justice);
            config.SetValue(OsuSetting.ShowGoodJudgement, good);
            config.SetValue(OsuSetting.ShowBadJudgement, bad);

            Assert.That(palette.HitResultLabel(HitResult.Perfect, "Perfect").ToString(), Is.EqualTo(justice ? "Justice" : "Perfect"));
            Assert.That(palette.HitResultLabel(HitResult.Ok, "OK").ToString(), Is.EqualTo(good ? "Good" : "OK"));
            Assert.That(palette.HitResultLabel(HitResult.Meh, "Meh").ToString(), Is.EqualTo(bad ? "Bad" : "Meh"));
            Assert.That(palette.HitResultLabel(HitResult.Good, "Typo").ToString(), Is.EqualTo("Typo"));
            Assert.That(palette.HitResultLabel(HitResult.Great, "Great").ToString(), Is.EqualTo("Great"));
            Assert.That(palette.HitResultLabel(HitResult.Miss, "Miss").ToString(), Is.EqualTo("Miss"));
            Assert.That(palette.ForHitResult(HitResult.Perfect), Is.EqualTo(justice ? Color4Extensions.FromHex("FFD447") : original.ForHitResult(HitResult.Perfect)));
            Assert.That(palette.ForHitResult(HitResult.Ok), Is.EqualTo(original.ForHitResult(HitResult.Ok)));
            Assert.That(palette.ForHitResult(HitResult.Meh), Is.EqualTo(original.ForHitResult(HitResult.Meh)));
        }

        [Test]
        public void PlayerEditedDimSurvivesARestart()
        {
            config.SetValue(OsuSetting.DimLevel, 0.1);
            config.Save();
            config.Dispose();
            config = new OsuConfigManager(new NativeStorage(tempPath));

            Assert.That(config.Get<double>(OsuSetting.DimLevel), Is.EqualTo(0.1), "a player's own dim is never migrated");
        }

        /// <summary>
        /// Backlog 468 retired <c>OsuSetting.Prefer24HourTime</c>: every clock and timestamp is
        /// 24-hour now. An install that booted before then holds a stored line for it (always, since
        /// every key is persisted from its culture-sourced default), and that line must be harmless:
        /// the config still loads, the rest of the file is still read, and the next save drops it.
        /// </summary>
        [TestCase("True")]
        [TestCase("garbage")]
        public void AStored24HourTimeLineIsDroppedWithoutMigration(string storedValue)
        {
            config.Dispose();
            File.WriteAllText(Path.Combine(tempPath, "game.ini"), $"Prefer24HourTime = {storedValue}\nShowFpsDisplay = True\n");
            config = new OsuConfigManager(new NativeStorage(tempPath));

            Assert.That(Enum.GetNames<OsuSetting>(), Has.No.Member("Prefer24HourTime"), "the setting is gone");
            Assert.That(config.Get<bool>(OsuSetting.ShowFpsDisplay), Is.True, "the rest of the file is still read");

            config.Save();

            string saved = File.ReadAllText(Path.Combine(tempPath, "game.ini"));
            Assert.That(saved, Does.Not.Contain("Prefer24HourTime"), "the stale line is dropped on save");
            Assert.That(saved, Does.Contain("ShowFpsDisplay"));
        }

        /// <summary>
        /// Backlog 483 retired the legacy osu! settings named in the NOTE at the end of
        /// <see cref="OsuSetting"/>, each line here holding a value an install could have stored for it
        /// (every key is persisted from its default on first boot, so every install that booted before
        /// then holds all of them). Together they must be harmless: the config still loads, the rest of
        /// the file is still read, and the next save writes none of them back.
        /// </summary>
        private static readonly string[] retired_legacy_setting_lines =
        {
            "ScoreDisplayMode = Classic",
            "FadePlayfieldWhenHealthLow = False",
            "MenuVoice = True",
            "MenuBackgroundSource = Skin",
            "ShowConvertedBeatmaps = False",
            "TouchDisableGameplayTaps = True",
            "EditorSubmissionNotifyOnDiscussionReplies = True",
            "UserOnlineStatus = DoNotDisturb",
            "HitLighting = True",
            "AlwaysPlayFirstComboBreak = True",
            "FloatingComments = False",
            "PositionalHitsoundsLevel = 0.2",
            "MenuParallax = True",
            "SeasonalBackgroundMode = Never",
            "KeyOverlay = True",
            "ChatDisplayHeight = 0.4",
            "NotifyOnUsernameMentioned = True",
            "NotifyOnPrivateMessage = True",
            "NotifyOnFriendPresenceChange = True",
            "DashboardSortMode = LastVisit",
            "DashboardDisplayStyle = Card",
            "MultiplayerRoomFilter = All",
            "MultiplayerShowInProgressFilter = True",
            "MultiplayerShowFullFilter = False",
            "BeatmapListingFeaturedArtistFilter = True",
            "EditorShowHitMarkers = True",
            "EditorAutoSeekOnPlacement = True",
            "EditorLimitedDistanceSnap = False",
            "EditorShowSpeedChanges = False",
            "EditorScaleOrigin = GridCentre",
            "EditorRotationOrigin = GridCentre",
            "EditorAdjustExistingObjectsOnTimingChanges = True",
            "EditorTimelineShowTicks = True",
            "EditorTimelineShowBreaks = True",
            "EditorContractSidebars = False",
            "LastProcessedMetadataId = -1",
            "LastOnlineTagsPopulation = ",
            "ReleaseStream = Lazer",
            "PMFriendsOnly = False",
            "WasSupporter = False",
            "ScalingBackgroundDim = 0.9",
            "ClassicMainMenu = True",
            "ClassicSongSelect = True",
            "BeatmapLeaderboardSortMode = Score",
            "BeatmapDetailModsFilter = True",
        };

        /// <summary>Everything Tactile had is in Linear, so whoever was on it starts on Linear again, and can pick Tactile anew.</summary>
        [Test]
        public void EverybodyIsMovedToLinearOnce()
        {
            config.Dispose();
            File.WriteAllLines(Path.Combine(tempPath, "game.ini"), new[] { "UpdateStream = Tactile" });

            config = new OsuConfigManager(new NativeStorage(tempPath));
            Assert.That(config.Get<ReleaseStream>(OsuSetting.ReleaseStreamChoice), Is.EqualTo(ReleaseStream.Linear));

            config.SetValue(OsuSetting.ReleaseStreamChoice, ReleaseStream.Tactile);
            config.Save();
            config.Dispose();

            config = new OsuConfigManager(new NativeStorage(tempPath));
            Assert.That(config.Get<ReleaseStream>(OsuSetting.ReleaseStreamChoice), Is.EqualTo(ReleaseStream.Tactile));
        }

        [Test]
        public void StoredLinesForTheRetiredLegacySettingsAreDroppedWithoutMigration()
        {
            string[] retiredKeys = retired_legacy_setting_lines.Select(l => l.Split('=')[0].Trim()).ToArray();

            config.Dispose();
            File.WriteAllLines(Path.Combine(tempPath, "game.ini"),
                retired_legacy_setting_lines.Concat(new[] { "ShowFpsDisplay = True", "DimLevel = 0.7", "MenuParallaxScale = 0.5" }));
            config = new OsuConfigManager(new NativeStorage(tempPath));

            Assert.That(Enum.GetNames<OsuSetting>().Intersect(retiredKeys), Is.Empty, "the settings are gone");
            Assert.Multiple(() =>
            {
                Assert.That(config.Get<bool>(OsuSetting.ShowFpsDisplay), Is.True, "the rest of the file is still read");
                Assert.That(config.Get<double>(OsuSetting.DimLevel), Is.EqualTo(0.7));
                Assert.That(config.Get<float>(OsuSetting.MenuParallaxScale), Is.EqualTo(0.5f), "a kept key sharing a retired key's prefix");
            });

            config.Save();

            string[] savedKeys = File.ReadAllLines(Path.Combine(tempPath, "game.ini"))
                                     .Where(l => l.Contains('='))
                                     .Select(l => l.Split('=')[0].Trim())
                                     .ToArray();

            Assert.That(savedKeys.Intersect(retiredKeys), Is.Empty, "the stale lines are dropped on save");
            Assert.That(savedKeys, Does.Contain("ShowFpsDisplay").And.Contain("MenuParallaxScale"));
        }

        /// <summary>
        /// <see cref="CaretStyle.None"/> is offered by the SUNG playhead dropdown only. It is not a
        /// caret shape: it means "draw no head at all", which the typing caret (whose whole job is
        /// to mark where YOU are) cannot express, and unlike the playhead it has no lit syllable
        /// group standing in for it. The typing dropdown therefore lists its items explicitly rather
        /// than taking the enum wholesale, and this pins that list against the enum in BOTH
        /// directions, so a sixth style added later either reaches the typing caret or is a
        /// deliberate second exclusion.
        /// </summary>
        [Test]
        public void OnlyTheSungPlayheadIsOfferedTheNoPlayheadStyle()
        {
            Assert.That(TypeBeatSettingsSubsection.TYPING_CARET_STYLES, Does.Not.Contain(CaretStyle.None));

            var everythingElse = Enum.GetValues<CaretStyle>().Where(s => s != CaretStyle.None);
            Assert.That(TypeBeatSettingsSubsection.TYPING_CARET_STYLES, Is.EquivalentTo(everythingElse),
                "every style that is not None must still reach the typing caret dropdown");
        }

        /// <summary>
        /// The row pitch is the player's spacing, floored at 1.3 times the font size so a large font
        /// cannot overlap rows; the floor never lowers a spacing the player chose. Worked values: at
        /// the default 96 spacing it binds nowhere in the size range (72 x 1.3 = 93.6); at the
        /// minimum 40 spacing it binds from size 31 up (at 24, 24 x 1.3 = 31.2, so 40 stands).
        /// </summary>
        [TestCase(96f, 42f, 96f)]
        [TestCase(40f, 42f, 54.6f)]
        [TestCase(200f, 72f, 200f)]
        public void RowPitchIsTheSpacingFlooredByTheFontSize(float spacing, float fontSize, float expected)
            => Assert.That(LyricStage.EffectiveRowPitch(spacing, fontSize), Is.EqualTo(expected).Within(1e-4));
    }
}

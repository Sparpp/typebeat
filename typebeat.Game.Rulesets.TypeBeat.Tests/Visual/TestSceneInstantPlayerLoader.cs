// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Input.Events;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Input;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Play.PlayerSettings;
using typebeat.Game.Tests.Visual;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Backlog 522: starting a map from solo song select goes straight into the playfield. The
    /// <see cref="SoloPlayerLoader"/> both song selects push still hosts the player (it loads it, owns quick
    /// retry and hands back to song select on quit) but builds none of the interstitial and pushes the player
    /// the moment it has loaded.
    ///
    /// <para>Every test keeps the cursor moving over a layer above the screen stack that takes the hover. The
    /// loader is then never hovered and the user is never idle, which holds the full interstitial forever
    /// (<see cref="TestOtherLoadersKeepTheInterstitial"/>), so a push under the same conditions proves the
    /// instant loader waits on neither.</para>
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneInstantPlayerLoader : ScreenTestScene
    {
        /// <summary>
        /// A thirty second intro, so a skipped intro moves the gameplay clock unmistakably.
        /// </summary>
        private const double first_line_time = 30000;

        private OsuScreen songSelect = null!;
        private HoverBlocker? blocker;
        private float cursorJitter = 10;

        private PlayerLoader? loader;
        private Player? observedPlayer;
        private double loaderPushedAt;

        // What the scene saw on every frame of the current loader's life.
        private bool loaderHovered;
        private bool userIdle;
        private bool interstitialBuilt;
        private double? playerLoadedAt;
        private double? playerPushedAt;

        [SetUpSteps]
        public override void SetUpSteps()
        {
            base.SetUpSteps();

            AddStep("reset", () =>
            {
                blocker?.Expire();
                blocker = null;
                loader = null;
                observedPlayer = null;
                loaderHovered = userIdle = interstitialBuilt = false;
                playerLoadedAt = playerPushedAt = null;
            });

            AddStep("set the map", () =>
            {
                Beatmap.Value = CreateWorkingBeatmap(createBeatmap());
                Ruleset.Value = Beatmap.Value.BeatmapInfo.Ruleset;
                SelectedMods.SetDefault();
            });

            AddStep("open song select", () => LoadScreen(songSelect = new StandInSongSelect()));
            AddUntilStep("song select is current", () => songSelect.IsLoaded && Stack.CurrentScreen == songSelect);

            AddStep("cover the screen with a layer that takes the hover", () => Add(blocker = new HoverBlocker()));
        }

        /// <summary>
        /// The player is pushed without waiting for <see cref="PlayerLoader.PlayerPushDelay"/> (set to a day
        /// here), without the loader being hovered or the user going idle, and without the half second
        /// debounce the full loader adds once the player is ready. No song details, settings panel or disclaimer
        /// is ever built, on a map the full loader shows two disclaimers for.
        /// </summary>
        [Test]
        public void TestStartsStraightIntoThePlayfield()
        {
            startSong(() => new DayLongDelaySoloPlayerLoader(() => new TestPlayer()));

            AddUntilStep("the player is pushed", () => busyCursor() && Stack.CurrentScreen is TestPlayer);

            AddAssert("the loader was never hovered", () => loaderHovered, () => Is.False);
            AddAssert("the user never went idle", () => userIdle, () => Is.False);
            AddAssert("pushed within a few frames of loading", () => playerPushedAt - playerLoadedAt, () => Is.LessThan(250));
            AddAssert("no song details, settings or disclaimers were ever built", () => interstitialBuilt, () => Is.False);
        }

        /// <summary>
        /// A first play keeps its intro (it is the player's to skip), while a quick retry through the same loader
        /// skips it as before, which also shows this map's intro is one an automatic skip would take. Quitting
        /// the retried player returns to song select.
        /// </summary>
        [Test]
        public void TestFirstPlayKeepsTheIntroAndQuickRetryWorks()
        {
            TestPlayer firstPlayer = null!;
            TestPlayer retriedPlayer = null!;
            double clockStartedAt = 0;

            startSong(() => new SoloPlayerLoader(() => new TestPlayer()));

            AddUntilStep("the player is pushed", () => busyCursor() && Stack.CurrentScreen is TestPlayer);
            AddStep("take the player", () => firstPlayer = (TestPlayer)Stack.CurrentScreen);

            AddAssert("the player was not told to skip the intro", () => firstPlayer.Configuration.AutomaticallySkipIntro, () => Is.False);
            AddUntilStep("the gameplay clock is running", () => firstPlayer.GameplayClockContainer.IsRunning);
            AddStep("note where it started", () => clockStartedAt = firstPlayer.GameplayClockContainer.CurrentTime);
            AddUntilStep("a second of the song has played", () => firstPlayer.GameplayClockContainer.CurrentTime >= clockStartedAt + 1000);
            AddAssert("still in the intro", () => firstPlayer.GameplayClockContainer.CurrentTime, () => Is.LessThan(first_line_time - 20000));

            AddStep("quick retry", () => firstPlayer.Restart(true));
            AddUntilStep("the retried player is pushed", () => busyCursor() && Stack.CurrentScreen is TestPlayer p && p != firstPlayer);
            AddStep("take the retried player", () => retriedPlayer = (TestPlayer)Stack.CurrentScreen);

            AddAssert("the retry skips the intro", () => retriedPlayer.Configuration.AutomaticallySkipIntro, () => Is.True);
            AddUntilStep("the retry is past the intro", () => retriedPlayer.GameplayClockContainer.CurrentTime > first_line_time - 5000);
            AddAssert("the retry built no interstitial either", () => interstitialBuilt, () => Is.False);

            AddStep("quit the player", () => retriedPlayer.Exit());
            AddUntilStep("back at song select", () => Stack.CurrentScreen == songSelect);
        }

        /// <summary>
        /// The control: every other loader (multiplayer, spectating, replays, the editor) keeps the full
        /// interstitial, and under this scene's cursor it holds a loaded player well past its push delay.
        /// </summary>
        [Test]
        public void TestOtherLoadersKeepTheInterstitial()
        {
            startSong(() => new PlayerLoader(() => new TestPlayer()));

            AddUntilStep("the song details come in", () => busyCursor() && loader!.ChildrenOfType<BeatmapMetadataDisplay>().SingleOrDefault()?.Alpha > 0);
            AddAssert("the settings panels are there", () => loader!.ChildrenOfType<PlayerSettingsGroup>().Count(), () => Is.EqualTo(3));
            AddAssert("both disclaimers are there", () => loader!.ChildrenOfType<PlayerLoaderDisclaimer>().Count(), () => Is.EqualTo(2));

            AddUntilStep("the player loads and its push delay passes", () =>
                busyCursor() && loader!.CurrentPlayer?.LoadState == LoadState.Ready && Time.Current > loaderPushedAt + 4000);
            AddAssert("the player is held", () => Stack.CurrentScreen, () => Is.SameAs(loader));
        }

        private void startSong(Func<PlayerLoader> createLoader) =>
            AddStep("start the song", () =>
            {
                loaderPushedAt = Time.Current;
                songSelect.Push(loader = createLoader());
            });

        /// <summary>
        /// Moves the cursor over the hover-taking layer, a little differently every frame, so the user is never idle.
        /// </summary>
        private bool busyCursor()
        {
            cursorJitter = -cursorJitter;
            InputManager.MoveMouseTo(blocker!.ScreenSpaceDrawQuad.Centre + new Vector2(cursorJitter, 0));
            return true;
        }

        protected override void Update()
        {
            base.Update();

            if (loader?.IsLoaded != true)
                return;

            interstitialBuilt |= loader.ChildrenOfType<BeatmapMetadataDisplay>().Any()
                                 || loader.ChildrenOfType<PlayerSettingsGroup>().Any()
                                 || loader.ChildrenOfType<PlayerLoaderDisclaimer>().Any();

            if (Stack.CurrentScreen == loader)
            {
                loaderHovered |= loader.IsHovered;
                userIdle |= loader.ChildrenOfType<IdleTracker>().Single().IsIdle.Value;
            }

            if (loader.CurrentPlayer is not Player player)
                return;

            if (player != observedPlayer)
            {
                observedPlayer = player;
                playerLoadedAt = playerPushedAt = null;
            }

            if (player.LoadState >= LoadState.Ready)
                playerLoadedAt ??= Time.Current;

            if (Stack.CurrentScreen == player)
                playerPushedAt ??= Time.Current;
        }

        private static IBeatmap createBeatmap()
        {
            var line = new LyricLine
            {
                RawText = "ab",
                StartTime = first_line_time,
                EndTime = first_line_time + 4000,
                SingEndTime = first_line_time + 2000,
                Units = new[] { new TimedUnit { Text = "ab", StartTime = first_line_time, EndTime = first_line_time + 2000 } },
            };

            var beatmap = new Beatmap
            {
                // Two disclaimers the full loader would show, so one slipping into the instant loader has something to show.
                EpilepsyWarning = true,
                HitObjects = new List<Rulesets.Objects.HitObject>
                {
                    new TypeBeatHitObject
                    {
                        StartTime = first_line_time,
                        LineIndex = 0,
                        Line = line,
                        Granularity = TimingGranularity.Line,
                    },
                },
            };

            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.BeatmapInfo.Status = BeatmapOnlineStatus.Loved;
            return beatmap;
        }

        /// <summary>
        /// The solo loader with a push delay no test outlives, so a push proves the delay is not waited for.
        /// </summary>
        private partial class DayLongDelaySoloPlayerLoader : SoloPlayerLoader
        {
            protected override double PlayerPushDelay => TimeSpan.FromDays(1).TotalMilliseconds;

            public DayLongDelaySoloPlayerLoader(Func<Player> createPlayer)
                : base(createPlayer)
            {
            }
        }

        /// <summary>
        /// Stands in for song select: the screen the loader is pushed from and returns to.
        /// </summary>
        private partial class StandInSongSelect : OsuScreen
        {
        }

        /// <summary>
        /// Sits above the screen stack and takes the hover, while letting mouse movement through to the loader's idle tracker.
        /// </summary>
        private partial class HoverBlocker : Drawable
        {
            public HoverBlocker()
            {
                RelativeSizeAxes = Axes.Both;
            }

            protected override bool OnHover(HoverEvent e) => true;
        }
    }
}

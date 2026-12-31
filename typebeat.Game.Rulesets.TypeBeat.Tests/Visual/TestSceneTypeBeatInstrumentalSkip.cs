// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics.Containers;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Replays;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// End-to-end coverage of the mid-song instrumental skip over a map with one qualifying (>10s)
    /// instrumental gap, built through the PRODUCTION line resolution
    /// (<see cref="TimingJsonLoader.BuildLines"/>) so it carries the real decoder shape: line
    /// windows are CONTIGUOUS: the line before the gap stays active (complete, input-inert) for
    /// the entire instrumental, because its window runs to the next line's start. This is the
    /// exact shape of the user's "immortal flame" / "neon rain" maps, on which two prior
    /// hole-between-lines synthetic tests falsely passed. Drives a real <see cref="Player"/> and
    /// pushes actual key presses through the whole input stack: Space while the line is being
    /// typed is consumed by typing; after the line is fully typed Space is the global skip key, which the offered
    /// mid-song <see cref="SkipOverlay"/> takes before the typing handler and performs the skip.
    ///
    /// <para>Since backlog 208 the caret is UNPINNED by default, so finishing line 0 parks the
    /// player, untouched, at the head of line 1 while the song is still inside line 0's window.
    /// An offered skip takes Space, the global skip key, before the typing handler sees it; the typing
    /// handler's own gate is tested in <c>TypeBeatKeyGateTest</c>.</para>
    ///
    /// <para>The player here can PAUSE, as a real one can, because a skip taken while the game was
    /// paused froze the run (a Discord report): the tests at the bottom pin that no skip, intro or
    /// mid-song, mouse or key, is taken on a paused clock.</para>
    /// </summary>
    public partial class TestSceneTypeBeatInstrumentalSkip : PlayerTestScene
    {
        /// <summary>
        /// How far the frame-stable clock may trail the gameplay clock before it counts itself as
        /// catching up (<c>FrameStabilityContainer</c>'s own threshold).
        /// </summary>
        private const double clock_agreement_ms = 200;

        /// <summary>How far the whole map is pushed into the song, so one test has an intro long enough to skip.</summary>
        private double introMs;

        protected override Ruleset CreatePlayerRuleset() => new TypeBeatRuleset();

        protected override TestPlayer CreatePlayer(Ruleset ruleset) => new PausablePlayer();

        private Configuration.TypeBeatRulesetConfigManager config
            => (Configuration.TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        /// <summary>
        /// The Space probe below has to leave the line RECOVERABLE, and with word skipping on a
        /// space pressed inside a word abandons it whole, which would end the line before it is
        /// typed. Declared rather than inherited, exactly as <c>TestSceneTypeBeatWordInput</c> does.
        /// </summary>
        public override void SetUpSteps()
        {
            AddStep("word skipping off", () => config.SetValue(Configuration.TypeBeatRulesetSetting.SpaceSkipsWord, false));

            // Every test starts on the SHIPPED newline setting (manual, since PR 2): the config
            // manager is shared across the fixture, so the one test that opts out below must not
            // leave its arm standing for the next.
            AddStep("manual newlines at the shipped default", () =>
                config.SetValue(Configuration.TypeBeatRulesetSetting.ManualNewlines, config.GetBindable<bool>(Configuration.TypeBeatRulesetSetting.ManualNewlines).Default));
            AddStep("the map without an intro", () => introMs = 0);
            base.SetUpSteps();
        }

        private TypeBeatPlayfield playfield => (TypeBeatPlayfield)Player.DrawableRuleset.Playfield;

        // The single deferred (mid-song) overlay; the intro/outro overlays are not deferred.
        private SkipOverlay instrumentalOverlay => Player.ChildrenOfType<SkipOverlay>().Single(o => o.IsDeferred);

        private SkipOverlay introOverlay => ((PausablePlayer)Player).SkipIntroOverlay;

        private PauseOverlay pauseOverlay => Player.ChildrenOfType<PauseOverlay>().Single();

        private double gameplayTime => Player.GameplayClockContainer.CurrentTime;

        private double frameStableTime => Player.DrawableRuleset.FrameStableClock.CurrentTime;

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Test";
            beatmap.BeatmapInfo.Metadata.Title = "InstrumentalGap";

            // Real decoder shape via BuildLines: line 0 sings "ab" 1000-2000, line 1 sings "cd"
            // from 14000, so line 0's WINDOW runs to 14000 (contiguous; no dead zone anywhere).
            // Perceived gap = 14000 - 2000 = 12000 >= 10s -> qualifies. Skip period opens at
            // SingEnd + settle = 3000; line 1 activates at 14000; skip target = 11000. Every time
            // here moves later by introMs, which is 0 except in the one test that wants an intro.
            double t = introMs;

            var built = TimingJsonLoader.BuildLines(new[]
            {
                new TimingJsonLoader.RawLine("ab", t + 1000, t + 2000, false,
                    new List<(string, double, double, double, List<double>)> { ("ab", t + 1000, t + 2000, 1.0, new List<double>()) }),
                new TimingJsonLoader.RawLine("cd", t + 14000, t + 15000, false,
                    new List<(string, double, double, double, List<double>)> { ("cd", t + 14000, t + 15000, 1.0, new List<double>()) }),
            }, songEndMs: t + 30000);

            for (int i = 0; i < built.Count; i++)
            {
                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = built[i].StartTime,
                    LineIndex = i,
                    Line = built[i],
                    Granularity = TimingGranularity.Word,
                });
            }

            return beatmap;
        }

        [Test]
        public void TestSpaceSkipsInGapNotWhileTyping()
        {
            AddUntilStep("gameplay started", () => Player.GameplayClockContainer.CurrentTime > 0);

            AddAssert("one deferred instrumental overlay exists", () => Player.ChildrenOfType<SkipOverlay>().Count(o => o.IsDeferred) == 1);

            // Contiguity sanity: the gap lives INSIDE line 0's window (its EndTime is line 1's start).
            AddAssert("line 0 window runs to line 1 start", () => playfield.Engine.Lines[0].EndTime == playfield.Engine.Lines[1].StartTime);

            // While the opening line is being typed the skip machinery must be dormant, and a Space
            // press (Space is a typeable character) must NOT skip; it belongs to the typing surface.
            AddUntilStep("line 0 active", () => playfield.Engine.ActiveLineIndex == 0);
            AddAssert("overlay dormant during typing", () => !instrumentalOverlay.InSkipPeriod && !instrumentalOverlay.IsButtonVisible);
            AddStep("press Space while typing", () => InputManager.Key(Key.Space));
            AddAssert("no skip while typing", () => instrumentalOverlay.SkipCount == 0);
            AddAssert("clock did not jump", () => Player.GameplayClockContainer.CurrentTime < 10000);
            AddAssert("it went into the line as a typo instead", () => playfield.Engine.Lines[0].Cells[0].State == CellState.Wrong);

            // Take the probe back, then type the line out, so what follows is a player who FINISHED
            // line 0 rather than one who spoiled its first cell.
            AddStep("backspace the probe away", () => InputManager.Key(Key.BackSpace));
            AddStep("type 'a'", () => InputManager.Key(Key.A));
            AddStep("type 'b'", () => InputManager.Key(Key.B));

            // Finishing it PARKS the caret past the end of line 0: the rush bound (backlog 218) does
            // not open entry into line 1 until 12500 (its activation, 14000, less the 1500 ms drag
            // grace it mirrors), and the song is still inside line 0's window. A complete line takes
            // no input, and Space is the global skip key, which an offered skip takes before the typing handler.
            AddAssert("line 0 done, caret parked past its end", () =>
                playfield.Engine.ActiveLineIndex == 0
                && playfield.Engine.IsLineComplete
                && playfield.Engine.NextUnsealedLineIndex == 0);

            // Once the vocals have ended (+ settle) the overlay opens its skip period, with the
            // player parked on a finished line and the song still on it too. The song's window never
            // closes here (the windows are contiguous), which is why neither that nor the caret's
            // own line can be what says a skip is possible: being FINISHED is.
            AddAssert("the song's own window is still open", () => playfield.Engine.SongWindowOpen);

            AddUntilStep("in the instrumental gap", () =>
                playfield.Engine.ActiveLineIndex == 0
                && playfield.Engine.IsLineComplete
                && Player.GameplayClockContainer.CurrentTime > 3000
                && Player.GameplayClockContainer.CurrentTime < 10500);

            AddUntilStep("overlay skip period open", () => instrumentalOverlay.InSkipPeriod);
            AddUntilStep("overlay button shown", () => instrumentalOverlay.IsButtonVisible);

            // A real Space press in the gap must skip through the full input stack, landing the
            // player at the run-up before line 1 (skip target 11000 = activation 14000 - 3000).
            AddStep("press Space in the gap", () => InputManager.Key(Key.Space));
            assertSkipJumpsTo(() => instrumentalOverlay, 10900);
            AddAssert("exactly one skip recorded", () => instrumentalOverlay.SkipCount == 1);

            // Clean up like the intro overlay: no ghost overlay lingering or reappearing.
            AddUntilStep("overlay closed after skip", () => !instrumentalOverlay.InSkipPeriod && !instrumentalOverlay.IsButtonVisible);
            AddWaitStep("let a few frames pass", 5);
            AddAssert("overlay stays closed", () => !instrumentalOverlay.InSkipPeriod && !instrumentalOverlay.IsButtonVisible);
            AddAssert("no second skip", () => instrumentalOverlay.SkipCount == 1);
            AddAssert("gameplay still live", () => !playfield.Engine.IsFinished && !Player.GameplayState.HasFailed);

            // The song then reaches line 1 normally: the rush bound opens at 12500, the deferred roll
            // hands the parked caret over, and line 0 seals at the boundary with nothing missed (it
            // was fully typed).
            AddUntilStep("line 1 becomes active", () => playfield.Engine.ActiveLineIndex == 1);
        }

        /// <summary>
        /// A player still typing the line when its vocals are over is offered no skip until they have finished it, nor in the
        /// moment after: Space is also the key that ends a line, so the press that follows their last letter is not a skip.
        /// </summary>
        [Test]
        public void TestNoSkipUntilTheLineBeforeIsFinished()
        {
            AddUntilStep("line 0 active", () => playfield.Engine.ActiveLineIndex == 0);
            AddStep("type 'a'", () => InputManager.Key(Key.A));

            AddUntilStep("well into the gap, the line unfinished", () => gameplayTime > 4000);
            AddAssert("no skip is offered", () => !instrumentalOverlay.InSkipPeriod && !instrumentalOverlay.IsButtonVisible);

            AddStep("finish the line and press Space", () =>
            {
                InputManager.Key(Key.B);
                InputManager.Key(Key.Space);
                InputManager.Key(Key.Space);
            });
            AddAssert("the line is finished", () => playfield.Engine.Lines[0].Cells.All(c => c.State == CellState.Correct));
            AddWaitStep("let a few frames pass", 5);
            AddAssert("nothing was skipped", () => instrumentalOverlay.SkipCount == 0 && gameplayTime < 10500);

            AddUntilStep("the skip is offered now", () => instrumentalOverlay.InSkipPeriod && instrumentalOverlay.IsButtonVisible);
            AddStep("press Space", () => InputManager.Key(Key.Space));
            assertSkipJumpsTo(() => instrumentalOverlay, 10900);
            AddAssert("exactly one skip recorded", () => instrumentalOverlay.SkipCount == 1);
        }

        /// <summary>Going back into a finished line to fix it takes the skip away again until it is finished once more.</summary>
        [Test]
        public void TestErasingIntoTheLineTakesTheSkipAway()
        {
            finishLineZeroAndWaitForTheSkip();

            AddStep("erase the last letter", () => InputManager.Key(Key.BackSpace));
            AddUntilStep("the skip is gone", () => !instrumentalOverlay.InSkipPeriod && !instrumentalOverlay.IsButtonVisible);
            AddStep("type it again", () => InputManager.Key(Key.B));
            AddUntilStep("and is offered again", () => instrumentalOverlay.InSkipPeriod && instrumentalOverlay.IsButtonVisible);
            AddAssert("nothing was skipped", () => instrumentalOverlay.SkipCount == 0);
        }

        /// <summary>Whoever watches a replay is not typing: the break can be skipped though the player it is of left the line unfinished.</summary>
        [Test]
        public void TestAReplayOffersTheSkipWhateverWasTyped()
        {
            AddStep("play back a run that typed nothing", () => Player.DrawableRuleset.SetReplayScore(new Score { Replay = new Replay() }));
            AddUntilStep("the skip is offered", () => instrumentalOverlay.InSkipPeriod);
            AddAssert("on an unfinished line", () => playfield.Engine.Lines[0].Cells[0].State != CellState.Correct);
        }

        /// <summary>
        /// THE INTERACTION BACKLOG 241 HAD TO GET RIGHT: a player who presses Enter part way through
        /// the line before a long instrumental must still be able to skip it. Driven end to end on
        /// the same decoder-shaped map as the test above, from a state the test above cannot reach:
        /// the caret is parked past the end of an INCOMPLETE line, with one character typed and one
        /// still owed.
        ///
        /// <para>Space is the global skip key, which an offered skip takes before the typing handler. The
        /// line is neither untouched nor past the song's window (the decoder's windows are contiguous),
        /// and both are asserted below.</para>
        ///
        /// <para>Pinned on the AUTOMATIC hand-over, which is the arm where Enter parks the caret: under
        /// manual newlines (the shipped default since PR 2) Enter is the newline and hands the caret
        /// to the next line instead, so the same promise is kept through a different door, pinned by
        /// <see cref="TestSpaceStillSkipsAfterAManualNewline"/> below.</para>
        /// </summary>
        [Test]
        public void TestSpaceStillSkipsAfterALineSkip()
        {
            AddStep("manual newlines off", () => config.SetValue(Configuration.TypeBeatRulesetSetting.ManualNewlines, false));
            AddStep("reload the player on that arm", () => LoadPlayer());
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
            AddAssert("the engine is on the automatic hand-over", () => !playfield.Engine.ManualNewlines);

            AddUntilStep("gameplay started", () => Player.GameplayClockContainer.CurrentTime > 0);
            AddUntilStep("line 0 active", () => playfield.Engine.ActiveLineIndex == 0);

            AddStep("type 'a'", () => InputManager.Key(Key.A));
            AddAssert("one character in, one still owed", () =>
                playfield.Engine.Lines[0].Cells[0].State == CellState.Correct
                && playfield.Engine.Lines[0].Cells[1].State == CellState.Untyped);

            AddStep("give the line up with Enter", () => InputManager.Key(Key.Enter));

            AddAssert("the caret parked past the end of an unfinished line", () =>
                playfield.Engine.ActiveLineIndex == 0
                && playfield.Engine.IsLineComplete
                && playfield.Engine.NextUnsealedLineIndex == 0
                && playfield.Engine.Lines[0].Cells[1].State == CellState.Untyped);

            // The line was given up part way, and the song is still on it.
            AddAssert("the narrow Space carve-out cannot fire here", () => !playfield.Engine.ActiveLineUntouched);
            AddAssert("and the song's own window never closes", () => playfield.Engine.SongWindowOpen);

            AddUntilStep("overlay skip period open", () => instrumentalOverlay.InSkipPeriod);
            AddUntilStep("overlay button shown", () => instrumentalOverlay.IsButtonVisible);

            AddStep("press Space in the gap", () => InputManager.Key(Key.Space));
            assertSkipJumpsTo(() => instrumentalOverlay, 10900);
            AddAssert("exactly one skip recorded", () => instrumentalOverlay.SkipCount == 1);

            // And the run carries on: the deferred roll hands the parked caret to line 1 at 12500,
            // and the line they gave up seals with its one missed cell, at its own deadline.
            AddUntilStep("line 1 becomes active", () => playfield.Engine.ActiveLineIndex == 1);
            AddUntilStep("the abandoned cell is missed at the seal", () =>
                playfield.Engine.Lines[0].Cells[1].State == CellState.Missed);
            AddAssert("gameplay still live", () => !Player.GameplayState.HasFailed);
        }

        /// <summary>
        /// The same promise on the SHIPPED arm, manual newlines: a player who presses Enter part way
        /// through the line before a long instrumental must still be able to skip it. Here Enter is
        /// the newline, so it gives the rest of line 0 up AND hands the caret to line 1, which waits
        /// untouched for its entry window. Space is the global skip key, which an offered skip takes before
        /// the typing handler.
        /// </summary>
        [Test]
        public void TestSpaceStillSkipsAfterAManualNewline()
        {
            AddAssert("the engine is on the shipped manual newlines", () => playfield.Engine.ManualNewlines);

            AddUntilStep("gameplay started", () => Player.GameplayClockContainer.CurrentTime > 0);
            AddUntilStep("line 0 active", () => playfield.Engine.ActiveLineIndex == 0);

            AddStep("type 'a'", () => InputManager.Key(Key.A));
            AddStep("press Enter mid-line", () => InputManager.Key(Key.Enter));

            AddAssert("the caret was handed to line 1, which waits untouched", () =>
                playfield.Engine.ActiveLineIndex == 1
                && playfield.Engine.CaretIndex == 0
                && playfield.Engine.ActiveLineUntouched
                && playfield.Engine.NextUnsealedLineIndex == 0
                && playfield.Engine.Lines[0].Cells[1].State == CellState.Untyped);

            AddUntilStep("overlay skip period open", () => instrumentalOverlay.InSkipPeriod);
            AddUntilStep("overlay button shown", () => instrumentalOverlay.IsButtonVisible);

            AddStep("press Space in the gap", () => InputManager.Key(Key.Space));
            assertSkipJumpsTo(() => instrumentalOverlay, 10900);
            AddAssert("exactly one skip recorded", () => instrumentalOverlay.SkipCount == 1);
            AddAssert("and the space typed nothing onto line 1", () => playfield.Engine.ActiveLineUntouched);

            AddUntilStep("the abandoned cell is missed at the seal", () =>
                playfield.Engine.Lines[0].Cells[1].State == CellState.Missed);
            AddAssert("gameplay still live", () => !Player.GameplayState.HasFailed);
        }

        /// <summary>
        /// THE DISCORD REPORT, by mouse: "if you pause the screen in an intermission section you can
        /// click skip and then it breaks the current song". The gap's overlay was added to the stack
        /// AFTER the pause menu, so its SKIP button sat on top of the pause screen and took the click,
        /// and the skip seeked the gameplay clock while it was paused. A live play's frame-stable clock
        /// processes no paused frame, so it stayed where the pause left it, seconds behind, and once the
        /// game resumed a release build threw every frame away as a bad BASS time: nothing moved and no
        /// key was read, with the song playing on (see <c>Player.PerformSkipTo</c>). A debug or test
        /// build catches the frame-stable clock up through the gap instead, which is why what this
        /// asserts is the split itself, while paused.
        /// </summary>
        [Test]
        public void TestPauseMenuTakesTheClickInAGap()
        {
            double pausedAt = 0;

            finishLineZeroAndWaitForTheSkip();
            pauseWithEscape(() => pausedAt = gameplayTime);

            AddStep("click where the skip button is drawn", () =>
            {
                InputManager.MoveMouseTo(instrumentalOverlay);
                InputManager.Click(MouseButton.Left);
            });

            assertNothingSkippedWhilePaused(() => instrumentalOverlay, () => pausedAt);
            AddAssert("and no skip is offered on the pause screen", () => !instrumentalOverlay.InSkipPeriod && !instrumentalOverlay.IsButtonVisible);

            resumeWithEscape();

            AddUntilStep("the skip is offered again", () => instrumentalOverlay.InSkipPeriod);
            AddStep("click the skip button", () =>
            {
                InputManager.MoveMouseTo(instrumentalOverlay);
                InputManager.Click(MouseButton.Left);
            });
            assertSkipJumpsTo(() => instrumentalOverlay, 10900);
            AddAssert("exactly one skip recorded", () => instrumentalOverlay.SkipCount == 1);

            AddUntilStep("line 1 becomes active", () => playfield.Engine.ActiveLineIndex == 1);
            AddStep("type 'c'", () => InputManager.Key(Key.C));
            AddAssert("the key reached the line", () => playfield.Engine.Lines[1].Cells[0].State == CellState.Correct);
        }

        /// <summary>
        /// The same report by KEY. Both default bindings of the skip key (<c>GlobalAction.SkipCutscene</c>)
        /// are pressed on the pause screen: Space never reached the overlay there (the pause menu takes it
        /// first, as <c>Select</c>), but the forward mouse button did, as would any key a player bound the
        /// skip to. Then the clock is stopped with NO menu, the way the editor's quick pause
        /// (<c>EditorPlayer</c>, Ctrl+P) and a replay's pause stop it: nothing takes Space there, so it is
        /// the skip key, and a skip on that stopped clock split the two clocks just the same.
        /// </summary>
        [Test]
        public void TestSkipKeyDoesNothingOnAPausedClock()
        {
            double pausedAt = 0;

            finishLineZeroAndWaitForTheSkip();
            pauseWithEscape(() => pausedAt = gameplayTime);

            AddStep("press the forward mouse button", () => InputManager.Click(MouseButton.Button2));
            AddStep("press Space", () => InputManager.Key(Key.Space));
            assertNothingSkippedWhilePaused(() => instrumentalOverlay, () => pausedAt);

            resumeWithEscape();

            AddStep("stop the clock with no menu, as the editor's quick pause does", () => Player.GameplayClockContainer.Stop());
            AddUntilStep("stopped", () => !Player.GameplayClockContainer.IsRunning);
            AddStep("note where the clock stopped", () => pausedAt = gameplayTime);
            AddStep("press Space", () => InputManager.Key(Key.Space));
            assertNothingSkippedWhilePaused(() => instrumentalOverlay, () => pausedAt);

            AddStep("start the clock again", () => Player.GameplayClockContainer.Start());
            AddUntilStep("the skip is offered again", () => instrumentalOverlay.InSkipPeriod);
            AddStep("press Space", () => InputManager.Key(Key.Space));
            assertSkipJumpsTo(() => instrumentalOverlay, 10900);
            AddAssert("exactly one skip recorded", () => instrumentalOverlay.SkipCount == 1);
        }

        /// <summary>
        /// The INTRO skip, held to the same rule. It was always under the pause menu, so the mouse never
        /// reached it, but the forward mouse button did, and skipped the intro behind the menu. That seek
        /// was harmless (it lands before gameplay starts, where the frame-stable clock jumps freely), so
        /// this pins the rule rather than a freeze: no skip of any kind is taken on a paused clock.
        /// </summary>
        [Test]
        public void TestIntroSkipWaitsForTheClock()
        {
            double pausedAt = 0;

            AddStep("push the map ten seconds into the song", () => introMs = 10_000);
            AddStep("reload the player with the intro", () => LoadPlayer());
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
            AddUntilStep("the intro skip is offered", () => introOverlay.InSkipPeriod);

            // Escape leaves the map this early, so the pause key pauses it.
            AddStep("pause with the middle mouse button", () => InputManager.Click(MouseButton.Middle));
            waitForPauseMenu(() => pausedAt = gameplayTime);

            AddStep("press the forward mouse button", () => InputManager.Click(MouseButton.Button2));
            assertNothingSkippedWhilePaused(() => introOverlay, () => pausedAt);

            resumeWithEscape();

            AddUntilStep("the intro skip is offered again", () => introOverlay.InSkipPeriod);
            AddStep("press Space", () => InputManager.Key(Key.Space));
            assertSkipJumpsTo(() => introOverlay, 7900);
            AddAssert("exactly one skip recorded", () => introOverlay.SkipCount == 1);
        }

        /// <summary>
        /// Before the first lyric there is nothing to come back to, so Escape leaves the map without the pause menu.
        /// Once the first lyric has been reached it pauses, and the screen takes no back press of its own.
        /// </summary>
        [Test]
        public void TestEscapeLeavesBeforeTheFirstLyric()
        {
            AddStep("push the map ten seconds into the song", () => introMs = 10_000);
            AddStep("reload the player with the intro", () => LoadPlayer());
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
            AddAssert("a back press would leave", () => Player.AllowUserExit);

            AddStep("press Escape", () => InputManager.Key(Key.Escape));
            AddUntilStep("the player was left", () => !Player.IsCurrentScreen());
            AddAssert("without the pause menu", () => pauseOverlay.State.Value == Visibility.Hidden);

            AddStep("reload the player with the intro", () => LoadPlayer());
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
            AddStep("go to the first lyric", () => Player.Seek(11_100));
            AddUntilStep("the first lyric was reached", () => frameStableTime > 11_000);
            AddAssert("a back press would not leave", () => !Player.AllowUserExit);
            pauseWithEscape(() => { });
            AddAssert("still on the player", () => Player.IsCurrentScreen());
        }

        /// <summary>
        /// Left alone, the song plays past the target too, so where the clock stands is asked as soon as the skip is taken.
        /// </summary>
        private void assertSkipJumpsTo(Func<SkipOverlay> overlay, double target)
        {
            AddUntilStep("the skip was taken", () => overlay().SkipCount == 1);
            AddAssert("the clock jumped to the target", () => gameplayTime, () => Is.GreaterThanOrEqualTo(target));
        }

        /// <summary>Type line 0 out, then wait in the instrumental gap until its skip is offered.</summary>
        private void finishLineZeroAndWaitForTheSkip()
        {
            AddUntilStep("gameplay started", () => gameplayTime > 0);
            AddUntilStep("line 0 active", () => playfield.Engine.ActiveLineIndex == 0);
            AddStep("type 'a'", () => InputManager.Key(Key.A));
            AddStep("type 'b'", () => InputManager.Key(Key.B));
            AddUntilStep("overlay skip period open", () => instrumentalOverlay.InSkipPeriod);
        }

        private void pauseWithEscape(Action notePausedAt)
        {
            AddStep("pause with Escape", () => InputManager.Key(Key.Escape));
            waitForPauseMenu(notePausedAt);
        }

        private void waitForPauseMenu(Action notePausedAt)
        {
            AddUntilStep("paused, with the pause menu up", () => Player.GameplayClockContainer.IsPaused.Value && pauseOverlay.State.Value == Visibility.Visible);
            AddStep("note where the clock stopped", notePausedAt);
        }

        /// <summary>
        /// Escape is the pause menu's Back, which continues. Waits for the menu to be GONE rather than
        /// hidden, because until then it still takes Space as its <c>Select</c>.
        /// </summary>
        private void resumeWithEscape()
        {
            AddStep("resume with Escape", () => InputManager.Key(Key.Escape));
            AddUntilStep("running, with the pause menu gone", () => !Player.GameplayClockContainer.IsPaused.Value && !pauseOverlay.IsPresent);
        }

        /// <summary>
        /// The state that froze the run is asserted FIRST: a skip on a paused clock moved the gameplay
        /// clock to the skip target and left the frame-stable clock where the pause had stopped it.
        /// </summary>
        private void assertNothingSkippedWhilePaused(Func<SkipOverlay> overlay, Func<double> pausedAt)
        {
            AddAssert("the frame-stable clock is still with the gameplay clock", () => frameStableTime, () => Is.EqualTo(gameplayTime).Within(clock_agreement_ms));
            AddAssert("the gameplay clock did not move", () => gameplayTime, () => Is.EqualTo(pausedAt()).Within(1));
            AddAssert("no skip was counted", () => overlay().SkipCount, () => Is.Zero);
            AddAssert("the clock is still paused", () => Player.GameplayClockContainer.IsPaused.Value);
        }

        /// <summary>
        /// <see cref="PlayerTestScene"/> builds a player that cannot pause, and the tests above are about
        /// what a pause does. Also hands out the intro overlay, which the base player keeps protected.
        /// </summary>
        private partial class PausablePlayer : TestPlayer
        {
            public PausablePlayer()
                : base(allowPause: true, showResults: false)
            {
            }

            public new SkipOverlay SkipIntroOverlay => base.SkipIntroOverlay;
        }
    }
}

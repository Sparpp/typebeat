// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Replays;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Scoring;
using typebeat.Game.Screens.Play;
using typebeat.Game.Screens.Play.Danmu;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A replay shows the danmu box as the player typed into it, and the danmu they sent flies when they sent it; their saved
    /// danmu on the difficulty is left out.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneTypeBeatDanmuReplay : PlayerTestScene
    {
        private const int beatmap_id = 4321;
        private const int player_id = 55;

        protected override bool HasCustomSteps => true;

        protected override Ruleset CreatePlayerRuleset() => new TypeBeatRuleset();

        private ReplayPlayer watcher = null!;

        private DrawableTypeBeatRuleset watched => watcher.ChildrenOfType<DrawableTypeBeatRuleset>().Single();

        private PlayerDanmu danmu => watcher.ChildrenOfType<PlayerDanmu>().Single();

        private int typed => watched.Engine.Lines.Sum(l => l.Cells.Count(c => c.State == CellState.Correct));

        private readonly List<GetBeatmapDanmuRequest> fetched = new List<GetBeatmapDanmuRequest>();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var line = new LyricLine
            {
                RawText = "abc", StartTime = 0, EndTime = 12000, SingEndTime = 8000,
                Units = new[] { new TimedUnit { Text = "abc", StartTime = 2000, EndTime = 8000 } },
            };

            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject> { new TypeBeatHitObject { StartTime = 0, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word } } };
            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.OnlineID = beatmap_id;
            return beatmap;
        }

        [Test]
        public void TestTheBoxIsShownAsTypedAndTheSentDanmuFlies()
        {
            AddStep("answer the requests", () =>
            {
                fetched.Clear();
                ((DummyAPIAccess)API).HandleRequest = request =>
                {
                    if (request is not GetBeatmapDanmuRequest get)
                        return false;

                    fetched.Add(get);
                    get.TriggerSuccess(new APIDanmuList());
                    return true;
                };
            });

            watch();

            AddUntilStep("the difficulty's danmu are fetched without the player's own", () => fetched.Count == 1 && fetched[0].BeatmapId == beatmap_id && fetched[0].ExcludeUserId == player_id);

            seekTo(2500);
            AddAssert("no box yet", () => danmu.Box.Alpha, () => Is.Zero);

            seekTo(3150);
            AddUntilStep("the box is open with what was typed so far", () => danmu.Box.Alpha == 1 && danmu.Box.Text == "h");

            seekTo(3250);
            AddUntilStep("more typed", () => danmu.Box.Text, () => Is.EqualTo("hi"));
            AddAssert("nothing flies before it is sent", () => danmu.Layer.Flying, () => Is.Empty);

            seekTo(3400);
            AddUntilStep("the box is shut", () => danmu.Box.Alpha, () => Is.Zero);
            AddUntilStep("the sent danmu flies", () => danmu.Layer.Flying.Select(f => f.Text), () => Is.EqualTo(new[] { "hi" }));
            AddAssert("the play is as it was", () => typed, () => Is.EqualTo(1));

            seekTo(4500);
            AddAssert("typing after the box went on", () => typed, () => Is.EqualTo(2));

            seekTo(2500);
            AddUntilStep("back before it all: nothing flies", () => danmu.Layer.Flying, () => Is.Empty);
            AddAssert("and no box", () => danmu.Box.Alpha, () => Is.Zero);
        }

        /// <summary>
        /// Going back a little in a replay leaves the danmu that were on screen then on screen, where they were then. The play's
        /// clock reports a negative rate while it goes back.
        /// </summary>
        [Test]
        public void TestGoingBackKeepsTheDanmuThatFlyThen()
        {
            AddStep("answer no requests", () => ((DummyAPIAccess)API).HandleRequest = null);

            watch();

            seekTo(4500);
            AddUntilStep("the sent danmu flies", () => danmu.Layer.Flying.Select(f => f.Text), () => Is.EqualTo(new[] { "hi" }));

            float there = 0;
            AddStep("note where it is", () => there = danmu.Layer.Flying.Single().Travelled);

            seekTo(6500);
            AddUntilStep("it has flown on", () => danmu.Layer.Flying.Single().Travelled, () => Is.GreaterThan(there + danmu.Layer.Speed * 1500));

            seekTo(4500);
            AddAssert("the clock went back", () => watched.FrameStableClock.Rate, () => Is.Negative);
            AddUntilStep("it still flies, where it was", () => danmu.Layer.Flying.SingleOrDefault()?.Travelled ?? 0, () => Is.EqualTo(there).Within(danmu.Layer.Speed * 100));
        }

        private void watch()
        {
            AddStep("watch", () =>
            {
                var ruleset = CreatePlayerRuleset();
                Ruleset.Value = ruleset.RulesetInfo;
                Beatmap.Value = CreateWorkingBeatmap(CreateBeatmap(ruleset.RulesetInfo));
                SelectedMods.Value = Array.Empty<Rulesets.Mods.Mod>();
                LoadScreen(watcher = new ReplayPlayer(new Score
                {
                    Replay = replay(),
                    ScoreInfo = new ScoreInfo { User = new APIUser { Id = player_id, Username = "player" } },
                }, new PlayerConfiguration { ShowResults = false }));
            });
            AddUntilStep("watching", () => watcher.IsLoaded && watcher.IsCurrentScreen() && watcher.Alpha == 1);
            AddStep("hold the clock", () => watcher.ChildrenOfType<GameplayClockContainer>().First().Stop());
        }

        private void seekTo(double time)
        {
            AddStep($"seek to {time}", () => watcher.Seek(time));
            AddUntilStep("there", () => Math.Abs(watched.FrameStableClock.CurrentTime - time) < FramedBeatmapClock.WINDOWS_BASE_AUDIO_OFFSET);
        }

        private static Replay replay()
        {
            var result = new Replay();

            result.Frames.Add(TypeBeatReplayFrame.CreateConfigFrame(0, true, true, true, true, true, true, flexibleLines: true, boundedRush: true, firstCharTiming: true));
            result.Frames.Add(new TypeBeatReplayFrame(2200, 'a'));
            result.Frames.Add(TypeBeatReplayFrame.CreateDanmuFrame(3000, DanmuFrameKind.Open, 0));
            result.Frames.Add(TypeBeatReplayFrame.CreateDanmuFrame(3100, DanmuFrameKind.Char, 'h'));
            result.Frames.Add(TypeBeatReplayFrame.CreateDanmuFrame(3200, DanmuFrameKind.Char, 'i'));
            result.Frames.Add(TypeBeatReplayFrame.CreateDanmuFrame(3300, DanmuFrameKind.Send, 0));
            result.Frames.Add(new TypeBeatReplayFrame(4000, 'b'));

            return result;
        }
    }
}

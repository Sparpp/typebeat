// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Input;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Online.Rooms;
using typebeat.Game.Online.Spectator;
using typebeat.Game.Replays.Legacy;
using typebeat.Game.Online.Solo;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Replays;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Play.Danmu;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Tests.Visual.Spectator;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The danmu box in a real play: it takes the keyboard without pausing, nothing typed into it reaches the engine or the
    /// replay's key frames, the replay records the box instead, and the play gets its text input back, in its own mode, when the
    /// box closes. Then what is sent, and where danmu fly.
    /// </summary>
    public partial class TestSceneTypeBeatDanmu : PlayerTestScene
    {
        private const int beatmap_id = 4321;
        private const long score_token = 77;

        protected override Ruleset CreatePlayerRuleset() => new TypeBeatRuleset();

        protected override bool HasCustomSteps => true;

        protected override TestPlayer CreatePlayer(Ruleset ruleset) => new TestPlayer(allowPause: true);

        private TypeBeatRulesetConfigManager config => (TypeBeatRulesetConfigManager)RulesetConfigs.GetConfigFor(new TypeBeatRuleset())!;

        private EmulatedTextInput os => ((KeycapManualInputManager)InputManager).TextInput;

        private TypeBeatPlayfield playfield => (TypeBeatPlayfield)Player.DrawableRuleset.Playfield;

        private TypingEngine engine => playfield.Engine;

        private PlayerDanmu danmu => Player.ChildrenOfType<PlayerDanmu>().Single();

        private List<TypeBeatReplayFrame> allFrames => Player.GameplayState.Score.Replay.Frames.OfType<TypeBeatReplayFrame>().ToList();

        private int keyFrameCount => allFrames.Count(f => f.IsKeyEvent);

        private string danmuFrames => string.Join(' ', allFrames.Where(f => f.IsDanmu).Select(f => (DanmuFrameKind)f.Character switch
        {
            DanmuFrameKind.Open => "open",
            DanmuFrameKind.Char => $"+{(char)f.DanmuValue}",
            DanmuFrameKind.Cut => $"cut{f.DanmuValue}",
            DanmuFrameKind.Send => "send",
            _ => "cancel",
        }));

        private readonly List<PostBeatmapDanmuRequest> posted = new List<PostBeatmapDanmuRequest>();
        private readonly List<GetDanmuStateRequest> stateChecks = new List<GetDanmuStateRequest>();
        private List<APIDanmu> onServer = new List<APIDanmu>();

        /// <summary>What the server answers instead of taking a danmu, and instead of letting one it took be shown.</summary>
        private string? refusalOfPost;
        private int erasedByPost;

        private string? refusalByCheck;

        private bool greekMap;

        [Cached(typeof(SpectatorClient))]
        private readonly TestSpectatorClient spectatorClient = new TestSpectatorClient();

        protected override void LoadComplete()
        {
            base.LoadComplete();
            Add(spectatorClient);
        }

        public override void SetUpSteps()
        {
            AddStep("word skipping off", () => config.SetValue(TypeBeatRulesetSetting.SpaceSkipsWord, false));
            AddStep("manual newlines off", () => config.SetValue(TypeBeatRulesetSetting.ManualNewlines, false));
            AddStep("default lyric size", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.LyricFontSize, 42f);
                config.SetValue(TypeBeatRulesetSetting.LineSpacing, 96f);
            });
            AddStep("a Latin map", () => greekMap = false);
            AddStep("nothing on the server", () =>
            {
                posted.Clear();
                stateChecks.Clear();
                refusalOfPost = refusalByCheck = null;
                erasedByPost = 0;
                onServer = new List<APIDanmu>();
            });
            AddStep("answer the requests", () => ((DummyAPIAccess)API).HandleRequest = request =>
            {
                switch (request)
                {
                    case CreateSoloScoreRequest token:
                        token.TriggerSuccess(new APIScoreToken { ID = score_token });
                        return true;

                    case GetBeatmapDanmuRequest get:
                        get.TriggerSuccess(new APIDanmuList { Danmu = onServer });
                        return true;

                    case PostBeatmapDanmuRequest post:
                        posted.Add(post);

                        if (refusalOfPost != null)
                        {
                            post.TriggerFailure(new APIException(refusalOfPost, null));
                            return true;
                        }

                        post.TriggerSuccess(new APIDanmuPosted { Id = 9, Time = post.Time, Text = post.Text, State = APIDanmuState.HELD, Erased = erasedByPost });
                        return true;

                    case GetDanmuStateRequest state:
                        stateChecks.Add(state);
                        state.TriggerSuccess(refusalByCheck != null
                            ? new APIDanmuState { Id = state.DanmuId, State = APIDanmuState.REFUSED, Message = refusalByCheck }
                            : new APIDanmuState { Id = state.DanmuId, State = APIDanmuState.SHOWN });
                        return true;
                }

                return false;
            });
            base.SetUpSteps();
        }

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.OnlineID = beatmap_id;
            beatmap.BeatmapInfo.Metadata.Artist = "Test";
            beatmap.BeatmapInfo.Metadata.Title = "Danmu";

            var line = new LyricLine
            {
                RawText = "abcd",
                StartTime = 0,
                EndTime = 600000,
                SingEndTime = 300000,
                Units = greekMap
                    ? new[] { new TimedUnit { Text = "abcd", StartTime = 0, EndTime = 300000, Original = "αβγδ" } }
                    : new[] { new TimedUnit { Text = "abcd", StartTime = 0, EndTime = 300000 } },
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = line.StartTime, LineIndex = 0, Line = line, Granularity = TimingGranularity.Word });

            return beatmap;
        }

        [Test]
        public void TestLettersTypedIntoTheBoxReachNeitherThePlayNorItsKeyFrames()
        {
            int keyFrames = 0;

            load();

            press(Key.A);
            AddAssert("a typed", () => engine.CaretIndex, () => Is.EqualTo(1));

            AddStep("open the box", () =>
            {
                keyFrames = keyFrameCount;
                InputManager.Key(Key.F7);
            });
            AddUntilStep("the box has the keyboard", () => danmu.Box.HasFocus);
            AddAssert("the play's input is lent", () => Player.DrawableRuleset.GameplayInputSuspended.Value);
            AddAssert("the song plays on", () => Player.GameplayClockContainer.IsRunning);

            press(Key.B);
            press(Key.C);
            press(Key.D);
            press(Key.BackSpace);

            // A key the box passes on, which the play would otherwise record.
            press(Key.F9);
            AddAssert("the box holds them", () => danmu.Box.Text, () => Is.EqualTo("bc"));
            AddAssert("the play took none of them", () => engine.CaretIndex == 1 && engine.Lines[0].Cells[1].State == CellState.Untyped && engine.Mistypes == 0);
            AddAssert("no key frame for them, nor for the danmu key", () => keyFrameCount, () => Is.EqualTo(keyFrames));
            AddAssert("the box is recorded instead", () => danmuFrames, () => Is.EqualTo("open +b +c +d cut2"));

            AddStep("send", () => InputManager.Key(Key.Enter));
            AddAssert("sent and shut", () => danmuFrames == "open +b +c +d cut2 send" && !danmu.Box.HasFocus && danmu.Box.Alpha == 0);
            AddAssert("the play has its input back, in its own mode", () =>
                !Player.DrawableRuleset.GameplayInputSuspended.Value && os.IsActive
                && os.ActiveProperties == new TextInputProperties(TextInputType.Code, AllowIme: false));

            press(Key.B);
            AddAssert("typing reaches the play again", () => engine.CaretIndex == 2 && engine.Lines[0].Cells[1].State == CellState.Correct);
            AddAssert("and its key frames", () => keyFrameCount, () => Is.EqualTo(keyFrames + 2));

            AddUntilStep("sent with the play's token", () => posted.Count == 1);
            AddAssert("the text, the difficulty, the token", () => posted[0].Text == "bc" && posted[0].BeatmapId == beatmap_id && posted[0].ScoreToken == score_token);
            AddUntilStep("it flies at once", () => danmu.Layer.Flying.Any(f => f.Text == "bc"));
            AddUntilStep("its state is read once", () => stateChecks.Count, () => Is.EqualTo(1));
            AddAssert("the replay carries nothing typed into the box as a keystroke", () => allFrames.Where(f => !f.IsDanmu && !f.IsKeyEvent && f.Character >= ' ')
                                                                                                    .Select(f => f.Character), () => Is.EqualTo(new[] { 'a', 'b' }));
        }

        /// <summary>A spectator sees the box live: its frames go out in the stream with the play's others.</summary>
        [Test]
        public void TestTheBoxIsStreamedToSpectators()
        {
            var streamed = new List<LegacyReplayFrame>();
            Action<int, FrameDataBundle> onFrames = null!;

            AddStep("listen to the local user's stream", () =>
            {
                int local = API.LocalUser.Value.Id;
                spectatorClient.OnNewFrames += onFrames = (user, bundle) =>
                {
                    if (user == local)
                        streamed.AddRange(bundle.Frames);
                };
            });

            load();

            AddStep("open the box", () => InputManager.Key(Key.F7));
            AddUntilStep("the box has the keyboard", () => danmu.Box.HasFocus);
            press(Key.H);
            AddStep("send", () => InputManager.Key(Key.Enter));

            AddUntilStep("the box went out in the stream", () => streamed.Where(f => f.MouseX is >= 0x0B and <= 0x10).Select(f => ((int)f.MouseX!, (int)(f.MouseY ?? 0))),
                () => Is.EqualTo(new[] { (0x0B, 0), (0x0C, 'h'), (0x0F, 0) }));

            AddStep("stop listening", () => spectatorClient.OnNewFrames -= onFrames);
        }

        [Test]
        public void TestARefusalIsToldInThePlayWithoutTakingItsKeyboard()
        {
            AddStep("the server takes none", () => refusalOfPost = "not now");
            load();

            AddStep("open the box", () => InputManager.Key(Key.F7));
            AddUntilStep("the box has the keyboard", () => danmu.Box.HasFocus);
            press(Key.H);
            AddStep("send", () => InputManager.Key(Key.Enter));

            AddUntilStep("the answer shows", () => danmu.Answer.Alpha == 1 && danmu.Answer.Message == "not now");
            AddAssert("the box is shut and nothing flies", () => danmu.Box.Alpha == 0 && !danmu.Layer.Flying.Any());

            press(Key.A);
            AddAssert("typing reaches the play meanwhile", () => engine.CaretIndex == 1 && danmu.Answer.Alpha == 1);

            AddUntilStep("and it goes", () => danmu.Answer.Alpha, () => Is.Zero);
        }

        [Test]
        public void TestARefusalWaitsWhileTheNextDanmuIsWritten()
        {
            AddStep("the check refuses all", () => refusalByCheck = "not that");
            load();

            AddStep("open the box", () => InputManager.Key(Key.F7));
            AddUntilStep("the box has the keyboard", () => danmu.Box.HasFocus);
            press(Key.H);
            AddStep("send", () => InputManager.Key(Key.Enter));

            AddStep("open the box again", () => InputManager.Key(Key.F7));
            AddUntilStep("the box has the keyboard", () => danmu.Box.HasFocus);
            AddUntilStep("the check has answered", () => stateChecks.Count, () => Is.EqualTo(1));
            AddAssert("not over the box", () => danmu.Box.Alpha == 1 && danmu.Answer.Alpha == 0);

            AddStep("close the box", () => InputManager.Key(Key.Escape));
            AddUntilStep("told now", () => danmu.Answer.Alpha == 1 && danmu.Answer.Message == "not that");
        }

        [Test]
        public void TestThePlayerIsToldThatTheirOldestWent()
        {
            AddStep("the server drops one for it", () => erasedByPost = 1);
            load();

            AddStep("open the box", () => InputManager.Key(Key.F7));
            AddUntilStep("the box has the keyboard", () => danmu.Box.HasFocus);
            press(Key.H);
            AddStep("send", () => InputManager.Key(Key.Enter));

            AddUntilStep("told", () => danmu.Answer.Alpha == 1 && danmu.Answer.Message == "Erased 1 oldest danmu");
            AddAssert("the new one flies", () => danmu.Layer.Flying.Count(), () => Is.EqualTo(1));
        }

        [Test]
        public void TestThePlayTimeIsTheTimeTheBoxOpened()
        {
            double openedAt = 0;

            load();

            AddStep("open the box", () =>
            {
                openedAt = Player.DrawableRuleset.FrameStableClock.CurrentTime;
                InputManager.Key(Key.F7);
            });
            AddUntilStep("the box has the keyboard", () => danmu.Box.HasFocus);
            AddWaitStep("wait", 5);
            press(Key.H);
            press(Key.I);
            AddStep("send", () => InputManager.Key(Key.Enter));
            AddUntilStep("sent", () => posted.Count == 1);
            AddAssert("at the time the box opened", () => posted[0].Time, () => Is.EqualTo(openedAt).Within(100));
        }

        [TestCase(Key.Escape)]
        [TestCase(Key.F7)]
        public void TestTheBoxIsClosedWithoutSending(Key key)
        {
            load();

            AddStep("open the box", () => InputManager.Key(Key.F7));
            AddUntilStep("the box has the keyboard", () => danmu.Box.HasFocus);
            press(Key.X);
            AddStep($"press {key}", () => InputManager.Key(key));
            AddAssert("shut without sending", () => danmuFrames == "open +x cancel" && !danmu.Box.HasFocus);
            AddAssert("not paused", () => !Player.GameplayClockContainer.IsPaused.Value);
            AddAssert("the play has its input back", () => !Player.DrawableRuleset.GameplayInputSuspended.Value && os.IsActive);

            press(Key.A);
            AddAssert("typing reaches the play again", () => engine.CaretIndex, () => Is.EqualTo(1));
            AddAssert("nothing sent", () => posted, () => Is.Empty);
        }

        [Test]
        public void TestAPauseDiscardsTheBox()
        {
            load();

            AddStep("open the box", () => InputManager.Key(Key.F7));
            AddUntilStep("the box has the keyboard", () => danmu.Box.HasFocus);
            press(Key.X);
            AddUntilStep("pause", () => Player.Pause());
            AddAssert("shut without sending", () => danmuFrames == "open +x cancel");

            AddStep("resume", () => Player.Resume());
            AddUntilStep("the play has its input back", () => os.IsActive && !Player.DrawableRuleset.GameplayInputSuspended.Value);
            press(Key.A);
            AddAssert("typing reaches the play again", () => engine.CaretIndex, () => Is.EqualTo(1));
        }

        [Test]
        public void TestTheBoxRefusesWhatTheGameCannotDraw()
        {
            load();

            AddStep("open the box", () => InputManager.Key(Key.F7));
            AddUntilStep("the box has the keyboard", () => danmu.Box.HasFocus);
            AddStep("commit Hebrew, an emoji and a letter", () => os.Text("\u05D0😀a"));
            AddAssert("only the letter is in", () => danmu.Box.Text, () => Is.EqualTo("a"));
            AddStep("commit more than fit", () => os.Text(new string('z', 40)));
            AddAssert("held to 30", () => danmu.Box.Text.Length, () => Is.EqualTo(DanmuText.MAX_LENGTH));
        }

        [Test]
        public void TestAPolyglotPlayGetsItsInputMethodBack()
        {
            AddStep("a Greek map", () => greekMap = true);
            load(new TypeBeatModPolyglot());

            AddAssert("typed through the input method", () => os.ActiveProperties, () => Is.EqualTo(new TextInputProperties(TextInputType.Text, true)));
            ime("α");
            AddAssert("α typed", () => engine.CaretIndex, () => Is.EqualTo(1));

            AddStep("open the box", () => InputManager.Key(Key.F7));
            AddUntilStep("the box has the keyboard", () => danmu.Box.HasFocus);

            ime("你好");
            ime("β");
            AddAssert("the box holds what was committed", () => danmu.Box.Text, () => Is.EqualTo("你好β"));
            AddAssert("the play took none of it", () => engine.CaretIndex == 1 && engine.Lines[0].Cells[1].State == CellState.Untyped && engine.Mistypes == 0);
            AddAssert("recorded as the box", () => danmuFrames, () => Is.EqualTo("open +你 +好 +β"));

            AddStep("send", () => InputManager.Key(Key.Enter));
            AddAssert("the input method is the play's again", () =>
                !Player.DrawableRuleset.GameplayInputSuspended.Value && os.ActiveProperties == new TextInputProperties(TextInputType.Text, true));

            ime("β");
            AddAssert("typing reaches the play again", () => engine.CaretIndex == 2 && engine.Lines[0].Cells[1].State == CellState.Correct);
            AddUntilStep("sent", () => posted.Count == 1 && posted[0].Text == "你好β");
        }

        [Test]
        public void TestDanmuFlyAboveTheLyricsAndNoneWithoutRoom()
        {
            AddStep("danmu on the server", () => onServer = Enumerable.Range(0, 8).Select(i => new APIDanmu { Id = i, Time = 500, Text = $"danmu {i}" }).ToList());
            load();

            AddUntilStep("some fly", () => danmu.Layer.Flying.Any());
            AddAssert("one to a lane, the rest skipped", () => danmu.Layer.Flying.Count(), () => Is.EqualTo(danmu.Layer.LaneCount));
            AddAssert("three or four lanes at the default size", () => danmu.Layer.LaneCount, () => Is.InRange(3, 4));
            AddAssert("the band ends above the lyric stack", () =>
                danmu.Layer.ToScreenSpace(new osuTK.Vector2(0, danmu.Layer.BandBottom)).Y <= playfield.LyricStackTopScreenSpace + 1);
            AddAssert("every one inside the band", () => danmu.Layer.Flying.All(f => f.Y >= danmu.Layer.BandTop && f.Y + DanmuLanes.LANE_HEIGHT <= danmu.Layer.BandBottom));

            AddStep("the largest lyrics", () =>
            {
                config.SetValue(TypeBeatRulesetSetting.LyricFontSize, 72f);
                config.SetValue(TypeBeatRulesetSetting.LineSpacing, 200f);
            });
            load();

            AddUntilStep("no room: no lanes", () => danmu.Layer.LaneCount, () => Is.Zero);
            AddAssert("nothing flies", () => danmu.Layer.Flying, () => Is.Empty);
        }

        [Test]
        public void TestASeekRebuildsWhatFlies()
        {
            AddStep("danmu on the server", () => onServer = new List<APIDanmu>
            {
                new APIDanmu { Id = 1, Time = 1000, Text = "early" },
                new APIDanmu { Id = 2, Time = 20000, Text = "late" },
            });
            load();

            AddUntilStep("the early one flies", () => danmu.Layer.Flying.Select(f => f.Text), () => Is.EquivalentTo(new[] { "early" }));
            AddStep("seek past the late one", () => Player.GameplayClockContainer.Seek(21000));
            AddUntilStep("only the late one flies, part of the way across", () =>
                danmu.Layer.Flying.Select(f => f.Text).SequenceEqual(new[] { "late" }) && danmu.Layer.Flying.Single().Travelled > 0);
        }

        [Test]
        public void TestHiddenWithTheSettingAndWithTheHud()
        {
            AddStep("danmu on the server", () => onServer = new List<APIDanmu> { new APIDanmu { Id = 1, Time = 500, Text = "hello" } });
            load();

            AddUntilStep("it flies", () => danmu.Layer.Flying.Any() && danmu.Layer.Alpha == 1);

            AddStep("turn danmu off", () => LocalConfig.SetValue(Game.Configuration.OsuSetting.ShowDanmu, false));
            AddAssert("hidden", () => danmu.Layer.Alpha, () => Is.Zero);
            AddStep("turn danmu on", () => LocalConfig.SetValue(Game.Configuration.OsuSetting.ShowDanmu, true));

            AddStep("hide the HUD", () => Player.HUDOverlay.ShowHud.Value = false);
            AddAssert("hidden with it", () => danmu.Layer.Alpha, () => Is.Zero);
            AddStep("show the HUD", () => Player.HUDOverlay.ShowHud.Value = true);
            AddAssert("shown again", () => danmu.Layer.Alpha, () => Is.EqualTo(1));
        }

        private void load(params Mod[] mods)
        {
            AddStep($"load with [{string.Join(' ', mods.Select(m => m.Acronym))}]", () => LoadPlayer(mods));
            AddUntilStep("player loaded", () => Player.IsLoaded && Player.Alpha == 1);
            AddUntilStep("line 0 active", () => engine.ActiveLineIndex == 0);
        }

        private void press(Key key) => AddStep($"press {key}", () => InputManager.Key(key));

        private void ime(string text) => AddStep($"commit \"{text}\" through the input method", () =>
        {
            os.TriggerImeComposition(text, text.Length, 0);
            os.TriggerImeResult(text);
        });
    }
}

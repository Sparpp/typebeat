// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Extensions.IEnumerableExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Input;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Tests.Beatmaps;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The main menu's danmu: the ones of the difficulty its lyrics are typed from, fetched for each song, flying between the
    /// logo and the lyrics, in the menu's parallax, and hidden with the setting.
    /// </summary>
    public partial class TestSceneMenuDanmu : OsuGameTestScene
    {
        private ButtonSystem buttons => Game.ChildrenOfType<ButtonSystem>().Single();

        private MenuDanmu danmu => Game.ChildrenOfType<MenuDanmu>().Single();

        private readonly List<GetBeatmapDanmuRequest> fetched = new List<GetBeatmapDanmuRequest>();

        [TestCase(1f)]
        [TestCase(1.6f)]
        public void TestDanmuFlyBetweenTheLogoAndTheLyrics(float uiScale)
        {
            AddStep("no idling", () => Game.ChildrenOfType<GameIdleTracker>().ToArray().ForEach(t => t.Expire()));
            AddStep("set the size", () => Game.LocalConfig.SetValue(OsuSetting.UIScale, uiScale));
            AddStep("answer the requests", () =>
            {
                fetched.Clear();
                ((DummyAPIAccess)API).HandleRequest = request =>
                {
                    if (request is not GetBeatmapDanmuRequest get)
                        return false;

                    fetched.Add(get);
                    get.TriggerSuccess(new APIDanmuList
                    {
                        Danmu = Enumerable.Range(0, 10).Select(i => new APIDanmu { Id = i, Time = 0, Text = $"danmu {get.BeatmapId} {i}" }).ToList(),
                    });
                    return true;
                };
            });

            AddStep("open the menu", () => buttons.State = ButtonSystemState.TopLevel);
            AddStep("a song from the server", () => Game.Beatmap.Value = songWithId(111));

            AddUntilStep("its danmu are fetched", () => fetched.Any(f => f.BeatmapId == 111));
            AddUntilStep("they fly", () => danmu.Layer.Flying.Any(f => f.Text.StartsWith("danmu 111", System.StringComparison.Ordinal)));
            AddAssert("in the parallax, with the lyrics", () => danmu.FindClosestParent<ParallaxContainer>(), () => Is.Not.Null);

            AddAssert("below the logo's letters", () => top(danmu.Layer.Flying.MinBy(f => f.Y)!), () => Is.GreaterThanOrEqualTo(lettersBottom()));
            AddAssert("above the lyrics", () => bottom(danmu.Layer.Flying.MaxBy(f => f.Y)!), () => Is.LessThanOrEqualTo(top(Game.ChildrenOfType<MenuLyrics>().Single())));
            AddAssert("one to a lane", () => danmu.Layer.Flying.Count(), () => Is.EqualTo(danmu.Layer.LaneCount));

            AddStep("the next song", () => Game.Beatmap.Value = songWithId(222));
            AddUntilStep("its danmu are fetched", () => fetched.Any(f => f.BeatmapId == 222));
            AddUntilStep("only they fly", () => danmu.Layer.Flying.Any() && danmu.Layer.Flying.All(f => f.Text.StartsWith("danmu 222", System.StringComparison.Ordinal)));

            AddStep("turn danmu off", () => Game.LocalConfig.SetValue(OsuSetting.ShowDanmu, false));
            AddAssert("hidden", () => danmu.Layer.Alpha, () => Is.Zero);
            AddStep("turn danmu on", () => Game.LocalConfig.SetValue(OsuSetting.ShowDanmu, true));
            AddAssert("shown", () => danmu.Layer.Alpha, () => Is.EqualTo(1));

            AddStep("a song the server does not have", () => Game.Beatmap.Value = songWithId(0));
            AddUntilStep("none fly", () => danmu.Layer.Flying, () => Is.Empty);
        }

        private WorkingBeatmap songWithId(int id)
        {
            var beatmap = new TestBeatmap(new TypeBeatRuleset().RulesetInfo);
            beatmap.BeatmapInfo.OnlineID = id;
            beatmap.BeatmapInfo.Metadata.Title = $"Song {id}";
            return CreateWorkingBeatmap(beatmap);
        }

        /// <summary>The wordmark's letters end 356 rows down its 417-row picture; the rest below them is clear.</summary>
        private float lettersBottom()
        {
            var words = Game.ChildrenOfType<OsuLogo>().Single().ChildrenOfType<Sprite>().First(s => s.Width == 490);
            return top(words) + (bottom(words) - top(words)) * 356 / 417;
        }

        private float top(Drawable drawable) => Game.ToLocalSpace(drawable.ScreenSpaceDrawQuad).AABBFloat.Top;

        private float bottom(Drawable drawable) => Game.ToLocalSpace(drawable.ScreenSpaceDrawQuad).AABBFloat.Bottom;
    }
}

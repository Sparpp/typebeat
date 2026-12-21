// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Online.API;
using typebeat.Game.Overlays;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Menu;
using typebeat.Game.Tests.Visual;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The intro over a map with a beatdrop: the lines sung from the keyboard's landing to the drop are typed out above the
    /// keyboard, which moves down for them and lights up as they are typed.
    /// </summary>
    public partial class TestSceneIntroLyrics : OsuTestScene
    {
        private const double drop = 20000;

        /// <summary>
        /// When the keyboard lands and when the menu comes up, on the intro's clock. The drop lands on the second.
        /// </summary>
        private const double landing = 1325, reveal = 3000;

        [Resolved]
        private OsuGameBase game { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        private IntroTriangles? intro;

        private readonly List<Frame> frames = new List<Frame>();

        /// <summary>
        /// What one frame showed, from the keyboard's landing on.
        /// </summary>
        private record Frame(double Time, string Text, float TextLeft, float TextRight, float KeyboardY, bool KeyboardShown, int KeysLit);

        protected override void UpdateAfterChildren()
        {
            base.UpdateAfterChildren();

            var keyboard = intro?.ChildrenOfType<IntroKeyboard>().SingleOrDefault();

            if (keyboard == null || keyboard.Time.Current < landing || keyboard.Time.Current >= reveal)
                return;

            // Headless frames come far quicker than anything on screen changes.
            if (frames.Count > 0 && keyboard.Time.Current < frames[^1].Time + 5)
                return;

            var text = intro.ChildrenOfType<OsuSpriteText>().Single(t => t.Alpha > 0);
            var quad = intro!.ToLocalSpace(text.ScreenSpaceDrawQuad);

            frames.Add(new Frame(keyboard.Time.Current, text.Text.ToString(), quad.TopLeft.X, quad.TopRight.X, keyboard.Y, keyboard.IsPresent, keyboard.LitKeys.Count));
        }

        [Test]
        public void TestLinesAreTypedAsTheyAreSung()
        {
            IntroKeyboard keyboard = null!;
            Frame[] finished = null!;

            // Headless tests have none of the game's fonts, and so no width to place a line by.
            AddStep("load the intro's font", () => game.AddFont(game.Resources, @"Fonts/Torus/Torus-Light"));

            AddStep("save a map that sings into its drop", () =>
            {
                var ruleset = realm.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
                var working = beatmaps.CreateNew(ruleset, api.LocalUser.Value);
                var content = map();

                content.BeatmapInfo = working.BeatmapInfo;
                beatmaps.Save(working.BeatmapInfo, content);
            });

            AddStep("run the intro", () =>
            {
                frames.Clear();

                var logo = new OsuLogo
                {
                    Alpha = 0,
                    RelativePositionAxes = Axes.Both,
                    Position = new Vector2(0.5f),
                };
                var notifications = new NotificationOverlay();
                OsuScreenStack stack;

                Child = new DependencyProvidingContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    CachedDependencies = new (Type, object)[]
                    {
                        (typeof(OsuLogo), logo),
                        (typeof(INotificationOverlay), notifications),
                    },
                    Children = new Drawable[]
                    {
                        stack = new OsuScreenStack { RelativeSizeAxes = Axes.Both },
                        logo,
                        notifications,
                    },
                };

                stack.Push(intro = new IntroTriangles());
            });

            AddUntilStep("the keyboard is there", () => (keyboard = intro!.ChildrenOfType<IntroKeyboard>().SingleOrDefault()!) != null);

            // The intro runs in real time on a clock of its own, while a headless test's frames run faster than that.
            AddUntilStep("the intro plays to its reveal", () => keyboard.Time.Current, () => Is.GreaterThanOrEqualTo(reveal));

            // The last frame of each line.
            AddStep("find the finished lines", () => finished = frames.Where((f, i) => i == frames.Count - 1 || (f.Text.Length > 0 && !frames[i + 1].Text.StartsWith(f.Text, StringComparison.Ordinal))).ToArray());

            AddAssert("each line builds up to the whole of it", () => finished.Select(f => f.Text), () => Is.EqualTo(new[] { "type along with me", "until it drops" }));
            AddAssert("one character after another", () => frames.All(f => finished.Any(line => line.Text.StartsWith(f.Text, StringComparison.Ordinal))));
            AddAssert("the second as it is sung", () => frames.First(f => f.Text == "u").Time, () => Is.EqualTo(2100).Within(100));
            AddAssert("its last syllable as well", () => frames.First(f => f.Text == "unt").Time, () => Is.EqualTo(2400).Within(100));

            AddAssert("each finished line is in the middle", () => finished.All(f => Math.Abs((f.TextLeft + f.TextRight) / 2 - intro!.DrawWidth / 2) < 1 && f.TextRight - f.TextLeft > 100));
            AddAssert("and never moved as it was typed", () => finished.All(line => frames.Where(f => f.Text.Length > 0 && line.Text.StartsWith(f.Text, StringComparison.Ordinal)).All(f => Math.Abs(f.TextLeft - line.TextLeft) < 1)));

            AddAssert("the keyboard stays to the end", () => frames.All(f => f.KeyboardShown) && frames[^1].Time > reveal - 100);
            AddAssert("below the lines", () => frames[^1].KeyboardY, () => Is.GreaterThan(0));
            AddAssert("lighting up as they are typed", () => frames.Any(f => f.KeysLit > 0) && frames.All(f => f.KeysLit == 0 || f.Text.Length > 0));

            AddStep("restore the game", () =>
            {
                intro = null;
                game.FadeIn();
                Beatmap.Disabled = false;
            });
        }

        /// <summary>
        /// Two lines: one begun before the keyboard lands and still being sung as it does, and one with a word in two syllables.
        /// </summary>
        private static TypeBeatBeatmap map()
        {
            static TimedUnit word(string text, double start, double end) => new TimedUnit { Text = text, StartTime = drop - reveal + start, EndTime = drop - reveal + end, Source = TimingSource.Explicit };

            var lines = new[]
            {
                new[] { word("type", 700, 900), word("along", 900, 1200), word("with", 1200, 1700), word("me", 1700, 2000) },
                new[]
                {
                    new TimedUnit
                    {
                        Text = "until", StartTime = drop - 900, EndTime = drop - 500, Source = TimingSource.Explicit,
                        SyllableBoundaries = new[] { drop - 600 }, SyllableSplits = new[] { 2 },
                    },
                    word("it", 2500, 2600), word("drops", 2600, 2900),
                },
            };

            var beatmap = new TypeBeatBeatmap
            {
                BeatmapInfo = { Ruleset = new TypeBeatRuleset().RulesetInfo },
                IntroBeatdropTime = drop,
            };

            for (int i = 0; i < lines.Length; i++)
            {
                var units = lines[i];

                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = units[0].StartTime,
                    Granularity = TimingGranularity.Syllable,
                    LineIndex = i,
                    Line = new LyricLine
                    {
                        RawText = string.Join(' ', units.Select(u => u.Text)),
                        StartTime = units[0].StartTime,
                        EndTime = i + 1 < lines.Length ? lines[i + 1][0].StartTime : drop + 1000,
                        SingEndTime = units[^1].EndTime,
                        Units = units,
                    },
                });
            }

            return beatmap;
        }
    }
}

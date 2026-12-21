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
    /// The intro over a map with a beatdrop: the words sung from the keyboard's landing to the drop build up round the
    /// keyboard, each letter appearing when its word, or its syllable of the word, starts being sung, and staying.
    /// </summary>
    public partial class TestSceneIntroLyrics : OsuTestScene
    {
        /// <summary>
        /// The intro lands the drop 3000 ms in, so a word sung this long before the drop shows that long before the reveal.
        /// </summary>
        private const double drop = 20000;

        [Resolved]
        private OsuGameBase game { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        [Resolved]
        private IAPIProvider api { get; set; } = null!;

        private readonly Dictionary<IntroLyricLetter, double> firstSeen = new Dictionary<IntroLyricLetter, double>();
        private IntroTriangles? intro;

        protected override void Update()
        {
            base.Update();

            if (intro == null)
                return;

            foreach (var letter in intro.ChildrenOfType<IntroLyricLetter>())
            {
                if (letter.Alpha > 0 && !firstSeen.ContainsKey(letter))
                    firstSeen[letter] = letter.Time.Current;
            }
        }

        [Test]
        public void TestWordsBuildUpAsTheyAreSung()
        {
            IReadOnlyList<IntroLyricLetter> letters = null!;
            List<double> expected = null!;

            AddStep("save a map that sings into its drop", () =>
            {
                var ruleset = realm.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
                var working = beatmaps.CreateNew(ruleset, api.LocalUser.Value);
                var content = map();

                content.BeatmapInfo = working.BeatmapInfo;
                beatmaps.Save(working.BeatmapInfo, content);

                // What the intro should show, read back from the saved file as the intro reads it: each piece's letters at
                // the moment the piece starts, the drop landing 3000 ms in.
                var saved = beatmaps.GetWorkingBeatmap(realm.Run(r => r.Find<BeatmapInfo>(working.BeatmapInfo.ID)!.Detach()));
                var sung = new TypeBeatRuleset().GetSungWords(saved.Beatmap).Select(w => w with { StartTime = w.StartTime + 3000 - drop, EndTime = w.EndTime + 3000 - drop });

                expected = IntroLyrics.Words(sung, 1325, 3000)
                                      .SelectMany(word => word.SelectMany(piece => Enumerable.Repeat(piece.StartTime, piece.Text.Length)))
                                      .OrderBy(t => t)
                                      .ToList();
            });

            AddAssert("it sings five words there, one in two syllables", () => expected.Distinct().Count(), () => Is.EqualTo(6));

            AddStep("run the intro", () =>
            {
                firstSeen.Clear();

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

            AddUntilStep("its letters are laid out", () => (letters = intro!.ChildrenOfType<IntroLyricLetter>().ToList()).Count, () => Is.EqualTo(expected.Count));
            AddAssert("each is timed to its word or syllable", () => letters.Select(l => l.AppearsAt).OrderBy(t => t), () => Is.EqualTo(expected).Within(0.001));
            AddAssert("they are on the stage", () => letters.All(l => l.Position.X >= 0 && l.Position.Y >= 0 && l.Position.X + l.Size.X <= 1.001f && l.Position.Y + l.Size.Y <= 1.001f));

            // The intro runs on a clock of its own, in real time, while a headless test's frames run faster than that: wait on
            // the intro's clock, which the letters share.
            AddUntilStep("the intro plays to its reveal", () => letters[0].Time.Current, () => Is.GreaterThanOrEqualTo(3000));

            AddAssert("every letter appeared", () => firstSeen.Count, () => Is.EqualTo(expected.Count));
            AddAssert("none before it was sung", () => letters.All(l => firstSeen[l] >= l.AppearsAt));
            AddAssert("each as it was sung", () => letters.Max(l => firstSeen[l] - l.AppearsAt), () => Is.LessThan(300));

            AddStep("restore the game", () =>
            {
                intro = null;
                game.FadeIn();
                Beatmap.Disabled = false;
            });
        }

        /// <summary>
        /// Four plain words and one in two syllables, sung from 1600 ms before the drop.
        /// </summary>
        private static TypeBeatBeatmap map()
        {
            var units = new List<TimedUnit>
            {
                new TimedUnit { Text = "type", StartTime = drop - 1600, EndTime = drop - 1300, Source = TimingSource.Explicit },
                new TimedUnit { Text = "to", StartTime = drop - 1300, EndTime = drop - 1000, Source = TimingSource.Explicit },
                new TimedUnit { Text = "the", StartTime = drop - 1000, EndTime = drop - 700, Source = TimingSource.Explicit },
                new TimedUnit { Text = "beat", StartTime = drop - 700, EndTime = drop - 400, Source = TimingSource.Explicit },
                new TimedUnit { Text = "until", StartTime = drop - 400, EndTime = drop - 50, Source = TimingSource.Explicit, SyllableBoundaries = new[] { drop - 200 }, SyllableSplits = new[] { 2 } },
            };

            var beatmap = new TypeBeatBeatmap
            {
                BeatmapInfo = { Ruleset = new TypeBeatRuleset().RulesetInfo },
                IntroBeatdropTime = drop,
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = drop - 1600,
                Granularity = TimingGranularity.Syllable,
                LineIndex = 0,
                Line = new LyricLine
                {
                    RawText = string.Join(' ', units.Select(u => u.Text)),
                    StartTime = drop - 1600,
                    EndTime = drop + 1000,
                    SingEndTime = drop - 50,
                    Units = units,
                },
            });

            return beatmap;
        }
    }
}

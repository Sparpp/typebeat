// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using osu.Framework.Timing;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Objects;
using typebeat.Game.Rulesets.Objects.Drawables;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using typebeat.Game.Screens.Play;
using typebeat.Game.Skinning;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A <see cref="DrawableHitObject"/> builds its hit sound only once it has samples to play. type!beat's
    /// objects never carry any, so a map's thousands of per-character drawables carry no sound at all;
    /// an object that does have samples still gets one, and every hit still reports what it played to
    /// <see cref="GameplayState"/> (storyboard HitSound triggers read that), empty or not.
    /// </summary>
    public partial class TestSceneHitObjectSamples : OsuTestScene
    {
        private GameplayState gameplayState = null!;
        private TestDrawableHitObject drawable = null!;

        protected override Ruleset CreateRuleset() => new TypeBeatRuleset();

        [Test]
        public void TestTypeBeatMapBuildsNoHitSounds()
        {
            DrawableTypeBeatRuleset drawableRuleset = null!;

            AddStep("load a two-line map", () =>
            {
                var ruleset = new TypeBeatRuleset();
                var beatmap = new Beatmap { HitObjects = new List<HitObject>() };
                beatmap.BeatmapInfo.Ruleset = ruleset.RulesetInfo;

                for (int i = 0; i < 2; i++)
                {
                    double start = 1000 + i * 3000;
                    beatmap.HitObjects.Add(new TypeBeatHitObject
                    {
                        StartTime = start,
                        LineIndex = i,
                        Granularity = TimingGranularity.Word,
                        Line = new LyricLine
                        {
                            RawText = "ab cd", StartTime = start, EndTime = start + 3000, SingEndTime = start + 2000,
                            Units = new[]
                            {
                                new TimedUnit { Text = "ab", StartTime = start, EndTime = start + 1000 },
                                new TimedUnit { Text = "cd", StartTime = start + 1000, EndTime = start + 2000 },
                            },
                        },
                    });
                }

                var playable = CreateWorkingBeatmap(beatmap).GetPlayableBeatmap(ruleset.RulesetInfo, Array.Empty<Mod>());
                Child = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Clock = new FramedClock(new ManualClock { CurrentTime = 1500 }),
                    Child = drawableRuleset = new DrawableTypeBeatRuleset(ruleset, playable, Array.Empty<Mod>()),
                };
            });
            AddUntilStep("loaded", () => drawableRuleset.IsLoaded);
            AddWaitStep("let the objects load their samples", 3);

            AddAssert("every line and cell is a hit object", () => allHitObjects(drawableRuleset).Count(), () => Is.EqualTo(2 + 2 * 5));
            AddAssert("their samples have been loaded", () => allHitObjects(drawableRuleset).All(h => h.IsAlive));
            AddAssert("none of them built a hit sound", () => allHitObjects(drawableRuleset).SelectMany(h => h.ChildrenOfType<SkinnableSound>()), () => Is.Empty);
        }

        [Test]
        public void TestObjectWithoutSamplesBuildsNoSound()
        {
            createDrawable(new HitObject());
            AddWaitStep("let samples load", 2);

            AddAssert("no sound", () => drawable.Sound, () => Is.Null);
            AddAssert("no sound drawable", () => drawable.ChildrenOfType<SkinnableSound>(), () => Is.Empty);

            AddStep("play the samples", () => drawable.PlaySamples());
            AddAssert("the hit still reports an empty sample list", () => gameplayState.LastPlayedSamples.Value, () => Is.SameAs(Array.Empty<ISampleInfo>()));

            AddStep("stop and kill", () =>
            {
                drawable.StopAllSamples();
                drawable.OnKilled();
            });
            AddAssert("still no sound", () => drawable.Sound, () => Is.Null);
        }

        [Test]
        public void TestObjectWithSamplesBuildsItsSound()
        {
            var sample = new HitSampleInfo(HitSampleInfo.HIT_NORMAL);

            createDrawable(new HitObject { Samples = new[] { sample } });
            AddUntilStep("sound built", () => drawable.Sound, () => Is.Not.Null);
            AddAssert("one sound drawable", () => drawable.ChildrenOfType<SkinnableSound>().Count(), () => Is.EqualTo(1));
            AddAssert("it carries the sample", () => drawable.Sound!.Samples, () => Is.EqualTo(new ISampleInfo[] { sample }));

            AddStep("play the samples", () => drawable.PlaySamples());
            AddAssert("the hit reports the sample", () => gameplayState.LastPlayedSamples.Value, () => Is.EqualTo(new ISampleInfo[] { sample }));
        }

        [Test]
        public void TestSamplesAddedLaterBuildTheSound()
        {
            var sample = new HitSampleInfo(HitSampleInfo.HIT_CLAP);
            var hitObject = new HitObject();

            createDrawable(hitObject);
            AddWaitStep("let samples load", 2);
            AddAssert("no sound yet", () => drawable.Sound, () => Is.Null);

            AddStep("add a sample", () => hitObject.Samples.Add(sample));
            AddAssert("sound built", () => drawable.Sound, () => Is.Not.Null);
            AddAssert("one sound drawable", () => drawable.ChildrenOfType<SkinnableSound>().Count(), () => Is.EqualTo(1));
            AddAssert("it carries the sample", () => drawable.Sound!.Samples, () => Is.EqualTo(new ISampleInfo[] { sample }));
        }

        private void createDrawable(HitObject hitObject) => AddStep("create drawable", () =>
        {
            gameplayState = new GameplayState(new Beatmap { HitObjects = new List<HitObject> { hitObject } }, new TypeBeatRuleset());
            Child = new DependencyProvidingContainer
            {
                RelativeSizeAxes = Axes.Both,
                CachedDependencies = new (Type, object)[] { (typeof(GameplayState), gameplayState) },
                Child = drawable = new TestDrawableHitObject(hitObject),
            };
        });

        private static IEnumerable<DrawableHitObject> allHitObjects(DrawableTypeBeatRuleset drawableRuleset)
            => drawableRuleset.Playfield.AllHitObjects.SelectMany(h => h.NestedHitObjects.Prepend(h));

        private partial class TestDrawableHitObject : DrawableHitObject
        {
            public PausableSkinnableSound? Sound => Samples;

            public TestDrawableHitObject(HitObject hitObject)
                : base(hitObject)
            {
            }
        }
    }
}

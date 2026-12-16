// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Graphics;
using typebeat.Game.Beatmaps;
using typebeat.Game.Rulesets.Mods;
using typebeat.Game.Rulesets.Objects;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Mods;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Play.Preview;

namespace typebeat.Game.Rulesets.TypeBeat.UI
{
    /// <summary>
    /// The demo a gameplay preset preview plays (backlog 586, <see cref="TypeBeatRuleset.CreateGameplayPreview"/>): two
    /// lyric lines, autoplayed on a loop. The words come at a comfortable pace (about 60 WPM overall) but not an even
    /// one, so word pace colours have something to show, and three of them are split into syllables, so the syllable
    /// groups and the sung caret have something to follow.
    ///
    /// <para>It is played under <see cref="TypeBeatModLiterate"/> so the first line reads as written: without it the
    /// default stream drops the '!' and the line would read "welcome to typebeat". Nothing else differs on these all
    /// lower-case lines.</para>
    /// </summary>
    public static class TypeBeatGameplayPreview
    {
        /// <summary>Where the demo starts and goes back to: a moment before the first word, so the stack is seen counting in.</summary>
        public const double LOOP_START = -500;

        /// <summary>Where the demo goes back to the start: a moment after the last word, so the finished line is seen.</summary>
        public const double LOOP_END = 11300;

        /// <summary>The preview drawable: the demo, autoplayed on its own clock.</summary>
        public static Drawable Create(TypeBeatRuleset ruleset) =>
            new GameplayPreviewPlayback(ruleset, CreateBeatmap(ruleset.RulesetInfo), new Mod[] { new TypeBeatModLiterate() }, LOOP_START, LOOP_END);

        /// <summary>The demo beatmap, before conversion. A new one on every call: a preview owns its beatmap.</summary>
        public static Beatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<HitObject>() };
            beatmap.BeatmapInfo.Ruleset = ruleset;

            var lines = new[]
            {
                line(1000, 4800, 5300,
                    word("welcome", 1000, 2750, (1700, 3)),
                    word("to", 2900, 3150),
                    word("type!beat", 3300, 4800)),
                line(5300, 10050, 11050,
                    word("type", 5300, 5800),
                    word("along", 5950, 7350, (6250, 1)),
                    word("with", 7500, 8000),
                    word("the", 8100, 8400),
                    word("music", 8550, 10050, (9250, 2))),
            };

            for (int i = 0; i < lines.Length; i++)
            {
                beatmap.HitObjects.Add(new TypeBeatHitObject
                {
                    StartTime = lines[i].StartTime,
                    LineIndex = i,
                    Line = lines[i],
                    Granularity = TimingGranularity.Syllable,
                });
            }

            return beatmap;
        }

        /// <summary>A line active from <paramref name="start"/>, sung until <paramref name="singEnd"/>, sealed at <paramref name="end"/>.</summary>
        private static LyricLine line(double start, double singEnd, double end, params TimedUnit[] words) => new LyricLine
        {
            RawText = string.Join(' ', words.Select(w => w.Text)),
            StartTime = start,
            EndTime = end,
            SingEndTime = singEnd,
            Units = words,
        };

        /// <summary>A word sung from <paramref name="start"/> to <paramref name="end"/>; each later syllable gives the time it starts and the character it starts at.</summary>
        private static TimedUnit word(string text, double start, double end, params (double Time, int Char)[] syllables) => new TimedUnit
        {
            Text = text,
            StartTime = start,
            EndTime = end,
            Source = TimingSource.Explicit,
            SyllableBoundaries = syllables.Select(s => s.Time).ToArray(),
            SyllableSplits = syllables.Select(s => s.Char).ToArray(),
        };
    }
}

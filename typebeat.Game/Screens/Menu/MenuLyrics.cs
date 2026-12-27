// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Logging;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Fonts;
using typebeat.Game.Graphics.Sprites;
using osuTK;
using typebeat.Game.Rulesets;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The lyrics of the song that is playing, typed out line by line over the grey of what is still to come as they are sung, with the backing vocals popping up over them.
    /// They are those of the highest difficulty, as lower ones often have freestyle characters in place of words, and in the song's own script if the map has it.
    /// </summary>
    public partial class MenuLyrics : CompositeDrawable
    {
        public const float WIDTH = 900;

        private const float font_size = 64;

        private const float brightness = 1;

        private const float untyped_brightness = 0.75f;

        /// <summary>
        /// How far the middle of the letters is below the middle of a line, for the height of the line.
        /// </summary>
        private const float letter_drop = 0.11f;

        /// <summary>
        /// The same for a line of only East Asian characters, which reach higher.
        /// </summary>
        private const float east_asian_letter_drop = 0.03f;

        private const float backing_font_size = 27;

        /// <summary>
        /// The space between a line and the backing vocals over it.
        /// </summary>
        private const float backing_gap = 6;

        /// <summary>
        /// How far below its place a backing vocal comes from.
        /// </summary>
        private const float backing_rise = 38;

        private const double backing_pop_duration = 280;

        /// <summary>
        /// Once the typing stops, the caret is on for this long, then off for this long, and so on.
        /// </summary>
        private const double caret_blink = 500;

        /// <summary>
        /// The time from one character to the next, where the singing leaves enough.
        /// </summary>
        private const double key_interval = 50;

        /// <summary>
        /// How long a line stays after its last word if the next one does not take its place.
        /// </summary>
        private const double linger = 2000;

        [Resolved]
        private IBindable<WorkingBeatmap> beatmap { get; set; } = null!;

        [Resolved]
        private IBeatSyncProvider beatSyncSource { get; set; } = null!;

        [Resolved]
        private BeatmapManager beatmaps { get; set; } = null!;

        [Resolved]
        private LyricFontManager? fonts { get; set; }

        [Resolved]
        private IBindable<RulesetInfo> ruleset { get; set; } = null!;

        [Resolved]
        private IRulesetConfigCache rulesetConfigs { get; set; } = null!;

        /// <summary>
        /// The characters on screen.
        /// </summary>
        public string TypedText => text.Text.ToString();

        /// <summary>
        /// The backing vocals on screen.
        /// </summary>
        public IEnumerable<string> ShownBacking => backing.Where(t => t.Alpha > 0).Select(t => t.Text.ToString());

        /// <summary>
        /// The difficulty the lyrics are from.
        /// </summary>
        private WorkingBeatmap source = null!;

        // Null until the source is loaded.
        private Task<IReadOnlyList<Line>>? reading;

        // Null until they are read.
        private IReadOnlyList<Line>? lines;

        private Container content = null!;
        private OsuSpriteText text = null!;
        private OsuSpriteText wholeText = null!;
        private Box caret = null!;
        private Container<OsuSpriteText> backing = null!;

        private IBindable<float>? caretSmoothing;

        private Line? shownLine;
        private int shownCount;
        private double lastTyped;

        [BackgroundDependencyLoader]
        private void load()
        {
            Size = new Vector2(WIDTH, font_size);

            InternalChild = content = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
                Children = new Drawable[]
                {
                    // Solid colours, as what is typed covers the same characters untyped.
                    wholeText = createText(untyped_brightness),
                    text = createText(brightness),
                    caret = new Box
                    {
                        Colour = OsuColour.Gray(brightness),
                        Anchor = Anchor.Centre,
                        Origin = Anchor.CentreLeft,
                        Size = new Vector2(4, font_size),
                    },
                    backing = new Container<OsuSpriteText>
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = OsuColour.Gray(brightness),
                    },
                }
            };
        }

        private static OsuSpriteText createText(float brightness) => new OsuSpriteText
        {
            Shadow = false,
            Colour = OsuColour.Gray(brightness),
            Anchor = Anchor.Centre,
            Origin = Anchor.CentreLeft,
            Font = OsuFont.GetFont(size: font_size, weight: FontWeight.Bold),
        };

        protected override void LoadComplete()
        {
            base.LoadComplete();

            beatmap.BindValueChanged(b =>
            {
                lines = null;
                reading = null;
                source = highestDifficulty(b.NewValue);
                source.BeginAsyncLoad();
            }, true);

            ruleset.BindValueChanged(r =>
            {
                var instance = r.NewValue?.CreateInstance();
                caretSmoothing = instance?.GetCaretSmoothing(rulesetConfigs.GetConfigFor(instance));
            }, true);
        }

        protected override void Update()
        {
            base.Update();

            if (reading == null && source.BeatmapLoaded)
            {
                var toRead = source;
                // Finding a font for another script can take long.
                reading = Task.Run(() => readLines(toRead));
            }

            if (lines == null && reading?.IsCompletedSuccessfully == true)
            {
                lines = reading.GetResultSafely();
                content.FadeTo(lines.Count > 0 ? 1 : 0, 300, Easing.OutQuint);
            }

            double now = beatSyncSource.Clock.CurrentTime;

            var line = lines?.LastOrDefault(l => l.StartTime <= now);
            if (now > line?.EndTime + linger)
                line = null;

            int count = line?.Times.Count(t => t <= now) ?? 0;
            bool newLine = line != shownLine;

            if (newLine)
            {
                backing.Clear();

                foreach (var word in line?.Backing ?? Array.Empty<BackingWord>())
                {
                    backing.Add(new OsuSpriteText
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.BottomCentre,
                        Alpha = 0,
                        Shadow = false,
                        Text = word.Text,
                        Font = OsuFont.GetFont(size: backing_font_size, weight: FontWeight.Bold),
                    });
                }
            }

            if (newLine || count != shownCount)
            {
                shownLine = line;
                shownCount = count;
                lastTyped = Time.Current;

                text.Text = line?.Text[..count] ?? string.Empty;
                wholeText.Text = line?.Text ?? string.Empty;
            }

            // The whole line is in the middle from its first character on, so what is typed stays where it is as more comes.
            float scale = Math.Min(1, (WIDTH - caret.Width) / Math.Max(1, wholeText.DrawWidth));

            text.Scale = wholeText.Scale = caret.Scale = new Vector2(scale);
            text.X = wholeText.X = -wholeText.DrawWidth * scale / 2;

            // What is seen of the line is in the middle, rather than the space it has.
            content.Y = -font_size * scale * (wholeText.Text.ToString().All(c => c == ' ' || c >= '\u2E80') ? east_asian_letter_drop : letter_drop);

            // Centred between two characters, to not cover the next one.
            float caretX = text.X + ((count > 0 ? text.DrawWidth : 0) - caret.Width / 2) * scale;

            // As in a play, where it does not travel from one line to the next either.
            caret.X = newLine || !(caretSmoothing?.Value > 0) ? caretX : (float)Interpolation.DampContinuously(caret.X, caretX, caretSmoothing.Value, Time.Elapsed);
            caret.Alpha = !string.IsNullOrEmpty(line?.Text) && (Time.Current - lastTyped) % (caret_blink * 2) < caret_blink ? 1 : 0;

            for (int i = 0; i < backing.Count; i++)
                updateBacking(backing[i], line!.Backing[i], (i + 0.5f) / backing.Count, now, scale);
        }

        /// <param name="drawable">The backing vocal.</param>
        /// <param name="word">What it shows.</param>
        /// <param name="share">Where it is over the line if the mapper did not place it, from 0 at the line's start to 1 at its end.</param>
        /// <param name="now">The song's time.</param>
        /// <param name="lineScale">The scale of the line below it.</param>
        private void updateBacking(OsuSpriteText drawable, BackingWord word, float share, double now, float lineScale)
        {
            double progress = Math.Clamp((now - word.StartTime) / backing_pop_duration, 0, 1);
            float popped = (float)Interpolation.ValueAt(progress, 0d, 1d, 0d, 1d, Easing.OutBack);

            float x = word.Anchor is double anchor ? ((float)anchor - 0.5f) * WIDTH : (share - 0.5f) * wholeText.DrawWidth * lineScale;
            float furthest = Math.Max(0, (WIDTH - drawable.DrawWidth) / 2);

            drawable.Position = new Vector2(Math.Clamp(x, -furthest, furthest), -font_size * lineScale / 2 - backing_gap + backing_rise * (1 - popped));
            drawable.Scale = new Vector2(0.55f + 0.45f * popped);
            drawable.Rotation = word.Tilt * popped;
            drawable.Alpha = (float)Math.Min(1, progress * 3);
        }

        /// <summary>
        /// The difficulty with the most stars out of the set of <paramref name="playing"/>, or <paramref name="playing"/> itself for a map that is not in the library.
        /// </summary>
        private WorkingBeatmap highestDifficulty(WorkingBeatmap playing)
        {
            if (playing.BeatmapInfo.BeatmapSet == null)
                return playing;

            var id = playing.BeatmapInfo.BeatmapSet.ID;

            // Looked up rather than taken from the playing map, whose copy of the set can be from before an edit.
            return beatmaps.QueryBeatmapSet(s => s.ID == id)?.PerformRead(set =>
            {
                // One with a song file of its own may be timed differently.
                string? audio = audioOf(playing.BeatmapInfo);

                var highest = set.Beatmaps.AsEnumerable()
                                 .Where(b => audioOf(b) == audio)
                                 .OrderByDescending(b => b.StarRating)
                                 .ThenByDescending(b => b.ID == playing.BeatmapInfo.ID)
                                 .FirstOrDefault();

                return highest == null || highest.ID == playing.BeatmapInfo.ID ? playing : beatmaps.GetWorkingBeatmap(highest);

                string? audioOf(BeatmapInfo b) => set.GetFile(b.Metadata.AudioFile)?.File.Hash;
            }) ?? playing;
        }

        private IReadOnlyList<Line> readLines(WorkingBeatmap working)
        {
            try
            {
                var ruleset = working.BeatmapInfo.Ruleset.CreateInstance();

                var read = LinesFrom(ruleset.GetSungWords(working.Beatmap), ruleset.GetBackingWords(working.Beatmap));

                fonts?.EnsureCoverage(read.SelectMany(l => l.Text.Concat(l.Backing.SelectMany(w => w.Text))));

                return read;
            }
            catch (Exception e)
            {
                // The menu does without them rather than going down with a map that cannot be read.
                Logger.Log($"Could not read the lyrics of the menu's song: {e.Message}");
                return Array.Empty<Line>();
            }
        }

        /// <summary>
        /// The lines of a song and when each character lands. A word starts when it is sung, a word split into syllables one syllable
        /// at a time, and is typed faster only where the next one comes sooner.
        /// </summary>
        public static IReadOnlyList<Line> LinesFrom(IReadOnlyList<SungWord> words, IReadOnlyList<BackingWord> backing)
        {
            var wordsOf = words.ToLookup(w => w.Line);
            var backingOf = backing.ToLookup(w => w.Line);

            var parts = words.Select(w => w.Line).Union(backing.Select(w => w.Line))
                             .Select(l => (Words: wordsOf[l].ToArray(), Backing: backingOf[l].ToArray()))
                             .Select(l => (l.Words, l.Backing, Start: l.Words.Select(w => w.StartTime).Concat(l.Backing.Select(w => w.StartTime)).Min()))
                             .OrderBy(l => l.Start)
                             .ToArray();
            var lines = new List<Line>();

            for (int i = 0; i < parts.Length; i++)
            {
                var sung = parts[i].Words;
                string text = string.Empty;
                var times = new List<double>();

                for (int j = 0; j < sung.Length; j++)
                {
                    var word = sung[j];
                    SungWord? next = j + 1 < sung.Length ? sung[j + 1] : null;

                    string typed = next?.ContinuesWord == false ? word.Text + ' ' : word.Text;
                    double start = times.Count > 0 ? Math.Max(times[^1], word.StartTime) : word.StartTime;
                    double end = next?.StartTime ?? (i + 1 < parts.Length ? parts[i + 1].Start : double.PositiveInfinity);
                    double interval = Math.Clamp((end - start) / typed.Length, 0, key_interval);

                    text += typed;
                    times.AddRange(Enumerable.Range(0, typed.Length).Select(k => start + k * interval));
                }

                double lineEnd = sung.Select(w => w.EndTime).Concat(parts[i].Backing.Select(w => w.EndTime)).Max();

                lines.Add(new Line(text, times, parts[i].Backing, parts[i].Start, lineEnd));
            }

            return lines;
        }

        /// <param name="Text">The line once it is typed out.</param>
        /// <param name="Times">When each character of <paramref name="Text"/> lands, on the song's clock (ms).</param>
        /// <param name="Backing">The words sung in its background.</param>
        /// <param name="StartTime">When its first word starts being sung, in its background or not (ms).</param>
        /// <param name="EndTime">When its last word stops being sung (ms).</param>
        public record Line(string Text, IReadOnlyList<double> Times, IReadOnlyList<BackingWord> Backing, double StartTime, double EndTime);
    }
}

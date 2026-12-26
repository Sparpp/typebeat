// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Logging;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics;
using typebeat.Game.Graphics.Sprites;
using osuTK;

namespace typebeat.Game.Screens.Menu
{
    /// <summary>
    /// The lyrics of the song that is playing, typed out line by line as they are sung. Shows nothing for a song without lyrics.
    /// </summary>
    public partial class MenuLyrics : CompositeDrawable
    {
        public const float WIDTH = 900;

        private const float font_size = 64;

        /// <summary>
        /// The space above the text, which puts it in the middle, and below it, with the line at the end.
        /// </summary>
        private const float padding = 12;

        private const float caret_gap = 6;

        private const float opacity = 0.5f;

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

        /// <summary>
        /// The characters on screen.
        /// </summary>
        public string TypedText => text.Text.ToString();

        // Null until the map is loaded.
        private IReadOnlyList<Line>? lines;

        private Container content = null!;
        private OsuSpriteText text = null!;
        private OsuSpriteText wholeText = null!;
        private Box caret = null!;

        private Line? shownLine;
        private int shownCount;
        private double lastTyped;

        [BackgroundDependencyLoader]
        private void load()
        {
            Size = new Vector2(WIDTH, font_size + padding * 2);

            // Hidden apart from this, which has to keep updating to notice the next song.
            InternalChild = content = new Container
            {
                RelativeSizeAxes = Axes.Both,
                Alpha = 0,
                Children = new Drawable[]
                {
                    text = createText(),
                    wholeText = createText().With(t => t.Alpha = 0),
                    caret = new Box
                    {
                        Anchor = Anchor.BottomCentre,
                        Origin = Anchor.BottomLeft,
                        Y = -padding,
                        Size = new Vector2(4, font_size),
                    },
                    new Box
                    {
                        Anchor = Anchor.BottomCentre,
                        Origin = Anchor.BottomCentre,
                        Size = new Vector2(WIDTH, 3),
                    },
                }
            };
        }

        private static OsuSpriteText createText() => new OsuSpriteText
        {
            Anchor = Anchor.BottomCentre,
            Origin = Anchor.BottomLeft,
            Y = -padding,
            Font = OsuFont.GetFont(size: font_size, weight: FontWeight.Bold),
        };

        protected override void LoadComplete()
        {
            base.LoadComplete();

            beatmap.BindValueChanged(b =>
            {
                lines = null;
                b.NewValue.BeginAsyncLoad();
            }, true);
        }

        protected override void Update()
        {
            base.Update();

            if (lines == null && beatmap.Value.BeatmapLoaded)
            {
                lines = readLines(beatmap.Value);
                content.FadeTo(lines.Count > 0 ? opacity : 0, 300, Easing.OutQuint);
            }

            double now = beatSyncSource.Clock.CurrentTime;

            var line = lines?.LastOrDefault(l => l.Times[0] <= now);
            if (now > line?.EndTime + linger)
                line = null;

            int count = line?.Times.Count(t => t <= now) ?? 0;

            if (line != shownLine || count != shownCount)
            {
                shownLine = line;
                shownCount = count;
                lastTyped = Time.Current;

                text.Text = line?.Text[..count] ?? string.Empty;
                wholeText.Text = line?.Text ?? string.Empty;
            }

            // The whole line is in the middle from its first character on, so what is typed stays where it is as more comes.
            float scale = Math.Min(1, (WIDTH - caret_gap - caret.Width) / Math.Max(1, wholeText.DrawWidth));

            text.Scale = caret.Scale = new Vector2(scale);
            text.X = -wholeText.DrawWidth * scale / 2;
            caret.X = text.X + (count > 0 ? text.DrawWidth + caret_gap : 0) * scale;
            caret.Alpha = (Time.Current - lastTyped) % (caret_blink * 2) < caret_blink ? 1 : 0;
        }

        private static IReadOnlyList<Line> readLines(WorkingBeatmap working)
        {
            try
            {
                return LinesFrom(working.BeatmapInfo.Ruleset.CreateInstance().GetSungWords(working.Beatmap));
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
        public static IReadOnlyList<Line> LinesFrom(IReadOnlyList<SungWord> words)
        {
            var sung = words.GroupBy(w => w.Line).Select(l => l.ToArray()).OrderBy(l => l[0].StartTime).ToArray();
            var lines = new List<Line>();

            for (int i = 0; i < sung.Length; i++)
            {
                string text = string.Empty;
                var times = new List<double>();

                for (int j = 0; j < sung[i].Length; j++)
                {
                    var word = sung[i][j];
                    SungWord? next = j + 1 < sung[i].Length ? sung[i][j + 1] : null;

                    string typed = next?.ContinuesWord == false ? word.Text + ' ' : word.Text;
                    double start = times.Count > 0 ? Math.Max(times[^1], word.StartTime) : word.StartTime;
                    double end = next?.StartTime ?? (i + 1 < sung.Length ? sung[i + 1][0].StartTime : double.PositiveInfinity);
                    double interval = Math.Clamp((end - start) / typed.Length, 0, key_interval);

                    text += typed;
                    times.AddRange(Enumerable.Range(0, typed.Length).Select(k => start + k * interval));
                }

                lines.Add(new Line(text, times, sung[i][^1].EndTime));
            }

            return lines;
        }

        /// <param name="Text">The line once it is typed out.</param>
        /// <param name="Times">When each character of <paramref name="Text"/> lands, on the song's clock (ms).</param>
        /// <param name="EndTime">When its last word stops being sung (ms).</param>
        public record Line(string Text, IReadOnlyList<double> Times, double EndTime);
    }
}

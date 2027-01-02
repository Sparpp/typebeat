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
using osu.Framework.Graphics.Sprites;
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
    /// The lyrics of the song that is playing, typed out line by line over the grey of what is still to come as they are sung, the caret taking as long over a held letter as it is held, and the letter a little larger meanwhile, with the backing vocals popping up over them.
    /// They are those of the highest difficulty, as lower ones often have freestyle characters in place of words (which look as in a play), and in the song's own script if the map has it.
    /// They are in that difficulty's own font where it has one and the player lets maps choose their font, as in a play.
    /// Where there are none, in a song without lyrics or a longer break from the singing, a <see cref="MenuSpectrum"/> takes their place.
    /// </summary>
    public partial class MenuLyrics : CompositeDrawable
    {
        public const float WIDTH = 900;

        /// <summary>
        /// The least there is between a line and the sides of the screen, where that is narrower than <see cref="WIDTH"/>, as on a phone held upright.
        /// </summary>
        private const float side_margin = 24;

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
        /// The width of the stage the mapper places the backing vocals on, in sizes of its lyrics' font.
        /// </summary>
        private const float stage_width = 1366f / 42;

        /// <summary>
        /// How much of the stage a line takes up at most, which a longer one shrinks to.
        /// </summary>
        private const float stage_line_share = 0.9f;

        /// <summary>
        /// Once the typing stops, the caret is on for this long, then off for this long, and so on.
        /// </summary>
        private const double caret_blink = 500;

        /// <summary>
        /// The time from one character to the next, where the singing leaves enough.
        /// </summary>
        private const double key_interval = 50;

        /// <summary>
        /// How much a held letter grows while it is held, with how long it takes to grow and to shrink back.
        /// </summary>
        private const float held_scale = 1.08f;

        private const double held_grow_duration = 80;
        private const double held_shrink_duration = 100;

        /// <summary>
        /// How long a line stays after its last word if the next one does not take its place.
        /// </summary>
        private const double linger = 2000;

        /// <summary>
        /// The least time without a line for the spectrum to come up.
        /// </summary>
        private const double shortest_break = 3000;

        private const double spectrum_fade = 300;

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
        /// What is typed so far, with <see cref="SungWord.FREESTYLE"/> for each freestyle character.
        /// </summary>
        public string TypedText => shownLine?.Text[..shownCount] ?? string.Empty;

        /// <summary>
        /// The backing vocals on screen.
        /// </summary>
        public IEnumerable<string> ShownBacking => backing.Where(t => t.Alpha > 0).Select(t => t.Text.ToString());

        /// <summary>
        /// The font the lyrics are typed out in, or null for the game's own.
        /// </summary>
        public string? FontFamily { get; private set; }

        /// <summary>The difficulty the lines are typed from: the highest of the playing set with the same song. Null before load.</summary>
        public WorkingBeatmap? Source => source;

        /// <summary>
        /// The difficulty the lyrics are from.
        /// </summary>
        private WorkingBeatmap source = null!;

        // Null until the source is loaded.
        private Task<(IReadOnlyList<Line> Lines, string? Font)>? reading;

        // Null until they are read.
        private IReadOnlyList<Line>? lines;

        private MenuSpectrum spectrum = null!;
        private Container content = null!;
        private Container<Drawable> characters = null!;
        private Box caret = null!;
        private Container<OsuSpriteText> backing = null!;

        private IBindable<float>? caretSmoothing;

        // The shown line, cut into its held letters, its freestyle characters and what is between them.
        private readonly List<Piece> pieces = new List<Piece>();

        private bool spectrumShown;

        private Line? shownLine;
        private int shownCount;

        // Where the caret is on its way to.
        private float caretTarget;
        private bool wasHolding;
        private double lastTyped;

        [BackgroundDependencyLoader]
        private void load()
        {
            Size = new Vector2(WIDTH, font_size);

            InternalChildren = new Drawable[]
            {
                spectrum = new MenuSpectrum
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Alpha = 0,
                },
                content = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Alpha = 0,
                    Children = new Drawable[]
                    {
                        characters = new Container<Drawable>
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                        },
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
                },
            };
        }

        private FontUsage font => fontOf(font_size);

        private FontUsage fontOf(float size) => FontFamily == null ? OsuFont.GetFont(size: size, weight: FontWeight.Bold) : new FontUsage(FontFamily, size);

        private OsuSpriteText createText(string text, float brightness) => new OsuSpriteText
        {
            Shadow = false,
            Colour = OsuColour.Gray(brightness),
            Text = text,
            Font = font,
        };

        private void showLine(Line? line)
        {
            pieces.Clear();
            characters.Clear();

            string text = line?.Text ?? string.Empty;
            Ruleset? instance = null;

            for (int start = 0, end; start < text.Length; start = end)
            {
                var hold = line!.Holds.FirstOrDefault(h => h.Start == start);
                end = hold?.End ?? start + 1;

                if (text[start] == SungWord.FREESTYLE)
                {
                    instance ??= source.BeatmapInfo.Ruleset.CreateInstance();

                    if (instance.CreateFreestyleCharacter(source.Beatmap, rulesetConfigs.GetConfigFor(instance), font, start) is FreestyleCharacter freestyle)
                        add(new Piece(start, end, freestyle, null, null, hold));

                    continue;
                }

                // Solid colours, as what is typed covers the same characters untyped.
                if (hold != null)
                {
                    // Typed as far as the caret is through it.
                    var letter = createText(text[start..end], brightness);
                    add(new Piece(start, end, createText(text[start..end], untyped_brightness), letter, new Container { Height = font_size, Masking = true, Child = letter }, hold));
                    continue;
                }

                while (end < text.Length && text[end] != SungWord.FREESTYLE && line.Holds.All(h => h.Start != end))
                    end++;

                var typed = createText(string.Empty, brightness);
                add(new Piece(start, end, createText(text[start..end], untyped_brightness), typed, typed, null));
            }

            void add(Piece piece)
            {
                pieces.Add(piece);

                foreach (var drawable in new[] { piece.Whole, piece.Over }.OfType<Drawable>())
                {
                    drawable.Anchor = drawable.Origin = Anchor.CentreLeft;
                    characters.Add(drawable);
                }
            }
        }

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

            float screenWidth = Parent == null ? WIDTH : Parent.DrawWidth / Scale.X - side_margin * 2;
            Width = Math.Min(WIDTH, screenWidth);

            if (reading == null && source.BeatmapLoaded)
            {
                var toRead = source;
                // Finding a font for another script can take long.
                reading = Task.Run(() => readLines(toRead));
            }

            if (lines == null && reading?.IsCompletedSuccessfully == true)
            {
                (lines, FontFamily) = reading.GetResultSafely();
                content.FadeTo(lines.Count > 0 ? 1 : 0, 300, Easing.OutQuint);
            }

            double now = beatSyncSource.Clock.CurrentTime;

            var line = lines?.LastOrDefault(l => l.StartTime <= now);
            if (now > line?.EndTime + linger)
                line = null;

            bool showSpectrum = line == null && lines != null && isLongBreak(lines, now);

            if (showSpectrum != spectrumShown)
            {
                spectrumShown = showSpectrum;
                spectrum.FadeTo(showSpectrum ? 1 : 0, spectrum_fade, Easing.OutQuint);
            }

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
                        Font = fontOf(backing_font_size),
                    });
                }
            }

            if (newLine || count != shownCount)
            {
                shownLine = line;
                shownCount = count;
                lastTyped = Time.Current;

                if (newLine)
                    showLine(line);

                foreach (var piece in pieces)
                {
                    if (piece.Whole is FreestyleCharacter freestyle)
                        freestyle.Typed = count > piece.Start;
                    else if (piece.Hold == null)
                        piece.Typed!.Text = line!.Text[piece.Start..Math.Clamp(count, piece.Start, piece.End)];
                }
            }

            float lineWidth = 0;
            float typedWidth = 0;
            bool holding = false;

            foreach (var piece in pieces)
            {
                float pieceScale = piece.Hold != null && count > piece.Start ? heldScale(piece.Hold, now) : 1;
                // Grows upwards and to both sides from where it stands on the line, without moving the rest of it.
                float pieceX = lineWidth - piece.Whole.DrawWidth * (pieceScale - 1) / 2;
                float pieceY = pieceScale == 1 ? 0 : -(footOf(piece.Whole) - font_size / 2) * (pieceScale - 1);

                piece.Whole.Position = new Vector2(pieceX, pieceY);
                piece.Whole.Scale = new Vector2(pieceScale);

                if (piece.Over != null)
                {
                    piece.Over.Position = new Vector2(pieceX, pieceY);
                    piece.Over.Scale = new Vector2(pieceScale);
                }

                if (piece.Hold is Hold hold)
                {
                    float progress = count > piece.Start ? (float)Math.Clamp((now - hold.StartTime) / Math.Max(1, hold.EndTime - hold.StartTime), 0, 1) : 0;

                    holding |= count > piece.Start && now < hold.EndTime;

                    if (piece.Over != null)
                        piece.Over.Width = piece.Whole.DrawWidth * progress;

                    if (count > piece.Start)
                        typedWidth = pieceX + piece.Whole.DrawWidth * pieceScale * progress;
                }
                else if (count >= piece.End)
                    typedWidth = lineWidth + piece.Whole.DrawWidth;
                else if (count > piece.Start)
                    typedWidth = lineWidth + piece.Typed!.DrawWidth;

                lineWidth += piece.Whole.DrawWidth;
            }

            // The whole line is in the middle from its first character on, so what is typed stays where it is as more comes.
            float scale = Math.Min(1, (DrawWidth - caret.Width) / Math.Max(1, lineWidth));

            characters.Size = new Vector2(lineWidth, font_size);
            characters.Scale = caret.Scale = new Vector2(scale);

            // What is seen of the line is in the middle, rather than the space it has.
            content.Y = -font_size * scale * (line?.Text.All(c => c == ' ' || (c >= '\u2E80' && c != SungWord.FREESTYLE)) != false ? east_asian_letter_drop : letter_drop);

            // Centred between two characters, to not cover the next one.
            float caretX = (typedWidth - lineWidth / 2 - caret.Width / 2) * scale;

            if (holding)
            {
                // Smoothing is for the way to the letter, as it would keep the caret behind all the way through it.
                caret.X += wasHolding ? caretX - caretTarget : 0;
                lastTyped = Time.Current;
            }

            wasHolding = holding;
            caretTarget = caretX;

            // As in a play, where it does not travel from one line to the next either.
            caret.X = newLine || !(caretSmoothing?.Value > 0) ? caretX : (float)Interpolation.DampContinuously(caret.X, caretX, caretSmoothing.Value, Time.Elapsed);
            caret.Alpha = !string.IsNullOrEmpty(line?.Text) && (Time.Current - lastTyped) % (caret_blink * 2) < caret_blink ? 1 : 0;

            if (backing.Count > 0)
                updateBacking(line!.Backing, now, scale, lineWidth, screenWidth);
        }

        /// <summary>
        /// How far below its top a character stands on the line. A freestyle character does not tell.
        /// </summary>
        private static float footOf(Drawable character) => (character as OsuSpriteText)?.LineBaseHeight ?? font_size * 0.75f;

        /// <summary>
        /// The size of a held letter that has landed: it grows as the hold starts and shrinks back once it is over.
        /// </summary>
        private static float heldScale(Hold hold, double now)
        {
            double held = Math.Clamp(now, hold.StartTime, hold.EndTime) - hold.StartTime;
            double grown = Interpolation.ValueAt(Math.Min(held, held_grow_duration), 1d, held_scale, 0, held_grow_duration, Easing.OutQuad);

            return (float)Interpolation.ValueAt(Math.Clamp(now - hold.EndTime, 0, held_shrink_duration), grown, 1d, 0, held_shrink_duration, Easing.InOutQuad);
        }

        /// <summary>
        /// Whether the time, at which no line is shown, is in a break worth bringing up the spectrum for, and not so close to the end of it that it is still there as the next line comes.
        /// </summary>
        private static bool isLongBreak(IReadOnlyList<Line> lines, double now)
        {
            double start = lines.LastOrDefault(l => l.StartTime <= now)?.EndTime + linger ?? 0;
            double end = lines.FirstOrDefault(l => l.StartTime > now)?.StartTime ?? double.PositiveInfinity;

            return end - start >= shortest_break && now < end - spectrum_fade;
        }

        /// <summary>
        /// Places the backing vocals over the line, as large and as far apart next to it as in a play. Where that is wider than the screen they are all smaller, to keep them apart.
        /// </summary>
        /// <param name="words">What they show.</param>
        /// <param name="now">The song's time.</param>
        /// <param name="lineScale">The scale of the line below them.</param>
        /// <param name="lineWidth">The width of the line below them, before its scale.</param>
        /// <param name="screenWidth">The width there is for them.</param>
        private void updateBacking(IReadOnlyList<BackingWord> words, double now, float lineScale, float lineWidth, float screenWidth)
        {
            float stageWidth = Math.Max(font_size * stage_width, lineWidth / stage_line_share);

            // Each in its own share of the line's width if the mapper did not place it.
            float[] places = words.Select((word, i) =>
            {
                float x = word.Anchor is double anchor ? ((float)anchor - 0.5f) * stageWidth : ((i + 0.5f) / words.Count - 0.5f) * lineWidth;
                float furthest = Math.Max(0, (stageWidth - backing[i].DrawWidth) / 2);

                return Math.Clamp(x, -furthest, furthest);
            }).ToArray();

            float width = places.Select((x, i) => Math.Abs(x) * 2 + backing[i].DrawWidth).Max();
            float scale = Math.Min(lineScale, screenWidth / Math.Max(1, width));

            for (int i = 0; i < words.Count; i++)
            {
                double progress = Math.Clamp((now - words[i].StartTime) / backing_pop_duration, 0, 1);
                float popped = (float)Interpolation.ValueAt(progress, 0d, 1d, 0d, 1d, Easing.OutBack);

                backing[i].Position = new Vector2(places[i] * scale, -font_size * lineScale / 2 - (backing_gap - backing_rise * (1 - popped)) * scale);
                backing[i].Scale = new Vector2((0.55f + 0.45f * popped) * scale);
                backing[i].Rotation = words[i].Tilt * popped;
                backing[i].Alpha = (float)Math.Min(1, progress * 3);
            }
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

        private (IReadOnlyList<Line> Lines, string? Font) readLines(WorkingBeatmap working)
        {
            try
            {
                var ruleset = working.BeatmapInfo.Ruleset.CreateInstance();

                var read = LinesFrom(ruleset.GetSungWords(working.Beatmap), ruleset.GetBackingWords(working.Beatmap));

                string? font = read.Count > 0 ? ruleset.GetMenuLyricFont(working, rulesetConfigs.GetConfigFor(ruleset), fonts) : null;

                // For what the map's font, or the game's own, has no letter for.
                fonts?.EnsureCoverage(read.SelectMany(l => l.Text.Where(c => c != SungWord.FREESTYLE).Concat(l.Backing.SelectMany(w => w.Text))));

                return (read, font);
            }
            catch (Exception e)
            {
                // The menu does without them rather than going down with a map that cannot be read.
                Logger.Log($"Could not read the lyrics of the menu's song: {e.Message}");
                return (Array.Empty<Line>(), null);
            }
        }

        /// <summary>
        /// The lines of a song and when each character lands. A word starts when it is sung, a word split into syllables one syllable
        /// at a time, and is typed faster only where the next one comes sooner. Nothing lands while a letter is held.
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
                var holds = new List<Hold>();

                for (int j = 0; j < sung.Length; j++)
                {
                    var word = sung[j];
                    SungWord? next = j + 1 < sung.Length ? sung[j + 1] : null;

                    string typed = next?.ContinuesWord == false ? word.Text + ' ' : word.Text;
                    double start = times.Count > 0 ? Math.Max(times[^1], word.StartTime) : word.StartTime;
                    double end = next?.StartTime ?? (i + 1 < parts.Length ? parts[i + 1].Start : double.PositiveInfinity);

                    if (word.Held)
                    {
                        double heldUntil = Math.Max(start, Math.Min(word.EndTime, end));

                        holds.Add(new Hold(times.Count, times.Count + word.Text.Length, start, heldUntil));
                        text += typed;
                        times.AddRange(Enumerable.Repeat(start, word.Text.Length));
                        // The space after it.
                        times.AddRange(Enumerable.Repeat(heldUntil, typed.Length - word.Text.Length));
                        continue;
                    }

                    double interval = Math.Clamp((end - start) / typed.Length, 0, key_interval);

                    text += typed;
                    times.AddRange(Enumerable.Range(0, typed.Length).Select(k => start + k * interval));
                }

                double lineEnd = sung.Select(w => w.EndTime).Concat(parts[i].Backing.Select(w => w.EndTime)).Max();

                lines.Add(new Line(text, times, holds, parts[i].Backing, parts[i].Start, lineEnd));
            }

            return lines;
        }

        /// <param name="Start">The place of its first character in the line.</param>
        /// <param name="End">The place after its last one.</param>
        /// <param name="Whole">All of it, or a freestyle character.</param>
        /// <param name="Typed">What is typed of it. Null for a freestyle character, which shows that itself.</param>
        /// <param name="Over">What lies over <paramref name="Whole"/>: <paramref name="Typed"/>, or what cuts it off at the caret in a held letter.</param>
        /// <param name="Hold">The hold it is, if it is one.</param>
        private record Piece(int Start, int End, Drawable Whole, OsuSpriteText? Typed, Drawable? Over, Hold? Hold);

        /// <param name="Start">The place of the held letter in its line.</param>
        /// <param name="End">The place after it.</param>
        /// <param name="StartTime">When it lands and the caret starts through it (ms).</param>
        /// <param name="EndTime">When the caret is through it (ms).</param>
        public record Hold(int Start, int End, double StartTime, double EndTime);

        /// <param name="Text">The line once it is typed out, with <see cref="SungWord.FREESTYLE"/> for each freestyle character.</param>
        /// <param name="Times">When each character of <paramref name="Text"/> lands, on the song's clock (ms).</param>
        /// <param name="Holds">Its held letters, in order.</param>
        /// <param name="Backing">The words sung in its background.</param>
        /// <param name="StartTime">When its first word starts being sung, in its background or not (ms).</param>
        /// <param name="EndTime">When its last word stops being sung (ms).</param>
        public record Line(string Text, IReadOnlyList<double> Times, IReadOnlyList<Hold> Holds, IReadOnlyList<BackingWord> Backing, double StartTime, double EndTime);
    }
}

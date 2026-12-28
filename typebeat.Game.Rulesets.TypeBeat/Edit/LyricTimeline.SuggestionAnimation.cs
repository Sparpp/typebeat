// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using osu.Framework.Extensions.Color4Extensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Utils;
using typebeat.Game.Graphics.Sprites;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review.Conversion;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.UI;
using osuTK;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    public partial class LyricTimeline
    {
        /// <summary>
        /// Plays what a flag suggests on the strip, over and over: as it is now, eased to how it would be, and faded back.
        /// The changed words are drawn again over their own blocks, which are hidden meanwhile. Every layout of the strip shows
        /// those again, so the map is never touched and nothing is left to undo when this stops.
        /// </summary>
        internal sealed class SuggestionAnimation
        {
            internal const double NOW_MS = 500;
            internal const double MOVE_MS = 900;
            internal const double SUGGESTED_MS = 1200;
            internal const double FADE_MS = 400;

            // What is drawn again comes over its own block just before it moves: a text that does not fit is narrowed, not cut short.
            private const double fade_in_ms = 200;

            internal const double LOOP_MS = NOW_MS + MOVE_MS + SUGGESTED_MS + FADE_MS;

            private readonly LyricTimeline strip;
            private readonly Container<SuggestedMark> lineLayer;
            private readonly List<SuggestedWord> words = new List<SuggestedWord>();
            private readonly List<SuggestedBacking> backings = new List<SuggestedBacking>();

            // What is hidden while its change is drawn.
            private readonly HashSet<(TypeBeatHitObject, int)> changedWords = new HashSet<(TypeBeatHitObject, int)>();
            private readonly HashSet<(TypeBeatHitObject, int)> changedBacking = new HashSet<(TypeBeatHitObject, int)>();
            private readonly HashSet<(TypeBeatHitObject, int)> movedBacking = new HashSet<(TypeBeatHitObject, int)>();
            private readonly HashSet<TypeBeatHitObject> changedStarts = new HashSet<TypeBeatHitObject>();
            private readonly Dictionary<TypeBeatHitObject, LyricLine> bandsTo = new Dictionary<TypeBeatHitObject, LyricLine>();

            /// <summary>Whether words go and no other word changes, which is not animated.</summary>
            public bool OnlyRemovesWords { get; }

            /// <summary>The same of the backing vocals.</summary>
            public bool OnlyRemovesBacking { get; }

            public SuggestionAnimation(LyricTimeline strip, Container<SuggestedMark> lineLayer, IReadOnlyList<TypeBeatHitObject> current, IReadOnlyList<LyricLine> suggested)
            {
                this.strip = strip;
                this.lineLayer = lineLayer;

                // The lines nothing is done to are the map's own.
                int shorter = Math.Min(current.Count, suggested.Count);
                int first = 0;
                int last = 0;

                while (first < shorter && ReferenceEquals(current[first].Line, suggested[first]))
                    first++;

                while (last < shorter - first && ReferenceEquals(current[^(last + 1)].Line, suggested[^(last + 1)]))
                    last++;

                var before = current.Skip(first).Take(current.Count - first - last).ToArray();
                var after = suggested.Skip(first).Take(suggested.Count - first - last).ToArray();

                var changes = wordChanges(before, after);
                OnlyRemovesWords = changes.Count > 0 && changes.All(c => c.After == null);

                if (!OnlyRemovesWords)
                {
                    foreach (var (from, to) in changes)
                    {
                        if (!isNear(from?.Unit.StartTime, from?.Unit.EndTime) && !isNear(to?.Unit.StartTime, to?.Unit.EndTime))
                            continue;

                        if (from is { } word)
                            changedWords.Add((word.HitObject!, word.Index));

                        var drawable = new SuggestedWord(strip, from, to, from?.HitObject ?? nearest(before, to!.Value.Line));
                        words.Add(drawable);
                        strip.suggestedWordLayer.Add(drawable);
                    }

                    addLines(before, after, changes.Count == 0);
                }

                var backingChanges = backingChangesOf(before, after);
                OnlyRemovesBacking = backingChanges.Count > 0 && backingChanges.All(c => c.After == null);

                if (!OnlyRemovesBacking)
                {
                    foreach (var (from, to) in backingChanges)
                    {
                        if (!isNear(from?.Vocal.StartTime, from?.BlockEnd) && !isNear(to?.Vocal.StartTime, to?.BlockEnd))
                            continue;

                        if (from is { } word)
                        {
                            changedBacking.Add((word.HitObject!, word.Index));

                            // Its dotted line only goes where it would no longer meet the word.
                            if (to is not { } there || there.Vocal.StartTime != word.Vocal.StartTime || there.Vocal.EndTime != word.Vocal.EndTime)
                                movedBacking.Add((word.HitObject!, word.Index));
                        }

                        var drawable = new SuggestedBacking(strip, from, to, from?.HitObject ?? nearest(before, to!.Value.Line));
                        backings.Add(drawable);
                        strip.suggestedBackingLayer.Add(drawable);
                    }
                }
            }

            /// <summary>Whether the strip shows that stretch, or as much again to either side.</summary>
            // shortcut: scrolled further than that, words stay as they are now until the flag is hovered again or the strip zoomed out. Worth drawing on the way when flags reach that far.
            private bool isNear(double? start, double? end) => end >= strip.windowStart - strip.windowLength && start <= strip.windowStart + strip.windowLength * 2;

            /// <summary>The line of now that something new is drawn as a part of.</summary>
            private static TypeBeatHitObject? nearest(IEnumerable<TypeBeatHitObject> lines, LyricLine to) => lines.MinBy(l => Math.Abs(l.Line.StartTime - to.StartTime));

            private static IReadOnlyList<(Word? Before, Word? After)> wordChanges(IReadOnlyList<TypeBeatHitObject> before, IReadOnlyList<LyricLine> after)
            {
                var from = before.SelectMany(l => l.Line.Units.Select((u, i) => new Word(u, l.Line, l, i))).ToArray();
                var to = after.SelectMany(l => l.Units.Select((u, i) => new Word(u, l, null, i))).ToArray();

                if (from.Length == to.Length)
                    return from.Zip(to, (a, b) => ((Word?)a, (Word?)b)).Where(isChanged).ToArray();

                var changes = new List<(Word?, Word?)>();

                foreach (var run in LyricAlignment.AlignWords(from.Select(w => w.Unit).ToArray(), to.Select(w => w.Unit).ToArray()))
                {
                    var olds = from.Skip(run.Upload).Take(run.UploadCount);
                    var news = to.Skip(run.Local).Take(run.LocalCount);

                    if (run.UploadCount == run.LocalCount)
                        changes.AddRange(olds.Zip(news, (a, b) => ((Word?)a, (Word?)b)).Where(isChanged));
                    else
                        changes.AddRange(olds.Select(a => ((Word?)a, (Word?)null)).Concat(news.Select(b => ((Word?)null, (Word?)b))));
                }

                return changes;

                static bool isChanged((Word? Before, Word? After) pair) => !ReviewSuggestion.IsSame(pair.Before!.Value.Unit, pair.After!.Value.Unit);
            }

            private static IReadOnlyList<(BackingWord? Before, BackingWord? After)> backingChangesOf(IReadOnlyList<TypeBeatHitObject> before, IReadOnlyList<LyricLine> after)
            {
                var from = before.SelectMany(l => wordsOf(l.Line, l)).ToArray();
                var to = after.SelectMany(l => wordsOf(l, null)).ToArray();

                // A word is drawn unlike a later piece of one, so they are no pair.
                if (from.Select(w => w.Vocal.Joined).SequenceEqual(to.Select(w => w.Vocal.Joined)))
                    return from.Zip(to, (a, b) => ((BackingWord?)a, (BackingWord?)b)).Where(p => !isSame(p.Item1!.Value, p.Item2!.Value)).ToArray();

                return from.Where(a => !to.Any(b => isSame(a, b))).Select(a => ((BackingWord?)a, (BackingWord?)null))
                           .Concat(to.Where(b => !from.Any(a => isSame(a, b))).Select(b => ((BackingWord?)null, (BackingWord?)b))).ToArray();

                static bool isSame(BackingWord a, BackingWord b) => a.Vocal.Text == b.Vocal.Text && a.Vocal.Joined == b.Vocal.Joined
                                                                    && a.Vocal.StartTime == b.Vocal.StartTime && a.Vocal.EndTime == b.Vocal.EndTime && a.BlockEnd == b.BlockEnd;

                static IEnumerable<BackingWord> wordsOf(LyricLine line, TypeBeatHitObject? hitObject)
                    => line.BackingVocals.Select((v, i) => new BackingWord(v, v.Joined ? v.EndTime : line.BackingVocals[BackingVocals.RunEnd(line.BackingVocals, i)].EndTime, line, hitObject, i));
            }

            private void addLines(IReadOnlyList<TypeBeatHitObject> before, IReadOnlyList<LyricLine> after, bool wordsStay)
            {
                bool paired = before.Count == after.Count;

                var starts = paired
                    ? before.Zip(after, (a, b) => ((TypeBeatHitObject?)a, (double?)b.StartTime)).Where(p => p.Item1!.Line.StartTime != p.Item2)
                    : before.Where(a => after.All(b => b.StartTime != a.Line.StartTime)).Select(a => ((TypeBeatHitObject?)a, (double?)null))
                            .Concat(after.Where(b => before.All(a => a.Line.StartTime != b.StartTime)).Select(b => ((TypeBeatHitObject?)null, (double?)b.StartTime)));

                foreach (var (line, to) in starts.ToArray())
                {
                    if (line != null)
                        changedStarts.Add(line);

                    lineLayer.Add(new SuggestedMark(line?.Line.StartTime, to, new Box { RelativeSizeAxes = Axes.Both, Colour = TypeBeatStyle.Caret }) { Width = 3 });
                }

                if (!paired)
                    return;

                for (int i = 0; i < before.Count; i++)
                    bandsTo[before[i]] = after[i];

                // The strip does not mark where a line's singing ends, so a change of that alone would show nothing.
                if (!wordsStay || lineLayer.Count > 0)
                    return;

                foreach (var (a, b) in before.Zip(after).Where(p => p.First.Line.SingEndTime != p.Second.SingEndTime))
                {
                    var line = dottedLine();
                    line.Colour = TypeBeatStyle.Caret;
                    lineLayer.Add(new SuggestedMark(a.Line.SingEndTime, b.SingEndTime, line) { Width = 2 });
                }
            }

            /// <summary>Draws it <paramref name="elapsed"/> ms in, after the strip's own layout.</summary>
            public void Update(double elapsed)
            {
                double time = elapsed % LOOP_MS;
                float progress = (float)Interpolation.ApplyEasing(Easing.InOutCubic, Math.Clamp((time - NOW_MS) / MOVE_MS, 0, 1));
                float shown = (float)Interpolation.ApplyEasing(Easing.InOutSine, Math.Clamp(Math.Min((time - (NOW_MS - fade_in_ms)) / fade_in_ms, (LOOP_MS - time) / FADE_MS), 0, 1));

                strip.suggestedWordLayer.Alpha = strip.suggestedBackingLayer.Alpha = lineLayer.Alpha = shown;

                foreach (var word in words)
                    word.UpdateLayout(progress);

                foreach (var word in backings)
                    word.UpdateLayout(progress);

                foreach (var line in lineLayer)
                    line.UpdateLayout(strip, progress);

                foreach (var band in strip.bands)
                {
                    if (!bandsTo.TryGetValue(band.HitObject, out var to))
                        continue;

                    var from = band.HitObject.Line;
                    band.X = strip.PositionOf(Interpolation.Lerp(from.StartTime, to.StartTime, progress * shown));
                    band.Width = Math.Max(0, strip.PositionOf(Interpolation.Lerp(from.EndTime, to.EndTime, progress * shown)) - band.X);
                }

                hide(strip.blocks, b => changedWords.Contains((b.HitObject, b.Index)));
                hide(strip.syllableHandles, h => changedWords.Contains((h.HitObject, h.UnitIndex)));
                hide(strip.pauseRegions, p => changedWords.Contains((p.HitObject, p.UnitIndex)));
                hide(strip.holdRegions, h => changedWords.Contains((h.HitObject, h.UnitIndex)));
                hide(strip.boundaryHandles, h => changedStarts.Contains(h.HitObject));
                hide(strip.backingBlocks, b => changedBacking.Contains((b.HitObject, b.Index)));
                hide(strip.backingDividers, d => changedBacking.Contains((d.HitObject, d.Index)));
                hide(strip.backingConnectors, c => movedBacking.Contains((c.HitObject, c.Index)));

                void hide<T>(List<T> drawables, Func<T, bool> changed)
                    where T : Drawable
                {
                    foreach (var drawable in drawables)
                    {
                        if (changed(drawable))
                            drawable.Alpha *= 1 - shown;
                    }
                }
            }

            public void Clear()
            {
                strip.suggestedWordLayer.Clear();
                strip.suggestedBackingLayer.Clear();
                lineLayer.Clear();
            }
        }

        /// <summary>A word of a line, with where the strip draws it when it is one of now.</summary>
        internal readonly record struct Word(TimedUnit Unit, LyricLine Line, TypeBeatHitObject? HitObject, int Index);

        /// <summary>A backing word, and where its block ends: with its last piece.</summary>
        internal readonly record struct BackingWord(BackingVocal Vocal, double BlockEnd, LyricLine Line, TypeBeatHitObject? HitObject, int Index);

        private static float presence(bool before, bool after, float progress) => before && after ? 1 : after ? progress : 1 - progress;

        /// <summary>An upright line at a time that changes. One on a single side fades in or out.</summary>
        internal partial class SuggestedMark : CompositeDrawable
        {
            private readonly double? before;
            private readonly double? after;

            public SuggestedMark(double? before, double? after, Drawable line)
            {
                this.before = before;
                this.after = after;

                Anchor = Anchor.CentreLeft;
                Origin = Anchor.Centre;
                RelativeSizeAxes = Axes.Y;
                InternalChild = line;
            }

            public void UpdateLayout(LyricTimeline strip, float progress)
            {
                X = strip.PositionOf(Interpolation.Lerp(before ?? after!.Value, after ?? before!.Value, progress));
                Alpha = presence(before != null, after != null, progress);
            }
        }

        /// <summary>A pause or a hold in a word, whose edges move. A new one opens from its start, and one that goes closes to it.</summary>
        internal partial class SuggestedSpan : CompositeDrawable
        {
            private readonly (double Start, double End) before;
            private readonly (double Start, double End) after;
            private readonly OsuSpriteText? duration;
            private double shownDuration = -1;
            private readonly List<(Drawable Dot, double? Before, double? After)> ticks = new List<(Drawable, double?, double?)>();

            public SuggestedSpan(WordPause? before, WordPause? after)
                : this(before is { } a ? (a.StartTime, a.EndTime) : null, after is { } b ? (b.StartTime, b.EndTime) : null)
            {
                var end = dottedLine();
                end.Anchor = Anchor.CentreRight;

                InternalChildren = new Drawable[]
                {
                    new Box { RelativeSizeAxes = Axes.Both, Colour = TypeBeatStyle.Background, Alpha = 0.6f },
                    end,
                };
            }

            public SuggestedSpan(WordHold? before, WordHold? after)
                : this(before is { } a ? (a.StartTime, a.EndTime) : null, after is { } b ? (b.StartTime, b.EndTime) : null)
            {
                double[] old = before is { } from ? HoldTicks.UsableTicks(from) : HoldTicks.UsableTicks(after!.Value).Select(_ => this.before.Start).ToArray();
                double[] suggested = after is { } to ? HoldTicks.UsableTicks(to) : old.Select(_ => this.after.Start).ToArray();

                if (old.Length == suggested.Length)
                    ticks.AddRange(old.Zip(suggested, (o, s) => (tick(), (double?)o, (double?)s)));
                else
                    ticks.AddRange(old.Select(o => (tick(), (double?)o, (double?)null)).Concat(suggested.Select(s => (tick(), (double?)null, (double?)s))));

                AddInternal(new Box { RelativeSizeAxes = Axes.Both, Colour = TypeBeatStyle.HoldChar, Alpha = 0.55f });
                AddInternal(duration = new OsuSpriteText
                {
                    Anchor = Anchor.BottomCentre,
                    Origin = Anchor.BottomCentre,
                    Font = TypeBeatStyle.Mono(13),
                    Colour = TypeBeatStyle.TypedChar,
                });
                AddRangeInternal(ticks.Select(t => t.Dot));
                AddInternal(edge(Anchor.CentreLeft));
                AddInternal(edge(Anchor.CentreRight));

                static Drawable tick() => new Circle { Anchor = Anchor.CentreLeft, Origin = Anchor.Centre, Size = new Vector2(7), Colour = TypeBeatStyle.TypedChar };
                static Drawable edge(Anchor side) => new Box { Anchor = side, Origin = Anchor.Centre, RelativeSizeAxes = Axes.Y, Width = 2, Colour = TypeBeatStyle.TypedChar };
            }

            private SuggestedSpan((double Start, double End)? before, (double Start, double End)? after)
            {
                this.before = before ?? (after!.Value.Start, after.Value.Start);
                this.after = after ?? (this.before.Start, this.before.Start);

                Anchor = Origin = Anchor.CentreLeft;
                RelativeSizeAxes = Axes.Y;
                Height = 0.55f;
            }

            public void UpdateLayout(LyricTimeline strip, float progress, bool active)
            {
                double start = Interpolation.Lerp(before.Start, after.Start, progress);
                double end = Interpolation.Lerp(before.End, after.End, progress);

                X = strip.PositionOf(start);
                Width = strip.PositionOf(end) - X;
                // Its lines are not there before it is open.
                Alpha = Math.Clamp(Width / 2, 0, 1);

                if (duration == null)
                    return;

                if (shownDuration != end - start)
                {
                    shownDuration = end - start;
                    duration.Text = $"{shownDuration:0} ms";
                }

                duration.Alpha = Width < duration.DrawWidth ? 0 : active ? 0.75f : 0.4f;

                foreach (var (dot, from, to) in ticks)
                {
                    dot.X = strip.PositionOf(Interpolation.Lerp(from ?? to!.Value, to ?? from!.Value, progress)) - X;
                    dot.Alpha = presence(from != null, to != null, progress);
                }
            }
        }

        /// <summary>
        /// A word of the main track on its way to what is suggested, drawn as its <see cref="WordBlock"/> is, with its cuts, pauses
        /// and holds. Letters that stay move to where they would be, and a word on a single side fades in or out.
        /// </summary>
        internal partial class SuggestedWord : CompositeDrawable
        {
            private readonly LyricTimeline strip;
            private readonly Word? before;
            private readonly Word? after;
            private readonly TypeBeatHitObject? hitObject;

            private readonly Container block;
            private readonly Box body;
            private readonly Box sung;
            private readonly List<Letters> letters = new List<Letters>();
            private readonly List<SuggestedMark> cuts = new List<SuggestedMark>();
            private readonly List<SuggestedSpan> spans = new List<SuggestedSpan>();

            /// <summary>The block (test support).</summary>
            internal Drawable Block => block;

            /// <summary>Its pauses and holds (test support).</summary>
            internal IReadOnlyList<Drawable> Spans => spans;

            /// <summary>Its text, a piece at a time (test support).</summary>
            internal IEnumerable<OsuSpriteText> Labels => letters.Select(l => l.Label);

            public SuggestedWord(LyricTimeline strip, Word? before, Word? after, TypeBeatHitObject? hitObject)
            {
                this.strip = strip;
                this.before = before;
                this.after = after;
                this.hitObject = hitObject;

                RelativeSizeAxes = Axes.Both;

                var from = (before ?? after)!.Value;
                var to = (after ?? before)!.Value;

                addLetters(from, to);

                foreach (var (a, b) in pair(cutsOf(from.Unit), cutsOf(to.Unit), c => c.Char))
                    cuts.Add(new SuggestedMark(a?.Time, b?.Time, dottedLine()) { Height = 0.55f, Width = 2 });

                foreach (var (a, b) in pair(from.Unit.Pauses, to.Unit.Pauses, p => p.SplitChar))
                    spans.Add(new SuggestedSpan(a, b));

                foreach (var (a, b) in pair(HeldWord.UsableHolds(from.Unit), HeldWord.UsableHolds(to.Unit), h => h.Char))
                    spans.Add(new SuggestedSpan(a, b));

                InternalChildren = new Drawable[]
                {
                    block = new Container
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        RelativeSizeAxes = Axes.Y,
                        Height = 0.55f,
                        Masking = true,
                        CornerRadius = 4,
                        Children = new Drawable[]
                        {
                            body = new Box { RelativeSizeAxes = Axes.Both },
                            sung = new Box { RelativeSizeAxes = Axes.Both, Colour = TypeBeatStyle.SungAccent, Alpha = 0.45f },
                            new Container { RelativeSizeAxes = Axes.Both, ChildrenEnumerable = letters.Select(l => l.Label) },
                        },
                    },
                }.Concat(cuts).Concat(spans).ToArray();
            }

            private static IReadOnlyList<(int Char, double Time)> cutsOf(TimedUnit unit) => SyllableSegments.SplitsFor(unit).Zip(unit.SyllableBoundaries).ToArray();

            /// <summary>Each of a word's cuts, pauses or holds with what becomes of it: in order when there are as many, else by its letter.</summary>
            private static IEnumerable<(T? Before, T? After)> pair<T>(IReadOnlyList<T> before, IReadOnlyList<T> after, Func<T, int> letter)
                where T : struct
            {
                if (before.Count == after.Count)
                    return before.Zip(after, (a, b) => ((T?)a, (T?)b));

                return before.Select(a => ((T?)a, find(after, a))).Concat(after.Where(b => find(before, b) == null).Select(b => ((T?)null, (T?)b)));

                T? find(IReadOnlyList<T> list, T like) => list.Where(o => letter(o) == letter(like)).Select(o => (T?)o).FirstOrDefault();
            }

            /// <summary>The text in the pieces both sides cut it into, so that letters come apart where a cut or a pause would be.</summary>
            private void addLetters(Word from, Word to)
            {
                var old = runsOf(from);
                var suggested = runsOf(to);
                string text = string.Concat(old.Select(r => r.Text));

                if (text == string.Concat(suggested.Select(r => r.Text)))
                    add(text, old, suggested);
                else
                {
                    add(text, old, null);
                    add(string.Concat(suggested.Select(r => r.Text)), null, suggested);
                }

                void add(string whole, IReadOnlyList<PausedWord.Run>? a, IReadOnlyList<PausedWord.Run>? b)
                {
                    int start = 0;

                    foreach (int end in endsOf(a).Union(endsOf(b)).Order())
                    {
                        // The runs that hold this piece.
                        int inBefore = endsOf(a).Count(e => e <= start);
                        int inAfter = endsOf(b).Count(e => e <= start);

                        letters.Add(new Letters(new OsuSpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.Centre,
                            Font = strip.wordFont(showsOriginal(a != null ? from : to)),
                            Colour = TypeBeatStyle.TypedChar,
                            Text = whole[start..end],
                        }, a?[inBefore], b?[inAfter]));
                        start = end;
                    }
                }

                static IEnumerable<int> endsOf(IReadOnlyList<PausedWord.Run>? runs)
                {
                    int end = 0;

                    foreach (var run in runs ?? Array.Empty<PausedWord.Run>())
                        yield return end += run.Text.Length;
                }
            }

            private bool showsOriginal(Word word) => strip.state.ShowOriginalLyrics.Value && word.Unit.Original != null;

            private IReadOnlyList<PausedWord.Run> runsOf(Word word)
                => strip.runsOf(word.Unit, word.Line, FreestyleGlyphs.Substitute(word.Unit.Text, strip.freestylePool.For(strip.fontStore, strip.lyricFontFamily), FreestyleGlyphs.TickFor(strip.Time.Current)), showsOriginal(word));

            public void UpdateLayout(float progress)
            {
                var from = (before ?? after)!.Value.Unit;
                var to = (after ?? before)!.Value.Unit;

                Alpha = presence(before != null, after != null, progress);

                double start = Interpolation.Lerp(from.StartTime, to.StartTime, progress);
                double end = Interpolation.Lerp(from.EndTime, to.EndTime, progress);
                bool active = strip.state.ActiveLine.Value == hitObject;
                bool selected = active && before is { } word && strip.state.SelectedUnitIndices.Contains(word.Index);

                block.X = strip.PositionOf(start);
                block.Width = Math.Max(4, strip.PositionOf(end) - block.X);
                block.Alpha = active ? 1 : 0.55f;
                // Its own colour all along, as a hand-timed word's would read as a part of what is asked for.
                body.Colour = WordBlock.ColourOf(from, selected);
                sung.Width = (float)Math.Clamp((strip.editorClock.CurrentTime - start) / Math.Max(1, end - start), 0, 1);

                foreach (var letter in letters)
                {
                    var (oldX, oldScale, oldAlpha) = place(letter, l => l.Before);
                    var (newX, newScale, newAlpha) = place(letter, l => l.After);

                    if (letter.Before == null)
                        (oldX, oldScale) = (newX, newScale);
                    else if (letter.After == null)
                        (newX, newScale) = (oldX, oldScale);

                    letter.Label.X = (float)Interpolation.Lerp(oldX, newX, progress) - block.X;
                    letter.Label.Scale = new Vector2((float)Interpolation.Lerp(oldScale, newScale, progress), 1);
                    letter.Label.Alpha = (float)Interpolation.Lerp(oldAlpha, newAlpha, progress);
                }

                foreach (var cut in cuts)
                    cut.UpdateLayout(strip, progress);

                foreach (var span in spans)
                    span.UpdateLayout(strip, progress, active);
            }

            /// <summary>Where a piece of text stands on one side: with the rest of its run centred on it, narrowed where they do not fit, and hidden where a block hides it.</summary>
            private (float X, float Scale, float Alpha) place(Letters piece, Func<Letters, PausedWord.Run?> side)
            {
                if (side(piece) is not { } run)
                    return (0, 1, 0);

                float left = strip.PositionOf(run.StartTime);
                float width = strip.PositionOf(run.EndTime) - left;
                float total = 0;
                float offset = 0;

                foreach (var other in letters.Where(l => side(l) == run))
                {
                    if (other == piece)
                        offset = total + piece.Label.DrawWidth / 2;

                    total += other.Label.DrawWidth;
                }

                float scale = Math.Min(1, Math.Max(1, width - 6) / Math.Max(1, total));
                return (left + width / 2 + (offset - total / 2) * scale, scale, width < 16 ? 0 : 1);
            }

            private sealed record Letters(OsuSpriteText Label, PausedWord.Run? Before, PausedWord.Run? After);
        }

        /// <summary>A backing word on its way to what is suggested, drawn as its <see cref="BackingBlock"/> is.</summary>
        internal partial class SuggestedBacking : CompositeDrawable
        {
            private readonly LyricTimeline strip;
            private readonly BackingWord? before;
            private readonly BackingWord? after;
            private readonly TypeBeatHitObject? hitObject;
            private readonly OsuSpriteText? oldLabel;
            private readonly OsuSpriteText? newLabel;

            public SuggestedBacking(LyricTimeline strip, BackingWord? before, BackingWord? after, TypeBeatHitObject? hitObject)
            {
                this.strip = strip;
                this.before = before;
                this.after = after;
                this.hitObject = hitObject;

                bool laterPiece = (before ?? after)!.Value.Vocal.Joined;

                RelativePositionAxes = Axes.Y;
                RelativeSizeAxes = Axes.Y;
                Height = backing_block_height;
                Masking = true;
                CornerRadius = 4;
                BorderThickness = laterPiece ? 0 : 1.5f;

                AddInternal(new Box { RelativeSizeAxes = Axes.Both, Colour = TypeBeatStyle.TypedChar, Alpha = laterPiece ? 0 : 0.16f, AlwaysPresent = true });

                if (before is { } old)
                    AddInternal(oldLabel = label(old.Vocal.Text));

                if (after is { } suggested && suggested.Vocal.Text != before?.Vocal.Text)
                    AddInternal(newLabel = label(suggested.Vocal.Text));

                if (laterPiece)
                {
                    // The dotted line in front of it, inside the block, which cuts off what is not.
                    var divider = dottedLine();
                    divider.Anchor = divider.Origin = Anchor.CentreLeft;
                    AddInternal(divider);
                }

                OsuSpriteText label(string text) => new OsuSpriteText
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.Centre,
                    Font = TypeBeatStyle.Lyric(13, strip.lyricFontFamily),
                    Colour = TypeBeatStyle.TypedChar,
                    Text = text,
                };
            }

            public void UpdateLayout(float progress)
            {
                var from = (before ?? after)!.Value;
                var to = (after ?? before)!.Value;
                bool active = strip.state.ActiveLine.Value == hitObject;

                Alpha = (active ? 1 : 0.55f) * presence(before != null, after != null, progress);
                BorderColour = TypeBeatStyle.TypedChar.Opacity(active ? 0.7f : 0.45f);

                X = strip.PositionOf(Interpolation.Lerp(from.Vocal.StartTime, to.Vocal.StartTime, progress));
                Width = Math.Max(4, strip.PositionOf(Interpolation.Lerp(from.BlockEnd, to.BlockEnd, progress)) - X);
                // shortcut: a word with no block of now takes the track of the one in its place, until a suggestion can add overlapping backing vocals.
                Y = backing_block_top + (hitObject == null ? strip.backingScroll : strip.backingRowOffset(hitObject, from.Index));

                float width = strip.PositionOf(Interpolation.Lerp(from.Vocal.EndTime, to.Vocal.EndTime, progress)) - X;

                place(oldLabel, newLabel == null ? 1 : 1 - progress);
                place(newLabel, oldLabel == null ? 1 : progress);

                void place(OsuSpriteText? label, float alpha)
                {
                    if (label == null)
                        return;

                    label.X = width / 2;
                    label.Scale = new Vector2(Math.Min(1, Math.Max(1, width - 6) / Math.Max(1, label.DrawWidth)), 1);
                    label.Alpha = width < 14 ? 0 : alpha;
                }
            }
        }
    }
}

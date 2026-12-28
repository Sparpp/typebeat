// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osuTK;
using osuTK.Graphics;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    public partial class LineListPanel
    {
        public partial class LineRow
        {
            private int builtRepeatsRevision = -1;

            /// <summary>The marks on words of this line the player is asked about, in order (for scene tests).</summary>
            internal IEnumerable<Drawable> VisibleRepeatMarks => textBox.VisibleRepeatMarks;

            /// <summary>Marks the words of this line the player is asked about (see <see cref="LyricReviewState.Repeats"/>).</summary>
            private void markRepeats(LyricReviewState review)
            {
                builtRepeatsRevision = review.RepeatsRevision;
                textBox.ClearRepeats();

                foreach (var place in review.Repeats)
                {
                    if (place.Flag.LineIndex == HitObject.LineIndex && place.Flag.UnitIndex is int word
                                                                    && TypeBeatEditorOperations.ShownWord(HitObject.Line, word, builtShowOriginal) is (int start, int length))
                        textBox.MarkRepeat(place, start, length, place == review.Session?.Repeats?.Current);
                }
            }

            private partial class LineTextBox
            {
                private readonly List<RepeatMark> repeatMarks = new List<RepeatMark>();

                public IEnumerable<Drawable> VisibleRepeatMarks => repeatMarks.Where(m => m.Alpha > 0);

                public void ClearRepeats()
                {
                    foreach (var mark in repeatMarks)
                        TextContainer.Remove(mark, true);

                    repeatMarks.Clear();
                }

                /// <summary>Marks <paramref name="length"/> characters of the rest text from <paramref name="start"/> on.</summary>
                public void MarkRepeat(ReviewRepeatPlace place, int start, int length, bool current)
                {
                    var mark = new RepeatMark(place, start, length, current);

                    repeatMarks.Add(mark);
                    TextContainer.Add(mark);
                }

                private void updateRepeatMarks()
                {
                    foreach (var mark in repeatMarks)
                        mark.Alpha = placeBehind(mark, mark.Start, mark.Length) ? 1 : 0;
                }

                /// <summary>The place whose marked word is at <paramref name="screenSpacePos"/>, over the whole height of the box, or null.</summary>
                public ReviewRepeatPlace? RepeatAt(Vector2 screenSpacePos)
                {
                    if (repeatMarks.Count == 0 || !base.ReceivePositionalInputAt(screenSpacePos))
                        return null;

                    foreach (var mark in repeatMarks)
                    {
                        float x = mark.ToLocalSpace(screenSpacePos).X;

                        if (mark.Alpha > 0 && x >= 0 && x <= mark.DrawWidth)
                            return mark.Place;
                    }

                    return null;
                }

                // A press on a marked word is the row's (see OnClick): one that this box answered would give it the focus.
                public override bool ReceivePositionalInputAt(Vector2 screenSpacePos) => base.ReceivePositionalInputAt(screenSpacePos) && RepeatAt(screenSpacePos) == null;

                /// <summary>
                /// The mark behind a word the player is asked about, in the colours of a search: brighter on the one gone to, and grey and
                /// struck out once it was left out.
                /// </summary>
                private partial class RepeatMark : CompositeDrawable
                {
                    private static readonly Color4 left_out_colour = new Color4(150, 150, 155, 255);
                    private static readonly Color4 strike_colour = new Color4(170, 170, 175, 255);

                    public readonly ReviewRepeatPlace Place;

                    /// <summary>The characters of the shown text it is behind.</summary>
                    public readonly int Start, Length;

                    public RepeatMark(ReviewRepeatPlace place, int start, int length, bool current)
                    {
                        Place = place;
                        Start = start;
                        Length = length;

                        Depth = 1;
                        BypassAutoSizeAxes = Axes.Both;
                        Alpha = 0;

                        if (!place.LeftOut)
                        {
                            InternalChild = new Box
                            {
                                RelativeSizeAxes = Axes.Both,
                                Colour = current ? current_match_colour : match_colour,
                            };

                            return;
                        }

                        InternalChildren = new Drawable[]
                        {
                            new Container
                            {
                                RelativeSizeAxes = Axes.Both,
                                Padding = new MarginPadding { Horizontal = -2, Vertical = -1 },
                                Child = new Container
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Masking = true,
                                    CornerRadius = 2,
                                    BorderThickness = 1.5f,
                                    BorderColour = left_out_colour,
                                    // The outline is only drawn over something.
                                    Child = new Box { RelativeSizeAxes = Axes.Both, Alpha = 0, AlwaysPresent = true },
                                },
                            },
                            new Box
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                RelativeSizeAxes = Axes.X,
                                Height = 1.5f,
                                Y = 1,
                                Colour = strike_colour,
                            },
                        };
                    }
                }
            }
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Generic;
using System.Linq;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Shapes;
using osuTK.Graphics;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Edit
{
    public partial class LyricTimeline
    {
        /// <summary>The frames in the window round words the player is asked about, in order (test support).</summary>
        internal IEnumerable<Drawable> ReviewRepeatFrames => reviewLayer.ShownRepeatFrames;

        internal partial class ReviewLayer
        {
            private readonly Container<RepeatFrame> repeatFrames;
            private int builtRepeatsRevision = -1;

            public IEnumerable<Drawable> ShownRepeatFrames => repeatFrames.Where(f => f.Alpha > 0);

            /// <summary>Frames the words the player is asked about (see <see cref="LyricReviewState.Repeats"/>).</summary>
            private void updateRepeats()
            {
                if (review == null)
                    return;

                if (review.RepeatsRevision != builtRepeatsRevision)
                {
                    builtRepeatsRevision = review.RepeatsRevision;
                    repeatFrames.Clear();

                    foreach (var place in review.Repeats)
                        repeatFrames.Add(new RepeatFrame(place, place == review.Session?.Repeats?.Current));
                }

                for (int i = 0; i < repeatFrames.Count; i++)
                    repeatFrames[i].UpdateLayout(strip);
            }

            /// <summary>Leaves a picked word the player is asked about out, or puts it back in. False for any other.</summary>
            private bool toggleRepeat(Pick pick)
            {
                if (pick.What is not (PickKind.Word or PickKind.WordEdge or PickKind.Subdivision) || review?.Session == null || review.Repeats.Count == 0)
                    return false;

                var ordered = EditorLineSnapshot.For(strip.editorBeatmap).Lines;

                foreach (var place in review.Repeats)
                {
                    if (place.Flag.UnitIndex != pick.UnitIndex || place.Flag.LineIndex is not int line || line >= ordered.Count || ordered[line] != pick.HitObject)
                        continue;

                    review.Session.ToggleRepeat(place);
                    return true;
                }

                return false;
            }

            /// <summary>The frame round a word the player is asked about: brighter on the one gone to, and grey and empty once it was left out.</summary>
            private partial class RepeatFrame : Container
            {
                private static readonly Color4 frame_colour = new Color4(234, 110, 20, 255);
                private static readonly Color4 current_colour = new Color4(255, 150, 30, 255);
                private static readonly Color4 left_out_colour = new Color4(150, 150, 155, 255);
                private static readonly Color4 fill_colour = new Color4(255, 140, 20, 255);

                private readonly double start;
                private readonly double end;

                public RepeatFrame(ReviewRepeatPlace place, bool current)
                {
                    start = place.Flag.WordStartMs ?? 0;
                    end = place.Flag.WordEndMs ?? start;

                    Anchor = Origin = Anchor.CentreLeft;
                    RelativeSizeAxes = Axes.Y;
                    Height = MAIN_TRACK_HEIGHT * 0.55f;
                    Masking = true;
                    CornerRadius = 4;
                    BorderThickness = current ? 3.5f : 2.5f;
                    BorderColour = place.LeftOut ? left_out_colour : current ? current_colour : frame_colour;
                    Child = new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = fill_colour,
                        Alpha = place.LeftOut ? 0 : 0.1f,
                        // The frame is only drawn over something.
                        AlwaysPresent = true,
                    };
                }

                public void UpdateLayout(LyricTimeline strip)
                {
                    X = strip.PositionOf(start);
                    Width = strip.PositionOf(end) - X;
                    Alpha = X + Width >= 0 && X <= strip.DrawWidth ? 1 : 0;
                }
            }
        }
    }
}

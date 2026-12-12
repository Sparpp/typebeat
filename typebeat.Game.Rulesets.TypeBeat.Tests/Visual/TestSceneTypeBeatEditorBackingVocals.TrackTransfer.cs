// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osuTK;
using osuTK.Input;
using typebeat.Game.Rulesets.TypeBeat.Edit;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Dragging words ACROSS THE TRACKS: a typed word's block dragged up into the backing lane becomes a
    /// backing word of its line, and back down it is a typed word again, at exactly the times it had
    /// however far the cursor also moved sideways; a drag that stays on its own track is the ordinary move.
    /// </summary>
    public partial class TestSceneTypeBeatEditorBackingVocals
    {
        [Test]
        public void TestDraggingAWordIntoTheBackingLaneAndBack()
        {
            showLineOne();

            // "wanna" [1400, 2200], the second of "i wanna let my hair".
            AddStep("settle on 'wanna'", () => InputManager.MoveMouseTo(strip().WordBlockOf(lineAt(0), 1)));
            AddStep("press", () => InputManager.PressButton(MouseButton.Left));
            AddStep("start the drag", () => InputManager.MoveMouseTo(strip().WordBlockOf(lineAt(0), 1).ScreenSpaceDrawQuad.Centre + new Vector2(10, 0)));
            AddStep("drag it up into the lane, and sideways", () => InputManager.MoveMouseTo(inLane(strip().WordBlockOf(lineAt(0), 1).ScreenSpaceDrawQuad.Centre.X + 80)));
            AddUntilStep("the lane is offered", () => strip().TrackDropTarget == LyricTrack.Backing);
            AddAssert("the word has not moved while it is offered", () => lineAt(0).Line.Units[1].StartTime == 1400 && lineAt(0).Line.Units[1].EndTime == 2200);
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));

            AddAssert("it left the typed text", () => lineAt(0).Line.RawText == "i let my hair" && lineAt(0).Line.Units.Count == 4);
            AddAssert("and is a backing word at its own times", () => lineAt(0).Line.BackingVocals.Count(w => w.Text == "wanna" && w.StartTime == 1400 && w.EndTime == 2200) == 1);
            AddAssert("placed over the left of the line, where it sat", () => lineAt(0).Line.BackingVocals.Single(w => w.Text == "wanna").Anchor < 0.5);
            AddAssert("no other typed word moved", () => lineAt(0).Line.Units.Select(u => (u.StartTime, u.EndTime))
                                                                .SequenceEqual(new[] { (1000.0, 1400.0), (2200.0, 2800.0), (2800.0, 3400.0), (3400.0, 4600.0) }));
            AddAssert("it is selected on the backing track", () => state().BackingTrackSelected
                                                                   && state().SelectedBackingIndices.SetEquals(new[] { backingIndexOf("wanna") }));
            AddUntilStep("the strip draws it in the lane", () => strip().BackingBlockCount(lineAt(0)) == 3 && strip().TrackDropTarget == null);

            AddStep("settle on its backing block", () => InputManager.MoveMouseTo(strip().BackingBlockOf(lineAt(0), backingIndexOf("wanna"))));
            AddStep("press", () => InputManager.PressButton(MouseButton.Left));
            AddStep("start the drag", () => InputManager.MoveMouseTo(strip().BackingBlockOf(lineAt(0), backingIndexOf("wanna")).ScreenSpaceDrawQuad.Centre + new Vector2(10, 0)));
            AddStep("drag it down onto the main track, and sideways", () =>
                InputManager.MoveMouseTo(new Vector2(strip().BackingBlockOf(lineAt(0), backingIndexOf("wanna")).ScreenSpaceDrawQuad.Centre.X - 60, strip().ScreenSpaceDrawQuad.Centre.Y)));
            AddUntilStep("the main track is offered", () => strip().TrackDropTarget == LyricTrack.Main);
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));

            AddAssert("it is a typed word again, at its own times", () => lineAt(0).Line.RawText == "i wanna let my hair"
                                                                          && lineAt(0).Line.Units[1].Text == "wanna"
                                                                          && lineAt(0).Line.Units[1].StartTime == 1400 && lineAt(0).Line.Units[1].EndTime == 2200);
            AddAssert("the lane holds what it held before", () => lineAt(0).Line.BackingVocals.Select(w => w.Text).SequenceEqual(new[] { "down", "down" }));
            AddAssert("it is selected on the main track", () => !state().BackingTrackSelected && state().SelectedUnitIndices.SetEquals(new[] { 1 }));

            AddStep("undo", () =>
            {
                InputManager.PressKey(Key.ControlLeft);
                InputManager.Key(Key.Z);
                InputManager.ReleaseKey(Key.ControlLeft);
            });
            AddUntilStep("one undo takes back the last drop whole", () => lineAt(0).Line.RawText == "i let my hair"
                                                                         && lineAt(0).Line.BackingVocals.Any(w => w.Text == "wanna" && w.StartTime == 1400));
        }

        [Test]
        public void TestADragThatStaysOnItsTrackIsTheOrdinaryMove()
        {
            showLineOne();

            // "hair" [3400, 4600], the line's last word, with room after it to the line's end at 5000.
            AddStep("settle on 'hair'", () => InputManager.MoveMouseTo(strip().WordBlockOf(lineAt(0), 4)));
            AddStep("press", () => InputManager.PressButton(MouseButton.Left));
            AddStep("start the drag", () => InputManager.MoveMouseTo(strip().WordBlockOf(lineAt(0), 4).ScreenSpaceDrawQuad.Centre + new Vector2(10, 0)));
            AddStep("drag it a little later, staying on the main track", () =>
            {
                var block = strip().WordBlockOf(lineAt(0), 4).ScreenSpaceDrawQuad;
                float dx = strip().ToScreenSpace(new Vector2(strip().PositionOf(3700), 0)).X - strip().ToScreenSpace(new Vector2(strip().PositionOf(3400), 0)).X;
                InputManager.MoveMouseTo(new Vector2(block.Centre.X + dx - 10, block.Centre.Y - block.Height / 4));
            });
            AddAssert("no track is offered", () => strip().TrackDropTarget == null);
            AddStep("release", () => InputManager.ReleaseButton(MouseButton.Left));

            AddAssert("the word moved later", () => lineAt(0).Line.Units[4].StartTime > 3500);
            AddAssert("keeping its length", () => System.Math.Abs(lineAt(0).Line.Units[4].EndTime - lineAt(0).Line.Units[4].StartTime - 1200) < 1);
            AddAssert("and stayed typed", () => lineAt(0).Line.RawText == "i wanna let my hair" && lineAt(0).Line.BackingVocals.Count == 2);
        }

        /// <summary>The index of line 1's backing word <paramref name="text"/>.</summary>
        private int backingIndexOf(string text)
        {
            var words = lineAt(0).Line.BackingVocals;
            return Enumerable.Range(0, words.Count).Single(i => words[i].Text == text);
        }

        /// <summary>A screen-space point in the backing lane at screen X <paramref name="x"/>, halfway down it.</summary>
        private Vector2 inLane(float x)
        {
            var quad = strip().ScreenSpaceDrawQuad;
            return new Vector2(x, quad.TopLeft.Y + quad.Height * LyricTimeline.BACKING_LANE_HEIGHT * 0.5f);
        }
    }
}

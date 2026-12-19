using System.Linq;
using NUnit.Framework;
using osu.Framework.Testing;
using osuTK.Graphics;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public partial class TestSceneLongLyricViewport
    {
        /// <summary>
        /// A row scrolled far out of the list (after it was seen) stops updating once it has settled, and still shows an
        /// edit, and a selection made to its line while it is out of view, before it is scrolled
        /// back, and an undo once it is.
        /// </summary>
        [Test]
        public void OffScreenRowFollowsChangesToItsLine()
        {
            AddUntilStep("list ready", () => Editor.ChildrenOfType<LineListPanel.LineRow>().Count() == 100 && row(0).TextBox.Text == "hello");
            AddStep("pause", () => EditorClock.Stop());
            AddStep("scroll row 90 into view", () => Editor.ChildrenOfType<LineListPanel>().Single().ChildrenOfType<typebeat.Game.Graphics.Containers.OsuScrollContainer>().First().ScrollIntoView(row(90), false));
            AddUntilStep("row 90 text built", () => row(90).TextBox.Text == "hello" && !row(90).OffScreen);
            AddStep("scroll list to top", () => Editor.ChildrenOfType<LineListPanel>().Single().ChildrenOfType<typebeat.Game.Graphics.Containers.OsuScrollContainer>().First().ScrollToStart(false));
            AddUntilStep("row 90 settles off screen", () => row(90).OffScreen && row(90).SkippingUpdates);

            Color4 restColour = default;
            AddStep("note its tint", () => restColour = row(90).Background.Colour.TopLeft);

            AddStep("edit line 90 off screen", () =>
            {
                // As the row's own commit does: one change, so one undo step.
                EditorBeatmap.BeginChange();
                TypeBeatEditorOperations.SetLineText(EditorBeatmap, line(90), "world");
                EditorBeatmap.EndChange();
            });
            AddUntilStep("row shows the edit", () => row(90).TextBox.Text == "world");
            AddUntilStep("row settles again", () => row(90).SkippingUpdates);

            AddStep("multi-select line 90", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState.ToggleLine(line(90)));
            AddUntilStep("notch shows", () => row(90).SelectionNotch.Alpha == 1);
            AddAssert("row tinted", () => row(90).Background.Colour.TopLeft != restColour);
            AddStep("deselect", () => Editor.ChildrenOfType<LyricComposeScreen>().Single().EditState.ToggleLine(line(90)));
            AddUntilStep("notch hides", () => row(90).SelectionNotch.Alpha == 0 && row(90).Background.Colour.TopLeft == restColour);

            AddStep("undo the edit", () => Editor.Undo());
            AddUntilStep("line restored", () => line(90).Line.RawText == "hello");
            AddAssert("no stale edit shown", () => row(90).TextBox.Text != "world");
            AddStep("scroll back to it", () => Editor.ChildrenOfType<LineListPanel>().Single().ChildrenOfType<typebeat.Game.Graphics.Containers.OsuScrollContainer>().First().ScrollIntoView(row(90), false));
            AddUntilStep("row shows the line again", () => row(90).TextBox.Text == "hello");

            TypeBeatHitObject line(int i) => EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().ElementAt(i);
            LineListPanel.LineRow row(int i) => Editor.ChildrenOfType<LineListPanel.LineRow>().First(r => r.HitObject == line(i));
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Input;
using osu.Framework.Platform;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    public partial class TestSceneTypeBeatOriginalLyricInput : OsuManualInputManagerTestScene
    {
        [Resolved]
        private Clipboard clipboard { get; set; } = null!;

        /// <summary>A line end or a tab in the copied text separates words, and the box holds one line.</summary>
        [TestCase("keep on shining\r\nand never stop\n", "keep on shining and never stop")]
        [TestCase("one\ttwo\n\nthree", "one two three")]
        [TestCase("one line", "one line")]
        public void TestPastedLinesStayApart(string copied, string expected)
        {
            OriginalLyricTextBox box = null!;

            AddStep("create input", () => Child = box = new OriginalLyricTextBox { Anchor = Anchor.Centre, Origin = Anchor.Centre, Width = 400, Height = 40 });
            AddStep("focus", () =>
            {
                InputManager.MoveMouseTo(box);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("focused", () => box.HasFocus);
            AddStep("paste", () =>
            {
                clipboard.SetText(copied);
                InputManager.Keys(PlatformAction.Paste);
            });
            AddUntilStep("the words are apart", () => box.Text, () => Is.EqualTo(expected));
        }

        [TestCase(true, "「あいう」、。")]
        [TestCase(false, "[あいう],.")]
        public void TestCommittedInputAndIme(bool japanese, string expected)
        {
            OriginalLyricTextBox box = null!;
            var os = ((KeycapManualInputManager)InputManager).TextInput;
            AddStep("create input", () => Child = box = new OriginalLyricTextBox
            {
                Anchor = Anchor.Centre, Origin = Anchor.Centre, Width = 400, Height = 40,
                IsJapaneseOriginal = () => japanese,
            });
            AddStep("focus", () =>
            {
                InputManager.MoveMouseTo(box);
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("focused", () => box.HasFocus);
            AddStep("commit text", () => os.Text("[あいう],."));
            AddUntilStep("normalized without committing field", () => box.Text == expected);
            AddStep("move caret into text", () => InputManager.Key(Key.Home));
            AddStep("insert punctuation", () => os.Text("."));
            AddUntilStep("caret retained", () => box.Text == (japanese ? "。" : ".") + expected);
            AddStep("type after replaced character", () => os.Text("a"));
            AddUntilStep("caret remains after replacement", () => box.Text == (japanese ? "。a" : ".a") + expected);
            AddStep("clear input", () => box.Text = "");
            AddStep("compose", () => os.TriggerImeComposition("[あいう],.", 7, 0));
            AddUntilStep("composition untouched", () => box.Text == "[あいう],.");
            AddStep("finish composition", () => os.TriggerImeResult("[あいう],."));
            AddUntilStep("result normalized", () => box.Text == expected);
        }
    }
}

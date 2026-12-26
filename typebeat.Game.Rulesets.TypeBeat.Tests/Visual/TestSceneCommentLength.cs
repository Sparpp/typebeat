// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Localisation;
using osu.Framework.Testing;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Comments;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>A comment can be as long in the game as on the website.</summary>
    [HeadlessTest]
    public partial class TestSceneCommentLength : OsuTestScene
    {
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Blue);

        [Test]
        public void TestTwoThousandCharacters()
        {
            TestEditor editor = null!;

            AddStep("show the box", () => Child = editor = new TestEditor());
            AddStep("put in one too many", () => editor.ChildrenOfType<OsuTextBox>().Single().Text = new string('a', 2001));
            AddAssert("2,000 are kept", () => editor.ChildrenOfType<OsuTextBox>().Single().Text.Length, () => Is.EqualTo(2000));
        }

        private partial class TestEditor : CommentEditor
        {
            protected override LocalisableString FooterText => string.Empty;

            protected override void OnCommit(string text)
            {
            }

            protected override LocalisableString GetButtonText(bool isLoggedIn) => string.Empty;

            protected override LocalisableString GetPlaceholderText() => string.Empty;
        }
    }
}

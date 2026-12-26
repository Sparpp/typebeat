// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>The import screen's audio and lyrics slots are clicked to choose a file, as well as dropped onto.</summary>
    [TestFixture]
    public partial class TestSceneImportLyricsFileSlots : ScreenTestScene
    {
        private TestImportLyricsScreen screen = null!;

        private void loadImportScreen(bool systemDialog)
        {
            AddStep("load import screen", () => LoadScreen(screen = new TestImportLyricsScreen { HasSystemDialog = systemDialog }));
            AddUntilStep("import screen current", () => screen.IsCurrentScreen() && screen.IsLoaded);
        }

        [Test]
        public void ClickingASlotAsksForItsKindOfFileAndTakesTheAnswer()
        {
            loadImportScreen(true);

            clickSlot("audio");
            AddAssert("asked for audio and video", () => screen.Asked.Single(), () => Is.EquivalentTo(new[] { ".mp3", ".ogg", ".wav", ".mp4" }));

            clickSlot("audio");
            AddAssert("no second dialog while one is open", () => screen.Asked.Count, () => Is.EqualTo(1));

            AddStep("cancel", () => screen.Closed!(null));
            AddWaitStep("wait", 2);
            AddAssert("slot still empty", () => !shows("song.mp3"));

            clickSlot("audio");
            AddStep("choose a file", () => screen.Closed!("C:/music/song.mp3"));
            AddUntilStep("slot shows it", () => shows("song.mp3"));

            clickSlot("lyrics (optional)");
            AddAssert("asked for lyrics", () => screen.Asked.Last(), () => Is.EquivalentTo(new[] { ".txt", ".lrc", ".elrc", ".ttml" }));
            AddStep("choose a file", () => screen.Closed!("C:/music/words.lrc"));
            AddUntilStep("slot shows it beside the audio", () => shows("words.lrc") && shows("song.mp3"));
        }

        /// <summary>With no system dialog, or when it fails, the game's own file browser opens instead.</summary>
        [Test]
        public void WithoutASystemDialogTheGamesOwnBrowserOpens([Values] bool failsToShow)
        {
            loadImportScreen(failsToShow);

            clickSlot("audio");

            if (failsToShow)
                AddStep("the dialog fails", () => screen.Failed!());

            AddUntilStep("the browser opens", () => screen.ChildrenOfType<OsuFileSelector>().Any(s => s.IsLoaded));
            AddStep("memory is cleaned up", GC.Collect);
            AddStep("pick a file in it", () => screen.ChildrenOfType<OsuFileSelector>().Single().CurrentFile.Value = new FileInfo("song.mp3"));
            AddUntilStep("slot shows it", () => shows("song.mp3"));
            AddUntilStep("the browser closes", () => !screen.ChildrenOfType<OsuFileSelector>().Any());
        }

        /// <summary>The kinds of file it takes are listed at the end of a long line, which goes on below where the screen is narrow.</summary>
        [TestCase(1f)]
        [TestCase(0.6f)]
        [TestCase(0.4f)]
        public void EveryKindOfFileCanBeRead(float width)
        {
            loadImportScreen(true);
            AddStep($"the screen has {width} of the width", () => screen.Width = width);
            AddUntilStep("the lyrics files can be read", () =>
            {
                var end = screen.ChildrenOfType<SpriteText>().FirstOrDefault(t => t.Text.ToString().Contains(".ttml)"));
                var panel = screen.ChildrenOfType<OsuScrollContainer>().First().ScreenSpaceDrawQuad.AABBFloat;
                return end != null && end.DrawWidth > 0 && end.ScreenSpaceDrawQuad.AABBFloat.Right <= panel.Right && end.ScreenSpaceDrawQuad.AABBFloat.Left >= panel.Left;
            });
        }

        private void clickSlot(string label) => AddStep($"click the {label} slot", () =>
        {
            InputManager.MoveMouseTo(screen.ChildrenOfType<SpriteText>().First(t => t.Text.ToString() == label));
            InputManager.Click(MouseButton.Left);
        });

        private bool shows(string text) => screen.ChildrenOfType<SpriteText>().Any(t => t.Text.ToString() == text);

        private partial class TestImportLyricsScreen : ImportLyricsScreen
        {
            public bool HasSystemDialog { get; init; }

            public readonly List<string[]> Asked = new List<string[]>();

            public Action<string?>? Closed;
            public Action? Failed;

            protected override bool OpenSystemFileDialog(string filterName, string[] extensions, Action<string?> closed, Action failed)
            {
                if (!HasSystemDialog)
                    return false;

                Asked.Add(extensions);
                Closed = closed;
                Failed = failed;
                return true;
            }
        }
    }
}

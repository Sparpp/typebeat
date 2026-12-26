// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Testing;
using osu.Framework.Utils;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The setup tab's Resources section is where a map's audio file is swapped, and for type!beat
    /// it was invisible in practice: the section was handed to <see cref="SetupScreen"/> with
    /// <see cref="Drawable.RelativeSizeAxes"/> on X, so the screen's
    /// <c>Width = SetupScreen.COLUMN_WIDTH</c> was read as 450 TIMES the column rather than 450
    /// pixels. The section came out ~417000px wide and centred, which put its captions ~208000px
    /// off the left edge and its values the same distance off the right, leaving a blank strip
    /// where the audio picker should be. The controls exist; nobody can find them.
    ///
    /// These asserts pin the geometry rather than the property, so the section stays usable however
    /// it is sized in future.
    /// </summary>
    public partial class TestSceneTypeBeatSetupResources : EditorTestScene
    {
        private const int seeded_video_offset = 250;

        [Resolved]
        private OsuGameBase game { get; set; } = null!;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        // The map is given a background video so the video controls have something to act on;
        // CreateBeatmap alone cannot, since a beatmap carries no storyboard.
        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
            => base.CreateWorkingBeatmap(beatmap, storyboard ?? createVideoStoryboard());

        private static Storyboard createVideoStoryboard()
        {
            var storyboard = new Storyboard();
            storyboard.GetLayer(@"Video").Elements.Add(new StoryboardVideo(StoryboardElementSource.Beatmap, "song.mp4", seeded_video_offset));
            return storyboard;
        }

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap { HitObjects = new List<Rulesets.Objects.HitObject>() };
            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Smoke";
            beatmap.BeatmapInfo.Metadata.AudioFile = "audio.mp3";

            var line = new LyricLine
            {
                RawText = "hello world",
                StartTime = 1000,
                EndTime = 3000,
                SingEndTime = 3000,
                Units = new[] { new TimedUnit { Text = "hello world", StartTime = 1000, EndTime = 3000 } },
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = 1000, LineIndex = 0, Line = line, Granularity = TimingGranularity.Line });

            var second = new LyricLine
            {
                RawText = "second line",
                StartTime = 3000,
                EndTime = 5000,
                SingEndTime = 5000,
                Units = new[] { new TimedUnit { Text = "second line", StartTime = 3000, EndTime = 5000 } },
            };

            beatmap.HitObjects.Add(new TypeBeatHitObject { StartTime = 3000, LineIndex = 1, Line = second, Granularity = TimingGranularity.Line });
            return beatmap;
        }

        [Test]
        public void TestUndoingALaterEditDoesNotUnswapTheAudio()
        {
            // The swap copies the new file into the set and DELETES the old one, so an undo that
            // put the old filename back would leave the map pointing at a file that is gone.
            AddStep("edit a line", () => deleteFirstLine());
            AddStep("swap the audio file", () => EditorBeatmap.Metadata.AudioFile = "audio(1).wav");
            AddStep("edit another line", () => deleteFirstLine());

            AddStep("undo", () => Editor.Undo());
            AddUntilStep("the line edit was undone", () => EditorBeatmap.HitObjects.Count == 1);
            AddAssert("the audio swap was NOT undone", () => EditorBeatmap.Metadata.AudioFile == "audio(1).wav");

            AddStep("undo again", () => Editor.Undo());
            AddUntilStep("back to both lines", () => EditorBeatmap.HitObjects.Count == 2);
            AddAssert("the audio swap still stands", () => EditorBeatmap.Metadata.AudioFile == "audio(1).wav");
        }

        [Test]
        public void TestCommittingAnOffsetRetimesTheMapsVideo()
        {
            showSetup();

            commitOffset("-1500");

            // The setup screen mutates the working beatmap's storyboard; the editor saves its own.
            // If those were ever different objects the box would appear to work and save nothing.
            AddUntilStep("the edited storyboard carries the new offset", () => EditorBeatmap.Storyboard.PrimaryVideo!.StartTime == -1500);

            AddAssert("editor and working beatmap share one storyboard", () => ReferenceEquals(EditorBeatmap.Storyboard, Beatmap.Value.Storyboard));
            AddAssert("the video file is untouched", () => EditorBeatmap.Storyboard.PrimaryVideo!.Path == "song.mp4");
            AddAssert("still exactly one video element", () =>
                EditorBeatmap.Storyboard.GetLayer(@"Video").Elements.OfType<StoryboardVideo>().Count() == 1);
        }

        [Test]
        public void TestUnparseableOffsetRestoresTheCommittedValue()
        {
            showSetup();

            commitOffset("-1500");
            AddUntilStep("offset applied", () => EditorBeatmap.Storyboard.PrimaryVideo!.StartTime == -1500);

            // A lone minus is what the box holds mid-typing, and a number this size does not fit the
            // format's int field. Neither may reach the map, and neither may be left standing in the
            // box as though it had. (Letters and a decimal point are not typeable here at all: the
            // box is a whole-number box, which is what keeps a fractional offset, silently fatal to
            // the video element on the next load, out of the file.)
            commitOffset("-");
            AddAssert("a lone minus changed nothing", () => EditorBeatmap.Storyboard.PrimaryVideo!.StartTime == -1500);
            AddUntilStep("the box is restored to what the map carries", () => offsetBox().Current.Value == "-1500");

            commitOffset("99999999999999999999");
            AddAssert("an out-of-range offset changed nothing", () => EditorBeatmap.Storyboard.PrimaryVideo!.StartTime == -1500);
            AddUntilStep("the box is restored again", () => offsetBox().Current.Value == "-1500");
        }

        /// <summary>Swedish writes its minus as U+2212 and a comma in decimals. The numbers the game puts in a box use neither.</summary>
        [Test]
        public void TestNumbersAreTypedInALanguageWithItsOwnSigns()
        {
            CultureInfo previous = null!;

            AddStep("switch to a language with another minus and a decimal comma", () =>
            {
                previous = CultureInfo.CurrentCulture;

                var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
                culture.NumberFormat.NegativeSign = "\u2212";
                culture.NumberFormat.NumberDecimalSeparator = ",";
                culture.NumberFormat.NumberGroupSeparator = ".";
                CultureInfo.CurrentCulture = culture;
            });

            showSetup();
            commitOffset("-1500");
            AddUntilStep("the offset is negative", () => EditorBeatmap.Storyboard.PrimaryVideo!.StartTime == -1500);
            AddUntilStep("and shown so", () => offsetBox().Current.Value == "-1500");

            commitOffset("\u2212700");
            AddUntilStep("the language's own minus is taken too", () => EditorBeatmap.Storyboard.PrimaryVideo!.StartTime == -700);

            AddStep("shift by -12,5", () => shift("-12,5"));
            AddAssert("the lines moved", () => firstStart() == 987.5);
            AddStep("shift by 2.5", () => shift("2.5"));
            AddAssert("a point is a decimal point", () => firstStart() == 990);

            AddStep("switch back", () => CultureInfo.CurrentCulture = previous);
        }

        [Test]
        public void TestEmptyingTheBoxRemovesTheOffset()
        {
            showSetup();

            commitOffset("-1500");
            AddUntilStep("offset applied", () => EditorBeatmap.Storyboard.PrimaryVideo!.StartTime == -1500);

            commitOffset(string.Empty);

            AddUntilStep("an emptied box reads as no offset", () => EditorBeatmap.Storyboard.PrimaryVideo!.StartTime == 0);
            AddUntilStep("and the box shows the map's own value", () => offsetBox().Current.Value == "0");
        }

        [Test]
        public void TestClearingTheVideoDisablesTheOffsetBox()
        {
            showSetup();

            AddAssert("box starts live", () => !offsetBox().Current.Disabled);

            AddStep("clear the video", () => videoChooser().Current.Value = null);

            AddUntilStep("the map has no video", () => EditorBeatmap.Storyboard.PrimaryVideo == null);
            AddAssert("offset box is dead", () => offsetBox().Current.Disabled);
            AddAssert("and shows nothing", () => string.IsNullOrEmpty(offsetBox().Current.Value));
        }

        /// <summary>
        /// The setup tab stays loaded, hidden, once it has been looked at. A song dropped on another tab is a new song to import then,
        /// as it is before that, and not the new audio of the map being edited.
        /// </summary>
        [Test]
        public void TestFilesDroppedOnAnotherTabAreNotTheSetupTabs()
        {
            var beneath = new RecordingHandler();

            AddStep("register what takes files otherwise", () => game.RegisterImportHandler(beneath));
            showSetup();
            AddUntilStep("the choosers are loaded", () => section<ResourcesSection>().ChildrenOfType<FormFileSelector>().All(f => f.IsLoaded));

            AddStep("back to compose", () => Editor.Mode.Value = EditorScreenMode.Compose);
            AddStep("drop a song, lyrics and a video", () => game.Import("next.mp3", "next.lrc", "next.mp4"));
            AddUntilStep("none of them went to the setup tab", () => beneath.Received, () => Is.EquivalentTo(new[] { "next.mp3", "next.lrc", "next.mp4" }));
            AddAssert("the map's audio is what it was", () => EditorBeatmap.Metadata.AudioFile, () => Is.EqualTo("audio.mp3"));

            AddStep("show setup again", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddAssert("its choosers take files again", () => videoChooser().HandledExtensions.Contains(".mp4"));
            AddStep("unregister", () => game.UnregisterImportHandler(beneath));
        }

        private class RecordingHandler : ICanAcceptFiles
        {
            public readonly ConcurrentBag<string> Received = new ConcurrentBag<string>();

            public IEnumerable<string> HandledExtensions => new[] { ".mp3", ".lrc", ".mp4" };

            public Task Import(params string[] paths)
            {
                foreach (string path in paths)
                    Received.Add(path);

                return Task.CompletedTask;
            }

            public Task Import(ImportTask[] tasks, ImportParameters parameters = default) => Import(tasks.Select(t => t.Path).ToArray());
        }

        private void commitOffset(string text)
        {
            AddStep("click into the offset box", () =>
            {
                InputManager.MoveMouseTo(offsetBox());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("box focused", () => offsetTextBox().HasFocus);
            AddStep($"enter \"{text}\"", () => offsetTextBox().Text = text);
            AddStep("commit", () => InputManager.Key(Key.Enter));
        }

        private void shift(string text)
        {
            Editor.ChildrenOfType<FormNumberBox>().Single(b => b.Caption.ToString() == "Shift all timings (ms)").ChildrenOfType<OsuTextBox>().Single().Text = text;
            Editor.ChildrenOfType<FormButton>().Single(b => b.ButtonText.ToString() == "Shift timings").Action!();
        }

        private double firstStart() => TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[0].Line.StartTime;

        private void deleteFirstLine()
            => TypeBeatEditorOperations.DeleteLine(EditorBeatmap, EditorBeatmap.HitObjects.OfType<TypeBeatHitObject>().First());

        private void showSetup()
        {
            AddStep("switch to setup", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddUntilStep("setup screen shown", () => Editor.ChildrenOfType<SetupScreen>().Any());
            AddUntilStep("resources section present", () => Editor.ChildrenOfType<ResourcesSection>().Any());
        }

        private T section<T>() where T : SetupSection => Editor.ChildrenOfType<T>().Single();

        private FormFileSelector videoChooser()
            => Editor.ChildrenOfType<FormFileSelector>().Single(f => f.Caption.Equals(EditorSetupStrings.Video));

        // The setup screen carries several number boxes (the type!beat section has its own), so the
        // caption is what identifies this one.
        private static bool isVideoOffsetBox(FormNumberBox box) => box.Caption.ToString() == ResourcesSection.VIDEO_OFFSET_CAPTION;

        private FormNumberBox offsetBox() => Editor.ChildrenOfType<FormNumberBox>().Single(isVideoOffsetBox);

        private OsuTextBox offsetTextBox() => offsetBox().ChildrenOfType<OsuTextBox>().Single();
    }
}

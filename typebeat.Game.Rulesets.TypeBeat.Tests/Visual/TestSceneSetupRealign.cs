// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Input;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Song setup's Generate timing with no lyrics file chosen runs the aligner on the map's own lyrics, and asks for an
    /// aligner that really ran rather than the map's own line stamps back.
    /// </summary>
    public partial class TestSceneSetupRealign : EditorTestScene
    {
        private readonly StubImporter importer = new StubImporter();

        [Cached(typeof(INotificationOverlay))]
        private readonly RecordingNotificationOverlay notifications = new RecordingNotificationOverlay();

        [Resolved]
        private BeatmapManager manager { get; set; } = null!;

        [Resolved]
        private RealmAccess database { get; set; } = null!;

        protected override bool IsolateSavingFromDatabase => false;
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent)
        {
            var dependencies = new DependencyContainer(base.CreateChildDependencies(parent));
            dependencies.CacheAs<ILyricMapImporter>(importer);
            return dependencies;
        }

        /// <summary>A stored map with an audio file and two word-timed lines, the second with a backing word.</summary>
        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            var ruleset = database.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
            var created = manager.CreateNew(ruleset, API.LocalUser.Value);

            using (var audio = new MemoryStream(new byte[64]))
                manager.AddFile(created.BeatmapSetInfo, audio, "audio.ogg");

            created.BeatmapInfo.Metadata.AudioFile = "audio.ogg";

            var content = new TypeBeatBeatmap { BeatmapInfo = created.BeatmapInfo };
            content.HitObjects.Add(line(0, "hello world", 1000, 1500, Array.Empty<BackingVocal>()));
            content.HitObjects.Add(line(1, "second line", 3000, 3600, new[] { new BackingVocal("oh", 4200, 4400) }));
            manager.Save(created.BeatmapInfo, content);

            var info = database.Run(r => r.Find<BeatmapInfo>(created.BeatmapInfo.ID)!.Detach());
            ((IWorkingBeatmapCache)manager).Invalidate(info.BeatmapSet!);
            return manager.GetWorkingBeatmap(info);
        }

        private static TypeBeatHitObject line(int index, string text, double first, double second, IReadOnlyList<BackingVocal> backing)
        {
            string[] words = text.Split(' ');

            return new TypeBeatHitObject
            {
                StartTime = first,
                LineIndex = index,
                Granularity = TimingGranularity.Word,
                Line = new LyricLine
                {
                    RawText = text,
                    StartTime = first,
                    EndTime = first + 2000,
                    SingEndTime = second + 500,
                    Units = new[]
                    {
                        new TimedUnit { Text = words[0], StartTime = first, EndTime = second, Source = TimingSource.Explicit },
                        new TimedUnit { Text = words[1], StartTime = second, EndTime = second + 500, Source = TimingSource.Explicit },
                    },
                    BackingVocals = backing,
                },
            };
        }

        [Test]
        public void TheMapsOwnLyricsAreAlignedWhenNoFileIsChosen()
        {
            generateTiming();
            AddAssert("with the map's lyrics, stamped, the backing word in brackets", () => importer.Lyrics == "[00:01.00]hello world\n[00:03.00]second line (oh)\n");
            AddAssert("and only an aligner that ran will do", () => importer.RequireAligner);

            AddUntilStep("every word moved by the aligner's 300 ms", () => lines().SelectMany(l => l.Units.Select(u => u.StartTime)).SequenceEqual(new[] { 1300d, 1800, 3300, 3900 }));
            AddAssert("the backing word too", () => lines()[1].BackingVocals.Single() == new BackingVocal("oh", 4500, 4700));
            AddAssert("and nothing else", () => lines().Select(l => l.RawText).SequenceEqual(new[] { "hello world", "second line" }));

            AddStep("undo", () => Editor.Undo());
            AddUntilStep("one step back to the old times", () => lines()[0].Units[0].StartTime == 1000);
        }

        /// <summary>A hidden setup tab gets no updates, so the times used to wait for the mapper to open it again.</summary>
        [Test]
        public void TheTimesLandWhileAnotherTabIsOpen()
        {
            generateTiming(answerNow: false);
            AddStep("go to compose", () => Editor.Mode.Value = EditorScreenMode.Compose);
            AddStep("the aligner is done", () => importer.Gate!.SetResult());

            AddUntilStep("the words moved", () => starts().SequenceEqual(new[] { 1300d, 1800, 3300, 3900 }));
            AddUntilStep("the notification is done", () => progress().State == ProgressNotificationState.Completed);
            AddAssert("all on the compose tab", () => Editor.Mode.Value == EditorScreenMode.Compose);
        }

        [Test]
        public void LeavingTheEditorEndsTheRun()
        {
            Editor editor = null!;

            generateTiming(answerNow: false);
            AddStep("leave the editor", () => (editor = Editor).Exit());
            AddUntilStep("the editor is gone", () => editor.Parent == null);
            AddStep("the aligner is done", () => importer.Gate!.SetResult());
            AddUntilStep("the notification is not left running", () => progress().State == ProgressNotificationState.Cancelled);
        }

        [Test]
        public void TheTimesWaitForADragOrATapPass()
        {
            generateTiming(answerNow: false);
            AddStep("hold a drag", () => EditorBeatmap.BeginChange());
            AddStep("the aligner is done", () => importer.Gate!.SetResult());
            AddWaitStep("wait", 5);
            AddAssert("nothing moved under the drag", () => starts()[0] == 1000);

            AddStep("let go during a tap pass", () =>
            {
                Editor.RulesetAction.Armed.Value = true;
                EditorBeatmap.EndChange();
            });
            AddWaitStep("wait", 5);
            AddAssert("nor during the pass, which writes back the lines it started from", () => starts()[0] == 1000);

            AddStep("finish the pass", () => Editor.RulesetAction.Armed.Value = false);
            AddUntilStep("the words moved", () => starts().SequenceEqual(new[] { 1300d, 1800, 3300, 3900 }));
        }

        /// <summary>A box edits the line it was made for, so the times wait from the moment it has the cursor, not from the first letter.</summary>
        [Test]
        public void TheTimesWaitForTextBeingTyped()
        {
            generateTiming(answerNow: false);
            AddStep("go to compose", () => Editor.Mode.Value = EditorScreenMode.Compose);
            AddUntilStep("compose is ready", () => Editor.ChildrenOfType<LineListPanel>().Any(p => p.IsLoaded) && Editor.ChildrenOfType<LineListPanel.LineRow>().Any() && firstRow().IsLoaded);
            AddStep("click the first line", () => ((IFocusManager)InputManager).ChangeFocus(firstRow()));
            AddUntilStep("it takes text", () => firstRow().HasFocus);
            AddStep("the aligner is done", () => importer.Gate!.SetResult());
            AddWaitStep("wait", 10);
            AddAssert("nothing moved before a letter is typed", () => firstRow().HasFocus && starts()[2] == 3000);

            AddStep("type", () => firstRow().Text = "hello worlds");
            AddWaitStep("wait", 5);
            AddAssert("the text is still being typed", () => firstRow().HasFocus && firstRow().Text == "hello worlds");
            AddAssert("nothing moved", () => starts()[2] == 3000);

            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddUntilStep("the other line moved", () => starts()[2] == 3300);
            AddAssert("the typed line kept its text and times", () => lines()[0].RawText == "hello worlds" && starts()[0] == 1000);
        }

        [Test]
        public void TheTimesWaitForAWordBoxWithTheCursor()
        {
            OsuTextBox box = null!;

            AddStep("give the first line an original", () => TypeBeatEditorOperations.SetLineOriginal(EditorBeatmap, TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[0], "\u4F60\u597D \u4E16\u754C"));
            generateTiming(answerNow: false);
            AddStep("go to compose", () => Editor.Mode.Value = EditorScreenMode.Compose);
            AddUntilStep("the word boxes are ready", () => wordBox()?.IsLoaded == true);
            AddStep("click a word box", () => ((IFocusManager)InputManager).ChangeFocus(box = wordBox()!));
            AddUntilStep("it takes text", () => box.HasFocus);
            AddStep("the aligner is done", () => importer.Gate!.SetResult());
            AddWaitStep("wait", 10);
            AddAssert("nothing moved before a letter is typed", () => box.HasFocus && starts()[2] == 3000);

            AddStep("type and press enter", () =>
            {
                box.Text = "hullo";
                InputManager.Key(Key.Enter);
            });
            AddUntilStep("the other line moved", () => starts()[2] == 3300);
            AddAssert("the typed word is in the map", () => lines()[0].RawText == "hullo world" && starts()[0] == 1000);

            OsuTextBox? wordBox() => Editor.ChildrenOfType<WordScriptEditor>().SingleOrDefault()?.ChildrenOfType<OsuTextBox>().FirstOrDefault(b => b.Text == "hello");
        }

        [Test]
        public void ALyricsFileThatCannotBeReadIsSaid()
        {
            string path = Path.Combine(Path.GetTempPath(), $"typebeat_unreadable_{Guid.NewGuid():N}.lrc");

            openSetup();
            AddStep("select a file in an encoding nobody can name", () =>
            {
                File.WriteAllBytes(path, new byte[] { 0xEA, 0xE1, 0xEB, 0xE7, 0x20, 0xEC, 0xDD, 0xF1, 0xE1 });
                EditorBeatmap.Metadata.Language = BeatmapLanguage.Unspecified;
                Editor.ChildrenOfType<TypeBeatSetupSection>().Single().ChildrenOfType<FormFileSelector>().Single(s => s.Caption.ToString() == "Lyrics file")
                      .Current.Value = new FileInfo(path);
            });
            AddUntilStep("the message", () => notifications.Posted.OfType<SimpleNotification>().LastOrDefault()?.Text.ToString(),
                () => Is.EqualTo("This lyrics file could not be read. Save it as UTF-8 and try again"));
            AddAssert("the map keeps its lines", () => lines().Count, () => Is.EqualTo(2));
            AddStep("clean up", () => File.Delete(path));
        }

        [Test]
        public void TheShiftIsReportedAsFarAsItWent()
        {
            openSetup();
            AddStep("shift the lines 5 seconds earlier", () => shift("-5000"));
            AddAssert("the first line is at the start", () => starts()[0] == 0);
            AddAssert("the second it could move is reported", () => notifications.Posted.OfType<SimpleNotification>().Last().Text.ToString() == "Shifted all lyric timings by -1000 ms");

            AddStep("shift again", () => shift("-50"));
            AddAssert("nothing moved, nothing is claimed", () => notifications.Posted.OfType<SimpleNotification>().Last().Text.ToString() == "Shifted all lyric timings by 0 ms");
            AddAssert("the number stays", () => shiftBox().Current.Value == "-50");
        }

        private void openSetup()
        {
            AddStep("open setup", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddUntilStep("setup ready", () => Editor.ChildrenOfType<TypeBeatSetupSection>().Any());
        }

        private void generateTiming(bool answerNow = true)
        {
            openSetup();
            AddStep("generate timing with no file", () =>
            {
                importer.Lyrics = null;
                importer.Gate = answerNow ? null : new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                notifications.Posted.Clear();
                button("Generate timing").Action!();
            });
            AddUntilStep("the aligner was asked", () => importer.Lyrics != null);
        }

        private void shift(string text)
        {
            shiftBox().Current.Value = text;
            button("Shift timings").Action!();
        }

        private FormButton button(string text) => Editor.ChildrenOfType<TypeBeatSetupSection>().Single().ChildrenOfType<FormButton>().Single(b => b.ButtonText.ToString() == text);

        private FormNumberBox shiftBox() => Editor.ChildrenOfType<FormNumberBox>().Single(b => b.Caption.ToString() == "Shift all timings (ms)");

        private OsuTextBox firstRow() => Editor.ChildrenOfType<LineListPanel.LineRow>().Single(r => r.HitObject == TypeBeatEditorOperations.OrderedLines(EditorBeatmap)[0]).TextBox;

        private ProgressNotification progress() => notifications.Posted.OfType<ProgressNotification>().Single();

        private double[] starts() => lines().SelectMany(l => l.Units.Select(u => u.StartTime)).ToArray();

        private List<LyricLine> lines() => TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(h => h.Line).ToList();

        /// <summary>An aligner that moves every word of the lyrics it is given 300 ms later.</summary>
        private class StubImporter : ILyricMapImporter
        {
            public volatile string? Lyrics;
            public volatile bool RequireAligner;

            /// <summary>Holds the answer back until it is set, when there is one.</summary>
            public TaskCompletionSource? Gate;

            public (string Artist, string Title) GuessArtistTitle(string audioPath, string? lyricsPath, BeatmapLanguage language) => ("A", "T");

            public Task<LyricImportResult> BuildOszAsync(string audioPath, string? lyricsPath, string artist, string title, Action<string> progress, CancellationToken token,
                                                         bool useAutomaticAlignment, IReadOnlyList<BeatmapLanguage> languages,
                                                         AlignerVocalMode vocalMode = AlignerVocalMode.Aligned, bool useServerAligner = false, bool isolateVocals = false)
                => throw new NotSupportedException();

            public async Task<(LyricImportResult Result, string? TimingJson)> ProduceTimingJsonAsync(string audioPath, string lyricsContent, string artist, string title, Action<string> progress,
                                                                                                  CancellationToken token, bool useAutomaticAlignment = true, string? language = null,
                                                                                                  AlignerVocalMode vocalMode = AlignerVocalMode.Aligned, bool allowLineFallback = true,
                                                                                                  bool requireAligner = false)
            {
                RequireAligner = requireAligner;
                Lyrics = lyricsContent;

                if (Gate != null)
                    await Gate.Task.ConfigureAwait(false);

                var times = new Dictionary<string, (double, double)>
                {
                    ["hello"] = (1000, 1500), ["world"] = (1500, 2000), ["second"] = (3000, 3600), ["line"] = (3600, 4100), ["oh"] = (4200, 4400),
                };
                var lines = new JsonArray();

                foreach (string row in lyricsContent.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    string text = row[(row.IndexOf(']') + 1)..];
                    var words = new JsonArray();

                    foreach (string written in text.Split(' '))
                    {
                        var (start, end) = times[written.Trim('(', ')')];
                        words.Add(new JsonObject { ["text"] = written.Trim('(', ')'), ["start_ms"] = start + 300, ["end_ms"] = end + 300 });
                    }

                    lines.Add(new JsonObject { ["text"] = text, ["start_ms"] = words[0]!["start_ms"]!.DeepClone(), ["end_ms"] = words[^1]!["end_ms"]!.DeepClone(), ["words"] = words });
                }

                return (LyricImportResult.Ok(string.Empty), new JsonObject { ["version"] = 2, ["song_end_ms"] = 20000, ["lines"] = lines }.ToJsonString());
            }

            public Bindable<bool>? ServerAlignerPreference => null;

            public Bindable<bool>? IsolateVocalsPreference => null;
        }

        private class RecordingNotificationOverlay : INotificationOverlay
        {
            public readonly List<Notification> Posted = new List<Notification>();

            public void Post(Notification notification) => Posted.Add(notification);

            public void Hide()
            {
            }

            public IBindable<int> UnreadCount { get; } = new Bindable<int>();

            public IEnumerable<Notification> AllNotifications => Posted;
        }
    }
}

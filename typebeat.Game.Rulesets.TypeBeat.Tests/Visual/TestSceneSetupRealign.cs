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
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Song setup's Generate timing with no lyrics file chosen runs the aligner on the map's own lyrics, and asks for an
    /// aligner that really ran rather than the map's own line stamps back.
    /// </summary>
    public partial class TestSceneSetupRealign : EditorTestScene
    {
        private readonly StubImporter importer = new StubImporter();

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
            AddStep("open setup", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddUntilStep("setup ready", () => Editor.ChildrenOfType<TypeBeatSetupSection>().Any());
            AddStep("generate timing with no file", () => Editor.ChildrenOfType<TypeBeatSetupSection>().Single()
                                                                  .ChildrenOfType<FormButton>().Single(b => b.ButtonText.ToString() == "Generate timing").Action!());

            AddUntilStep("the aligner was asked", () => importer.Lyrics != null);
            AddAssert("with the map's lyrics, stamped, the backing word in brackets", () => importer.Lyrics == "[00:01.00]hello world\n[00:03.00]second line (oh)\n");
            AddAssert("and only an aligner that ran will do", () => importer.RequireAligner);

            AddUntilStep("every word moved by the aligner's 300 ms", () => lines().SelectMany(l => l.Units.Select(u => u.StartTime)).SequenceEqual(new[] { 1300d, 1800, 3300, 3900 }));
            AddAssert("the backing word too", () => lines()[1].BackingVocals.Single() == new BackingVocal("oh", 4500, 4700));
            AddAssert("and nothing else", () => lines().Select(l => l.RawText).SequenceEqual(new[] { "hello world", "second line" }));

            AddStep("undo", () => Editor.Undo());
            AddUntilStep("one step back to the old times", () => lines()[0].Units[0].StartTime == 1000);
        }

        private List<LyricLine> lines() => TypeBeatEditorOperations.OrderedLines(EditorBeatmap).Select(h => h.Line).ToList();

        /// <summary>An aligner that moves every word of the lyrics it is given 300 ms later.</summary>
        private class StubImporter : ILyricMapImporter
        {
            public volatile string? Lyrics;
            public volatile bool RequireAligner;

            public (string Artist, string Title) GuessArtistTitle(string audioPath) => ("A", "T");

            public Task<LyricImportResult> BuildOszAsync(string audioPath, string? lyricsPath, string artist, string title, Action<string> progress, CancellationToken token,
                                                         bool useAutomaticAlignment, IReadOnlyList<BeatmapLanguage> languages,
                                                         AlignerVocalMode vocalMode = AlignerVocalMode.Aligned, bool useServerAligner = false, bool isolateVocals = false)
                => throw new NotSupportedException();

            public Task<(LyricImportResult Result, string? TimingJson)> ProduceTimingJsonAsync(string audioPath, string lyricsContent, string artist, string title, Action<string> progress,
                                                                                            CancellationToken token, bool useAutomaticAlignment = true, string? language = null,
                                                                                            AlignerVocalMode vocalMode = AlignerVocalMode.Aligned, bool allowLineFallback = true,
                                                                                            bool requireAligner = false)
            {
                RequireAligner = requireAligner;
                Lyrics = lyricsContent;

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

                return Task.FromResult((LyricImportResult.Ok(string.Empty), (string?)new JsonObject { ["version"] = 2, ["song_end_ms"] = 20000, ["lines"] = lines }.ToJsonString()));
            }

            public Bindable<bool>? ServerAlignerPreference => null;

            public Bindable<bool>? IsolateVocalsPreference => null;
        }
    }
}

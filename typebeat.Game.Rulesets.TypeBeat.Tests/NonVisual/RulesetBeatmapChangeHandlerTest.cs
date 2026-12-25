// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using osu.Framework.Graphics;
using typebeat.Game.Beatmaps;
using typebeat.Game.IO;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Edit.Review;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.Edit;
using Decoder = typebeat.Game.Beatmaps.Formats.Decoder;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Putting an encoded state back onto the editor's map (<see cref="RulesetBeatmapChangeHandler.ApplyState"/>), which undo
    /// and the edits a review held (backlog 557) both do: everything the native encoder writes comes back, so held edits come
    /// back exactly as they were held, while the files that are saved the moment they change are left as the editor has them.
    /// </summary>
    [TestFixture]
    public class RulesetBeatmapChangeHandlerTest
    {
        [SetUp]
        public void SetUp() => LyricBeatmapDecoder.Register();

        [Test]
        public void HeldEditsComeBackExactlyAsTheyWereHeld()
        {
            var edited = loadSaved();

            edited.Metadata.Tags = @"new tags here";
            edited.Metadata.Source = @"a game";
            edited.BeatmapInfo.DifficultyName = @"Insane";
            edited.Metadata.LyricFont = @"Noto Serif";
            edited.Metadata.LyricFontFile = @"lyricfont.ttf";
            edited.Metadata.Languages = new[] { BeatmapLanguage.Japanese, BeatmapLanguage.English };
            edited.Metadata.ArtistUnicode = @"アーティスト";
            edited.BeatmapInfo.BeatDivisor = 8;
            edited.PreviewTime.Value = 1234;
            edited.IntroBeatdrop.Value = 2500;
            edited.FreestyleColour.Value = Colour4.Red;
            TypeBeatEditorOperations.SetLineText(edited, lineAt(edited, 0), @"alpha gamma");

            string held = encode(edited);

            var reopened = loadSaved();
            RulesetBeatmapChangeHandler.ApplyState(reopened, bytes(held), withEditorSettings: true);

            Assert.That(encode(reopened), Is.EqualTo(held));
        }

        [Test]
        public void UndoPutsBackWhatTheMapSaysAndLeavesTheGridAndSavedFilesAlone()
        {
            var editorBeatmap = loadSaved();
            var changeHandler = new RulesetBeatmapChangeHandler(editorBeatmap, new TypeBeatRuleset());

            editorBeatmap.SaveState();

            // None is a change of the map: the grid is the mapper's view of it, and the gain and the files are saved the moment they change.
            editorBeatmap.BeatmapInfo.BeatDivisor = 8;
            editorBeatmap.Metadata.AudioGain = 0.5;
            editorBeatmap.Metadata.AudioFile = @"new.mp3";
            editorBeatmap.Metadata.BackgroundFile = @"new.jpg";

            editorBeatmap.BeginChange();
            editorBeatmap.Metadata.Tags = @"new tags here";
            editorBeatmap.Metadata.Source = @"a game";
            editorBeatmap.BeatmapInfo.DifficultyName = @"Insane";
            editorBeatmap.Metadata.LyricFont = @"Noto Serif";
            editorBeatmap.EndChange();

            changeHandler.RestoreState(-1);

            Assert.Multiple(() =>
            {
                Assert.That(editorBeatmap.Metadata.Tags, Is.EqualTo(@"old tags"));
                Assert.That(editorBeatmap.Metadata.Source, Is.EqualTo(@"a song"));
                Assert.That(editorBeatmap.BeatmapInfo.DifficultyName, Is.EqualTo(@"Normal"));
                Assert.That(editorBeatmap.Metadata.LyricFont, Is.Empty);

                Assert.That(editorBeatmap.BeatmapInfo.BeatDivisor, Is.EqualTo(8), "the grid stays");
                Assert.That(editorBeatmap.Metadata.AudioGain, Is.EqualTo(0.5), "the gain stays");
                Assert.That(editorBeatmap.Metadata.AudioFile, Is.EqualTo(@"new.mp3"), "the audio stays");
                Assert.That(editorBeatmap.Metadata.BackgroundFile, Is.EqualTo(@"new.jpg"), "the background stays");
            });

            changeHandler.RestoreState(1);

            Assert.Multiple(() =>
            {
                Assert.That(editorBeatmap.Metadata.Tags, Is.EqualTo(@"new tags here"));
                Assert.That(editorBeatmap.Metadata.Source, Is.EqualTo(@"a game"));
                Assert.That(editorBeatmap.BeatmapInfo.DifficultyName, Is.EqualTo(@"Insane"));
                Assert.That(editorBeatmap.Metadata.LyricFont, Is.EqualTo(@"Noto Serif"));
            });
        }

        [Test]
        public void UndoTakesBackTheNoteOfWhatWasDone()
        {
            var editorBeatmap = loadSaved();
            editorBeatmap.KeepsReviewEdits = true;

            var changeHandler = new RulesetBeatmapChangeHandler(editorBeatmap, new TypeBeatRuleset());

            editorBeatmap.SaveState();
            TypeBeatEditorOperations.ShiftAllTimes(editorBeatmap, 50);

            string noted = editorBeatmap.ReviewEdits;
            Assert.That(ReviewEditLog.Read(noted), Is.EqualTo(new[] { new ReviewOffset(50) }));

            changeHandler.RestoreState(-1);

            Assert.That(lineAt(editorBeatmap, 0).StartTime, Is.EqualTo(1000));
            Assert.That(editorBeatmap.ReviewEdits, Is.Null);

            changeHandler.RestoreState(1);

            Assert.That(lineAt(editorBeatmap, 0).StartTime, Is.EqualTo(1050));
            Assert.That(editorBeatmap.ReviewEdits, Is.EqualTo(noted));
        }

        [Test]
        public void ABookmarkIsUndoneAndRedone()
        {
            var editorBeatmap = loadSaved();
            var changeHandler = new RulesetBeatmapChangeHandler(editorBeatmap, new TypeBeatRuleset());

            editorBeatmap.SaveState();
            editorBeatmap.Bookmarks.Add(1500);
            editorBeatmap.Bookmarks.Add(2500);

            changeHandler.RestoreState(-1);
            Assert.That(editorBeatmap.Bookmarks, Is.EqualTo(new[] { 1500 }));

            changeHandler.RestoreState(-1);
            Assert.That(editorBeatmap.Bookmarks, Is.Empty);

            changeHandler.RestoreState(1);
            changeHandler.RestoreState(1);
            Assert.That(editorBeatmap.Bookmarks, Is.EqualTo(new[] { 1500, 2500 }));
        }

        [Test]
        public void TheChartOfAnotherVersionLeavesTheBookmarks()
        {
            string version = encode(loadSaved());

            var editorBeatmap = loadSaved();
            editorBeatmap.Bookmarks.Add(1500);

            Assert.That(RulesetBeatmapChangeHandler.HasChart(new TypeBeatRuleset(), editorBeatmap, bytes(version)), Is.True, "a bookmark is no change of the chart");

            RulesetBeatmapChangeHandler.ApplyState(editorBeatmap, bytes(version), chartOnly: true);
            Assert.That(editorBeatmap.Bookmarks, Is.EqualTo(new[] { 1500 }));
        }

        /// <summary>
        /// The test map as an editor opens it from its saved file.
        /// </summary>
        private static EditorBeatmap loadSaved()
        {
            var beatmap = new Beatmap();
            beatmap.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
            beatmap.BeatmapInfo.DifficultyName = @"Normal";
            beatmap.BeatmapInfo.BeatDivisor = 4;
            beatmap.Metadata.Artist = @"Op";
            beatmap.Metadata.Title = @"Test";
            beatmap.Metadata.Author.Username = @"mapper";
            beatmap.Metadata.AudioFile = @"audio.mp3";
            beatmap.Metadata.BackgroundFile = @"bg.jpg";
            beatmap.Metadata.Tags = @"old tags";
            beatmap.Metadata.Source = @"a song";
            beatmap.Metadata.Languages = new[] { BeatmapLanguage.English };
            beatmap.Metadata.PreviewTime = 500;

            beatmap.HitObjects.Add(new TypeBeatHitObject
            {
                StartTime = 1000,
                LineIndex = 0,
                Granularity = TimingGranularity.Word,
                Line = new LyricLine
                {
                    RawText = @"alpha beta",
                    StartTime = 1000,
                    EndTime = 3000,
                    SingEndTime = 2800,
                    Units = new[]
                    {
                        new TimedUnit { Text = @"alpha", StartTime = 1000, EndTime = 1800, Source = TimingSource.Explicit },
                        new TimedUnit { Text = @"beta", StartTime = 1900, EndTime = 2800, Source = TimingSource.Explicit },
                    },
                },
            });

            var sb = new StringBuilder();

            using (var sw = new StringWriter(sb))
                TypeBeatBeatmapEncoder.Encode(beatmap, sw);

            using (var stream = new MemoryStream(bytes(sb.ToString())))
            using (var reader = new LineBufferedReader(stream))
            {
                var decoded = Decoder.GetDecoder<Beatmap>(reader).Decode(reader);
                decoded.BeatmapInfo.Ruleset = new TypeBeatRuleset().RulesetInfo;
                return new EditorBeatmap(decoded);
            }
        }

        private static string encode(EditorBeatmap editorBeatmap)
        {
            using (var stream = new MemoryStream())
            {
                RulesetBeatmapChangeHandler.WriteState(new TypeBeatRuleset(), editorBeatmap, stream);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private static byte[] bytes(string text) => new UTF8Encoding(false).GetBytes(text);

        private static TypeBeatHitObject lineAt(EditorBeatmap editorBeatmap, int index)
            => editorBeatmap.HitObjects.OfType<TypeBeatHitObject>().OrderBy(h => h.LineIndex).ElementAt(index);
    }
}

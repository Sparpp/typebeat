// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Localisation;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Localisation;
using typebeat.Game.Overlays.Dialog;
using typebeat.Game.Resources.Localisation.Web;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Screens.Edit.Setup;
using typebeat.Game.Storyboards;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Opening another screen on top of the editor (a test play, a submission the website refuses) and coming back must
    /// leave the editor on the one copy of the set it saves from. With two copies, a setup change made to every difficulty
    /// went to one and the editor's own save wrote the other's old file hashes back: the other difficulties then opened
    /// empty, and saving an empty one replaced its real file.
    /// </summary>
    public partial class TestSceneEditorReturnSiblingSaves : EditorTestScene
    {
        private const double beatdrop = 4321;
        private const int online_id = 987;

        [Resolved]
        private BeatmapManager manager { get; set; } = null!;

        [Resolved]
        private RealmAccess database { get; set; } = null!;

        /// <summary>Every difficulty of the fixture, the opened one first.</summary>
        private Guid[] ids = Array.Empty<Guid>();

        protected override bool IsolateSavingFromDatabase => false;
        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        /// <summary>Three difficulties whose files all state an intro beatdrop, which an empty map has none of.</summary>
        protected override WorkingBeatmap CreateWorkingBeatmap(IBeatmap beatmap, Storyboard? storyboard = null)
        {
            var ruleset = database.Run(r => r.Find<RulesetInfo>("typebeat")!.Detach());
            var first = manager.CreateNew(ruleset, API.LocalUser.Value);
            Guid firstId = first.BeatmapInfo.ID;

            manager.Save(first.BeatmapInfo, new TypeBeatBeatmap { BeatmapInfo = first.BeatmapInfo, IntroBeatdropTime = beatdrop });

            var setOrder = new List<Guid> { firstId };

            for (int i = 0; i < 2; i++)
                setOrder.Add(manager.CopyExistingDifficulty(reload(firstId).BeatmapSetInfo, reload(firstId)).BeatmapInfo.ID);

            ids = setOrder.ToArray();
            return reload(firstId);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SyncingMetadataKeepsEveryDifficulty(bool leaveFirst)
        {
            showSetup();
            if (leaveFirst) leaveAndReturn();

            AddStep("change the title and sync", () => sync("Synced"));
            assertEveryDifficulty("has its file and the title", b => b.Metadata.Title == "Synced");
            AddAssert("every file kept its content", () => ids.All(id => reload(id).Beatmap.IntroBeatdropTime == beatdrop));
        }

        [Test]
        public void SyncingMetadataReachesTheCreator()
        {
            showSetup();
            AddStep("correct the creator and sync", () =>
            {
                Editor.ChildrenOfType<MetadataSection>().Single().ChildrenOfType<FormTextBox>().Single(b => b.Caption.ToString() == "Creator").Current.Value = "rightname";
                sync("Synced");
            });
            assertEveryDifficulty("has the creator", b => b.Metadata.Author.Username == "rightname");
        }

        [Test]
        public void SyncingMetadataReachesTheLanguages()
        {
            showSetup();
            AddStep("choose two languages and sync", () =>
            {
                Editor.ChildrenOfType<MetadataSection>().Single().ChildrenOfType<FormMultiEnumDropdown<BeatmapLanguage>>().Single()
                      .SelectedValues.Value = new[] { BeatmapLanguage.Japanese, BeatmapLanguage.English };
                sync("Synced");
            });
            assertEveryDifficulty("has the languages", b => b.Metadata.Languages.SequenceEqual(new[] { BeatmapLanguage.Japanese, BeatmapLanguage.English }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ChangingTheBackgroundReachesEveryDifficulty(bool leaveFirst)
        {
            showSetup();
            if (leaveFirst) leaveAndReturn();

            AddStep("change the background everywhere", () => withImage(image =>
                Assert.That(Editor.ChildrenOfType<ResourcesSection>().Single().ChangeBackgroundImage(image, true), Is.True)));
            assertEveryDifficulty("has its file and the image", b => b.Metadata.BackgroundFile == "bg.png");
            AddAssert("every file states the image", () => ids.All(id => reload(id).Beatmap.Metadata.BackgroundFile == "bg.png"));
        }

        /// <summary>A save is refused when another difficulty has the name. The stored file still names the old image then.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void AResourceChangeWhoseSaveIsRefusedKeepsTheOldFile(bool everyDifficulty)
        {
            showSetup();
            AddStep("set a background", () => withImage(image => resources().ChangeBackgroundImage(image, everyDifficulty)));
            AddAssert("the stored file names it", () => row(ids[0], b => fileText(b.Hash).Contains("\"bg.png\"")));

            AddStep("take another difficulty's name", () => EditorBeatmap.BeatmapInfo.DifficultyName = row(ids[1], b => b.DifficultyName));
            AddStep("change the background", () => withImage(image => resources().ChangeBackgroundImage(image, everyDifficulty)));

            AddAssert("the save was refused", () => row(ids[0], b => fileText(b.Hash).Contains("\"bg.png\"")));
            AddAssert("the image it names is still there", () => row(ids[0], b => b.BeatmapSet!.GetFile("bg.png") != null));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void TheVocalsGoWithTheLastDifficultyThatPlaysTheirSong(bool everyDifficulty)
        {
            showSetup();
            AddStep("give every difficulty a song", () => withSong(1, song => Assert.That(resources().ChangeAudioTrack(song, true), Is.True)));
            AddStep("add its vocals", () => manager.AddFile(Beatmap.Value.BeatmapSetInfo, new MemoryStream(new byte[] { 1 }), VocalsStem.OGG_FILENAME));

            AddStep("choose the same song again", () => withSong(1, song => Assert.That(resources().ChangeAudioTrack(song, true), Is.True)));
            AddAssert("the vocals are still there", () => storedVocals() == VocalsStem.OGG_FILENAME);

            AddStep("choose another song", () => withSong(2, song => Assert.That(resources().ChangeAudioTrack(song, everyDifficulty), Is.True)));
            AddAssert(everyDifficulty ? "they went with their song" : "they stay for the others", () => storedVocals() == (everyDifficulty ? null : VocalsStem.OGG_FILENAME));
        }

        /// <summary>The importer stored the name as typed in both fields. The romanised box only takes ASCII and dropped the other letters.</summary>
        [TestCase("Beyonc\u00E9", "Beyonce")]
        [TestCase("\u591C\u306B\u99C6\u3051\u308B", "")]
        public void ANameThatIsNotAsciiSurvivesAnotherChangeInSetup(string name, string shown)
        {
            AddStep("name the song", () => EditorBeatmap.Metadata.Title = EditorBeatmap.Metadata.TitleUnicode = EditorBeatmap.Metadata.Artist = EditorBeatmap.Metadata.ArtistUnicode = name);
            showSetup();
            AddAssert("the romanised box shows what it can", () => metadataBox(EditorSetupStrings.RomanisedTitle).Current.Value == shown);

            AddStep("change the tags", () => metadataBox(BeatmapsetsStrings.ShowInfoMapperTags).Current.Value = "tag");
            AddAssert("the tags changed", () => EditorBeatmap.Metadata.Tags == "tag");
            AddAssert("the title kept every letter", () => EditorBeatmap.Metadata.Title == name && EditorBeatmap.Metadata.TitleUnicode == name);
            AddAssert("and the artist", () => EditorBeatmap.Metadata.Artist == name && EditorBeatmap.Metadata.ArtistUnicode == name);

            AddStep("type a romanised title", () => metadataBox(EditorSetupStrings.RomanisedTitle).Current.Value = "Typed");
            AddAssert("it is stored", () => EditorBeatmap.Metadata.Title == "Typed" && EditorBeatmap.Metadata.TitleUnicode == name);
        }

        /// <summary>The romanised box followed the original only up to the first letter that is not ASCII, and kept what it had by then.</summary>
        [Test]
        public void ATypedNameIsRomanisedAsAWhole()
        {
            AddStep("name it as an import did", () => EditorBeatmap.Metadata.Artist = EditorBeatmap.Metadata.ArtistUnicode = "Beyonc\u00E9");
            showSetup();

            typeArtist("Beyonce");
            assertArtist("a name corrected to ASCII is stored so", "Beyonce");
            typeArtist("B", "Beyonc", "Beyonc\u00E9");
            assertArtist("the accent is dropped", "Beyonce");
            typeArtist("Beyonc\u00E9 X");
            assertArtist("the box follows", "Beyonce X");
            typeArtist("\u591C", "\u591C\u306B");
            assertArtist("a name in another script is stored whole", "\u591C\u306B");

            AddStep("romanise it", () => metadataBox(EditorSetupStrings.RomanisedArtist).Current.Value = "Yoru ni");
            typeArtist("\u591C\u306B\u99C6");
            assertArtist("a typed romanisation stays", "Yoru ni");

            void typeArtist(params string[] texts) => AddStep($"type {texts[^1]}", () =>
            {
                foreach (string text in texts)
                    metadataBox(EditorSetupStrings.Artist).Current.Value = text;
            });

            void assertArtist(string description, string expected) => AddAssert(description, () => EditorBeatmap.Metadata.Artist, () => Is.EqualTo(expected));
        }

        [Test]
        public void TheOnlineIdOfARefusedSubmissionSurvivesTheNextSave()
        {
            leaveAndReturn(() => database.Write(r => r.Find<BeatmapInfo>(ids[0])!.BeatmapSet!.OnlineID = online_id));

            AddStep("save", () => Assert.That(Editor.Save(), Is.True));
            AddAssert("the set kept its online ID", () => row(ids[0], b => b.BeatmapSet!.OnlineID) == online_id);
        }

        /// <summary>
        /// A submission can have reached the website although it looked failed here. A lookup then links the difficulties while the
        /// submission screen is open.
        /// </summary>
        [Test]
        public void TheOnlineIdsOfTheDifficultiesSurviveTheNextSave()
        {
            leaveAndReturn(() => database.Write(r =>
            {
                r.Find<BeatmapInfo>(ids[0])!.OnlineID = 555;
                r.Find<BeatmapInfo>(ids[0])!.OnlineMD5Hash = "online";
                r.Find<BeatmapInfo>(ids[1])!.OnlineID = 556;
            }));

            AddStep("save", () => Assert.That(Editor.Save(), Is.True));
            AddAssert("the difficulties kept their online IDs", () => ids.Select(id => row(id, b => b.OnlineID)), () => Is.EqualTo(new[] { 555, 556, -1 }));
            AddAssert("and what was online", () => row(ids[0], b => b.OnlineMD5Hash), () => Is.EqualTo("online"));
        }

        /// <summary>The difficulty switched to is picked from the set the changes were made in, and saving it writes the whole set.</summary>
        [Test]
        public void ADiscardedTitleStaysDiscarded()
        {
            string title = string.Empty;

            AddStep("change the title", () =>
            {
                title = row(ids[0], b => b.Metadata.Title);
                EditorBeatmap.BeginChange();
                EditorBeatmap.Metadata.Title = "discarded";
                EditorBeatmap.EndChange();
            });
            AddStep("switch to another difficulty", () => Editor.SwitchToDifficulty(Beatmap.Value.BeatmapSetInfo.Beatmaps.Single(b => b.ID == ids[1])));
            AddUntilStep("asked first", () => DialogOverlay.CurrentDialog is PromptForSaveDialog);
            AddStep("forget the changes", () => ((PopupDialog)DialogOverlay.CurrentDialog!).PerformAction<PopupDialogDangerousButton>());
            AddUntilStep("the other one is open", () => Editor?.ReadyForUse == true && Editor.IsCurrentScreen() && EditorBeatmap.BeatmapInfo.ID == ids[1]);

            AddStep("save", () => Assert.That(Editor.Save(), Is.True));
            AddAssert("the title is the old one", () => row(ids[0], b => b.Metadata.Title), () => Is.EqualTo(title));
        }

        /// <summary>A map broken before the fix: a row with a hash no file of its set has opens empty.</summary>
        [Test]
        public void ADifficultyWithoutItsFileCannotReplaceAnother()
        {
            int files = 0;

            AddStep("break a difficulty", () => database.Write(r =>
            {
                var broken = r.Find<BeatmapInfo>(ids[1])!;
                broken.Hash = broken.MD5Hash = "0000";
                files = broken.BeatmapSet!.Files.Count;
            }));

            AddStep("saving it is refused", () =>
            {
                var broken = reload(ids[1]);
                Assert.That(broken.Beatmap.IntroBeatdropTime, Is.Null, "it did not open empty");
                Assert.Throws<InvalidOperationException>(() => manager.Save(broken.BeatmapInfo, broken.GetPlayableBeatmap(broken.BeatmapInfo.Ruleset)));
            });

            AddAssert("its file is untouched", () => row(ids[1], b => b.BeatmapSet!.Files.Count == files
                                                                         && b.BeatmapSet.Files.Count(f => f.Filename.EndsWith(".osu", StringComparison.Ordinal)) == ids.Length
                                                                         && b.BeatmapSet.Files.Where(f => f.Filename.EndsWith(".osu", StringComparison.Ordinal)).All(f => fileText(f.File.Hash).Contains("4321"))));
        }

        private void showSetup()
        {
            AddStep("open setup", () => Editor.Mode.Value = EditorScreenMode.SongSetup);
            AddUntilStep("sections ready", () => Editor.ChildrenOfType<MetadataSection>().Any() && Editor.ChildrenOfType<ResourcesSection>().Any());
        }

        private void leaveAndReturn(Action? whileAway = null)
        {
            TestScreen screen = null!;

            AddStep("open another screen", () => Editor.Push(screen = new TestScreen()));
            AddUntilStep("it is open", () => screen.IsCurrentScreen());
            if (whileAway != null) AddStep("change the database", whileAway);
            AddStep("go back", () => screen.Exit());
            AddUntilStep("back in the editor", () => Editor.IsCurrentScreen());
        }

        private ResourcesSection resources() => Editor.ChildrenOfType<ResourcesSection>().Single();

        private FormTextBox metadataBox(LocalisableString caption)
            => Editor.ChildrenOfType<MetadataSection>().Single().ChildrenOfType<FormTextBox>().Single(b => b.Caption.Equals(caption));

        private string? storedVocals() => row(ids[0], b => VocalsStem.FilenameIn(b.BeatmapSet!));

        private void sync(string title)
        {
            var section = Editor.ChildrenOfType<MetadataSection>().Single();
            section.ChildrenOfType<FormTextBox>().Single(b => b.Caption.ToString() == "Title").Current.Value = title;

            // What the confirmation dialog runs.
            typeof(MetadataSection).GetMethod("syncMetadataToAllOtherDifficulties", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(section, null);
        }

        private void assertEveryDifficulty(string description, Func<BeatmapInfo, bool> check)
            => AddAssert($"every difficulty {description}", () => ids.All(id => row(id, b => b.File != null && check(b))));

        // Read on the managed row: a detached set carries no files to resolve against.
        private T row<T>(Guid id, Func<BeatmapInfo, T> read) => database.Run(r => read(r.Find<BeatmapInfo>(id)!));

        private string fileText(string hash)
        {
            using var reader = new StreamReader(LocalStorage.GetStream(Path.Combine("files", hash[..1], hash[..2], hash)));
            return reader.ReadToEnd();
        }

        private static void withImage(Action<FileInfo> action)
        {
            string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.png");
            File.WriteAllBytes(path, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="));

            try
            {
                action(new FileInfo(path));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>A tenth of a second of 16 bit mono WAV, silent but for <paramref name="sample"/>, which tells songs apart.</summary>
        private static void withSong(byte sample, Action<FileInfo> action)
        {
            string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.wav");
            const int rate = 8000, bytes = rate / 5;

            using (var writer = new BinaryWriter(File.Create(path)))
            {
                writer.Write("RIFF"u8);
                writer.Write(36 + bytes);
                writer.Write("WAVEfmt "u8);
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)1);
                writer.Write(rate);
                writer.Write(rate * 2);
                writer.Write((short)2);
                writer.Write((short)16);
                writer.Write("data"u8);
                writer.Write(bytes);
                writer.Write(sample);
                writer.Write(new byte[bytes - 1]);
            }

            try
            {
                action(new FileInfo(path));
            }
            finally
            {
                File.Delete(path);
            }
        }

        private WorkingBeatmap reload(Guid id)
        {
            var info = database.Run(r => r.Find<BeatmapInfo>(id)!.Detach());
            ((IWorkingBeatmapCache)manager).Invalidate(info.BeatmapSet!);
            return manager.GetWorkingBeatmap(info);
        }

        private partial class TestScreen : OsuScreen
        {
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Net;
using NUnit.Framework;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Database;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Rulesets;
using typebeat.Game.Screens.Edit;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// "Edit externally" through the whole game: the map's files in a folder, whatever was changed there back in the editor
    /// afterwards, and an uploaded map still the same map online (the import asks the server, which knows it by its file name).
    /// </summary>
    public partial class TestSceneEditExternally : OsuGameTestScene
    {
        private const int set_id = 7401;
        private const int beatmap_id = 7411;

        private Editor? editor => Game.ScreenStack.CurrentScreen as Editor;

        private ExternalEditScreen? external => Game.ScreenStack.CurrentScreen as ExternalEditScreen;

        private string mapFile => Directory.GetFiles(external!.EditOperation!.MountedPath, "*.osu").Single();

        private string uploadedFile = string.Empty;

        [Test]
        public void TestWhatChangedInTheFolderIsInTheEditor()
        {
            openUploadedMap();
            mount();

            AddStep("change the tags and add a file", () =>
            {
                string text = File.ReadAllText(mapFile);
                Assert.That(text, Does.Contain("Tags:"));
                File.WriteAllText(mapFile, string.Join('\n', text.Split('\n').Select(l => l.StartsWith("Tags:", StringComparison.Ordinal) ? "Tags:from outside" : l)));
                File.WriteAllText(Path.Combine(external!.EditOperation!.MountedPath, "notes.txt"), "hello");
            });

            string folder = string.Empty;
            AddStep("finish", () =>
            {
                folder = external!.EditOperation!.MountedPath;
                button("finish").TriggerClick();
            });

            AddUntilStep("back in the editor", () => editor?.ReadyForUse == true);
            AddAssert("with the new tags", () => Game.Beatmap.Value.Metadata.Tags, () => Is.EqualTo("from outside"));
            AddAssert("and the new file", () => Game.Beatmap.Value.BeatmapSetInfo.GetFile("notes.txt"), () => Is.Not.Null);
            AddAssert("still the same map online", () => (Game.Beatmap.Value.BeatmapSetInfo.OnlineID, Game.Beatmap.Value.BeatmapInfo.OnlineID), () => Is.EqualTo((set_id, beatmap_id)));
            AddAssert("to be uploaded again", () => Game.Beatmap.Value.BeatmapInfo.Status, () => Is.EqualTo(BeatmapOnlineStatus.LocallyModified));
            AddAssert("the only copy", () => Game.Realm.Run(r => r.All<BeatmapSetInfo>().AsEnumerable().Count(s => !s.DeletePending && !s.Protected)), () => Is.EqualTo(1));
            AddAssert("the folder is gone", () => !Directory.Exists(folder));
        }

        [Test]
        public void TestNothingChangedIsTheSameMap()
        {
            Guid id = Guid.Empty;

            openUploadedMap();
            AddStep("note the map", () => id = Game.Beatmap.Value.BeatmapSetInfo.ID);
            mount();
            AddStep("finish", () => button("finish").TriggerClick());
            AddUntilStep("back in the editor", () => editor?.ReadyForUse == true);
            AddAssert("the same one", () => Game.Beatmap.Value.BeatmapSetInfo.ID, () => Is.EqualTo(id));
            AddAssert("still online", () => Game.Beatmap.Value.BeatmapInfo.OnlineID, () => Is.EqualTo(beatmap_id));
        }

        /// <summary>The server does not know the edited chart by its checksum, nor the renamed one by its file name.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void TestARenamedMapKeepsItsPlaceOnline(bool newDifficultyUnderTheOldName)
        {
            openUploadedMap(renamed: true);
            mount();

            AddStep("change the tags", () =>
            {
                string file = mapFile;
                string text = File.ReadAllText(file);
                File.WriteAllText(file, string.Join('\n', text.Split('\n').Select(l => l.StartsWith("Tags:", StringComparison.Ordinal) ? "Tags:from outside" : l)));

                if (newDifficultyUnderTheOldName)
                {
                    File.WriteAllText(Path.Combine(external!.EditOperation!.MountedPath, uploadedFile), string.Join('\n', text.Split('\n').Select(l =>
                        l.StartsWith("Version:", StringComparison.Ordinal) ? "Version:new"
                        : l.StartsWith("BeatmapID:", StringComparison.Ordinal) ? "BeatmapID:0"
                        : l)));
                }
            });
            AddStep("finish", () => button("finish").TriggerClick());

            AddUntilStep("back in the editor", () => editor?.ReadyForUse == true);
            AddAssert("with the new tags", () => Game.Beatmap.Value.Metadata.Tags, () => Is.EqualTo("from outside"));
            AddAssert("still the same map online", () => (Game.Beatmap.Value.BeatmapSetInfo.OnlineID, Game.Beatmap.Value.BeatmapInfo.OnlineID), () => Is.EqualTo((set_id, beatmap_id)));
            AddAssert("to be uploaded again", () => Game.Beatmap.Value.BeatmapInfo.Status, () => Is.EqualTo(BeatmapOnlineStatus.LocallyModified));

            if (newDifficultyUnderTheOldName)
                AddAssert("the new difficulty is not online", () => Game.Beatmap.Value.BeatmapSetInfo.Beatmaps.Single(b => b.DifficultyName == "new").OnlineID, () => Is.LessThanOrEqualTo(0));
        }

        [Test]
        public void TestAFileThatCannotBeReadLeavesTheMapAsItWas()
        {
            openUploadedMap();
            mount();

            string folder = string.Empty;
            AddStep("delete the map file, and leave other work there", () =>
            {
                folder = external!.EditOperation!.MountedPath;
                File.Delete(mapFile);
                File.WriteAllText(Path.Combine(folder, "notes.txt"), "hello");
            });
            AddStep("finish", () => button("finish").TriggerClick());
            AddUntilStep("back in the editor", () => editor?.ReadyForUse == true);
            AddAssert("the map is as it was", () => Game.Beatmap.Value.BeatmapInfo.OnlineID == beatmap_id && Game.Beatmap.Value.BeatmapInfo.File != null);
            AddAssert("the work is still in the folder", () => File.Exists(Path.Combine(folder, "notes.txt")));
            AddStep("clean up", () => Directory.Delete(folder, true));
        }

        /// <summary>The folder was once named after the map's hash, which made it the temporary folder itself for a map without one.</summary>
        [Test]
        public void TestAMapWithoutAHashGetsAFolderOfItsOwn()
        {
            openUploadedMap(withoutHash: true);
            AddAssert("it has none", () => Game.Beatmap.Value.BeatmapSetInfo.Hash, () => Is.Empty);
            mount();
            AddStep("finish", () => button("finish").TriggerClick());
            AddUntilStep("back in the editor", () => editor?.ReadyForUse == true);
        }

        private void openUploadedMap(bool withoutHash = false, bool renamed = false)
        {
            AddStep("an uploaded map", () =>
            {
                var ruleset = Game.Realm.Run(r => r.Find<RulesetInfo>(new TypeBeatRuleset().RulesetInfo.ShortName)!.Detach());
                var working = Game.BeatmapManager.CreateNew(ruleset, API.LocalUser.Value);
                // A new map has no files until it is saved. An uploaded one's say which map it is.
                working.BeatmapSetInfo.OnlineID = set_id;
                working.BeatmapInfo.OnlineID = working.Beatmap.BeatmapInfo.OnlineID = beatmap_id;
                Game.BeatmapManager.Save(working.BeatmapInfo, working.Beatmap);

                Game.Realm.Write(r =>
                {
                    var set = r.Find<BeatmapSetInfo>(working.BeatmapSetInfo.ID)!;
                    set.OnlineID = set_id;
                    set.Beatmaps[0].OnlineID = beatmap_id;
                    uploadedFile = set.Beatmaps[0].Path!;

                    if (withoutHash)
                        set.Hash = string.Empty;
                });

                // The server knows a difficulty by its checksum, which an edit changes, and then by its file name.
                ((DummyAPIAccess)API).HandleRequest = request =>
                {
                    if (request is not GetBeatmapRequest lookup)
                        return false;

                    if (lookup.Filename == uploadedFile)
                        lookup.TriggerSuccess(new APIBeatmap { OnlineID = beatmap_id, OnlineBeatmapSetID = set_id, Checksum = "0123456789abcdef0123456789abcdef", Status = BeatmapOnlineStatus.Pending });
                    else
                        lookup.TriggerFailure(new APIException("not found", null, HttpStatusCode.NotFound));

                    return true;
                };

                if (renamed)
                {
                    working = Game.BeatmapManager.GetWorkingBeatmap(working.BeatmapInfo, true);
                    working.Metadata.Title = "renamed since";
                    Game.BeatmapManager.Save(working.BeatmapInfo, working.Beatmap);
                }

                Game.Beatmap.Value = Game.BeatmapManager.GetWorkingBeatmap(working.BeatmapInfo, true);
                ((IScreen)Game.ScreenStack.CurrentScreen).Push(new EditorLoader());
            });
            AddUntilStep("the editor is open", () => editor?.ReadyForUse == true);
        }

        private void mount()
        {
            AddStep("press Ctrl+Shift+O", () =>
            {
                InputManager.PressKey(Key.ControlLeft);
                InputManager.PressKey(Key.ShiftLeft);
                InputManager.Key(Key.O);
                InputManager.ReleaseKey(Key.ShiftLeft);
                InputManager.ReleaseKey(Key.ControlLeft);
            });
            AddUntilStep("the files are in a folder", () => external?.EditOperation != null && File.Exists(mapFile));
            AddAssert("one made for them, with nothing else in it", () => Path.GetFileName(external!.EditOperation!.MountedPath).StartsWith("typebeat-edit-", StringComparison.Ordinal)
                                                                           && Directory.GetFiles(external.EditOperation.MountedPath).Length == Game.Beatmap.Value.BeatmapSetInfo.Files.Count);
            AddUntilStep("the buttons can be pressed", () => external.ChildrenOfType<RoundedButton>().Count() == 2 && external.ChildrenOfType<RoundedButton>().All(b => b.Enabled.Value));
        }

        private RoundedButton button(string text) => external.ChildrenOfType<RoundedButton>().Single(b => b.Text.ToString().Contains(text, StringComparison.OrdinalIgnoreCase));
    }
}

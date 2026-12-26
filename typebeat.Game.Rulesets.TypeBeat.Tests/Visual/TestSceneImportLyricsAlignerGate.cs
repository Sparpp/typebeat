// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.Containers;
using typebeat.Game.Graphics.Cursor;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online.API;
using typebeat.Game.Rulesets.TypeBeat.Import;
using typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual;
using typebeat.Game.Screens;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Backlog 409: the import screen's "automatic alignment" choice is greyed out and unticked while
    /// the local auto-aligner is not installed, and hovering it says where to install it, instead of
    /// letting the player press import and only then hit the importer's "not installed" failure.
    /// Backlog 413 adds the server aligner opt-in beside it, which those gates do not apply to.
    /// </summary>
    [TestFixture]
    public partial class TestSceneImportLyricsAlignerGate : ScreenTestScene
    {
        [Cached(typeof(ILocalAlignerManager))]
        private readonly FakeAlignerManager aligner = new FakeAlignerManager();

        [Cached(typeof(ILyricMapImporter))]
        private readonly FakeImporter importer = new FakeImporter();

        private ImportLyricsScreen screen = null!;

        private DummyAPIAccess dummyApi => (DummyAPIAccess)API;

        [SetUpSteps]
        public void SetUpGateSteps()
        {
            AddStep("signed in, nothing remembered", () =>
            {
                dummyApi.SetState(APIState.Online);
                importer.Preference.Value = false;
                importer.IsolatePreference.Value = true;
                importer.CallQueue.Clear();
                importer.Build = null;
                importer.Guess = null;
                aligner.DemucsInstalled = true;
                aligner.DemucsNeedsRepair = false;
            });
        }

        private void loadImportScreen(bool installed, bool needsRepair = false, string? installedVersion = "9", string? shippedVersion = "9")
        {
            AddStep($"aligner installed: {installed}, needs repair: {needsRepair}, v{installedVersion} of v{shippedVersion}", () =>
            {
                aligner.IsInstalled = installed;
                aligner.NeedsRepair = needsRepair;
                aligner.InstalledVersion = installedVersion;
                aligner.ShippedVersion = shippedVersion;
            });
            AddStep("load import screen", () => LoadScreen(screen = new ImportLyricsScreen()));
            AddUntilStep("import screen current", () => screen.IsCurrentScreen());
        }

        [Test]
        public void NotInstalledGreysOutTheChoiceAndSaysWhereToInstall()
        {
            loadImportScreen(installed: false);

            AddAssert("checkbox disabled", () => screen.AutomaticAlignment.Current.Disabled);
            AddAssert("checkbox unticked", () => !screen.AutomaticAlignment.Current.Value);
            AddAssert("tooltip says where to install", () => tooltipOf(screen), () => Does.StartWith(ImportLyricsScreen.ALIGNER_NOT_INSTALLED_TOOLTIP));
            AddAssert("tooltip names the server option", () => tooltipOf(screen), () => Does.EndWith(ImportLyricsScreen.SERVER_ALIGNER_ALTERNATIVE));
            // Clicking a disabled checkbox must not tick it.
            AddStep("hover the checkbox", () => InputManager.MoveMouseTo(screen.AutomaticAlignment));
            AddStep("click the checkbox", () => InputManager.Click(osuTK.Input.MouseButton.Left));
            AddAssert("still unticked", () => !screen.AutomaticAlignment.Current.Value);
        }

        [Test]
        public void InstalledLeavesTheChoiceEnabledWithNoTooltip()
        {
            loadImportScreen(installed: true);

            AddAssert("checkbox enabled", () => !screen.AutomaticAlignment.Current.Disabled);
            AddAssert("no tooltip", () => string.IsNullOrEmpty(tooltipOf(screen)));
            AddStep("tick it", () => screen.AutomaticAlignment.Current.Value = true);
            AddAssert("ticked", () => screen.AutomaticAlignment.Current.Value);
        }

        /// <summary>
        /// Backlog 410: an installed aligner whose version is not the one this build ships is refused
        /// by the importer, older or newer alike, so the choice is greyed out with a tooltip naming
        /// both versions and where to update it.
        /// </summary>
        [TestCase("8", "Your local auto-aligner is out of date (v8, this version of type!beat needs v9). "
                       + "Update it in Settings > Experimental > Lyric timing to use automatic alignment")]
        [TestCase("10", "Your local auto-aligner is from a newer version of type!beat (v10, this version of type!beat needs v9). "
                        + "Reinstall it in Settings > Experimental > Lyric timing to use automatic alignment")]
        public void MismatchedVersionGreysOutTheChoiceAndSaysWhereToUpdate(string? installedVersion, string expectedTooltip)
        {
            loadImportScreen(installed: true, installedVersion: installedVersion, shippedVersion: "9");

            AddAssert("checkbox disabled", () => screen.AutomaticAlignment.Current.Disabled);
            AddAssert("checkbox unticked", () => !screen.AutomaticAlignment.Current.Value);
            AddAssert("tooltip starts with the reason", () => tooltipOf(screen), () => Does.StartWith(expectedTooltip));
            AddAssert("tooltip names both versions and the place to update", () => tooltipOf(screen) == ImportLyricsScreen.AutomaticAlignmentTooltip(expectedTooltip, true));
        }

        /// <summary>The settings open over the screen, which stays the current one, and an install can end long after they closed.</summary>
        [Test]
        public void AnInstallMadeInTheSettingsShowsWithoutLeavingTheScreen()
        {
            AddStep("no Demucs either", () => aligner.DemucsInstalled = false);
            loadImportScreen(installed: false);
            AddAssert("both choices disabled", () => screen.AutomaticAlignment.Current.Disabled && screen.IsolateVocals.Current.Disabled);

            AddStep("both are installed", () => aligner.IsInstalled = aligner.DemucsInstalled = true);
            AddUntilStep("both choices enabled", () => !screen.AutomaticAlignment.Current.Disabled && !screen.IsolateVocals.Current.Disabled);
            AddAssert("no tooltip", () => string.IsNullOrEmpty(tooltipOf(screen)) && string.IsNullOrEmpty(isolateTooltipOf(screen)));

            AddStep("tick it", () => screen.AutomaticAlignment.Current.Value = true);
            AddWaitStep("a while", 20);
            AddAssert("still ticked", () => screen.AutomaticAlignment.Current.Value);
        }

        /// <summary>
        /// The state is re-read when the screen becomes current again, in both directions: a player
        /// who installs and comes back finds the choice enabled, and an aligner that went away while
        /// the screen was covered unticks the choice (and the estimated vocals one that depends on it).
        /// </summary>
        [Test]
        public void ResumingReReadsTheInstall()
        {
            loadImportScreen(installed: false);
            AddAssert("checkbox disabled", () => screen.AutomaticAlignment.Current.Disabled);

            coverAndResume(() => aligner.IsInstalled = true);
            AddAssert("enabled after the install", () => !screen.AutomaticAlignment.Current.Disabled);
            AddAssert("tooltip cleared", () => string.IsNullOrEmpty(tooltipOf(screen)));

            AddStep("tick it", () => screen.AutomaticAlignment.Current.Value = true);

            coverAndResume(() => aligner.IsInstalled = false);
            AddAssert("disabled again", () => screen.AutomaticAlignment.Current.Disabled);
            AddAssert("unticked", () => !screen.AutomaticAlignment.Current.Value);
            AddAssert("estimated vocals off and disabled with it", () => !screen.EstimatedVocals.Current.Value && screen.EstimatedVocals.Current.Disabled);
        }

        // -----------------------------------------------------------------------------------------
        // Backlog 413: the server aligner opt-in
        // -----------------------------------------------------------------------------------------

        /// <summary>A guest sees the choice greyed out, unticked, and told why; their stored choice is not touched.</summary>
        [Test]
        public void AGuestCannotTickTheServerChoice()
        {
            AddStep("signed out, server remembered", () =>
            {
                dummyApi.SetState(APIState.Offline);
                importer.Preference.Value = true;
            });
            loadImportScreen(installed: false);

            AddAssert("server choice disabled", () => screen.ServerAligner.Current.Disabled);
            AddAssert("server choice unticked", () => !screen.ServerAligner.Current.Value);
            AddAssert("tooltip says sign in", () => serverTooltipOf(screen), () => Is.EqualTo(ImportLyricsScreen.SERVER_ALIGNER_SIGN_IN_TOOLTIP));
            AddAssert("automatic alignment stays greyed out", () => screen.AutomaticAlignment.Current.Disabled && !screen.AutomaticAlignment.Current.Value);
            AddAssert("its tooltip tells a guest to sign in for the server", () => tooltipOf(screen),
                () => Does.StartWith(ImportLyricsScreen.ALIGNER_NOT_INSTALLED_TOOLTIP).And.EndWith(ImportLyricsScreen.SERVER_ALIGNER_ALTERNATIVE_GUEST));
            AddAssert("the stored choice is left alone", () => importer.Preference.Value);

            // Signing in on the screen brings the remembered choice back.
            AddStep("sign in", () => dummyApi.SetState(APIState.Online));
            AddUntilStep("server choice ticked again", () => screen.ServerAligner.Current.Value && !screen.ServerAligner.Current.Disabled);
            AddAssert("and automatic alignment with it", () => screen.AutomaticAlignment.Current.Value && !screen.AutomaticAlignment.Current.Disabled);

            AddStep("sign out", () => dummyApi.SetState(APIState.Offline));
            AddUntilStep("greyed out again", () => screen.ServerAligner.Current.Disabled && !screen.ServerAligner.Current.Value);
            AddAssert("automatic alignment greyed out with no local aligner", () => screen.AutomaticAlignment.Current.Disabled && !screen.AutomaticAlignment.Current.Value);
            AddAssert("the stored choice still survives", () => importer.Preference.Value);
        }

        /// <summary>
        /// With no local aligner, ticking the server choice ticks AND enables automatic alignment (the
        /// local gates do not apply to it), estimated vocals become available, and unticking automatic
        /// alignment unticks the server choice. Every player-made change is remembered.
        /// </summary>
        [Test]
        public void TickingTheServerChoiceEnablesAutomaticAlignmentWithoutALocalAligner()
        {
            loadImportScreen(installed: false);
            AddAssert("automatic alignment greyed out", () => screen.AutomaticAlignment.Current.Disabled);

            AddStep("tick the server choice", () => screen.ServerAligner.Current.Value = true);
            AddAssert("automatic alignment ticked and enabled", () => screen.AutomaticAlignment.Current.Value && !screen.AutomaticAlignment.Current.Disabled);
            AddAssert("its tooltip cleared", () => string.IsNullOrEmpty(tooltipOf(screen)));
            AddAssert("estimated vocals available", () => !screen.EstimatedVocals.Current.Disabled);
            AddAssert("remembered", () => importer.Preference.Value);

            AddStep("untick automatic alignment", () => screen.AutomaticAlignment.Current.Value = false);
            AddAssert("server choice unticked", () => !screen.ServerAligner.Current.Value);
            AddAssert("automatic alignment greyed out again", () => screen.AutomaticAlignment.Current.Disabled);
            AddAssert("the untick is remembered", () => !importer.Preference.Value);
        }

        /// <summary>With the local aligner fine, unticking the server choice leaves automatic alignment on, now local.</summary>
        [Test]
        public void UntickingTheServerChoiceKeepsALocalAlignment()
        {
            loadImportScreen(installed: true);

            AddStep("tick the server choice", () => screen.ServerAligner.Current.Value = true);
            AddAssert("automatic alignment ticked", () => screen.AutomaticAlignment.Current.Value);
            AddStep("untick the server choice", () => screen.ServerAligner.Current.Value = false);
            AddAssert("automatic alignment still ticked and enabled", () => screen.AutomaticAlignment.Current.Value && !screen.AutomaticAlignment.Current.Disabled);
        }

        [Test]
        public void TheRememberedChoiceComesBackTicked()
        {
            AddStep("server remembered", () => importer.Preference.Value = true);
            loadImportScreen(installed: false);

            AddAssert("server choice ticked", () => screen.ServerAligner.Current.Value);
            AddAssert("automatic alignment ticked and enabled", () => screen.AutomaticAlignment.Current.Value && !screen.AutomaticAlignment.Current.Disabled);
        }

        /// <summary>The import asks the importer for the server when ticked, even with a working local aligner, and not otherwise.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TheImportAsksForTheServerOnlyWhenTicked(bool ticked)
        {
            loadImportScreen(installed: true);

            AddStep("add audio and choose a language", () =>
            {
                screen.AddFiles(new[] { "Some Artist - A Song.mp3" });
                screen.Languages.Value = new[] { BeatmapLanguage.English };
            });
            AddStep("tick automatic alignment", () => screen.AutomaticAlignment.Current.Value = true);
            AddStep($"server choice: {ticked}", () => screen.ServerAligner.Current.Value = ticked);
            AddStep("import", () => screen.ImportButton.TriggerClick());
            AddUntilStep("importer called", () => importer.Calls.Count, () => Is.EqualTo(1));
            AddAssert("automatic alignment asked for", () => importer.Calls.Single().Automatic);
            AddAssert("server asked for exactly when ticked", () => importer.Calls.Single().Server, () => Is.EqualTo(ticked));
        }

        /// <summary>Most screens end with the form's button. What is said below it comes into sight: what is still missing, the progress, the error.</summary>
        [Test]
        public void WhatIsSaidBelowTheButtonComesIntoSight()
        {
            TaskCompletionSource<LyricImportResult> import = null!;

            AddStep("the importer takes its time", () =>
            {
                import = new TaskCompletionSource<LyricImportResult>();
                importer.Build = (_, _, _) => import.Task;
            });
            loadImportScreen(installed: true);
            AddWaitStep("wait", 5);
            AddAssert("the form begins at its top", () => scroll().Target, () => Is.EqualTo(0));

            AddStep("add audio alone", () => screen.AddFiles(new[] { "Some Artist - A Song.mp3" }));
            AddUntilStep("the missing language can be read", () => isInSight(text("select the song's language to import")));

            AddStep("back to the top", () => scroll().ScrollToStart(false));
            AddStep("choose a language and import", () =>
            {
                screen.Languages.Value = new[] { BeatmapLanguage.English };
                screen.ImportButton.TriggerClick();
            });
            AddUntilStep("the progress is in sight", () => isInSight(screen.ChildrenOfType<ImportProgressDisplay>().Single()));

            AddStep("back to the top", () => scroll().ScrollToStart(false));
            AddStep("the import fails", () => import.SetResult(LyricImportResult.Fail("unreadable")));
            AddUntilStep("the error can be read", () => isInSight(text("unreadable")));

            OsuScrollContainer scroll() => screen.ChildrenOfType<OsuScrollContainer>().First();

            SpriteText? text(string text) => screen.ChildrenOfType<SpriteText>().FirstOrDefault(t => t.Text.ToString().Contains(text));

            bool isInSight(Drawable? drawable)
            {
                if (drawable == null || drawable.DrawHeight == 0)
                    return false;

                var panel = scroll().ScreenSpaceDrawQuad.AABBFloat;
                var shown = drawable.ScreenSpaceDrawQuad.AABBFloat;
                return shown.Top >= panel.Top && shown.Bottom <= panel.Bottom;
            }
        }

        /// <summary>The screen closes when its import is done, so what is dropped on it until then would be gone with it.</summary>
        [Test]
        public void FilesDroppedWhileAnImportRunsAreIgnored()
        {
            TaskCompletionSource<LyricImportResult> import = null!;

            AddStep("the importer takes its time", () =>
            {
                import = new TaskCompletionSource<LyricImportResult>();
                importer.Build = (_, _, _) => import.Task;
            });
            loadImportScreen(installed: true);
            startImport(AlignerVocalMode.Aligned);

            AddStep("drop another song with its lyrics", () => screen.AddFiles(new[] { "Another - Song.mp3", "Another - Song.lrc" }));
            AddWaitStep("wait", 5);
            AddAssert("the slots show the running import", () => shows("Some Artist - A Song.mp3") && !shows("Another - Song.mp3") && !shows("Another - Song.lrc"));

            AddStep("the import fails", () => import.SetResult(LyricImportResult.Fail("stub")));
            AddUntilStep("wait for it to end", () => screen.ImportButton.Enabled.Value);
            AddStep("drop them again", () => screen.AddFiles(new[] { "Another - Song.mp3", "Another - Song.lrc" }));
            AddAssert("they are taken", () => shows("Another - Song.mp3") && shows("Another - Song.lrc"));

            bool shows(string text) => screen.ChildrenOfType<SpriteText>().Any(t => t.Text.ToString() == text);
        }

        /// <summary>A package the game cannot import ends like a failed build: on the screen, ready for another try.</summary>
        [Test]
        public void APackageThatDoesNotImportKeepsTheScreenOpen([Values] AlignerVocalMode vocalMode)
        {
            string directory = null!;

            AddStep("the importer packs an archive without a map in it", () =>
            {
                directory = Directory.CreateTempSubdirectory("typebeat-import-screen-").FullName;
                string path = Path.Combine(directory, "song.osz");

                using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
                using (var writer = new StreamWriter(zip.CreateEntry("notes.txt").Open()))
                    writer.Write("no map in here");

                importer.Build = (_, _, _) => Task.FromResult(LyricImportResult.Ok(path));
            });
            loadImportScreen(installed: true);
            startImport(vocalMode);

            AddUntilStep("the import can be tried again", () => importer.Calls.Count == 1 && screen.ImportButton.Enabled.Value);
            AddAssert("the import screen is still there", () => screen.IsCurrentScreen());
            AddUntilStep("the package is gone with its folder", () => !Directory.Exists(directory));
        }

        [Test]
        public void AnImportedPackageClosesTheScreen()
        {
            string directory = null!;
            string? package = null;

            AddStep("the importer packs a map", () =>
            {
                directory = Directory.CreateTempSubdirectory("typebeat-import-screen-").FullName;
                string audio = Path.Combine(directory, "Some Artist - A Song.mp3");
                AudioFixtures.WriteMinimalMp3(audio);

                importer.Build = async (artist, title, token) =>
                {
                    var result = await LyricMapImporter.BuildOszAsync(audio, null, artist, title, null, Array.Empty<string>(), _ => { }, token).ConfigureAwait(false);
                    package = result.OszPath;
                    return result;
                };
            });
            loadImportScreen(installed: true);
            startImport(AlignerVocalMode.Aligned);

            AddUntilStep("the import screen closes", () => !screen.IsCurrentScreen());
            AddUntilStep("the package is gone with its folder", () => package != null && !Directory.Exists(Path.GetDirectoryName(package)));
            AddStep("clean up", () => Directory.Delete(directory, true));
        }

        /// <summary>The artist and title come from the audio file's name, the newest file's until the player writes their own.</summary>
        [Test]
        public void TheGuessedTitleFollowsTheAudioFileUntilItIsEdited()
        {
            string packed = null!;

            AddStep("the importer guesses from the file's name", () =>
            {
                importer.Guess = LyricMapImporter.GuessArtistTitle;
                importer.Build = (artist, title, _) =>
                {
                    packed = $"{artist} / {title}";
                    return Task.FromResult(LyricImportResult.Fail("stub"));
                };
            });
            loadImportScreen(installed: true);
            AddStep("pick English", () => screen.Languages.Value = new[] { BeatmapLanguage.English });

            AddStep("the wrong file", () => screen.AddFiles(new[] { "First - One.mp3" }));
            AddStep("then the right one", () => screen.AddFiles(new[] { "Second - Two.mp3" }));
            AddStep("import", () => screen.ImportButton.TriggerClick());
            AddUntilStep("named after the right one", () => packed, () => Is.EqualTo("Second / Two"));

            AddUntilStep("wait for the import to end", () => screen.ImportButton.Enabled.Value);
            AddStep("write another title", () => screen.ChildrenOfType<LabelledTextBox>().Single(b => b.Current.Value == "Two").Current.Value = "Mine");
            AddStep("another file", () => screen.AddFiles(new[] { "Third - Three.mp3" }));
            AddStep("import", () => screen.ImportButton.TriggerClick());
            AddUntilStep("both are left as they were", () => packed, () => Is.EqualTo("Second / Mine"));
        }

        /// <summary>A lyrics file that names its song fills in what the song file's name does not say, in the encoding of the chosen language.</summary>
        [Test]
        public void TheLyricsFileNamesASongFileWithoutAName()
        {
            string lyrics = Path.Combine(Path.GetTempPath(), $"typebeat_names_{Guid.NewGuid():N}.lrc");

            AddStep("the importer guesses from the files", () =>
            {
                importer.Guess = LyricMapImporter.GuessArtistTitle;
                File.WriteAllBytes(lyrics, Encoding.Latin1.GetBytes("[ar:Beyonc\u00e9]\n[ti:D\u00e9j\u00e0 Vu]\n[00:01.00]la\n"));
            });
            loadImportScreen(installed: true);

            AddStep("a song file with a number for a name", () => screen.AddFiles(new[] { "track01.mp3" }));
            AddAssert("no artist yet", names, () => Is.EqualTo("Unknown / track01"));
            AddStep("its lyrics and its language", () =>
            {
                screen.AddFiles(new[] { lyrics });
                screen.Languages.Value = new[] { BeatmapLanguage.French };
            });
            AddAssert("named by the lyrics", names, () => Is.EqualTo("Beyonc\u00e9 / D\u00e9j\u00e0 Vu"));

            AddStep("a song file with both in its name", () => screen.AddFiles(new[] { "Second - Two.mp3" }));
            AddAssert("which the lyrics leave alone", names, () => Is.EqualTo("Second / Two"));

            AddStep("write another title, then the first files again", () =>
            {
                screen.ChildrenOfType<LabelledTextBox>().Single(b => b.Current.Value == "Two").Current.Value = "Mine";
                screen.AddFiles(new[] { "track01.mp3", lyrics });
                screen.Languages.Value = new[] { BeatmapLanguage.English };
            });
            AddAssert("what was written stays", names, () => Is.EqualTo("Second / Mine"));
            AddStep("clean up", () => File.Delete(lyrics));

            string names() => string.Join(" / ", screen.ChildrenOfType<LabelledTextBox>().Take(2).Select(b => b.Current.Value));
        }

        private void startImport(AlignerVocalMode vocalMode)
        {
            AddStep("add audio and choose a language", () =>
            {
                screen.AddFiles(new[] { "Some Artist - A Song.mp3" });
                screen.Languages.Value = new[] { BeatmapLanguage.English };
                screen.AutomaticAlignment.Current.Value = true;
                screen.EstimatedVocals.Current.Value = vocalMode == AlignerVocalMode.Estimated;
            });
            AddStep("import", () => screen.ImportButton.TriggerClick());
        }

        // -----------------------------------------------------------------------------------------
        // Backlog 562: the song's languages, picked as in the editor's song setup
        // -----------------------------------------------------------------------------------------

        /// <summary>
        /// The picker holds a SET under the editor's toggle rule, and an empty set still blocks the import:
        /// the first pick enables it, a second is added beside it, Instrumental clears every language and a
        /// language clears Instrumental, and taking the last one away disables the import again.
        /// </summary>
        [Test]
        public void TheLanguagePickerTogglesASetAndNeedsAtLeastOne()
        {
            loadImportScreen(installed: true);

            AddStep("add audio", () => screen.AddFiles(new[] { "Some Artist - A Song.mp3" }));
            AddAssert("nothing picked, import disabled", () => screen.Languages.Value.Count == 0 && !screen.ImportButton.Enabled.Value);

            AddStep("pick English", () => screen.LanguageDropdown.Toggle(BeatmapLanguage.English));
            AddAssert("import enabled", () => screen.ImportButton.Enabled.Value);

            AddStep("pick Japanese", () => screen.LanguageDropdown.Toggle(BeatmapLanguage.Japanese));
            AddAssert("both picked, in pick order", () => screen.Languages.Value, () => Is.EqualTo(new[] { BeatmapLanguage.English, BeatmapLanguage.Japanese }));

            AddStep("pick Instrumental", () => screen.LanguageDropdown.Toggle(BeatmapLanguage.Instrumental));
            AddAssert("Instrumental alone", () => screen.Languages.Value, () => Is.EqualTo(new[] { BeatmapLanguage.Instrumental }));

            AddStep("pick Korean", () => screen.LanguageDropdown.Toggle(BeatmapLanguage.Korean));
            AddAssert("Korean replaces Instrumental", () => screen.Languages.Value, () => Is.EqualTo(new[] { BeatmapLanguage.Korean }));

            AddStep("unpick Korean", () => screen.LanguageDropdown.Toggle(BeatmapLanguage.Korean));
            AddAssert("nothing picked, import disabled again", () => screen.Languages.Value.Count == 0 && !screen.ImportButton.Enabled.Value);
        }

        /// <summary>The import hands the importer every picked language, in pick order.</summary>
        [Test]
        public void TheImportPassesEveryPickedLanguage()
        {
            loadImportScreen(installed: true);

            AddStep("add audio", () => screen.AddFiles(new[] { "Some Artist - A Song.mp3" }));
            AddStep("pick English, then Japanese", () =>
            {
                screen.LanguageDropdown.Toggle(BeatmapLanguage.English);
                screen.LanguageDropdown.Toggle(BeatmapLanguage.Japanese);
            });
            AddStep("import", () => screen.ImportButton.TriggerClick());
            AddUntilStep("importer called", () => importer.Calls.Count, () => Is.EqualTo(1));
            AddAssert("both languages asked for", () => importer.Calls.Single().Languages, () => Is.EqualTo(new[] { BeatmapLanguage.English, BeatmapLanguage.Japanese }));
        }

        // -----------------------------------------------------------------------------------------
        // Backlog 414: the isolate vocals choice
        // -----------------------------------------------------------------------------------------

        /// <summary>The player's untick is remembered, and comes back unticked on the next visit.</summary>
        [Test]
        public void IsolateVocalsRemembersThePlayersChoice()
        {
            loadImportScreen(installed: true);

            AddStep("untick it", () => screen.IsolateVocals.Current.Value = false);
            AddAssert("remembered", () => !importer.IsolatePreference.Value);

            loadImportScreen(installed: true);
            AddAssert("comes back unticked", () => !screen.IsolateVocals.Current.Value && !screen.IsolateVocals.Current.Disabled);

            AddStep("tick it again", () => screen.IsolateVocals.Current.Value = true);
            AddAssert("remembered ticked", () => importer.IsolatePreference.Value);
        }

        /// <summary>
        /// The separation is local DEMUCS's (aligner version 12: its own install), so the choice greys
        /// out while Demucs is not installed or its install never finished, with that reason as its
        /// tooltip whatever the aligner's state, and the stored choice is left alone.
        /// </summary>
        [TestCase(false, false, ImportLyricsScreen.ISOLATE_VOCALS_NEEDS_DEMUCS_TOOLTIP)]
        [TestCase(false, true, ImportLyricsScreen.ISOLATE_VOCALS_DEMUCS_NEEDS_REPAIR_TOOLTIP)]
        public void IsolateVocalsGreysOutWithoutDemucs(bool demucsInstalled, bool demucsNeedsRepair, string expectedTooltip)
        {
            AddStep("Demucs", () =>
            {
                aligner.DemucsInstalled = demucsInstalled;
                aligner.DemucsNeedsRepair = demucsNeedsRepair;
            });
            loadImportScreen(installed: true);

            AddAssert("disabled", () => screen.IsolateVocals.Current.Disabled);
            AddAssert("unticked", () => !screen.IsolateVocals.Current.Value);
            AddAssert("tooltip is the Demucs reason", () => isolateTooltipOf(screen), () => Is.EqualTo(expectedTooltip));
            AddAssert("the stored choice is left alone", () => importer.IsolatePreference.Value);

            // The server aligner sends no stem, so ticking it changes nothing here.
            AddStep("tick the server choice", () => screen.ServerAligner.Current.Value = true);
            AddAssert("still disabled and unticked", () => screen.IsolateVocals.Current.Disabled && !screen.IsolateVocals.Current.Value);

            // Installing Demucs and coming back brings the remembered choice back.
            coverAndResume(() =>
            {
                aligner.DemucsInstalled = true;
                aligner.DemucsNeedsRepair = false;
            });
            AddAssert("enabled and ticked again", () => !screen.IsolateVocals.Current.Disabled && screen.IsolateVocals.Current.Value);
            AddAssert("tooltip cleared", () => string.IsNullOrEmpty(isolateTooltipOf(screen)));
        }

        /// <summary>
        /// The aligner no longer matters (aligner version 12): with Demucs installed the choice is the
        /// player's even when the local aligner is not installed, and local automatic alignment no
        /// longer forces it on, since a version 12 alignment writes no stem.
        /// </summary>
        [Test]
        public void IsolateVocalsFollowsDemucsNotTheAligner()
        {
            AddStep("untick remembered", () => importer.IsolatePreference.Value = false);
            loadImportScreen(installed: true);
            AddAssert("unticked from the stored choice", () => !screen.IsolateVocals.Current.Value);

            AddStep("tick automatic alignment", () => screen.AutomaticAlignment.Current.Value = true);
            AddAssert("still the player's choice", () => !screen.IsolateVocals.Current.Value && !screen.IsolateVocals.Current.Disabled);
            AddAssert("no tooltip", () => string.IsNullOrEmpty(isolateTooltipOf(screen)));

            coverAndResume(() => aligner.IsInstalled = false);
            AddAssert("without the aligner, still available", () => !screen.IsolateVocals.Current.Disabled);
            AddAssert("still not overwritten", () => !importer.IsolatePreference.Value);
        }

        /// <summary>The import asks for isolated vocals exactly as the choice is shown.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TheImportPassesTheIsolateVocalsChoice(bool ticked)
        {
            loadImportScreen(installed: true);

            AddStep("add audio and choose a language", () =>
            {
                screen.AddFiles(new[] { "Some Artist - A Song.mp3" });
                screen.Languages.Value = new[] { BeatmapLanguage.English };
            });
            AddStep($"isolate vocals: {ticked}", () => screen.IsolateVocals.Current.Value = ticked);
            AddStep("import", () => screen.ImportButton.TriggerClick());
            AddUntilStep("importer called", () => importer.Calls.Count, () => Is.EqualTo(1));
            AddAssert("no automatic alignment", () => !importer.Calls.Single().Automatic);
            AddAssert("isolation asked for exactly when ticked", () => importer.Calls.Single().Isolate, () => Is.EqualTo(ticked));
        }

        [Test]
        public void AGreyedOutIsolateVocalsChoiceIsNotAskedFor()
        {
            AddStep("no Demucs", () => aligner.DemucsInstalled = false);
            loadImportScreen(installed: false);

            AddStep("add audio and choose a language", () =>
            {
                screen.AddFiles(new[] { "Some Artist - A Song.mp3" });
                screen.Languages.Value = new[] { BeatmapLanguage.English };
            });
            AddStep("import", () => screen.ImportButton.TriggerClick());
            AddUntilStep("importer called", () => importer.Calls.Count, () => Is.EqualTo(1));
            AddAssert("isolation not asked for", () => !importer.Calls.Single().Isolate);
            AddAssert("the stored choice survives", () => importer.IsolatePreference.Value);
        }

        private void coverAndResume(Action change)
        {
            BlankScreen? cover = null;

            AddStep("push a screen on top", () => LoadScreen(cover = new BlankScreen()));
            AddUntilStep("cover current", () => cover!.IsCurrentScreen());
            AddStep("change the install", change);
            AddStep("exit the cover", () => cover!.Exit());
            AddUntilStep("import screen current again", () => screen.IsCurrentScreen());
        }

        private static string tooltipOf(ImportLyricsScreen screen) => ((IHasTooltip)screen.AutomaticAlignment).TooltipText.ToString();

        private static string serverTooltipOf(ImportLyricsScreen screen) => ((IHasTooltip)screen.ServerAligner).TooltipText.ToString();

        private static string isolateTooltipOf(ImportLyricsScreen screen) => ((IHasTooltip)screen.IsolateVocals).TooltipText.ToString();

        private partial class BlankScreen : OsuScreen
        {
        }

        internal class FakeAlignerManager : ILocalAlignerManager
        {
            public bool IsInstalled { get; set; }
            public bool NeedsRepair { get; set; }

            /// <summary>On by default, so the isolate vocals choice is available unless a case says otherwise.</summary>
            public bool DemucsInstalled { get; set; } = true;

            public bool DemucsNeedsRepair { get; set; }
            public string? InstalledDevice => null;
            public bool GpuDetected => false;
            public string? InstalledVersion { get; set; }
            public string? ShippedVersion { get; set; }

            public Task<LyricImportResult> InstallAsync(Action<string> progress, CancellationToken token) => throw new NotSupportedException();
        }

        /// <summary>Records what each import asked for and fails it at once, unless a test says otherwise; holds the remembered server choice.</summary>
        internal class FakeImporter : ILyricMapImporter
        {
            public readonly Bindable<bool> Preference = new Bindable<bool>();

            /// <summary>The remembered isolate vocals choice (backlog 414), on by default like the real setting.</summary>
            public readonly Bindable<bool> IsolatePreference = new Bindable<bool>(true);

            public readonly System.Collections.Concurrent.ConcurrentQueue<(bool Automatic, bool Server, bool Isolate, IReadOnlyList<BeatmapLanguage> Languages)> CallQueue =
                new System.Collections.Concurrent.ConcurrentQueue<(bool Automatic, bool Server, bool Isolate, IReadOnlyList<BeatmapLanguage> Languages)>();

            public List<(bool Automatic, bool Server, bool Isolate, IReadOnlyList<BeatmapLanguage> Languages)> Calls => CallQueue.ToList();

            /// <summary>What an import of an artist and a title comes to; null fails it.</summary>
            public Func<string, string, CancellationToken, Task<LyricImportResult>>? Build;

            public Bindable<bool>? ServerAlignerPreference => Preference.GetBoundCopy();

            public Bindable<bool>? IsolateVocalsPreference => IsolatePreference.GetBoundCopy();

            public Func<string, string?, BeatmapLanguage, (string Artist, string Title)>? Guess;

            public (string Artist, string Title) GuessArtistTitle(string audioPath, string? lyricsPath, BeatmapLanguage language)
                => Guess?.Invoke(audioPath, lyricsPath, language) ?? ("Some Artist", "A Song");

            public Task<LyricImportResult> BuildOszAsync(string audioPath, string? lyricsPath, string artist, string title, Action<string> progress, CancellationToken token,
                                                         bool useAutomaticAlignment, IReadOnlyList<BeatmapLanguage> languages,
                                                         AlignerVocalMode vocalMode = AlignerVocalMode.Aligned, bool useServerAligner = false, bool isolateVocals = false)
            {
                CallQueue.Enqueue((useAutomaticAlignment, useServerAligner, isolateVocals, languages));
                return Build?.Invoke(artist, title, token) ?? Task.FromResult(LyricImportResult.Fail("stub"));
            }

            public Task<(LyricImportResult Result, string? TimingJson)> ProduceTimingJsonAsync(string audioPath, string lyricsContent, string artist, string title, Action<string> progress,
                                                                                            CancellationToken token, bool useAutomaticAlignment = true, string? language = null,
                                                                                            AlignerVocalMode vocalMode = AlignerVocalMode.Aligned, bool allowLineFallback = true,
                                                                                            bool requireAligner = false)
                => throw new NotSupportedException();
        }
    }

    /// <summary>
    /// A build with no aligner installer at all (nothing caches <see cref="ILocalAlignerManager"/>,
    /// as in a headless scene): the choice is dead too, with a tooltip saying so.
    /// </summary>
    [TestFixture]
    public partial class TestSceneImportLyricsAlignerGateWithoutManager : ScreenTestScene
    {
        [Test]
        public void NoManagerGreysOutTheChoice()
        {
            ImportLyricsScreen screen = null!;

            AddStep("load import screen", () => LoadScreen(screen = new ImportLyricsScreen()));
            AddUntilStep("import screen current", () => screen.IsCurrentScreen());

            AddAssert("checkbox disabled", () => screen.AutomaticAlignment.Current.Disabled);
            AddAssert("checkbox unticked", () => !screen.AutomaticAlignment.Current.Value);
            AddAssert("tooltip gives the reason", () => ((IHasTooltip)screen.AutomaticAlignment).TooltipText.ToString(),
                () => Does.StartWith(ImportLyricsScreen.ALIGNER_UNAVAILABLE_TOOLTIP));
            AddAssert("tooltip says unavailable", () => ((IHasTooltip)screen.AutomaticAlignment).TooltipText.ToString()
                                                           == ImportLyricsScreen.AutomaticAlignmentTooltip(ImportLyricsScreen.ALIGNER_UNAVAILABLE_TOOLTIP, true));
        }
    }
}

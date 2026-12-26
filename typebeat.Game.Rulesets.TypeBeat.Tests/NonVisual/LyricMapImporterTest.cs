// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;
using typebeat.Game.Beatmaps.Formats;
using typebeat.Game.IO;
using typebeat.Game.Online.API;
using typebeat.Game.Rulesets.TypeBeat.Beatmaps;
using typebeat.Game.Rulesets.TypeBeat.Edit;
using typebeat.Game.Rulesets.TypeBeat.Gameplay;
using typebeat.Game.Rulesets.TypeBeat.Configuration;
using typebeat.Game.Rulesets.TypeBeat.Import;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Screens.ImportLyrics;
using AlignerVocalMode = typebeat.Game.Beatmaps.AlignerVocalMode;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// Ports the standalone MapImporter regression pins (detection / sanitisation / resolution)
    /// to the fork's <see cref="LyricMapImporter"/>, and adds the M6-specific .osz packaging pins:
    /// aligner-timing round-trip, line-only fallback granularity, and metadata escaping.
    /// </summary>
    [TestFixture]
    public class LyricMapImporterTest
    {
        private string tempRoot = null!;

        [SetUp]
        public void SetUp()
        {
            tempRoot = Path.Combine(Path.GetTempPath(), "tb_import_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            LyricBeatmapDecoder.Register();
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, true);
            }
            catch
            {
                // best effort
            }
        }

        [Test]
        public void HasLineStampsDetection()
        {
            Assert.That(LyricMapImporter.HasLineStamps("[00:01.00] hello\n[00:02.00] world\n[00:03.00]\n"), Is.True);
            Assert.That(LyricMapImporter.HasLineStamps("[ar:Artist]\n[Lyrics]\n[00:01.00] hello\n"), Is.True);
            Assert.That(LyricMapImporter.HasLineStamps("hello\nworld\n"), Is.False);
            Assert.That(LyricMapImporter.HasLineStamps("[00:01.00] hello\nworld\n"), Is.False);
            Assert.That(LyricMapImporter.HasLineStamps(""), Is.False);
            Assert.That(LyricMapImporter.HasLineStamps("[ar:OnlyMetadata]\n"), Is.False);
        }

        [Test]
        public void AnyStampedLineRunsTheAlignerInRefMode()
        {
            // Every line stamped: ref, as before.
            Assert.That(LyricMapImporter.AlignerAnchorMode("[00:01.00] hello\n[00:02.00] world\n[00:03.00]\n"), Is.EqualTo("ref"));

            // Only the section starts stamped (sparse anchors): still ref, where it used to be auto.
            const string sparse = "[00:01.00] hello\nworld\nagain\n[00:09.00] second verse\nmore\n[00:15.00]\n";
            Assert.That(LyricMapImporter.HasLineStamps(sparse), Is.False, "the LRC fallback still needs every line");
            Assert.That(LyricMapImporter.HasAnyLineStamp(sparse), Is.True);
            Assert.That(LyricMapImporter.AlignerAnchorMode(sparse), Is.EqualTo("ref"));

            // A single stamp, even on a later line, is enough.
            Assert.That(LyricMapImporter.AlignerAnchorMode("hello\n[00:05.00] world\n"), Is.EqualTo("ref"));

            // Bare text, metadata tags or a lone end marker carry no line stamp: auto.
            Assert.That(LyricMapImporter.AlignerAnchorMode("hello\nworld\n"), Is.EqualTo("auto"));
            Assert.That(LyricMapImporter.AlignerAnchorMode("[ar:Artist]\n[Lyrics]\nhello\n"), Is.EqualTo("auto"));
            Assert.That(LyricMapImporter.AlignerAnchorMode("hello\nworld\n[00:30.00]\n"), Is.EqualTo("auto"));
            Assert.That(LyricMapImporter.HasAnyLineStamp(""), Is.False);
        }

        /// <summary>
        /// The high-accuracy setting reaches the aligner as <c>--quality full</c>, and ONLY then: off
        /// (the default) adds no quality flag at all, so the run takes the script's own fast default.
        /// Walked from the setting itself through the service's read of it to the built command line,
        /// so neither half can drift without this noticing.
        /// </summary>
        [Test]
        public void HighAccuracySettingAddsQualityFullOnlyWhenOn()
        {
            string lab = makeLab();
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), "ALIGNER_VERSION = \"6\"\n");
            const string stamped = "[00:01.00] hello\n[00:02.00] world\n";

            using (var config = new TypeBeatRulesetConfigManager(null, new TypeBeatRuleset().RulesetInfo))
            {
                bool off = LyricMapImportService.HighQualityAlignment(config);
                Assert.That(off, Is.False, "high accuracy is opt-in");

                var fast = AlignerEnvironment.AlignerArguments(lab, "a.mp3", "l.txt", "out", stamped, off);

                Assert.That(fast, Does.Not.Contain("--quality"));
                Assert.That(fast, Is.EqualTo(new[] { "align_lyrics.py", "a.mp3", "l.txt", "-o", "out", "--anchors", "ref" }));

                config.SetValue(TypeBeatRulesetSetting.LocalAlignerHighQuality, true);
                bool on = LyricMapImportService.HighQualityAlignment(config);
                Assert.That(on, Is.True);

                var full = AlignerEnvironment.AlignerArguments(lab, "a.mp3", "l.txt", "out", stamped, on);

                Assert.That(full, Is.EqualTo(new[] { "align_lyrics.py", "a.mp3", "l.txt", "-o", "out", "--anchors", "ref", "--quality", "full" }));
            }

            // No config to read (the service before the cache resolves) must never mean the slow tier.
            Assert.That(LyricMapImportService.HighQualityAlignment(null), Is.False);

            // The flag rides alongside the others rather than replacing them: a CUDA install on bare
            // text still gets its device and its auto anchors.
            File.WriteAllText(Path.Combine(lab, AlignerEnvironment.DEVICE_MARKER_FILE), "cuda\n");

            Assert.That(AlignerEnvironment.AlignerArguments(lab, "a.mp3", "l.txt", "out", "hello\nworld\n", true), Is.EqualTo(new[]
            {
                "align_lyrics.py", "a.mp3", "l.txt", "-o", "out", "--device", "cuda", "--anchors", "auto", "--quality", "full",
            }));
        }

        /// <summary>
        /// The setting must never break an import on an aligner that predates the tiers: version 5
        /// (every copy a player has installed until they take the update) exits 2 on an unknown
        /// <c>--quality</c>, which would cost fully stamped lyrics their word timing and fail the
        /// rest outright. So the flag goes only to version 6 and newer, read off the script itself.
        /// </summary>
        [TestCase("ALIGNER_VERSION = \"5\"\n", false)]
        [TestCase("ALIGNER_VERSION = \"6\"\n", true)]
        [TestCase("ALIGNER_VERSION = \"6b\"\n", false)]
        [TestCase("# a version-1 script, no constant\n", false)]
        public void HighAccuracyFlagIsGatedOnTheScriptVersion(string script, bool expectFlag)
        {
            string lab = makeLab();
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), script);

            Assert.That(AlignerEnvironment.AlignerHasQualityTiers(lab), Is.EqualTo(expectFlag));

            var args = withoutFusedEvidenceFlags(AlignerEnvironment.AlignerArguments(lab, "a.mp3", "l.txt", "out", "[00:01.00] hello\n", true));

            if (expectFlag)
                Assert.That(args.TakeLast(2), Is.EqualTo(new[] { "--quality", "full" }));
            else
                Assert.That(args, Is.EqualTo(new[] { "align_lyrics.py", "a.mp3", "l.txt", "-o", "out", "--anchors", "ref" }));

            // The notice for the old-script case must not claim a stage of the import display.
            Assert.That(ImportProgressParser.Parse(AlignerEnvironment.HIGH_QUALITY_NEEDS_UPDATE).Stage, Is.Null);
        }

        /// <summary>
        /// Backlog 354: a set's estimated vocals reach the aligner as <c>--vocal-mode estimated</c>, and
        /// ONLY when it can honour them: the mode is chosen, the lyrics carry a line stamp to pace from,
        /// and the script is version 7 or newer (version 6, what every player has installed until the
        /// update, exits 2 on the unknown option and would cost the import its word timing). Aligned,
        /// every set's default, adds nothing, so the ordinary command line is unchanged.
        /// </summary>
        [TestCase("ALIGNER_VERSION = \"7\"\n", "[00:01.00] hello\n[00:02.00] world\n", AlignerVocalMode.Estimated, true)]
        [TestCase("ALIGNER_VERSION = \"12\"\n", "[00:01.00] hello\nworld\n", AlignerVocalMode.Estimated, true)]
        [TestCase("ALIGNER_VERSION = \"7\"\n", "[00:01.00] hello\n[00:02.00] world\n", AlignerVocalMode.Aligned, false)]
        [TestCase("ALIGNER_VERSION = \"6\"\n", "[00:01.00] hello\n[00:02.00] world\n", AlignerVocalMode.Estimated, false)]
        [TestCase("ALIGNER_VERSION = \"7\"\n", "hello\nworld\n", AlignerVocalMode.Estimated, false)]
        [TestCase("# a version-1 script, no constant\n", "[00:01.00] hello\n", AlignerVocalMode.Estimated, false)]
        public void EstimatedVocalsReachTheAlignerOnlyWhenItCanHonourThem(string script, string lyrics, AlignerVocalMode mode, bool expectFlag)
        {
            string lab = makeLab();
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), script);

            Assert.That(AlignerEnvironment.EstimatedVocalsApply(lab, lyrics, mode), Is.EqualTo(expectFlag));

            var args = withoutFusedEvidenceFlags(AlignerEnvironment.AlignerArguments(lab, "a.mp3", "l.txt", "out", lyrics, false, mode));
            string anchors = LyricMapImporter.AlignerAnchorMode(lyrics);

            if (expectFlag)
                Assert.That(args, Is.EqualTo(new[] { "align_lyrics.py", "a.mp3", "l.txt", "-o", "out", "--anchors", anchors, "--vocal-mode", "estimated" }));
            else
                Assert.That(args, Is.EqualTo(new[] { "align_lyrics.py", "a.mp3", "l.txt", "-o", "out", "--anchors", anchors }));
        }

        /// <summary>
        /// The vocal mode rides alongside high accuracy rather than replacing it, and the default
        /// parameter is Aligned, so every caller that predates the mode builds the line it always did.
        /// </summary>
        [Test]
        public void EstimatedVocalsRideAlongsideHighAccuracy()
        {
            string lab = makeLab();
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), "ALIGNER_VERSION = \"7\"\n");
            const string stamped = "[00:01.00] hello\n[00:02.00] world\n";

            Assert.That(AlignerEnvironment.AlignerArguments(lab, "a.mp3", "l.txt", "out", stamped, true, AlignerVocalMode.Estimated), Is.EqualTo(new[]
            {
                "align_lyrics.py", "a.mp3", "l.txt", "-o", "out", "--anchors", "ref", "--quality", "full", "--vocal-mode", "estimated",
            }));

            Assert.That(AlignerEnvironment.AlignerArguments(lab, "a.mp3", "l.txt", "out", stamped, true),
                Is.EqualTo(AlignerEnvironment.AlignerArguments(lab, "a.mp3", "l.txt", "out", stamped, true, AlignerVocalMode.Aligned)));
        }

        /// <summary>The command line with backlog 411's fused-evidence flags taken out, for tests about the other flags.</summary>
        private static List<string> withoutFusedEvidenceFlags(IReadOnlyList<string> args)
        {
            var kept = new List<string>();

            for (int i = 0; i < args.Count; i++)
            {
                if (args[i] == "--evidence" || args[i] == "--lyrics-language")
                    i++;
                else
                    kept.Add(args[i]);
            }

            return kept;
        }

        /// <summary>
        /// Backlog 411: every run of a version 10 or newer script asks for the fused evidence path
        /// and names the import's language, which the aligner routes on (only English takes the path).
        /// An older script would exit 2 on either unknown option and cost the import its word timing,
        /// so it gets neither, read off its version like <c>--quality</c>. The flags come last and ride
        /// alongside every other option; no language means no <c>--lyrics-language</c>, so the
        /// aligner's own detector decides.
        /// </summary>
        [TestCase("ALIGNER_VERSION = \"9\"\n", "english", null)]
        [TestCase("ALIGNER_VERSION = \"10\"\n", "english", "english")]
        [TestCase("ALIGNER_VERSION = \"12\"\n", "japanese", "japanese")]
        [TestCase("ALIGNER_VERSION = \"10\"\n", "  English ", "english")]
        [TestCase("ALIGNER_VERSION = \"10\"\n", null, "")]
        [TestCase("# a version-1 script, no constant\n", "english", null)]
        public void FusedEvidenceFlagsAreGatedOnTheScriptVersion(string script, string? language, string? expectedLanguage)
        {
            string lab = makeLab();
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), script);
            const string stamped = "[00:01.00] hello\n[00:02.00] world\n";
            var core = new List<string> { "align_lyrics.py", "a.mp3", "l.txt", "-o", "out", "--anchors", "ref" };

            // The unreadable versions predate the tiers too.
            if (AlignerEnvironment.AlignerHasQualityTiers(lab))
                core.AddRange(new[] { "--quality", "full" });

            var args = AlignerEnvironment.AlignerArguments(lab, "a.mp3", "l.txt", "out", stamped, true, language: language);

            Assert.That(AlignerEnvironment.AlignerHasFusedEvidence(lab), Is.EqualTo(expectedLanguage != null));

            if (expectedLanguage == null)
                Assert.That(args, Is.EqualTo(core));
            else if (expectedLanguage.Length == 0)
                Assert.That(args, Is.EqualTo(core.Concat(new[] { "--evidence", "fused" })));
            else
                Assert.That(args, Is.EqualTo(core.Concat(new[] { "--evidence", "fused", "--lyrics-language", expectedLanguage })));
        }

        /// <summary>
        /// The game ships the aligner whose flags it passes: the vendored script is version 10 or
        /// newer and declares both options, so a fresh install or an update is never handed a flag
        /// it would reject. Found the way <see cref="ShippedAlignerAcceptsVocalModes"/> finds it.
        /// </summary>
        [Test]
        public void ShippedAlignerAcceptsFusedEvidence()
        {
            string lab = Path.GetDirectoryName(vendoredAlignerScript())!;
            string script = File.ReadAllText(vendoredAlignerScript());

            Assert.Multiple(() =>
            {
                Assert.That(AlignerEnvironment.AlignerHasFusedEvidence(lab), Is.True, $"vendored aligner version {AlignerEnvironment.ReadAlignerVersion(lab)}");
                Assert.That(script, Does.Contain("ap.add_argument(\"--evidence\", choices=[\"mms\", \"fused\"]"));
                Assert.That(script, Does.Contain("ap.add_argument(\"--lyrics-language\""));

                // The model files fetch the setup scripts call (see ShippedSetupScriptsInstallTheFusedEvidencePackages).
                Assert.That(script, Does.Contain("def ensure_model_files("));
            });
        }

        /// <summary>The vendored aligner script, the closest <c>lyriclab/align_lyrics.py</c> above the test directory.</summary>
        private static string vendoredAlignerScript()
        {
            for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "lyriclab", "align_lyrics.py");

                if (File.Exists(candidate))
                    return candidate;
            }

            Assert.Fail("the vendored lyriclab/align_lyrics.py was not found above the test directory");
            return null!;
        }

        /// <summary>
        /// What a run asked for estimated vocals says up front: on, or why not (no stamp is named
        /// before an old install, since updating would not help it). None of the lines may claim a
        /// stage of the import display, and Aligned says nothing at all.
        /// </summary>
        [Test]
        public void EstimatedVocalsNoticeSaysWhyAndClaimsNoStage()
        {
            string lab = makeLab();
            const string stamped = "[00:01.00] hello\n";
            const string bare = "hello\n";

            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), "ALIGNER_VERSION = \"7\"\n");
            string? aligned = AlignerEnvironment.EstimatedVocalsNotice(lab, stamped, AlignerVocalMode.Aligned);
            string? on = AlignerEnvironment.EstimatedVocalsNotice(lab, stamped, AlignerVocalMode.Estimated);

            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), "ALIGNER_VERSION = \"6\"\n");
            string? old = AlignerEnvironment.EstimatedVocalsNotice(lab, stamped, AlignerVocalMode.Estimated);
            string? oldBare = AlignerEnvironment.EstimatedVocalsNotice(lab, bare, AlignerVocalMode.Estimated);

            Assert.Multiple(() =>
            {
                Assert.That(aligned, Is.Null);
                Assert.That(on, Is.EqualTo(AlignerEnvironment.ESTIMATED_VOCALS_ON));
                Assert.That(old, Is.EqualTo(AlignerEnvironment.ESTIMATED_VOCALS_NEEDS_UPDATE));
                Assert.That(oldBare, Is.EqualTo(AlignerEnvironment.ESTIMATED_VOCALS_NEED_STAMPS));

                foreach (string notice in new[]
                         {
                             AlignerEnvironment.ESTIMATED_VOCALS_ON, AlignerEnvironment.ESTIMATED_VOCALS_NEEDS_UPDATE, AlignerEnvironment.ESTIMATED_VOCALS_NEED_STAMPS,
                         })
                    Assert.That(ImportProgressParser.Parse(notice).Stage, Is.Null, notice);

                // The aligner's own line for the mode (align_lyrics.py, version 7) holds the display too.
                Assert.That(ImportProgressParser.Parse("[17:57:27] estimated vocals: every line paced evenly from its stamp; stamp lead 80 ms, 70 ms a letter").Stage,
                    Is.Null);
            });
        }

        /// <summary>
        /// The game ships the aligner it gates on: the vendored script must be new enough to accept
        /// <c>--vocal-mode</c>, or a fresh install would never honour a mapper's choice. Read off the
        /// repo's own <c>lyriclab/</c> (the closest one above the test directory), never through
        /// ResolveLyricLabDir, which prefers whatever set-up checkout sits nearby.
        /// </summary>
        [Test]
        public void ShippedAlignerAcceptsVocalModes()
        {
            string? vendored = null;

            for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null && vendored == null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "lyriclab", "align_lyrics.py")))
                    vendored = Path.Combine(dir.FullName, "lyriclab");
            }

            Assert.That(vendored, Is.Not.Null, "the vendored lyriclab/ should sit above the test directory");
            Assert.That(AlignerEnvironment.AlignerHasVocalModes(vendored!), Is.True, $"vendored aligner version {AlignerEnvironment.ReadAlignerVersion(vendored)}");
        }

        /// <summary>
        /// A setup script that ends with its own "setup failed: WHAT; ADVICE." sentence gets that
        /// sentence shown (without the prefix and the period), since it says what to do; the raw
        /// detail lines after it stay in the log. Output with no such line keeps the generic text.
        /// </summary>
        [Test]
        public void SetupFailureSentenceIsTheScriptsOwn()
        {
            Assert.That(AlignerEnvironment.SetupFailureSentence(
                    "installing torch ($Device) - this is the big download... | error: no solution found | "
                    + "setup failed: installing torch failed; check your internet connection and retry, or install the aligner later from Settings. | "
                    + "  detail: exit code 1; the tool's own output is above"),
                Is.EqualTo("installing torch failed; check your internet connection and retry, or install the aligner later from Settings"));

            Assert.That(AlignerEnvironment.SetupFailureSentence("py.exe : No suitable Python runtime found"), Is.Null);
            Assert.That(AlignerEnvironment.SetupFailureSentence(""), Is.Null);
            Assert.That(AlignerEnvironment.SetupFailureSentence("setup failed: ."), Is.Null);
        }

        [Test]
        public async Task BootstrapFailureShowsTheScriptsOwnSentence()
        {
            string lab = makeLab();
            File.WriteAllText(Path.Combine(lab, "setup.ps1"),
                "Write-Output 'installing torch...'\n"
                + "[Console]::Error.WriteLine('setup failed: installing torch failed; check your internet connection and retry, or install the aligner later from Settings.')\n"
                + "[Console]::Error.WriteLine('  detail: exit code 1')\n"
                + "exit 1\n");
            File.WriteAllText(Path.Combine(lab, "setup.sh"),
                "echo 'installing torch...'\n"
                + "echo 'setup failed: installing torch failed; check your internet connection and retry, or install the aligner later from Settings.' >&2\n"
                + "echo '  detail: exit code 1' >&2\n"
                + "exit 1\n");

            var result = await AlignerEnvironment.BootstrapEnvironmentAsync(lab, _ => { }, CancellationToken.None).ConfigureAwait(false);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo("installing torch failed; check your internet connection and retry, or install the aligner later from Settings"));
        }

        [Test]
        public void SanitizeFolderNameRemovesInvalidChars()
        {
            Assert.That(LyricMapImporter.SanitizeFolderName("AC/DC - T.N.T."), Is.EqualTo("AC DC - T.N.T"));
            Assert.That(LyricMapImporter.SanitizeFolderName("a<>:\"|?*b"), Is.EqualTo("a b"));
            Assert.That(LyricMapImporter.SanitizeFolderName("  spaced   out  "), Is.EqualTo("spaced out"));
            Assert.That(LyricMapImporter.SanitizeFolderName("???"), Is.EqualTo("Imported Map"));
        }

        [Test]
        public void GuessArtistTitleFromFilename()
        {
            Assert.That(LyricMapImporter.GuessArtistTitle(@"X:\music\Friday Pilots Club - Spectator Official Audio.mp3"),
                Is.EqualTo(("Friday Pilots Club", "Spectator Official Audio")));
            Assert.That(LyricMapImporter.GuessArtistTitle(@"X:\music\untitled.mp3"),
                Is.EqualTo(("Unknown", "untitled")));
        }

        [Test]
        public void ReadAlignerVersionReadsTheConstantOffTheScript()
        {
            string lab = Path.Combine(tempRoot, "lab");
            Directory.CreateDirectory(lab);

            // A version-1 script predates the constant: null, which the manager reads as "update available".
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), "#!/usr/bin/env python\nSAMPLE_RATE = 16000\n");
            Assert.That(AlignerEnvironment.ReadAlignerVersion(lab), Is.Null);

            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), "#!/usr/bin/env python\n# Bumped when the output changes.\nALIGNER_VERSION = \"2\"\n\nSAMPLE_RATE = 16000\n");
            Assert.That(AlignerEnvironment.ReadAlignerVersion(lab), Is.EqualTo("2"));

            // Only the module-level assignment counts, not a mention inside a string or comment.
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), "# ALIGNER_VERSION = \"9\" is documented above\n  ALIGNER_VERSION = \"3\"\n");
            Assert.That(AlignerEnvironment.ReadAlignerVersion(lab), Is.Null);

            Assert.That(AlignerEnvironment.ReadAlignerVersion(Path.Combine(tempRoot, "missing")), Is.Null);
            Assert.That(AlignerEnvironment.ReadAlignerVersion(null), Is.Null);

            // The shipped component itself declares a version, so a build never offers "update to null".
            string? vendored = AlignerEnvironment.ResolveLyricLabDir(null, AppContext.BaseDirectory);
            Assume.That(vendored, Is.Not.Null, "the vendored lyriclab component was not found beside the test binaries");
            Assert.That(AlignerEnvironment.ReadAlignerVersion(vendored), Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void ResolveLyricLabDirWalksUpFromStart()
        {
            // root/typebeat-lyriclab/align_lyrics.py  +  root/repo/(start)
            string lab = Path.Combine(tempRoot, "typebeat-lyriclab");
            Directory.CreateDirectory(lab);
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), "# stub");

            string start = Path.Combine(tempRoot, "repo", "bin");
            Directory.CreateDirectory(start);

            Assert.That(AlignerEnvironment.ResolveLyricLabDir(null, start), Is.EqualTo(lab));

            // An explicitly configured valid path wins.
            string configured = Path.Combine(tempRoot, "elsewhere");
            Directory.CreateDirectory(configured);
            File.WriteAllText(Path.Combine(configured, "align_lyrics.py"), "# stub");
            Assert.That(AlignerEnvironment.ResolveLyricLabDir(configured, start), Is.EqualTo(Path.GetFullPath(configured)));

            // An invalid configured path falls back to discovery.
            Assert.That(AlignerEnvironment.ResolveLyricLabDir(Path.Combine(tempRoot, "nope"), start), Is.EqualTo(lab));

            // Nothing to find within the ascent budget.
            string isolated = Path.Combine(tempRoot, "isolated", "deep", "start");
            Directory.CreateDirectory(isolated);
            Assert.That(AlignerEnvironment.ResolveLyricLabDir(null, isolated, maxAscendLevels: 1), Is.Null);
        }

        [Test]
        public void ResolveLyricLabDirPrefersVendoredComponentAndReadyVenvs()
        {
            // Vendored component at the repo root (next to the start dir), sibling checkout above it.
            string repoLab = Path.Combine(tempRoot, "repo", "lyriclab");
            string siblingLab = Path.Combine(tempRoot, "typebeat-lyriclab");
            Directory.CreateDirectory(repoLab);
            Directory.CreateDirectory(siblingLab);
            File.WriteAllText(Path.Combine(repoLab, "align_lyrics.py"), "# stub");
            File.WriteAllText(Path.Combine(siblingLab, "align_lyrics.py"), "# stub");

            string start = Path.Combine(tempRoot, "repo", "bin");
            Directory.CreateDirectory(start);

            // Neither has a venv: the vendored in-repo component wins (closest candidate).
            Assert.That(AlignerEnvironment.ResolveLyricLabDir(null, start), Is.EqualTo(repoLab));
            Assert.That(AlignerEnvironment.EnvironmentReady(repoLab), Is.False);

            // A candidate with a ready venv is preferred over a closer one without.
            string siblingPython = AlignerEnvironment.PythonExeFor(siblingLab);
            Directory.CreateDirectory(Path.GetDirectoryName(siblingPython)!);
            File.WriteAllText(siblingPython, "stub exe");
            Assert.That(AlignerEnvironment.ResolveLyricLabDir(null, start), Is.EqualTo(siblingLab));

            // Once the vendored component's venv exists too, it wins again.
            string repoPython = AlignerEnvironment.PythonExeFor(repoLab);
            Directory.CreateDirectory(Path.GetDirectoryName(repoPython)!);
            File.WriteAllText(repoPython, "stub exe");
            Assert.That(AlignerEnvironment.ResolveLyricLabDir(null, start), Is.EqualTo(repoLab));
            Assert.That(AlignerEnvironment.EnvironmentPresent(repoLab), Is.True);

            // A python alone is not an install (backlog 353): READY needs the setup sentinel too,
            // and a completed sibling now beats the closer, unconfirmed vendored venv.
            Assert.That(AlignerEnvironment.EnvironmentReady(repoLab), Is.False);
            Assert.That(AlignerEnvironment.EnvironmentNeedsRepair(repoLab), Is.True);
            File.WriteAllText(AlignerEnvironment.SetupSentinelFor(siblingLab), "ok");
            Assert.That(AlignerEnvironment.ResolveLyricLabDir(null, start), Is.EqualTo(siblingLab));
            File.WriteAllText(AlignerEnvironment.SetupSentinelFor(repoLab), "ok");
            Assert.That(AlignerEnvironment.EnvironmentReady(repoLab), Is.True);
            Assert.That(AlignerEnvironment.ResolveLyricLabDir(null, start), Is.EqualTo(repoLab));
        }

        [Test]
        public void ReleaseBuildFindsTheComponentOnlyBesideTheExecutable()
        {
            // What discovery finds gets its python, ffmpeg and setup script run, so a folder planted
            // above the install (C:\lyriclab, /tmp/lyriclab, Downloads) must not be found, however
            // ready it looks.
            string install = Path.Combine(tempRoot, "Users", "player", "typebeat", "current");
            string shipped = Path.Combine(install, "lyriclab");
            string planted = Path.Combine(tempRoot, "lyriclab");
            Directory.CreateDirectory(shipped);
            Directory.CreateDirectory(planted);
            File.WriteAllText(Path.Combine(shipped, "align_lyrics.py"), "# stub");
            File.WriteAllText(Path.Combine(planted, "align_lyrics.py"), "# stub");
            writeFakePython(planted, importsLoad: true);
            File.WriteAllText(AlignerEnvironment.SetupSentinelFor(planted), "ok");

            int release = AlignerEnvironment.DefaultAscendLevels(debugBuild: false);

            Assert.That(AlignerEnvironment.ResolveLyricLabDir(null, install, release), Is.EqualTo(shipped));
            Assert.That(FfmpegAudioTrackExtractor.FfmpegExeFor(AlignerEnvironment.ResolveLyricLabDir(null, install, release)!), Does.StartWith(install));

            Directory.Delete(shipped, recursive: true);
            Assert.That(AlignerEnvironment.ResolveLyricLabDir(null, install, release), Is.Null, "a build that shipped no component finds none");
        }

        [Test]
        public void DiscoveryNeverStartsFromTheWorkingDirectory()
        {
            // The working directory can be a folder someone else filled, such as an unpacked map pack.
            Assert.That(LyricMapImportService.StartDirectories(), Is.EqualTo(new[] { AppContext.BaseDirectory }));
        }

        [Test]
        public void OszPackagingRoundTripMatchesLoader()
        {
            // Real Spectator provenance: build an .osz from the aligner timing.json, then unzip +
            // decode the packaged .osu and confirm the hit objects match TimingJsonLoader.TryLoad.
            string timingPath = StandaloneMaps.Require("Friday Pilots Club - Spectator", "timing.json");
            string audioPath = StandaloneMaps.Require("Friday Pilots Club - Spectator", "Friday Pilots Club - Spectator Official Audio.mp3");
            string lyricsPath = StandaloneMaps.Require("Friday Pilots Club - Spectator", "lyrics.txt");

            string timingJson = File.ReadAllText(timingPath);
            string lyricsContent = File.ReadAllText(lyricsPath);

            Assert.That(TimingJsonLoader.TryLoad(timingPath, out var expected), Is.True);

            string oszPath = Path.Combine(tempRoot, "spectator.osz");
            var result = OszPackager.PackageOsz(oszPath, "Friday Pilots Club", "Spectator", audioPath, timingJson, lyricsContent);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.OszPath, Is.EqualTo(oszPath));
            Assert.That(File.Exists(oszPath), Is.True);

            using var archive = ZipFile.OpenRead(oszPath);

            // Self-contained set: audio + provenance both travel inside.
            Assert.That(archive.GetEntry("Friday Pilots Club - Spectator Official Audio.mp3"), Is.Not.Null, "audio missing");
            Assert.That(archive.GetEntry("timing.json"), Is.Not.Null, "provenance timing.json missing");
            Assert.That(archive.GetEntry("lyrics.txt"), Is.Not.Null, "provenance lyrics.txt missing");

            var osuEntry = archive.Entries.Single(e => e.FullName.EndsWith(".osu", StringComparison.OrdinalIgnoreCase));
            var beatmap = decode(readEntry(osuEntry));
            var hitObjects = beatmap.HitObjects.OfType<TypeBeatHitObject>().ToList();

            Assert.That(hitObjects.Count, Is.EqualTo(expected.Count));
            Assert.That(beatmap.BeatmapInfo.Ruleset.ShortName, Is.EqualTo("typebeat"));

            for (int i = 0; i < expected.Count; i++)
            {
                Assert.That(hitObjects[i].StartTime, Is.EqualTo(expected[i].StartTime), $"line {i} start");
                Assert.That(hitObjects[i].Line.RawText, Is.EqualTo(expected[i].RawText), $"line {i} text");
                Assert.That(hitObjects[i].Line.EndTime, Is.EqualTo(expected[i].EndTime), $"line {i} end");
                Assert.That(hitObjects[i].Line.Units.Count, Is.EqualTo(expected[i].Units.Count), $"line {i} units");
                // The real Spectator timing.json carries aligner-emitted words[].syllables[], which the
                // loader now threads into SyllableBoundaries, so the packaged map infers Syllable.
                Assert.That(hitObjects[i].Granularity, Is.EqualTo(TimingGranularity.Syllable));
            }
        }

        [Test]
        public void TtmlImportDeclaresUnsubmittedOnlineIds()
        {
            const string ttml = "<tt xmlns=\"http://www.w3.org/ns/ttml\"><body dur=\"3.000\"><div><p begin=\"1.000\" end=\"2.000\">hello world</p></div></body></tt>";
            string timing = LyricMapImporter.SynthesizeTimingJsonFromTtml(ttml)!;
            Assert.That(timing, Is.Not.Null);

            string audioPath = Path.Combine(tempRoot, "audio.mp3");
            File.WriteAllBytes(audioPath, new byte[] { 0x49, 0x44, 0x33 });
            string packagePath = Path.Combine(tempRoot, "ttml.osz");
            var result = OszPackager.PackageOsz(packagePath, "Artist", "Title", audioPath, timing, ttml);
            Assert.That(result.Success, Is.True, result.Error);

            using var archive = ZipFile.OpenRead(packagePath);
            string encoded = readEntry(archive.Entries.Single(e => e.FullName.EndsWith(".osu", StringComparison.OrdinalIgnoreCase)));
            var imported = decode(encoded);
            Assert.That(encoded, Does.Contain("BeatmapID:0"));
            Assert.That(encoded, Does.Contain("BeatmapSetID:-1"));
            Assert.That(imported.BeatmapInfo.OnlineID, Is.Zero);
            Assert.That(imported.BeatmapInfo.BeatmapSet!.OnlineID, Is.EqualTo(-1));
            Assert.That(imported.HitObjects.OfType<TypeBeatHitObject>().Single().Line.RawText, Is.EqualTo("hello world"));
        }

        /// <summary>The server takes a map only from the player its creator names, so an import is credited to who is signed in.</summary>
        [TestCase("Some Mapper", "Some Mapper")]
        [TestCase(null, LyricImportExtensions.PLACEHOLDER_CREATOR)]
        public async Task AnImportIsCreditedToTheSignedInPlayer(string? creator, string expected)
        {
            string audioPath = Path.Combine(tempRoot, "Some Artist - Some Song.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);

            string lyricsPath = Path.Combine(tempRoot, "lyrics.txt");
            File.WriteAllText(lyricsPath, "[00:01.00] hello world\n[00:03.00]\n");

            foreach (string? lyrics in new[] { lyricsPath, null })
            {
                var result = await LyricMapImporter.BuildOszAsync(audioPath, lyrics, "Some Artist", "Some Song", null, new[] { tempRoot }, _ => { },
                    CancellationToken.None, creator: creator).ConfigureAwait(false);

                Assert.That(result.Success, Is.True, result.Error);

                using (var archive = ZipFile.OpenRead(result.OszPath!))
                {
                    var osuEntry = archive.Entries.Single(e => e.FullName.EndsWith(".osu", StringComparison.OrdinalIgnoreCase));

                    Assert.That(decode(readEntry(osuEntry)).Metadata.Author.Username, Is.EqualTo(expected));
                    Assert.That(osuEntry.FullName, Is.EqualTo($"Some Artist - Some Song ({expected}) [typebeat].osu"));
                }

                Directory.Delete(Path.GetDirectoryName(result.OszPath!)!, true);
            }
        }

        /// <summary>A lyrics file saved in its language's older encoding is read in it, rather than losing its letters.</summary>
        [TestCase(1252, BeatmapLanguage.French, "je t'aime \u00e0 \u00e9t\u00e9 gar\u00e7on")]
        [TestCase(1250, BeatmapLanguage.Polish, "za\u017c\u00f3\u0142\u0107 g\u0119\u015bl\u0105")]
        [TestCase(1251, BeatmapLanguage.Russian, "\u043f\u0440\u0438\u0432\u0435\u0442 \u043c\u0438\u0440")]
        [TestCase(932, BeatmapLanguage.Japanese, "\u541b\u306e\u540d\u306f")]
        [TestCase(949, BeatmapLanguage.Korean, "\uc548\ub155 \uc138\uc0c1")]
        [TestCase(54936, BeatmapLanguage.Chinese, "\u4f60\u597d\u4e16\u754c")]
        public void ALyricsFileInAnOlderEncodingKeepsItsLetters(int codePage, BeatmapLanguage language, string lyric)
        {
            string text = $"[00:01.00]{lyric}\r\n[00:03.00]second line\r\n";
            byte[] bytes = CodePagesEncodingProvider.Instance.GetEncoding(codePage)!.GetBytes(text);

            Assert.That(LyricFileText.Decode(bytes, language), Is.EqualTo(text));
        }

        /// <summary>The names in a lyrics file stand in for what the song file's name does not say.</summary>
        [TestCase("track01.mp3", "[ti: Song [Live] ]\r\n[ar:Someone]\r\n[00:01.00]la", "Someone", "Song [Live]")]
        [TestCase("track01.mp3", "[AR:Someone]\n[ti:]\n[00:01.00]la", "Someone", "track01")]
        [TestCase("track01.mp3", "[ti:Song]\n[00:01.00]la", "Unknown", "Song")]
        [TestCase("track01.mp3", "[00:01.00]la [ar:Someone]", "Unknown", "track01")]
        [TestCase("Artist - Title.mp3", "[ar:Someone]\n[ti:Song]\n[00:01.00]la", "Artist", "Title")]
        public void TheLyricsFileNamesTheSongWhereTheSongFileDoesNot(string audio, string lyrics, string artist, string title)
        {
            string lyricsPath = Path.Combine(tempRoot, "names.lrc");
            File.WriteAllText(lyricsPath, lyrics);

            Assert.That(LyricMapImporter.GuessArtistTitle(audio, lyricsPath), Is.EqualTo((artist, title)));
            Assert.That(LyricMapImporter.GuessArtistTitle(audio, Path.Combine(tempRoot, "gone.lrc")), Is.EqualTo(LyricMapImporter.GuessArtistTitle(audio)));
        }

        /// <summary>
        /// What is no UTF-8 and cannot be read in its language's older encoding either: a language without one, and UTF-16 without
        /// a mark, which is none.
        /// </summary>
        [TestCase(1253, BeatmapLanguage.Other)]
        [TestCase(1200, BeatmapLanguage.Other)]
        [TestCase(1200, BeatmapLanguage.English)]
        public async Task ALyricsFileThatCannotBeReadIsRefused(int codePage, BeatmapLanguage language)
        {
            byte[] bytes = (codePage == 1200 ? Encoding.Unicode : CodePagesEncodingProvider.Instance.GetEncoding(codePage)!)
                .GetBytes("[00:01.00]\u03ba\u03b1\u03bb\u03b7\u03bc\u03ad\u03c1\u03b1 \u03ba\u03cc\u03c3\u03bc\u03b5\r\n[00:03.00]\r\n");

            Assert.That(LyricFileText.Decode(bytes, language), Is.Null);

            string audioPath = Path.Combine(tempRoot, "Some Artist - Some Song.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);

            string lyricsPath = Path.Combine(tempRoot, "lyrics.lrc");
            File.WriteAllBytes(lyricsPath, bytes);

            var result = await LyricMapImporter.BuildOszAsync(audioPath, lyricsPath, "Some Artist", "Some Song", null, new[] { tempRoot }, _ => { },
                CancellationToken.None, languages: new[] { language }).ConfigureAwait(false);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo("This lyrics file could not be read. Save it as UTF-8 and try again"));
        }

        /// <summary>Everything that was read right before still is, whatever the language.</summary>
        [Test]
        public void ALyricsFileInUnicodeIsNeverReadAsAnythingElse([Values(BeatmapLanguage.French, BeatmapLanguage.Japanese, BeatmapLanguage.Unspecified)] BeatmapLanguage language)
        {
            const string text = "caf\u00e9 \u541b\u306e\u540d\u306f";

            Assert.That(LyricFileText.Decode(Encoding.UTF8.GetBytes(text), language), Is.EqualTo(text));
            Assert.That(LyricFileText.Decode(Encoding.UTF8.GetBytes("a \uFFFD b"), language), Is.EqualTo("a \uFFFD b"), "the character itself");
            Assert.That(LyricFileText.Decode(Encoding.UTF8.GetBytes(text).Append((byte)0xE9).ToArray(), language), Is.EqualTo(text + "\uFFFD"), "one damaged byte");

            foreach (var encoding in new[] { Encoding.UTF8, Encoding.Unicode, Encoding.BigEndianUnicode })
                Assert.That(LyricFileText.Decode(encoding.GetPreamble().Concat(encoding.GetBytes(text)).ToArray(), language), Is.EqualTo(text), encoding.WebName);
        }

        /// <summary>Web entities some tools leave in their files are read as the characters they stand for; the ampersand itself is an authoring mark.</summary>
        [TestCase("[00:01.00]I don&#39;t, won&apos;t &quot;go&quot; caf&#xE9;", "[00:01.00]I don't, won't \"go\" caf\u00e9")]
        [TestCase("rock &amp; roll", "rock & roll")]
        [TestCase("me & you &&& Q&A; &#10; &#0; &#xD800;", "me & you &&& Q&A; &#10; &#0; &#xD800;")]
        [TestCase("<tt><body><p>me &amp; you</p></body></tt>", "<tt><body><p>me &amp; you</p></body></tt>")]
        public void EntitiesInALyricsFileAreRead(string text, string expected)
            => Assert.That(LyricFileText.Decode(Encoding.UTF8.GetBytes(text), BeatmapLanguage.English), Is.EqualTo(expected));

        [Test]
        public async Task AnImportReadsALyricsFileInAnOlderEncoding()
        {
            string audioPath = Path.Combine(tempRoot, "Some Artist - Some Song.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);

            string lyricsPath = Path.Combine(tempRoot, "lyrics.lrc");
            File.WriteAllBytes(lyricsPath, Encoding.Latin1.GetBytes("[00:01.00]je t'aime \u00e0 \u00e9t\u00e9 gar\u00e7on\n[00:03.00]\n"));

            var result = await LyricMapImporter.BuildOszAsync(audioPath, lyricsPath, "Some Artist", "Some Song", null, new[] { tempRoot }, _ => { },
                CancellationToken.None, languages: new[] { BeatmapLanguage.French }).ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);

            using (var archive = ZipFile.OpenRead(result.OszPath!))
            {
                var osuEntry = archive.Entries.Single(e => e.FullName.EndsWith(".osu", StringComparison.OrdinalIgnoreCase));
                Assert.That(decode(readEntry(osuEntry)).HitObjects.OfType<TypeBeatHitObject>().Single().Line.RawText, Is.EqualTo("je t'aime a ete garcon"));
            }

            Directory.Delete(Path.GetDirectoryName(result.OszPath!)!, true);
        }

        [Test]
        public void OnlyACompletedSignInNamesTheCreator()
        {
            var api = new DummyAPIAccess();

            api.SetState(APIState.Online);
            Assert.That(LyricMapImportService.Creator(api), Is.EqualTo(api.LocalUser.Value.Username));

            // Until then the session names what was typed to sign in, which may be an email address.
            api.SetState(APIState.Connecting);
            Assert.That(LyricMapImportService.Creator(api), Is.Null);
            Assert.That(LyricMapImportService.Creator(null), Is.Null);
        }

        [Test]
        public async Task LrcOnlyFallbackPackagesSyllableGranularityMap()
        {
            // No aligner reachable from the start dir + line-stamped lyrics -> map from the line stamps alone.
            string audioPath = Path.Combine(tempRoot, "Some Artist - Some Song.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);

            string lyricsPath = Path.Combine(tempRoot, "lyrics.txt");
            File.WriteAllText(lyricsPath, "[00:01.00] hello world\n[00:03.00] second line here\n[00:05.00]\n");

            var (artist, title) = LyricMapImporter.GuessArtistTitle(audioPath);

            var result = await LyricMapImporter.BuildOszAsync(
                audioPath, lyricsPath, artist, title,
                configuredLyricLabPath: null,
                startDirectories: new[] { tempRoot },
                progress: _ => { },
                token: CancellationToken.None).ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(result.OszPath, Is.Not.Null);

            using var archive = ZipFile.OpenRead(result.OszPath!);
            var osuEntry = archive.Entries.Single(e => e.FullName.EndsWith(".osu", StringComparison.OrdinalIgnoreCase));
            var beatmap = decode(readEntry(osuEntry));
            var hitObjects = beatmap.HitObjects.OfType<TypeBeatHitObject>().ToList();

            Assert.That(hitObjects.Count, Is.EqualTo(2));
            // Since backlog 363 (CHOICE B) an LRC import is syllabified once, here: "hello" and
            // "second" carry their natural subdivisions, so the map is Syllable rather than Line.
            Assert.That(hitObjects.All(h => h.Granularity == TimingGranularity.Syllable), Is.True, "expected syllable granularity");
            Assert.That(hitObjects[0].Line.Units[0].SyllableSplits, Is.EqualTo(Syllabifier.SplitPoints("hello")));
            Assert.That(hitObjects[0].Line.RawText, Is.EqualTo("hello world"));
            Assert.That(hitObjects[0].StartTime, Is.EqualTo(1000));

            // Clean up the temp .osz the importer produced outside tempRoot.
            try
            {
                Directory.Delete(Path.GetDirectoryName(result.OszPath!)!, true);
            }
            catch
            {
                // best effort
            }
        }

        #region Enhanced LRC (backlog 356)

        private const string enhanced_lyrics =
            "[00:01.00]a plain line here\n"
            + "[00:05.00]<00:05.00>Never <00:05.40>gonna <00:05.80>give <00:06.10>you <00:06.50>up<00:07.00>\n"
            + "[00:09.00]<00:09.00>out <00:08.00>of <00:09.50>order\n"
            + "[00:12.00]\n";

        /// <summary>
        /// An enhanced LRC short-circuits the ladder like a TTML: with a working aligner INSTALLED
        /// it is still never run, and the word-stamped map lands at Syllable granularity.
        /// </summary>
        [Test]
        public async Task EnhancedLrcSkipsAnInstalledAlignerAndImportsWordTimed()
        {
            string lab = makeLab();
            writeFakePython(lab, importsLoad: true);
            File.WriteAllText(AlignerEnvironment.SetupSentinelFor(lab), "python=3.11\n");
            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.True);

            string audioPath = Path.Combine(tempRoot, "a.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);

            var lines = new List<string>();
            var (result, timing) = await LyricMapImporter.ProduceTimingJsonAsync(
                audioPath, enhanced_lyrics, "A", "B", lab, Array.Empty<string>(),
                line => { lock (lines) lines.Add(line); }, CancellationToken.None).ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(lines, Has.Member(LyricMapImporter.ENHANCED_LRC_PROGRESS));
            Assert.That(lines, Has.None.Contains("aligner"), "the aligner is never consulted");
            Assert.That(lines, Has.None.Contains("no word-level timing"));

            // The one stamp behind its neighbour is clamped, counted and reported.
            Assert.That(result.Notice, Is.EqualTo("1 word stamp was out of order and was clamped"));
            Assert.That(lines, Has.Member(result.Notice));

            Assert.That(TimingJsonLoader.TryParse(timing!, out IReadOnlyList<LyricLine> decoded), Is.True);
            // Syllable, not Word: the once-at-import syllabification (backlog 363) cuts the
            // polysyllabic stamped words exactly as it cuts a plain LRC's or a TTML's.
            Assert.That(TypeBeatEditorOperations.InferGranularity(decoded), Is.EqualTo(TimingGranularity.Syllable));
            Assert.That(decoded[1].Units.Select(u => u.StartTime), Is.EqualTo(new[] { 5000.0, 5400, 5800, 6100, 6500 }));
            Assert.That(decoded[2].Units.Select(u => u.StartTime), Is.EqualTo(new[] { 9000.0, 9000, 9500 }));

            using var document = JsonDocument.Parse(timing!);
            var jsonLines = document.RootElement.GetProperty("lines");
            Assert.That(jsonLines[0].TryGetProperty("words", out _), Is.False, "the unstamped line keeps the plain shape");
            Assert.That(jsonLines[1].GetProperty("words").GetArrayLength(), Is.EqualTo(5));
        }

        [TestCase(".lrc")]
        [TestCase(".elrc")]
        public async Task EnhancedLrcPackagesWithItsNoticeEvenWithAutomaticAlignmentOff(string extension)
        {
            string audioPath = Path.Combine(tempRoot, "Some Artist - Some Song.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);
            string lyricsPath = Path.Combine(tempRoot, "lyrics" + extension);
            File.WriteAllText(lyricsPath, enhanced_lyrics);

            var result = await LyricMapImporter.BuildOszAsync(
                audioPath, lyricsPath, "Some Artist", "Some Song",
                configuredLyricLabPath: null,
                startDirectories: new[] { tempRoot },
                progress: _ => { },
                token: CancellationToken.None,
                useAutomaticAlignment: false).ConfigureAwait(false);

            try
            {
                Assert.That(result.Success, Is.True, result.Error);
                Assert.That(result.Notice, Is.EqualTo("1 word stamp was out of order and was clamped"));

                using var archive = ZipFile.OpenRead(result.OszPath!);
                var osuEntry = archive.Entries.Single(e => e.FullName.EndsWith(".osu", StringComparison.OrdinalIgnoreCase));
                var hitObjects = decode(readEntry(osuEntry)).HitObjects.OfType<TypeBeatHitObject>().ToList();

                Assert.That(hitObjects.Count, Is.EqualTo(3));
                Assert.That(hitObjects.All(h => h.Granularity == TimingGranularity.Syllable), Is.True, "syllabified once at import (backlog 363)");
                Assert.That(hitObjects[1].Line.Units.Select(u => u.StartTime), Is.EqualTo(new[] { 5000d, 5400, 5800, 6100, 6500 }));
                Assert.That(hitObjects[1].Line.Units.Select(u => u.EndTime), Is.EqualTo(new[] { 5400d, 5800, 6100, 6500, 7000 }));
            }
            finally
            {
                try
                {
                    Directory.Delete(Path.GetDirectoryName(result.OszPath!)!, true);
                }
                catch
                {
                    // best effort
                }
            }
        }

        #endregion

        #region The video split (backlog 234)

        [Test]
        public async Task Mp4SourceIsSplitIntoStandaloneAudioPlusBackgroundVideo()
        {
            // A dropped video container becomes TWO files: the extracted audio track (which is what
            // AudioFilename names, what alignment runs on, and what an audio-only download of the set
            // would ship) and the container, kept on as the map's [Events] video. Before the split
            // one file did both jobs, which made an audio-only download silent and let the "delete
            // all videos" maintenance action destroy the song.
            string mp4Path = Path.Combine(tempRoot, "Some Artist - Some Song.mp4");
            File.WriteAllText(mp4Path, "fake video");

            string lyricsPath = Path.Combine(tempRoot, "lyrics.txt");
            File.WriteAllText(lyricsPath, "[00:01.00] one two\n[00:03.00]\n");

            var extractor = FakeAudioTrackExtractor.Producing(".mp3");

            var result = await LyricMapImporter.BuildOszAsync(
                mp4Path, lyricsPath, "Some Artist", "Some Song",
                configuredLyricLabPath: null,
                startDirectories: new[] { tempRoot },
                progress: _ => { },
                token: CancellationToken.None,
                useAutomaticAlignment: true,
                audioExtractor: extractor).ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(extractor.VideoPath, Is.EqualTo(mp4Path), "the container is what gets split");
            Assert.That(extractor.OutputDirectory, Is.EqualTo(Path.GetDirectoryName(result.OszPath)),
                "the extracted file belongs in the import temp dir, which the caller cleans up");
            Assert.That(Directory.GetFileSystemEntries(extractor.OutputDirectory!), Is.EqualTo(new[] { result.OszPath }), "it is in the package now, which is all that stays");

            try
            {
                using var archive = ZipFile.OpenRead(result.OszPath!);

                Assert.Multiple(() =>
                {
                    Assert.That(archive.GetEntry("Some Artist - Some Song.mp3"), Is.Not.Null, "the extracted audio must travel in the set");
                    Assert.That(archive.GetEntry("video.mp4"), Is.Not.Null, "the video must travel in the set too");
                });

                string osuText = readEntry(archive.Entries.Single(e => e.FullName.EndsWith(".osu", StringComparison.OrdinalIgnoreCase)));

                Assert.Multiple(() =>
                {
                    Assert.That(osuText, Does.Contain("AudioFilename: Some Artist - Some Song.mp3"));

                    // Byte-identical to the line the unsplit import has always written: an extraction
                    // is sample-accurate, so the video needs no offset (backlog 232's seam stays at 0).
                    Assert.That(osuText, Does.Contain("Video,0,\"video.mp4\""));

                    // The whole point of splitting BEFORE alignment: the local aligner sees the audio,
                    // never the container. One variable (BuildOszAsync's effectiveAudioPath) is both
                    // what alignment is handed and what AudioFilename is written from, so the decoded
                    // AudioFile IS that pin. It used to be read off the remote aligner stub's first
                    // argument; that seam is gone with the server-side aligner, and a local run cannot
                    // be stubbed (it needs a real lyriclab environment).
                    Assert.That(decode(osuText).Metadata.AudioFile, Is.EqualTo(Path.GetFileName(extractor.ProducedPath)));
                });
            }
            finally
            {
                deleteImportTemp(result.OszPath);
            }
        }

        [Test]
        public async Task WithNoExtractorAVideoImportIsRefused()
        {
            // A video is never a map's audio (osu parity): BASS on Linux decodes no AAC/MP4, so a map
            // whose AudioFilename is an mp4 is silent there. Without an extractor the import FAILS,
            // saying why and what to do, and nothing is packaged.
            string mp4Path = Path.Combine(tempRoot, "Some Artist - Some Song.mp4");
            File.WriteAllText(mp4Path, "fake video");

            string lyricsPath = Path.Combine(tempRoot, "lyrics.txt");
            File.WriteAllText(lyricsPath, "[00:01.00] one two\n[00:03.00]\n");

            var extractor = FakeAudioTrackExtractor.Unavailable("no ffmpeg found on this machine");

            var result = await LyricMapImporter.BuildOszAsync(
                mp4Path, lyricsPath, "Some Artist", "Some Song",
                configuredLyricLabPath: null,
                startDirectories: new[] { tempRoot },
                progress: _ => { },
                token: CancellationToken.None,
                useAutomaticAlignment: true,
                audioExtractor: extractor).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(result.Success, Is.False, "a video must not be packaged as the map's audio");
                Assert.That(result.OszPath, Is.Null);
                Assert.That(result.Error, Does.Contain("no ffmpeg found on this machine"), "the failure says why");
                Assert.That(Directory.Exists(extractor.OutputDirectory), Is.False, "the failed import leaves no temp directory behind");
            });
        }

        [Test]
        public async Task ABlankMapFromAVideoIsSplitToo()
        {
            // The split sits ABOVE the blank/aligned branch, so a video dropped with no lyrics (the
            // "write the words in the editor" import) is split exactly the same way.
            string mp4Path = Path.Combine(tempRoot, "A - B.mp4");
            File.WriteAllText(mp4Path, "fake video");

            var result = await LyricMapImporter.BuildOszAsync(
                mp4Path, lyricsPath: null, "A", "B",
                configuredLyricLabPath: null,
                startDirectories: new[] { tempRoot },
                progress: _ => { },
                token: CancellationToken.None,
                audioExtractor: FakeAudioTrackExtractor.Producing(".mp3")).ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);

            try
            {
                using var archive = ZipFile.OpenRead(result.OszPath!);
                string osuText = readEntry(archive.Entries.Single(e => e.FullName.EndsWith(".osu", StringComparison.OrdinalIgnoreCase)));

                Assert.Multiple(() =>
                {
                    Assert.That(archive.GetEntry("A - B.mp3"), Is.Not.Null);
                    Assert.That(archive.GetEntry("video.mp4"), Is.Not.Null);
                    Assert.That(osuText, Does.Contain("AudioFilename: A - B.mp3"));
                    Assert.That(osuText, Does.Contain("Video,0,\"video.mp4\""));
                });
            }
            finally
            {
                deleteImportTemp(result.OszPath);
            }
        }

        [Test]
        public async Task AFailedExtractionRefusesABlankVideoImportToo()
        {
            // The refusal sits ABOVE the blank/aligned branch, like the split itself: a video dropped
            // with no lyrics fails the same way when its audio cannot be extracted, and the reason the
            // extractor gave (here an encoder failure rather than a missing binary) is carried through.
            string mp4Path = Path.Combine(tempRoot, "A - B.mp4");
            File.WriteAllText(mp4Path, "fake video");

            var result = await LyricMapImporter.BuildOszAsync(
                mp4Path, lyricsPath: null, "A", "B",
                configuredLyricLabPath: null,
                startDirectories: new[] { tempRoot },
                progress: _ => { },
                token: CancellationToken.None,
                audioExtractor: FakeAudioTrackExtractor.Unavailable("Unknown encoder 'libmp3lame'")).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(result.Success, Is.False);
                Assert.That(result.Error, Is.EqualTo(LyricMapImporter.VideoNeedsExtractorMessage("Unknown encoder 'libmp3lame'")));
            });
        }

        [Test]
        public async Task AnExtractedTrackIsProbedToo()
        {
            // The probe runs on whatever becomes the AudioFilename, so an extractor that produced
            // something BASS cannot decode (here an AAC stream under an .mp3 name) fails the import.
            string mp4Path = Path.Combine(tempRoot, "A - B.mp4");
            File.WriteAllText(mp4Path, "fake video");

            var result = await LyricMapImporter.BuildOszAsync(
                mp4Path, lyricsPath: null, "A", "B",
                configuredLyricLabPath: null,
                startDirectories: new[] { tempRoot },
                progress: _ => { },
                token: CancellationToken.None,
                audioExtractor: FakeAudioTrackExtractor.Producing(".mp3", adtsHeader)).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(result.Success, Is.False);
                Assert.That(result.Error, Does.Contain(AudioProbeMessages.Problem(AudioFormatProbe.Probe(new MemoryStream(adtsHeader)))));
            });
        }

        [TestCase(".mp3")]
        [TestCase(".ogg")]
        [TestCase(".wav")]
        public async Task AMislabeledAudioFileIsRefusedNamingWhatItHolds(string extension)
        {
            // The extension is not evidence: an M4A renamed to .mp3 (the commonest way a silent map is
            // made) is still an MP4 container, which BASS on Linux cannot decode. The import fails
            // before alignment, naming what the file holds and what to convert it to.
            string audioPath = Path.Combine(tempRoot, "Some Artist - Some Song" + extension);
            File.WriteAllBytes(audioPath, m4aHeader);

            string lyricsPath = Path.Combine(tempRoot, "lyrics.txt");
            File.WriteAllText(lyricsPath, "[00:01.00] one two\n[00:03.00]\n");

            var lines = new List<string>();

            var result = await LyricMapImporter.BuildOszAsync(
                audioPath, lyricsPath, "Some Artist", "Some Song",
                configuredLyricLabPath: null,
                startDirectories: new[] { tempRoot },
                progress: lines.Add,
                token: CancellationToken.None,
                useAutomaticAlignment: true).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(result.Success, Is.False);
                Assert.That(result.Error, Does.Contain("Some Artist - Some Song" + extension));
                Assert.That(result.Error, Does.Contain("an MP4/M4A container"));
                Assert.That(lines, Has.None.Contains("packaging"), "refused before anything ran");
            });
        }

        [Test]
        public async Task OggVorbisNamedMp3IsAccepted()
        {
            // The other direction of "content, not extension": BASS opens Ogg Vorbis whatever the file
            // is called, so the import does too.
            string audioPath = Path.Combine(tempRoot, "A - B.mp3");
            File.WriteAllBytes(audioPath, oggVorbisHeader);

            var result = await LyricMapImporter.BuildOszAsync(
                audioPath, lyricsPath: null, "A", "B",
                configuredLyricLabPath: null,
                startDirectories: new[] { tempRoot },
                progress: _ => { },
                token: CancellationToken.None).ConfigureAwait(false);

            try
            {
                Assert.That(result.Success, Is.True, result.Error);
            }
            finally
            {
                deleteImportTemp(result.OszPath);
            }
        }

        /// <summary>
        /// Kana, Hangul and Cyrillic are spelled out by the romaniser of the lyrics, with the marks no lyric is typed with. A name with
        /// a kanji or a hanja in it has no one reading and stays, and so does one in any other script.
        /// </summary>
        [TestCase("さくら", null, "sakura")]
        [TestCase("レディー・ガガ", "english", "redii gaga")]
        [TestCase("Eve「ドラマツルギー」", "japanese", "Eve \"doramatsurugii\"")]
        [TestCase("방탄소년단", "korean", "bangtansonyeondan")]
        [TestCase("Кино & Ленинград", "russian", "Kino & Leningrad")]
        [TestCase("Я… #1", null, "Ya... #1")]
        [TestCase("Океан Ельзи", "russian", "Okean Elzi")]
        [TestCase("Океан Ельзи", "ukrainian", "Okean Elzy")]
        [TestCase("夜に駆ける", "japanese", "夜に駆ける")]
        [TestCase("時々", "japanese", "時々")]
        [TestCase("李 이", "korean", "李 이")]
        [TestCase("Μουσική", null, "Μουσική")]
        [TestCase("Кино Μουσική", "russian", "Кино Μουσική")]
        [TestCase("Beyoncé", null, "Beyonce")]
        public void ANameIsRomanisedWhereItsScriptHasOneSpelling(string name, string? language, string expected)
            => Assert.That(OszPackager.RomanisedName(name, language), Is.EqualTo(expected));

        [TestCase("Beyonc\u00E9", "Beyonce")]
        [TestCase("\u3055\u304F\u3089", "sakura")]
        [TestCase("\u591C\u306B\u99C6\u3051\u308B", "\u591C\u306B\u99C6\u3051\u308B")]
        public void AnImportedNameIsStoredAsWrittenAndRomanised(string name, string romanised)
        {
            string audioPath = Path.Combine(tempRoot, "A - B.mp3");
            File.WriteAllText(audioPath, "fake audio");

            string packagePath = Path.Combine(tempRoot, "names.osz");
            var result = OszPackager.PackageOsz(packagePath, name, name, audioPath, LyricMapImporter.BLANK_TIMING_JSON, string.Empty);
            Assert.That(result.Success, Is.True, result.Error);

            using var archive = ZipFile.OpenRead(packagePath);
            var metadata = decode(readEntry(archive.Entries.Single(e => e.FullName.EndsWith(".osu", StringComparison.OrdinalIgnoreCase)))).Metadata;

            Assert.That((metadata.Artist, metadata.ArtistUnicode, metadata.Title, metadata.TitleUnicode), Is.EqualTo((romanised, name, romanised, name)));
        }

        [Test]
        public void ThePackagerRejectsAVideoInTheAudioSlot()
        {
            string mp4Path = Path.Combine(tempRoot, "A - B.mp4");
            File.WriteAllText(mp4Path, "fake video");

            string packagePath = Path.Combine(tempRoot, "video.osz");
            var result = OszPackager.PackageOsz(packagePath, "A", "B", mp4Path, LyricMapImporter.BLANK_TIMING_JSON, string.Empty);

            Assert.Multiple(() =>
            {
                Assert.That(result.Success, Is.False);
                Assert.That(result.Error, Does.StartWith("the map data was rejected:"));
                Assert.That(result.Error, Does.Contain("A - B.mp4"));
                Assert.That(File.Exists(packagePath), Is.False, "nothing is written");
            });
        }

        /// <summary>The start of an M4A: a 32 byte ftyp box (brand M4A) and a moov header.</summary>
        private static readonly byte[] m4aHeader =
        {
            0x00, 0x00, 0x00, 0x20, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'M', (byte)'4', (byte)'A', (byte)' ',
            0x00, 0x00, 0x00, 0x00, (byte)'M', (byte)'4', (byte)'A', (byte)' ', (byte)'m', (byte)'p', (byte)'4', (byte)'2',
            (byte)'i', (byte)'s', (byte)'o', (byte)'m', 0x00, 0x00, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x08, (byte)'m', (byte)'o', (byte)'o', (byte)'v',
        };

        /// <summary>An AAC ADTS frame header (MPEG-4, AAC LC, 44.1 kHz, stereo) and some payload.</summary>
        private static readonly byte[] adtsHeader = { 0xFF, 0xF1, 0x50, 0x80, 0x02, 0x1F, 0xFC, 0x21, 0x00, 0x49, 0x90, 0x02, 0x19 };

        /// <summary>The first page of an Ogg Vorbis stream, as far as the identification header's magic.</summary>
        private static readonly byte[] oggVorbisHeader =
        {
            (byte)'O', (byte)'g', (byte)'g', (byte)'S', 0x00, 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0x01, 0x00, 0x00, 0x00,
            0, 0, 0, 0, 0, 0, 0, 0, 0x01, 0x1E,
            0x01, (byte)'v', (byte)'o', (byte)'r', (byte)'b', (byte)'i', (byte)'s', 0x00, 0x00, 0x00, 0x00, 0x02, 0x44, 0xAC, 0x00, 0x00,
            0, 0, 0, 0, 0x00, 0xEE, 0x02, 0x00, 0, 0, 0, 0, 0xB8, 0x01,
        };

        [Test]
        public void TheFfmpegThatCameWithDemucsIsUsed()
        {
            string demucs = Path.Combine(tempRoot, "demucs");
            string ffmpeg = FfmpegAudioTrackExtractor.FfmpegExeFor(demucs);
            Directory.CreateDirectory(Path.GetDirectoryName(ffmpeg)!);
            File.WriteAllText(ffmpeg, string.Empty);

            Assert.That(FfmpegAudioTrackExtractor.Resolve(null, new[] { tempRoot }, demucs), Is.EqualTo(ffmpeg));
        }

        /// <summary>The map is read without the spaces around the name of its audio file, so the name has none in front.</summary>
        [Test]
        public async Task ASongWhoseNameStartsWithASpaceIsHeard()
        {
            string audio = Path.Combine(tempRoot, " Artist - Song.mp3");
            File.Move(writeFakeAudio(), audio);

            var result = await LyricMapImporter.BuildOszAsync(audio, null, "Artist", "Song", null, new[] { tempRoot }, _ => { },
                CancellationToken.None, useAutomaticAlignment: false).ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);

            using (var archive = System.IO.Compression.ZipFile.OpenRead(result.OszPath!))
            using (var reader = new StreamReader(archive.Entries.Single(e => e.Name.EndsWith(".osu", StringComparison.Ordinal)).Open()))
            {
                string named = reader.ReadToEnd().Split('\n').Single(l => l.StartsWith("AudioFilename:", StringComparison.Ordinal))["AudioFilename:".Length..].Trim();
                Assert.That(archive.Entries.Select(e => e.FullName), Does.Contain(named));
            }

            Directory.Delete(Path.GetDirectoryName(result.OszPath)!, true);
        }

        [Test]
        public async Task ASongWithALongNameIsImported()
        {
            string audio = writeFakeAudio();

            // 100 characters, which is 300 bytes in a file name.
            var result = await LyricMapImporter.BuildOszAsync(audio, null, new string('歌', 40), new string('曲', 60), null, new[] { tempRoot }, _ => { },
                CancellationToken.None, useAutomaticAlignment: false, languages: new[] { BeatmapLanguage.Japanese }).ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(File.Exists(result.OszPath), Is.True);
            Directory.Delete(Path.GetDirectoryName(result.OszPath)!, true);
        }

        [Test]
        public async Task RealFfmpegExtractionProducesAStandaloneAudioFile()
        {
            // The one test that exercises a real container and a real encoder. Self-skipping in the
            // web repo's IsFfmpegAvailable style: the extractor is resolved the way an import would
            // resolve it, and the fixture is SYNTHESISED by that same binary (a 2s tone in an mp4),
            // so no binary media has to be checked into the repo.
            string? ffmpeg = FfmpegAudioTrackExtractor.Resolve(null, new[] { tempRoot });

            if (ffmpeg == null)
                Assert.Ignore("no ffmpeg (aligner venv or PATH); a video import is refused without one.");

            string mp4Path = Path.Combine(tempRoot, "Some Artist - Some Song.mp4");

            if (!synthesiseToneMp4(ffmpeg!, mp4Path, out string synthesisError))
                Assert.Ignore($"this ffmpeg cannot synthesise the fixture: {synthesisError}");

            var lines = new List<string>();
            string outputDir = Path.Combine(tempRoot, "extracted");

            var extraction = await new FfmpegAudioTrackExtractor(null, new[] { tempRoot })
                .ExtractAsync(mp4Path, outputDir, lines.Add, CancellationToken.None).ConfigureAwait(false);

            Assert.That(extraction.Success, Is.True, extraction.Reason);

            string audioPath = extraction.AudioPath!;
            byte[] head = File.ReadAllBytes(audioPath);

            Assert.Multiple(() =>
            {
                Assert.That(Path.GetFileNameWithoutExtension(audioPath), Is.EqualTo("Some Artist - Some Song"), "the extracted file keeps the source stem");

                // Never .m4a/.aac: BASS decodes no AAC on Linux, and neither the editor's audio
                // chooser nor the site's player content types know the extension.
                Assert.That(Path.GetExtension(audioPath), Is.AnyOf(".mp3", ".ogg"));

                Assert.That(head.Length, Is.GreaterThan(1024), "two seconds of encoded audio is never this small");
                Assert.That(looksLikeEncodedAudio(head), Is.True, "the output should start with an ID3 tag, an mpeg frame sync or an Ogg page");
                Assert.That(lines, Does.Contain(FfmpegAudioTrackExtractor.EXTRACTING_NOTICE));
            });
        }

        [Test]
        public async Task APlaylistNamedMp4OpensNothing()
        {
            string? ffmpeg = FfmpegAudioTrackExtractor.Resolve(null, new[] { tempRoot });
            string error = "no ffmpeg";

            if (ffmpeg == null || !synthesiseToneMp4(ffmpeg, Path.Combine(tempRoot, "other.mp4"), out error))
                Assert.Ignore(error);

            string playlist = Path.Combine(tempRoot, "song.mp4");
            File.WriteAllText(playlist, "ffconcat version 1.0\nfile other.mp4\n");

            var extraction = await new FfmpegAudioTrackExtractor(null, new[] { tempRoot })
                .ExtractAsync(playlist, Path.Combine(tempRoot, "extracted"), _ => { }, CancellationToken.None).ConfigureAwait(false);

            Assert.That(extraction.Success, Is.False);
        }

        /// <summary>Writes a two-second tone into an mp4 (aac track) with the given ffmpeg.</summary>
        private static bool synthesiseToneMp4(string ffmpeg, string destination, out string error)
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = ffmpeg,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            foreach (string arg in new[]
                     {
                         "-nostdin", "-y", "-v", "error",
                         "-f", "lavfi", "-i", "sine=frequency=440:duration=2",
                         "-c:a", "aac", destination,
                     })
            {
                psi.ArgumentList.Add(arg);
            }

            try
            {
                using var process = System.Diagnostics.Process.Start(psi)!;
                error = process.StandardError.ReadToEnd().Trim();
                process.StandardOutput.ReadToEnd();
                process.WaitForExit();

                if (process.ExitCode == 0 && new System.IO.FileInfo(destination).Length > 0)
                    return true;

                if (error.Length == 0)
                    error = $"exit code {process.ExitCode}";

                return false;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }

        private static bool looksLikeEncodedAudio(byte[] head)
        {
            if (head.Length < 4)
                return false;

            bool id3 = head[0] == 'I' && head[1] == 'D' && head[2] == '3';
            bool frameSync = head[0] == 0xFF && (head[1] & 0xE0) == 0xE0;
            bool ogg = head[0] == 'O' && head[1] == 'g' && head[2] == 'g' && head[3] == 'S';

            return id3 || frameSync || ogg;
        }

        /// <summary>
        /// Stands in for ffmpeg: writes a text file where a real extraction would put the audio (the
        /// packaging path decodes nothing), or reports itself unavailable. Also records what it was
        /// asked to split, which is how the "alignment gets the extracted file" pin is made.
        /// </summary>
        private class FakeAudioTrackExtractor : IAudioTrackExtractor
        {
            public string? VideoPath;
            public string? OutputDirectory;
            public string? ProducedPath;

            private readonly string? extension;
            private readonly string reason;
            private readonly byte[]? content;

            private FakeAudioTrackExtractor(string? extension, string reason, byte[]? content = null)
            {
                this.extension = extension;
                this.reason = reason;
                this.content = content;
            }

            /// <summary>Writes <paramref name="content"/>, or a minimal valid mp3 when none is given.</summary>
            public static FakeAudioTrackExtractor Producing(string extension, byte[]? content = null) => new FakeAudioTrackExtractor(extension, string.Empty, content);

            public static FakeAudioTrackExtractor Unavailable(string reason) => new FakeAudioTrackExtractor(null, reason);

            public Task<AudioExtractionResult> ExtractAsync(string videoPath, string outputDirectory, Action<string> progress, CancellationToken token)
            {
                VideoPath = videoPath;
                OutputDirectory = outputDirectory;

                if (extension == null)
                    return Task.FromResult(AudioExtractionResult.Unavailable(reason));

                Directory.CreateDirectory(outputDirectory);
                ProducedPath = Path.Combine(outputDirectory, Path.GetFileNameWithoutExtension(videoPath) + extension);
                if (content != null)
                    File.WriteAllBytes(ProducedPath, content);
                else
                    AudioFixtures.WriteMinimalMp3(ProducedPath);

                return Task.FromResult(AudioExtractionResult.Ok(ProducedPath));
            }
        }

        /// <summary>Removes the temp directory the importer produced outside <c>tempRoot</c>.</summary>
        private static void deleteImportTemp(string? oszPath)
        {
            try
            {
                if (oszPath != null)
                    Directory.Delete(Path.GetDirectoryName(oszPath)!, true);
            }
            catch
            {
                // best effort
            }
        }

        #endregion

        [Test]
        public async Task UnstampedLyricsWithoutAlignerFails()
        {
            string audioPath = Path.Combine(tempRoot, "a.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);
            string lyricsPath = Path.Combine(tempRoot, "plain.txt");
            File.WriteAllText(lyricsPath, "just some words\nwith no timestamps\n");

            var result = await LyricMapImporter.BuildOszAsync(
                audioPath, lyricsPath, "A", "B", null, new[] { tempRoot }, _ => { }, CancellationToken.None).ConfigureAwait(false);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("timestamp"));
        }

        [Test]
        public async Task BootstrapReturnsOkWhenEnvironmentAlreadyReady()
        {
            // A built venv exists: bootstrap must short-circuit to Ok (Success) without spawning the
            // setup process. This pins the "Ok result" contract the install notification keys its
            // flip-to-completed on; see TypeBeatSettingsSubsection.startInstall.
            string lab = Path.Combine(tempRoot, "lyriclab");
            Directory.CreateDirectory(lab);
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), "# stub");

            string python = AlignerEnvironment.PythonExeFor(lab);
            Directory.CreateDirectory(Path.GetDirectoryName(python)!);
            File.WriteAllText(python, "stub exe");
            File.WriteAllText(AlignerEnvironment.SetupSentinelFor(lab), "python=3.11\n");
            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.True);

            bool anyProgress = false;
            var result = await AlignerEnvironment.BootstrapEnvironmentAsync(
                lab, _ => anyProgress = true, CancellationToken.None).ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(anyProgress, Is.False, "a ready environment should not emit setup progress");
        }

        [Test]
        public async Task BootstrapFailsWithClearErrorWhenNoSetupScript()
        {
            // No venv and no setup script to build one: bootstrap must fail with a descriptive error
            // (not hang) so the notification surfaces a failure state rather than a stale line.
            string lab = Path.Combine(tempRoot, "lyriclab");
            Directory.CreateDirectory(lab);

            var result = await AlignerEnvironment.BootstrapEnvironmentAsync(
                lab, _ => { }, CancellationToken.None).ConfigureAwait(false);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain(AlignerEnvironment.SetupScriptName));
        }

        [Test]
        public async Task BootstrapFailureShowsAPlainSentenceNotTheRawScriptError()
        {
            // Backlog 349: a failing setup script used to hand its raw output (a PowerShell
            // NativeCommandError record) straight to the player. The player now gets one plain
            // sentence; the raw text goes to the log only.
            string lab = Path.Combine(tempRoot, "lyriclab");
            Directory.CreateDirectory(lab);
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), "# stub");
            File.WriteAllText(Path.Combine(lab, "setup.ps1"), "[Console]::Error.WriteLine('py.exe : No suitable Python runtime found'); exit 103\n");
            File.WriteAllText(Path.Combine(lab, "setup.sh"), "echo 'py.exe : No suitable Python runtime found' >&2\nexit 103\n");

            var lines = new List<string>();
            var result = await AlignerEnvironment.BootstrapEnvironmentAsync(
                lab, line => { lock (lines) lines.Add(line); }, CancellationToken.None).ConfigureAwait(false);

            Assert.That(result.Success, Is.False);
            lock (lines)
                Assert.That(lines, Has.Some.Contains("No suitable Python"), "the fake script's raw error should have streamed as progress");
            Assert.That(result.Error, Does.Contain("could not finish"));
            Assert.That(result.Error, Does.Not.Contain("No suitable Python"));
            Assert.That(result.Error, Does.Not.Contain("103"));
        }

        #region The vocals stem (backlog 392)

        /// <summary>
        /// A lyriclab stub whose script declares version 9 (the first that writes the vocals stem).
        /// </summary>
        private string makeVocalsLab()
        {
            string lab = Path.Combine(tempRoot, "lyriclab");
            Directory.CreateDirectory(lab);
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), $"ALIGNER_VERSION = \"{AlignerEnvironment.PERSISTS_VOCALS_STEM_ALIGNER_VERSION}\"\n");
            return lab;
        }

        [Test]
        public void ProducedVocalsStemIsFoundOnlyForAnAlignerThatWritesIt()
        {
            string lab = makeVocalsLab();
            string outDir = Path.Combine(tempRoot, "out");
            Directory.CreateDirectory(outDir);
            string stem = Path.Combine(outDir, VocalsStem.WAV_FILENAME);
            File.WriteAllBytes(stem, new byte[] { 1, 2, 3 });

            // The stem the aligner wrote is trusted for a version-9 script...
            Assert.That(LyricMapImporter.FindProducedVocalsStem(lab, outDir), Is.EqualTo(stem));

            // ...and ignored for an older one that could not have written it, so a stale file in a
            // reused out dir never becomes a map's vocals waveform.
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), "ALIGNER_VERSION = \"8\"\n");
            Assert.That(LyricMapImporter.FindProducedVocalsStem(lab, outDir), Is.Null);

            // A version-9 script with no stem file (a --no-separate run) is likewise no stem.
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), $"ALIGNER_VERSION = \"{AlignerEnvironment.PERSISTS_VOCALS_STEM_ALIGNER_VERSION}\"\n");
            File.Delete(stem);
            Assert.That(LyricMapImporter.FindProducedVocalsStem(lab, outDir), Is.Null);
        }

        [Test]
        public void PackageOszKeepsTheAlignersLocalPathsOutOfTheMap()
        {
            // A map's files are uploaded with it and downloaded by everyone. The aligner's note on a failed
            // fused pass is the exception's own text, which names files by full path, OS user name included.
            string audioPath = Path.Combine(tempRoot, "audio.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);
            const string lines = "\"song_end_ms\":8000,\"lines\":[{\"text\":\"one two\",\"start_ms\":1000,\"end_ms\":3000}]}";
            const string failed = "{\"version\":2,\"engine\":{\"evidence\":\"mms\",\"evidence_note\":"
                                  + "\"failed: FileNotFoundError: [Errno 2] No such file or directory: 'C:\\\\Users\\\\alice\\\\models\\\\ep.pt'\"}," + lines;

            string oszPath = Path.Combine(tempRoot, "note.osz");
            Assert.That(OszPackager.PackageOsz(oszPath, "A", "B", audioPath, failed, "one two").Success, Is.True);

            using (var archive = ZipFile.OpenRead(oszPath))
            using (var reader = new StreamReader(archive.GetEntry("timing.json")!.Open()))
            {
                string stored = reader.ReadToEnd();

                Assert.That(stored, Does.Not.Contain("alice"));
                Assert.That(stored, Does.Contain("failed: FileNotFoundError"), "what failed is still recorded");
            }

            // Every other document is stored as the aligner wrote it.
            const string ordinary = "{\"version\":2,\"engine\":{\"evidence\":\"mms\",\"evidence_note\":\"not English\"}," + lines;
            Assert.That(TimingJsonPostProcess.DropLocalDetail(ordinary), Is.SameAs(ordinary));
            Assert.That(TimingJsonPostProcess.DropLocalDetail("not json"), Is.EqualTo("not json"));
        }

        [Test]
        [Platform(Exclude = "Win")]
        public void PackageOszNamesTheSongAsEverySystemAllows()
        {
            string audioPath = Path.Combine(tempRoot, "NieR: Automata, what?.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);

            string oszPath = Path.Combine(tempRoot, "named.osz");
            var result = OszPackager.PackageOsz(oszPath, "A", "B", audioPath, LyricMapImporter.BLANK_TIMING_JSON, string.Empty);
            Assert.That(result.Success, Is.True, result.Error);

            using var archive = ZipFile.OpenRead(oszPath);
            using var reader = new StreamReader(archive.Entries.Single(e => e.Name.EndsWith(TypeBeatFileExtensions.DIFFICULTY_WRITTEN, StringComparison.Ordinal)).Open());

            Assert.That(reader.ReadToEnd(), Does.Contain("AudioFilename: NieR Automata, what.mp3"));
            Assert.That(archive.GetEntry("NieR Automata, what.mp3"), Is.Not.Null, "the file has the name the difficulty asks for");
        }

        [Test]
        public void PackageOszCarriesTheVocalsStemUnderItsFixedName()
        {
            string audioPath = Path.Combine(tempRoot, "audio.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);
            string timing = "{\"version\":2,\"song_end_ms\":8000,\"lines\":[{\"text\":\"one two\",\"start_ms\":1000,\"end_ms\":3000}]}";

            string stemWav = Path.Combine(tempRoot, VocalsStem.WAV_FILENAME);
            File.WriteAllBytes(stemWav, new byte[] { 0x52, 0x49, 0x46, 0x46 });

            string oszPath = Path.Combine(tempRoot, "withstem.osz");
            var result = OszPackager.PackageOsz(oszPath, "A", "B", audioPath, timing, "one two", vocalsStemSourcePath: stemWav);

            Assert.That(result.Success, Is.True, result.Error);

            using (var archive = ZipFile.OpenRead(oszPath))
            {
                Assert.That(archive.GetEntry(VocalsStem.WAV_FILENAME), Is.Not.Null, "the stem must travel as vocals.wav so the editor finds it");
                Assert.That(archive.GetEntry(VocalsStem.OGG_FILENAME), Is.Null);
            }

            // An Ogg-sourced stem lands under the Ogg name (the encoder's choice upstream).
            string stemOgg = Path.Combine(tempRoot, "some_encoded.ogg");
            File.WriteAllBytes(stemOgg, new byte[] { 0x4f, 0x67, 0x67, 0x53 });
            string oszOgg = Path.Combine(tempRoot, "oggstem.osz");
            var oggResult = OszPackager.PackageOsz(oszOgg, "A", "B", audioPath, timing, "one two", vocalsStemSourcePath: stemOgg);

            Assert.That(oggResult.Success, Is.True, oggResult.Error);

            using (var archive = ZipFile.OpenRead(oszOgg))
                Assert.That(archive.GetEntry(VocalsStem.OGG_FILENAME), Is.Not.Null, "an encoded stem rides as vocals.ogg");
        }

        [Test]
        public void PackageOszWithoutAStemStillSucceedsAndCarriesNone()
        {
            string audioPath = Path.Combine(tempRoot, "audio.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);
            string timing = "{\"version\":2,\"song_end_ms\":8000,\"lines\":[{\"text\":\"one two\",\"start_ms\":1000,\"end_ms\":3000}]}";

            string oszPath = Path.Combine(tempRoot, "nostem.osz");
            var result = OszPackager.PackageOsz(oszPath, "A", "B", audioPath, timing, "one two");

            Assert.That(result.Success, Is.True, result.Error);

            using var archive = ZipFile.OpenRead(oszPath);
            Assert.That(archive.GetEntry(VocalsStem.WAV_FILENAME), Is.Null);
            Assert.That(archive.GetEntry(VocalsStem.OGG_FILENAME), Is.Null);
        }

        [Test]
        public void VocalsStemFilenameInAcceptsEitherExtension()
        {
            Assert.Multiple(() =>
            {
                Assert.That(VocalsStem.IsStemFileName(VocalsStem.OGG_FILENAME), Is.True);
                Assert.That(VocalsStem.IsStemFileName(VocalsStem.WAV_FILENAME), Is.True);
                Assert.That(VocalsStem.IsStemFileName("VOCALS.OGG"), Is.True, "case-insensitive, matching the realm lookup");
                Assert.That(VocalsStem.IsStemFileName("audio.mp3"), Is.False);
                Assert.That(VocalsStem.IsStemFileName(null), Is.False);
            });
        }

        [Test]
        public void ShippedAlignerPersistsTheVocalsStem()
        {
            // The vendored script must actually copy the stem into its output dir (backlog 392), and
            // only when it separated. Found the way ShippedAlignerAcceptsVocalModes finds it.
            string? vendored = null;

            for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null && vendored == null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "lyriclab", "align_lyrics.py")))
                    vendored = Path.Combine(dir.FullName, "lyriclab", "align_lyrics.py");
            }

            Assert.That(vendored, Is.Not.Null);

            string script = File.ReadAllText(vendored!);

            Assert.Multiple(() =>
            {
                Assert.That(script, Does.Contain("def persist_vocals_stem"));
                Assert.That(script, Does.Contain("persist_vocals_stem(out_dir, stem, wav16)"));
                Assert.That(script, Does.Contain("if not args.no_separate:"), "a --no-separate run aligned on the mix and has no stem to keep");
                Assert.That(AlignerEnvironment.AlignerPersistsVocalsStem(Path.GetDirectoryName(vendored!)!), Is.True);
            });
        }

        #endregion

        #region Setup sentinel and repair (backlog 353)

        private string makeLab()
        {
            string lab = Path.Combine(tempRoot, "lyriclab");
            Directory.CreateDirectory(lab);
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), "# stub");
            return lab;
        }

        /// <summary>
        /// A venv python that really runs: exit 0 whatever it is asked (its "imports load") or exit
        /// non-zero (they do not). On Windows a copy of doskey.exe / where.exe, which do exactly that
        /// for "-c ..." without reading stdin; elsewhere a shell script.
        /// </summary>
        internal static void writeFakePython(string lab, bool importsLoad)
        {
            string python = AlignerEnvironment.PythonExeFor(lab);
            Directory.CreateDirectory(Path.GetDirectoryName(python)!);

            if (OperatingSystem.IsWindows())
            {
                File.Copy(Path.Combine(Environment.SystemDirectory, importsLoad ? "doskey.exe" : "where.exe"), python, overwrite: true);
                return;
            }

            File.WriteAllText(python, importsLoad
                ? "#!/bin/sh\nexit 0\n"
                : "#!/bin/sh\necho \"ModuleNotFoundError: No module named 'torch'\" >&2\nexit 1\n");
            File.SetUnixFileMode(python, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        /// <summary>Fake setup scripts that rebuild a venv WITH its sentinel, noting whether the old venv was still there.</summary>
        private static void writeRebuildingSetupScripts(string lab)
        {
            File.WriteAllText(Path.Combine(lab, "setup.ps1"),
                "if (Test-Path '.venv\\canary.txt') { Set-Content -Path 'saw-canary.txt' -Value 'yes' }\n"
                + "New-Item -ItemType Directory -Force -Path '.venv\\Scripts' | Out-Null\n"
                + "Set-Content -Path '.venv\\Scripts\\python.exe' -Value 'rebuilt'\n"
                + $"Set-Content -Path '.venv\\{AlignerEnvironment.SETUP_SENTINEL_FILE}' -Value 'python=3.11'\n"
                + "exit 0\n");
            File.WriteAllText(Path.Combine(lab, "setup.sh"),
                "if [ -e .venv/canary.txt ]; then echo yes > saw-canary.txt; fi\n"
                + "mkdir -p .venv/bin\necho rebuilt > .venv/bin/python\n"
                + $"echo python=3.11 > .venv/{AlignerEnvironment.SETUP_SENTINEL_FILE}\n"
                + "exit 0\n");
        }

        [Test]
        public async Task BootstrapDoesNotShortCircuitOnASentinelLessVenv()
        {
            // THE bug: a python.exe left by a setup whose torch install failed read as installed, so
            // the setup never ran again. That python cannot even start here (it is a text file).
            string lab = makeLab();
            string python = AlignerEnvironment.PythonExeFor(lab);
            Directory.CreateDirectory(Path.GetDirectoryName(python)!);
            File.WriteAllText(python, "stub exe");

            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.False);
            Assert.That(AlignerEnvironment.EnvironmentNeedsRepair(lab), Is.True);

            var lines = new List<string>();
            var result = await AlignerEnvironment.BootstrapEnvironmentAsync(
                lab, line => { lock (lines) lines.Add(line); }, CancellationToken.None).ConfigureAwait(false);

            // No setup script to rebuild with, so it fails, and it does so without having deleted
            // the venv it had no way to replace.
            Assert.That(result.Success, Is.False, "a sentinel-less venv must not short-circuit to Ok");
            Assert.That(result.Error, Does.Contain(AlignerEnvironment.SetupScriptName));
            Assert.That(File.Exists(python), Is.True);
            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.False);
            lock (lines)
                Assert.That(lines, Has.Some.Contains("checking the existing aligner environment"));
        }

        [Test]
        public async Task BootstrapAdoptsAWorkingSentinelLessVenv()
        {
            // A healthy install from before the sentinel: its imports load, so it is kept as it is
            // and gets the sentinel the setup would have written. No setup script is present, so
            // any attempt to rebuild would fail this test.
            string lab = makeLab();
            writeFakePython(lab, importsLoad: true);
            File.WriteAllText(Path.Combine(lab, ".venv", "canary.txt"), "the existing environment");

            var result = await AlignerEnvironment.BootstrapEnvironmentAsync(lab, _ => { }, CancellationToken.None).ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(File.Exists(AlignerEnvironment.SetupSentinelFor(lab)), Is.True);
            Assert.That(File.Exists(Path.Combine(lab, ".venv", "canary.txt")), Is.True, "adoption must not touch the venv");
            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.True);
        }

        [Test]
        public async Task BootstrapRepairDeletesABrokenVenvAndRerunsSetup()
        {
            // The one-click heal: a sentinel-less venv whose imports fail is deleted BEFORE the setup
            // re-runs (the fake setup notes whether the old venv was still there), and the rebuilt
            // environment is ready.
            string lab = makeLab();
            writeFakePython(lab, importsLoad: false);
            File.WriteAllText(Path.Combine(lab, ".venv", "canary.txt"), "from the broken install");
            writeRebuildingSetupScripts(lab);

            var lines = new List<string>();
            var result = await AlignerEnvironment.BootstrapEnvironmentAsync(
                lab, line => { lock (lines) lines.Add(line); }, CancellationToken.None).ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(File.Exists(Path.Combine(lab, ".venv", "canary.txt")), Is.False, "the broken venv should be gone");
            Assert.That(File.Exists(Path.Combine(lab, "saw-canary.txt")), Is.False, "the venv must be deleted before the setup re-runs");
            Assert.That(File.ReadAllText(AlignerEnvironment.PythonExeFor(lab)).Trim(), Is.EqualTo("rebuilt"));
            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.True);
            lock (lines)
                Assert.That(lines, Has.Some.Contains("incomplete, rebuilding"));
        }

        [Test]
        public async Task BootstrapFailsWhenSetupExitsCleanlyWithoutWritingTheSentinel()
        {
            // A setup that exits 0 but never reached its last act did not complete: plain sentence.
            string lab = makeLab();
            File.WriteAllText(Path.Combine(lab, "setup.ps1"),
                "New-Item -ItemType Directory -Force -Path '.venv\\Scripts' | Out-Null\nSet-Content -Path '.venv\\Scripts\\python.exe' -Value 'x'\nexit 0\n");
            File.WriteAllText(Path.Combine(lab, "setup.sh"), "mkdir -p .venv/bin\necho x > .venv/bin/python\nexit 0\n");

            var result = await AlignerEnvironment.BootstrapEnvironmentAsync(lab, _ => { }, CancellationToken.None).ConfigureAwait(false);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("could not finish"));
            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.False);
        }

        /// <summary>The game's vendored lyriclab/ (the source of the shipped scripts), found above the test binaries.</summary>
        private static string vendoredLyricLab()
        {
            for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "lyriclab");

                if (File.Exists(Path.Combine(candidate, "setup.ps1")) && File.Exists(Path.Combine(candidate, "setup.sh")))
                    return candidate;
            }

            Assert.Fail("the vendored lyriclab/ was not found above the test directory");
            return null!;
        }

        /// <summary>The uv version the shipped setup scripts pin, which they require of a uv on PATH.</summary>
        private static string pinnedUvVersion(string shippedLab)
            => System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(shippedLab, "setup.sh")), "^UV_VERSION='([^']+)'",
                System.Text.RegularExpressions.RegexOptions.Multiline).Groups[1].Value;

        /// <summary>
        /// lyriclab/VENDORED.md records which upstream state the vendored copy matches; the aligner
        /// version it names must be the one the shipped script declares, so a sync cannot leave it behind.
        /// </summary>
        [Test]
        public void VendoredRecordNamesTheShippedAlignerVersion()
        {
            string lab = vendoredLyricLab();
            string? version = AlignerEnvironment.ReadAlignerVersion(lab);

            Assert.That(version, Is.Not.Null);
            Assert.That(File.ReadAllLines(Path.Combine(lab, "VENDORED.md")), Has.Member($"- ALIGNER_VERSION: {version}"));
        }

        [Test]
        public void ShippedSetupScriptsWriteTheSentinelTheGameReads()
        {
            // The sentinel's name is shared by three files; a drift silently makes every install
            // read as needing repair forever (or, the other way, never).
            string lab = vendoredLyricLab();

            Assert.That(File.ReadAllText(Path.Combine(lab, "setup.ps1")), Does.Contain($"$sentinel = '.venv\\{AlignerEnvironment.SETUP_SENTINEL_FILE}'"));
            Assert.That(File.ReadAllText(Path.Combine(lab, "setup.sh")), Does.Contain($"SENTINEL='.venv/{AlignerEnvironment.SETUP_SENTINEL_FILE}'"));

            // And the setup's own import check is the adoption probe's, for each component, so an
            // install the game adopts passed exactly what a fresh setup would have required of it.
            string ps1 = File.ReadAllText(Path.Combine(lab, "setup.ps1"));
            string sh = File.ReadAllText(Path.Combine(lab, "setup.sh"));

            Assert.That(ps1, Does.Contain($"$imports = if ($isDemucs) {{ '{AlignerEnvironment.DEMUCS_IMPORTS}' }} else {{ '{AlignerEnvironment.ALIGNER_IMPORTS}' }}"));
            Assert.That(ps1, Does.Contain("& $py -c \"import $imports\""));
            Assert.That(sh, Does.Contain($"IMPORTS='{AlignerEnvironment.DEMUCS_IMPORTS}'"));
            Assert.That(sh, Does.Contain($"IMPORTS='{AlignerEnvironment.ALIGNER_IMPORTS}'"));
            Assert.That(sh, Does.Contain("\"$PY\" -c \"import $IMPORTS\""));
        }

        /// <summary>
        /// Aligner version 12: the aligner's install no longer carries Demucs, and Demucs is a
        /// component of its own, with the package list both scripts spell the same way.
        /// </summary>
        [Test]
        public void ShippedSetupScriptsInstallTheAlignerAndDemucsApart()
        {
            string lab = vendoredLyricLab();
            string ps1 = File.ReadAllText(Path.Combine(lab, "setup.ps1"));
            string sh = File.ReadAllText(Path.Combine(lab, "setup.sh"));

            Assert.Multiple(() =>
            {
                Assert.That(AlignerEnvironment.ALIGNER_PACKAGES, Does.Not.Contain("demucs"));
                Assert.That(AlignerEnvironment.ALIGNER_IMPORTS, Does.Not.Contain("demucs").And.Contain("transformers"));
                Assert.That(ps1, Does.Contain($"$demucsPackages = '{AlignerEnvironment.DEMUCS_PACKAGES}' -split ' '"));
                Assert.That(sh, Does.Contain($"DEMUCS_PACKAGES='{AlignerEnvironment.DEMUCS_PACKAGES}'"));
                Assert.That(ps1, Does.Contain("[ValidateSet('aligner', 'demucs')]"));
                Assert.That(sh, Does.Contain("--component=aligner|--component=demucs) COMPONENT="));
            });
        }

        /// <summary>
        /// The setup scripts install only files whose hash is in the lock files beside them, so every pin must be in
        /// one, with a hash.
        /// </summary>
        [Test]
        public void EveryPinnedPackageIsInTheLockFilesWithItsHash()
        {
            string lab = vendoredLyricLab();
            string sh = File.ReadAllText(Path.Combine(lab, "setup.sh"));
            const string packages = $"{AlignerEnvironment.ALIGNER_PACKAGES} {AlignerEnvironment.DEMUCS_PACKAGES} {AlignerEnvironment.FUSED_EVIDENCE_PACKAGES} {AlignerEnvironment.ONNX_RUNTIME_PACKAGE} {AlignerEnvironment.ONNX_RUNTIME_PROCESSOR_PACKAGE}";

            Assert.Multiple(() =>
            {
                foreach (string device in new[] { "cpu", "cuda" })
                {
                    string torch = System.Text.RegularExpressions.Regex.Match(sh, $@"{device}\) +TORCH_VERSION='([^']+)'").Groups[1].Value;
                    assertLocked($"torch-{device}.lock", $"torch=={torch} torchaudio=={torch}");
                }

                assertLocked("packages.lock", packages);
            });

            void assertLocked(string file, string pins)
            {
                string text = File.ReadAllText(Path.Combine(lab, file)).ReplaceLineEndings("\n");

                foreach (string pin in pins.Split(' '))
                    Assert.That(text, Does.Match($@"(?m)^{System.Text.RegularExpressions.Regex.Escape(pin)}(\+\w+)?( ;.*)? \\\n +--hash=sha256:[0-9a-f]{{64}}"), $"{pin} in {file}");
            }
        }

        [Test]
        public async Task ShippedSetupScriptRunAgainstAFakeUvEndsReady()
        {
            // The real vendored setup script, driven end to end by the game's bootstrap against a
            // fake uv (nothing is downloaded): uv "venv" drops a python that exits 0 for every
            // "-c" step, "pip" succeeds, "--version" answers the pinned version. PATH is narrowed to
            // the fake plus the system, so a real uv on this machine can never be reached.
            string shipped = vendoredLyricLab();
            string lab = makeLab();
            File.Copy(Path.Combine(shipped, AlignerEnvironment.SetupScriptName), Path.Combine(lab, AlignerEnvironment.SetupScriptName));
            string uvVersion = pinnedUvVersion(shipped);

            string fakeUv = Path.Combine(tempRoot, "fakeuv");
            Directory.CreateDirectory(fakeUv);
            string path;

            if (OperatingSystem.IsWindows())
            {
                File.WriteAllText(Path.Combine(fakeUv, "uv.cmd"), string.Join("\r\n",
                    "@echo off",
                    "if /i \"%~1\"==\"--version\" echo uv " + uvVersion,
                    "if /i \"%~1\"==\"venv\" goto venv",
                    "exit /b 0",
                    ":venv",
                    "if not exist .venv\\Scripts mkdir .venv\\Scripts",
                    "copy /y \"%SystemRoot%\\System32\\doskey.exe\" .venv\\Scripts\\python.exe >nul",
                    "exit /b %errorlevel%") + "\r\n");
                path = string.Join(Path.PathSeparator, fakeUv, Environment.SystemDirectory, Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0"));
            }
            else
            {
                string uv = Path.Combine(fakeUv, "uv");
                File.WriteAllText(uv, "#!/bin/sh\nif [ \"$1\" = --version ]; then echo \"uv " + uvVersion + "\"; fi\nif [ \"$1\" = venv ]; then mkdir -p .venv/bin; printf '#!/bin/sh\\nexit 0\\n' > .venv/bin/python; chmod +x .venv/bin/python; fi\nexit 0\n");
                File.SetUnixFileMode(uv, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                path = string.Join(Path.PathSeparator, fakeUv, "/usr/bin", "/bin");
            }

            string? originalPath = Environment.GetEnvironmentVariable("PATH");
            var lines = new List<string>();
            LyricImportResult result;

            try
            {
                Environment.SetEnvironmentVariable("PATH", path);
                result = await AlignerEnvironment.BootstrapEnvironmentAsync(
                    lab, line => { lock (lines) lines.Add(line); }, CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                Environment.SetEnvironmentVariable("PATH", originalPath);
            }

            lock (lines)
                Assert.That(result.Success, Is.True, $"{result.Error}\n{string.Join("\n", lines)}");

            string sentinel = File.ReadAllText(AlignerEnvironment.SetupSentinelFor(lab));
            Assert.That(sentinel, Does.Contain("python=3.11"));
            Assert.That(sentinel, Does.Contain("device=cpu"));
            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.True);
            lock (lines)
                Assert.That(lines, Has.Some.Contains("verifying the installed packages import"));
        }

        /// <summary>
        /// Backlog 411: both shipped setup scripts install the same required set and the same
        /// version 10 fused-evidence pair (phonemizer, espeakng-loader) by its own call, and fetch
        /// the model files through the aligner's own function; and the pair stays OUT of the import
        /// check that gates the sentinel (and of the adoption probe, which shares it), so a platform
        /// without an espeakng-loader wheel still gets an installed aligner that runs the version 9
        /// path.
        /// </summary>
        [Test]
        public void ShippedSetupScriptsInstallTheFusedEvidencePackages()
        {
            string lab = vendoredLyricLab();
            string ps1 = File.ReadAllText(Path.Combine(lab, "setup.ps1"));
            string sh = File.ReadAllText(Path.Combine(lab, "setup.sh"));

            Assert.Multiple(() =>
            {
                Assert.That(ps1, Does.Contain($"$alignerPackages = '{AlignerEnvironment.ALIGNER_PACKAGES}' -split ' '"));
                Assert.That(sh, Does.Contain($"ALIGNER_PACKAGES='{AlignerEnvironment.ALIGNER_PACKAGES}'"));
                Assert.That(ps1, Does.Contain($"$fusedPackages = '{AlignerEnvironment.FUSED_EVIDENCE_PACKAGES}' -split ' '"));
                Assert.That(sh, Does.Contain($"FUSED_PACKAGES='{AlignerEnvironment.FUSED_EVIDENCE_PACKAGES}'"));
                Assert.That(ps1, Does.Contain("& $uvExe pip install --python $py $locked --excludes $torchLock $fusedPackages"));
                Assert.That(sh, Does.Contain("\"$UV\" pip install --python \"$PY\" $LOCKED --excludes \"$TORCH_LOCK\" $FUSED_PACKAGES"));
                Assert.That(ps1, Does.Contain("align_lyrics.ensure_model_files(component='$modelSet')"));
                Assert.That(sh, Does.Contain("align_lyrics.ensure_model_files(component='$model_set')"));
                Assert.That(ps1, Does.Contain("[switch]$Update"));
                Assert.That(sh, Does.Contain("--update) UPDATE=1 ;;"));

                Assert.That(AlignerEnvironment.ALIGNER_IMPORTS, Does.Not.Contain("phonemizer").And.Not.Contain("espeakng"));
                Assert.That(AlignerEnvironment.ALIGNER_PACKAGES, Does.Not.Contain("phonemizer").And.Not.Contain("espeakng"));
            });
        }

        /// <summary>
        /// Aligner version 14: both setup scripts install ONNX Runtime by its own call on a processor install, and
        /// fetch the converted model's set when it went in, under the name the aligner's own table gives that set; and
        /// the runtime stays OUT of the import check, so a platform without its wheel still gets an installed
        /// aligner that runs the published model.
        /// </summary>
        [Test]
        public void ShippedSetupScriptsInstallOnnxRuntimeOnProcessorInstalls()
        {
            string lab = vendoredLyricLab();
            string ps1 = File.ReadAllText(Path.Combine(lab, "setup.ps1"));
            string sh = File.ReadAllText(Path.Combine(lab, "setup.sh"));
            string aligner = File.ReadAllText(Path.Combine(lab, "align_lyrics.py"));

            Assert.Multiple(() =>
            {
                Assert.That(ps1, Does.Contain($"$runtimePackages = @(\"{AlignerEnvironment.ONNX_RUNTIME_PACKAGE}; platform_machine == 'AMD64'\", "
                                              + $"\"{AlignerEnvironment.ONNX_RUNTIME_PROCESSOR_PACKAGE}; platform_machine != 'AMD64'\")"));
                Assert.That(sh, Does.Contain($"RUNTIME_GPU=\"{AlignerEnvironment.ONNX_RUNTIME_PACKAGE}; "));
                Assert.That(sh, Does.Contain($"RUNTIME_CPU=\"{AlignerEnvironment.ONNX_RUNTIME_PROCESSOR_PACKAGE}; "));
                Assert.That(ps1, Does.Contain("$runtimeList = if ($isDemucs) { @($runtimePackages[0]) } else { $runtimePackages }"));
                Assert.That(ps1, Does.Contain("& $uvExe pip install --python $py $locked --excludes $torchLock $runtimeList"));
                Assert.That(sh, Does.Contain("\"$UV\" pip install --python \"$PY\" $LOCKED --excludes \"$TORCH_LOCK\" \"$RUNTIME_GPU\" \"$RUNTIME_CPU\""));
                // Demucs: the WebGPU build alone, where it exists.
                Assert.That(sh, Does.Contain("\"$UV\" pip install --python \"$PY\" $LOCKED --excludes \"$TORCH_LOCK\" \"$RUNTIME_GPU\" || rc=$?"));
                // An update takes out whichever build is there first: the two cannot share an environment.
                Assert.That(ps1, Does.Contain("& $uvExe pip uninstall --python $py onnxruntime onnxruntime-webgpu"));
                Assert.That(sh, Does.Contain("\"$UV\" pip uninstall --python \"$PY\" onnxruntime onnxruntime-webgpu"));
                Assert.That(ps1, Does.Contain("if ($Device -eq 'cpu') { Install-Runtime }"));
                Assert.That(sh, Does.Contain("[ \"$DEVICE\" = 'cpu' ] && install_runtime"));
                Assert.That(ps1, Does.Contain("$modelSet = if (-not $runtimeInstalled) { $Component } elseif ($isDemucs) { 'demucs-onnx' } else { 'aligner-onnx' }"));
                Assert.That(sh, Does.Contain("model_set='aligner-onnx'"));
                Assert.That(sh, Does.Contain("model_set='demucs-onnx'"));
                Assert.That(aligner, Does.Contain("MODEL_COMPONENTS[\"aligner-onnx\"] = "));
                Assert.That(aligner, Does.Contain("MODEL_COMPONENTS[\"demucs-onnx\"] = "));
                // The published model goes as soon as setup or an update has the converted one in place.
                Assert.That(aligner, Does.Match(@"if keys is None and component == ""aligner-onnx"":\s+retire_published_model\(\)"));

                Assert.That(AlignerEnvironment.ALIGNER_IMPORTS, Does.Not.Contain("onnxruntime"));
                Assert.That(AlignerEnvironment.ALIGNER_PACKAGES, Does.Not.Contain("onnxruntime"));
                Assert.That(AlignerEnvironment.DEMUCS_IMPORTS, Does.Not.Contain("onnxruntime"));
                Assert.That(AlignerEnvironment.DEMUCS_PACKAGES, Does.Not.Contain("onnxruntime"));
            });
        }

        /// <summary>Fake setup scripts that record the arguments they were run with (into setup-args.txt) and exit with <paramref name="exitCode"/>.</summary>
        private static void writeRecordingSetupScripts(string lab, int exitCode)
        {
            File.WriteAllText(Path.Combine(lab, "setup.ps1"), $"Set-Content -Path 'setup-args.txt' -Value ($args -join ' ')\nexit {exitCode}\n");
            File.WriteAllText(Path.Combine(lab, "setup.sh"), $"echo \"$*\" > setup-args.txt\nexit {exitCode}\n");
        }

        /// <summary>A completed install: a venv python whose imports load, its setup sentinel, and a canary in the venv.</summary>
        private string makeCompletedInstall()
        {
            string lab = makeLab();
            writeFakePython(lab, importsLoad: true);
            File.WriteAllText(AlignerEnvironment.SetupSentinelFor(lab), "python=3.11");
            File.WriteAllText(Path.Combine(lab, ".venv", "canary.txt"), "the existing environment");
            return lab;
        }

        [Test]
        public async Task BootstrapRunsTheSetupUpdateOnACompletedInstallWhenAsked()
        {
            // The Update button (InstallAsync) copies new scripts over a completed install. Before
            // backlog 411 the bootstrap then returned at once, so a venv never got the packages the
            // new aligner added. With updateExisting it runs the setup's update mode, in place.
            string lab = makeCompletedInstall();
            writeRecordingSetupScripts(lab, exitCode: 0);
            string argsFile = Path.Combine(lab, "setup-args.txt");

            var plain = await AlignerEnvironment.BootstrapEnvironmentAsync(lab, _ => { }, CancellationToken.None).ConfigureAwait(false);

            Assert.That(plain.Success, Is.True, plain.Error);
            Assert.That(File.Exists(argsFile), Is.False, "without updateExisting a completed install is left as it stands");

            var lines = new List<string>();
            var updated = await AlignerEnvironment.BootstrapEnvironmentAsync(
                lab, line => { lock (lines) lines.Add(line); }, CancellationToken.None, "cpu", updateExisting: true).ConfigureAwait(false);

            Assert.That(updated.Success, Is.True, updated.Error);
            Assert.That(File.Exists(argsFile), Is.True, "the setup script did not run");
            Assert.That(File.ReadAllText(argsFile).Trim(), Does.EndWith(OperatingSystem.IsWindows() ? "-Update" : "--update"));
            Assert.That(File.Exists(Path.Combine(lab, ".venv", "canary.txt")), Is.True, "an update must not touch the venv");
            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.True);
        }

        [Test]
        public async Task BootstrapUpdatesAnAdoptedSentinelLessVenvToo()
        {
            // A pre-sentinel install is adopted in place and then updated, since it is just as
            // likely to lack the new packages.
            string lab = makeLab();
            writeFakePython(lab, importsLoad: true);
            writeRecordingSetupScripts(lab, exitCode: 0);

            var result = await AlignerEnvironment.BootstrapEnvironmentAsync(lab, _ => { }, CancellationToken.None, "cpu", updateExisting: true).ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.True);
            Assert.That(File.ReadAllText(Path.Combine(lab, "setup-args.txt")).Trim(), Does.EndWith(OperatingSystem.IsWindows() ? "-Update" : "--update"));
        }

        /// <summary>
        /// The Demucs install (aligner version 12) runs the same scripts with their component switch;
        /// the aligner's runs carry none (it is the scripts' default), so its command line is unchanged.
        /// </summary>
        [Test]
        public async Task TheDemucsInstallRunsTheSetupWithItsComponentSwitch()
        {
            string lab = makeCompletedInstall();
            writeRecordingSetupScripts(lab, exitCode: 0);
            string argsFile = Path.Combine(lab, "setup-args.txt");

            var demucs = await AlignerEnvironment.BootstrapEnvironmentAsync(lab, _ => { }, CancellationToken.None, "cpu", updateExisting: true,
                component: LocalComponent.Demucs).ConfigureAwait(false);

            Assert.That(demucs.Success, Is.True, demucs.Error);
            Assert.That(File.ReadAllText(argsFile).Trim(), Does.Contain(OperatingSystem.IsWindows() ? "-Component demucs" : "--component=demucs"));

            var aligner = await AlignerEnvironment.BootstrapEnvironmentAsync(lab, _ => { }, CancellationToken.None, "cpu", updateExisting: true).ConfigureAwait(false);

            Assert.That(aligner.Success, Is.True, aligner.Error);
            Assert.That(File.ReadAllText(argsFile), Does.Not.Contain("omponent"));
        }

        /// <summary>
        /// Updating to aligner version 12 UNINSTALLS the previous aligner completely first: its
        /// environment (which carried Demucs), caches and device marker, and the models only it used,
        /// by name AND size, so a same-named file that is not ours stays. htdemucs stays while the
        /// separate Demucs install uses it. An install already on version 12 is not removed.
        /// </summary>
        [Test]
        public void UpdatingToVersion12RemovesThePreviousAlignerCompletely()
        {
            string lab = makeCompletedInstall();
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), "ALIGNER_VERSION = \"11\"\n");
            File.WriteAllText(Path.Combine(lab, AlignerEnvironment.DEVICE_MARKER_FILE), "cpu");
            Directory.CreateDirectory(Path.Combine(lab, "work"));
            Directory.CreateDirectory(Path.Combine(lab, "out"));

            string checkpoints = Path.Combine(tempRoot, "checkpoints");
            Directory.CreateDirectory(checkpoints);

            void fake(string name, long size)
            {
                using var f = File.Create(Path.Combine(checkpoints, name));
                f.SetLength(size);
            }

            fake("model.pt", 1_262_047_414);
            fake("qmul_multilingual_baseline_ca1a3923d6.pt", 57_491_286);
            fake("955717e8-8726e21a.th", 84_141_911);
            fake("someone-elses.pt", 10);

            Assert.That(AlignerEnvironment.MustRemovePreviousAligner(lab, "12"), Is.True);
            Assert.That(AlignerEnvironment.MustRemovePreviousAligner(lab, "11"), Is.False, "a shipped copy before 12 updates in place as before");

            var lines = new List<string>();
            Assert.That(AlignerEnvironment.RemovePreviousAligner(lab, checkpoints, keepDemucsModel: true, lines.Add), Is.Null);

            Assert.Multiple(() =>
            {
                Assert.That(Directory.Exists(Path.Combine(lab, ".venv")), Is.False, "the environment, Demucs and all");
                Assert.That(Directory.Exists(Path.Combine(lab, "work")) || Directory.Exists(Path.Combine(lab, "out")), Is.False);
                Assert.That(File.Exists(Path.Combine(lab, AlignerEnvironment.DEVICE_MARKER_FILE)), Is.False);
                Assert.That(File.Exists(Path.Combine(checkpoints, "model.pt")), Is.False, "MMS_FA");
                Assert.That(File.Exists(Path.Combine(checkpoints, "qmul_multilingual_baseline_ca1a3923d6.pt")), Is.False);
                Assert.That(File.Exists(Path.Combine(checkpoints, "955717e8-8726e21a.th")), Is.True, "kept for the Demucs install");
                Assert.That(File.Exists(Path.Combine(checkpoints, "someone-elses.pt")), Is.True);
                Assert.That(lines, Has.Some.Contains("model.pt"));
            });

            // Without a Demucs install, htdemucs goes too; and a same-named file of another size is not ours.
            fake("model.pt", 123);
            Assert.That(AlignerEnvironment.RemovePreviousAligner(lab, checkpoints, keepDemucsModel: false, _ => { }), Is.Null);
            Assert.That(File.Exists(Path.Combine(checkpoints, "955717e8-8726e21a.th")), Is.False);
            Assert.That(File.Exists(Path.Combine(checkpoints, "model.pt")), Is.True);

            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), "ALIGNER_VERSION = \"12\"\n");
            Assert.That(AlignerEnvironment.MustRemovePreviousAligner(lab, "12"), Is.False);
        }

        [Test]
        public async Task AFailedSetupUpdateKeepsTheInstallAndSaysSo()
        {
            // The install still works without the new packages (the aligner runs its version 9
            // path), so a failed update is said and logged, never returned as a failed install.
            string lab = makeCompletedInstall();
            writeRecordingSetupScripts(lab, exitCode: 1);

            var lines = new List<string>();
            var result = await AlignerEnvironment.BootstrapEnvironmentAsync(
                lab, line => { lock (lines) lines.Add(line); }, CancellationToken.None, "cpu", updateExisting: true).ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.True);
            Assert.That(File.Exists(Path.Combine(lab, ".venv", "canary.txt")), Is.True);
            lock (lines)
                Assert.That(lines, Has.Some.EqualTo(AlignerEnvironment.ENVIRONMENT_UPDATE_INCOMPLETE));
        }

        [Test]
        public async Task ShippedSetupScriptUpdateAgainstAFakeUvInstallsTheNewPackagesInPlace()
        {
            // The real vendored setup script in its update mode, driven by the game's bootstrap
            // against a fake uv that logs every call (nothing is downloaded): the required set, the version 10
            // pair and (a processor install) version 14's ONNX Runtime, installed into the existing venv; no venv
            // created, torch untouched.
            string shipped = vendoredLyricLab();
            string lab = makeCompletedInstall();
            File.Copy(Path.Combine(shipped, AlignerEnvironment.SetupScriptName), Path.Combine(lab, AlignerEnvironment.SetupScriptName));
            string sentinelBefore = File.ReadAllText(AlignerEnvironment.SetupSentinelFor(lab));
            string uvVersion = pinnedUvVersion(shipped);

            string fakeUv = Path.Combine(tempRoot, "fakeuv");
            Directory.CreateDirectory(fakeUv);
            string path;

            if (OperatingSystem.IsWindows())
            {
                // The redirect comes first so a trailing digit in the arguments cannot read as a handle.
                File.WriteAllText(Path.Combine(fakeUv, "uv.cmd"), string.Join("\r\n", "@echo off", ">>uv-calls.txt echo %*",
                    "if /i \"%~1\"==\"--version\" echo uv " + uvVersion, "exit /b 0") + "\r\n");
                path = string.Join(Path.PathSeparator, fakeUv, Environment.SystemDirectory, Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0"));
            }
            else
            {
                string uv = Path.Combine(fakeUv, "uv");
                File.WriteAllText(uv, "#!/bin/sh\necho \"$*\" >> uv-calls.txt\nif [ \"$1\" = --version ]; then echo \"uv " + uvVersion + "\"; fi\nexit 0\n");
                File.SetUnixFileMode(uv, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                path = string.Join(Path.PathSeparator, fakeUv, "/usr/bin", "/bin");
            }

            string? originalPath = Environment.GetEnvironmentVariable("PATH");
            var lines = new List<string>();
            LyricImportResult result;

            try
            {
                Environment.SetEnvironmentVariable("PATH", path);
                result = await AlignerEnvironment.BootstrapEnvironmentAsync(
                    lab, line => { lock (lines) lines.Add(line); }, CancellationToken.None, "cpu", updateExisting: true).ConfigureAwait(false);
            }
            finally
            {
                Environment.SetEnvironmentVariable("PATH", originalPath);
            }

            string callsFile = Path.Combine(lab, "uv-calls.txt");
            // The script's own "is this uv usable" probe (--version) is not an install.
            string[] calls = File.Exists(callsFile)
                ? File.ReadAllLines(callsFile).Select(l => l.Trim()).Where(l => l.Length > 0 && l != "--version").ToArray()
                : Array.Empty<string>();

            lock (lines)
            {
                Assert.Multiple(() =>
                {
                    Assert.That(result.Success, Is.True, $"{result.Error}\n{string.Join("\n", lines)}");
                    Assert.That(lines, Has.Some.Contains("lyriclab environment updated"));
                    Assert.That(lines, Has.None.EqualTo(AlignerEnvironment.ENVIRONMENT_UPDATE_INCOMPLETE));
                    Assert.That(lines, Has.Some.Contains("fetching the model files"));
                    Assert.That(calls, Has.Length.EqualTo(4), string.Join("\n", calls));
                    Assert.That(calls.ElementAtOrDefault(0), Does.StartWith("pip install").And.EndWith(AlignerEnvironment.ALIGNER_PACKAGES));
                    Assert.That(calls.ElementAtOrDefault(1), Does.StartWith("pip install").And.EndWith(" " + AlignerEnvironment.FUSED_EVIDENCE_PACKAGES));
                    Assert.That(calls.ElementAtOrDefault(2), Does.StartWith("pip uninstall").And.EndWith(" onnxruntime onnxruntime-webgpu"));
                    Assert.That(calls.ElementAtOrDefault(3), Does.StartWith("pip install").And.Contain(AlignerEnvironment.ONNX_RUNTIME_PACKAGE + "; ")
                                                                .And.Contain(AlignerEnvironment.ONNX_RUNTIME_PROCESSOR_PACKAGE + "; "));
                    Assert.That(calls, Has.None.Contains(" -r torch-"));
                    Assert.That(File.Exists(Path.Combine(lab, ".venv", "canary.txt")), Is.True);
                    Assert.That(File.ReadAllText(AlignerEnvironment.SetupSentinelFor(lab)), Is.EqualTo(sentinelBefore));
                });
            }
        }

        [Test]
        public async Task ImportWithABrokenSentinelLessVenvPointsAtRepairAndDeletesNothing()
        {
            string lab = makeLab();
            writeFakePython(lab, importsLoad: false);
            string audioPath = Path.Combine(tempRoot, "a.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);

            var lines = new List<string>();
            var (result, timing) = await LyricMapImporter.ProduceTimingJsonAsync(
                audioPath, "just some words\nwith no timestamps\n", "A", "B", lab, Array.Empty<string>(),
                line => { lock (lines) lines.Add(line); }, CancellationToken.None).ConfigureAwait(false);

            Assert.That(result.Success, Is.False);
            Assert.That(timing, Is.Null);
            Assert.That(result.Error, Is.EqualTo(AlignerEnvironment.REPAIR_SUGGESTION));
            Assert.That(AlignerEnvironment.EnvironmentPresent(lab), Is.True, "an import must never delete the venv");
            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.False);
        }

        [Test]
        public async Task ImportAdoptsAWorkingSentinelLessVenv()
        {
            string lab = makeLab();
            writeFakePython(lab, importsLoad: true);
            string audioPath = Path.Combine(tempRoot, "a.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);

            // The fake python then "runs" the aligner and produces nothing, so the import still
            // fails; what is pinned is that the probe adopted the venv on the way.
            await LyricMapImporter.ProduceTimingJsonAsync(
                audioPath, "just some words\n", "A", "B", lab, Array.Empty<string>(), _ => { }, CancellationToken.None).ConfigureAwait(false);

            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.True);
        }

        [Test]
        public void AlignerThatCannotImportItsPackagesSuggestsRepair()
        {
            // The runtime half: an installed (sentinel) venv whose python cannot import torch. The
            // sentinel is withdrawn so Settings offers Repair, and the error says so in words.
            string lab = makeLab();
            writeFakePython(lab, importsLoad: true);
            File.WriteAllText(AlignerEnvironment.SetupSentinelFor(lab), "python=3.11");

            var result = AlignerEnvironment.AlignerFailure(lab, 1, "Traceback (most recent call last):\nModuleNotFoundError: No module named 'torch'");

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo(AlignerEnvironment.REPAIR_SUGGESTION));
            Assert.That(result.Error, Does.Not.Contain("Traceback"));
            Assert.That(AlignerEnvironment.EnvironmentNeedsRepair(lab), Is.True);

            // Any other failure is reported as it always was and leaves the install alone.
            File.WriteAllText(AlignerEnvironment.SetupSentinelFor(lab), "python=3.11");
            var other = AlignerEnvironment.AlignerFailure(lab, 2, "RuntimeError: demucs did not produce vocals.wav");

            Assert.That(other.Error, Does.StartWith("aligner exited with code 2"));
            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.True);
        }

        /// <summary>
        /// Version 10 logs a WARNING when its fused path falls back for want of an OPTIONAL package,
        /// and the line names the missing module. An unrelated failure later in the same run, with
        /// that line still in the tail, must not read as a broken install (which would withdraw the
        /// sentinel of a venv whose required imports load); a real import failure still does.
        /// </summary>
        [Test]
        public void AFusedEvidenceFallbackWarningIsNotAMissingPackage()
        {
            const string warning = "[12:40:02] WARNING: fused evidence failed (RuntimeError: a dependency is missing (No module named 'phonemizer'); "
                                   + "install phonemizer and espeakng-loader); keeping the version 9 path";

            Assert.Multiple(() =>
            {
                Assert.That(AlignerEnvironment.IsMissingPackageFailure($"{warning} | Traceback (most recent call last): | OSError: [Errno 28] No space left on device"), Is.False);
                Assert.That(AlignerEnvironment.IsMissingPackageFailure("WARNING: something optional raised ImportError, carrying on"), Is.False);
                Assert.That(AlignerEnvironment.IsMissingPackageFailure("fallback: hyphenation dictionary en: ModuleNotFoundError: No module named 'pyphen' | "
                                                                     + "Traceback (most recent call last): | OSError: [Errno 28] No space left on device"), Is.False);
                Assert.That(AlignerEnvironment.IsMissingPackageFailure($"{warning} | Traceback (most recent call last): | ModuleNotFoundError: No module named 'torch'"), Is.True);
                Assert.That(AlignerEnvironment.IsMissingPackageFailure("Traceback (most recent call last):\nModuleNotFoundError: No module named 'torch'"), Is.True);
                Assert.That(AlignerEnvironment.IsMissingPackageFailure("ImportError: DLL load failed while importing _C"), Is.True);
            });
        }

        #endregion

        #region Aligner version gate (backlog 410)

        private const string fully_stamped_lyrics = "[00:01.00] hello\n[00:02.00] world\n";

        /// <summary>
        /// A completed install (venv python and setup sentinel) whose script declares
        /// <paramref name="version"/>, null for a version-1 script with no constant. Its python is
        /// the do-nothing fake, so a run that DID happen produces no timing and the ladder falls back
        /// to the line stamps, which is what makes a refusal distinguishable from a run.
        /// </summary>
        private string makeInstalledLab(string? version)
        {
            string lab = makeLab();
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), version == null ? "# predates the constant\n" : $"ALIGNER_VERSION = \"{version}\"\n");
            writeFakePython(lab, importsLoad: true);
            File.WriteAllText(AlignerEnvironment.SetupSentinelFor(lab), "python=3.11\n");
            Assert.That(AlignerEnvironment.EnvironmentReady(lab), Is.True);
            return lab;
        }

        private string writeFakeAudio()
        {
            string audioPath = Path.Combine(tempRoot, "Some Artist - Some Song.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);
            return audioPath;
        }

        [TestCase("8", "9", AlignerVersionStatus.Older)]
        [TestCase(null, "9", AlignerVersionStatus.Older)]
        [TestCase("10", "9", AlignerVersionStatus.Newer)]
        [TestCase("9", "9", AlignerVersionStatus.Matches)]
        [TestCase(null, "1", AlignerVersionStatus.Matches)]
        [TestCase("9b", "9", AlignerVersionStatus.Different)]
        [TestCase("9b", "9b", AlignerVersionStatus.Matches)]
        [TestCase("8", null, AlignerVersionStatus.Matches)]
        public void VersionRuleRefusesAnyMismatch(string? installed, string? shipped, AlignerVersionStatus expected)
        {
            Assert.That(LocalAlignerVersion.Compare(installed, shipped), Is.EqualTo(expected));
            Assert.That(LocalAlignerVersion.StatusOf(false, installed, shipped), Is.EqualTo(AlignerVersionStatus.Matches), "nothing installed is never a mismatch");
        }

        /// <summary>
        /// The guard every import entry point goes through: an installed aligner of any version but the
        /// required one is refused with the advice, and never run (no "aligner unavailable ... trying
        /// next option" line, which a run of the fake python would produce on its way to the line
        /// stamps), and the import does NOT quietly fall back to those stamps.
        /// </summary>
        [TestCase("8", "your local auto-aligner is out of date (v8, this version of type!beat needs v9). "
                       + "Update it in Settings > Experimental > Lyric timing to use automatic alignment")]
        [TestCase(null, "your local auto-aligner is out of date (v1, this version of type!beat needs v9). "
                        + "Update it in Settings > Experimental > Lyric timing to use automatic alignment")]
        [TestCase("10", "your local auto-aligner is from a newer version of type!beat (v10, this version of type!beat needs v9). "
                        + "Reinstall it in Settings > Experimental > Lyric timing to use automatic alignment")]
        public async Task MismatchedAlignerIsRefusedAndNeverRun(string? installedVersion, string expectedError)
        {
            string lab = makeInstalledLab(installedVersion);
            string audioPath = writeFakeAudio();

            var lines = new List<string>();
            var (result, timing) = await LyricMapImporter.ProduceTimingJsonAsync(
                audioPath, fully_stamped_lyrics, "A", "B", lab, Array.Empty<string>(),
                line => { lock (lines) lines.Add(line); }, CancellationToken.None,
                useAutomaticAlignment: true, requiredAlignerVersion: "9").ConfigureAwait(false);

            Assert.That(result.Success, Is.False, "refused, not fallen back to the line stamps");
            Assert.That(timing, Is.Null);
            Assert.That(result.Error, Is.EqualTo(expectedError));

            lock (lines)
                Assert.That(lines, Has.None.Contains("trying next option"), "the aligner never ran");
        }

        /// <summary>
        /// The packaging entry point refuses the same way with automatic alignment on, and with it off
        /// imports exactly as before: the line-stamp path never consults the aligner, mismatched or not.
        /// </summary>
        [Test]
        public async Task BuildOszRefusesAMismatchedAlignerOnlyWhenAlignmentIsOn()
        {
            string lab = makeInstalledLab("8");
            string audioPath = writeFakeAudio();
            string lyricsPath = Path.Combine(tempRoot, "lyrics.lrc");
            File.WriteAllText(lyricsPath, fully_stamped_lyrics);

            var lines = new List<string>();
            var refused = await LyricMapImporter.BuildOszAsync(audioPath, lyricsPath, "Some Artist", "Some Song", lab, Array.Empty<string>(),
                line => { lock (lines) lines.Add(line); }, CancellationToken.None, useAutomaticAlignment: true, requiredAlignerVersion: "9").ConfigureAwait(false);

            Assert.That(refused.Success, Is.False);
            Assert.That(refused.Error, Does.StartWith("your local auto-aligner is out of date (v8, this version of type!beat needs v9)"));
            lock (lines)
                Assert.That(lines, Has.None.Contains("trying next option"), "the aligner never ran");

            var lineStamped = await LyricMapImporter.BuildOszAsync(audioPath, lyricsPath, "Some Artist", "Some Song", lab, Array.Empty<string>(),
                _ => { }, CancellationToken.None, useAutomaticAlignment: false, requiredAlignerVersion: "9").ConfigureAwait(false);

            Assert.That(lineStamped.Success, Is.True, lineStamped.Error);
        }

        /// <summary>
        /// Lyrics that need no aligner (an enhanced LRC carries its own word stamps) import with
        /// automatic alignment on even when the installed aligner mismatches: the refusal sits where
        /// the aligner would run, not in front of the whole ladder.
        /// </summary>
        [Test]
        public async Task WordStampedLyricsImportPastAMismatchedAligner()
        {
            string lab = makeInstalledLab("8");
            string audioPath = writeFakeAudio();

            var (result, timing) = await LyricMapImporter.ProduceTimingJsonAsync(
                audioPath, enhanced_lyrics, "A", "B", lab, Array.Empty<string>(), _ => { }, CancellationToken.None,
                useAutomaticAlignment: true, requiredAlignerVersion: "9").ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(timing, Is.Not.Null);
        }

        /// <summary>
        /// A matching aligner that runs and fails (the do-nothing fake writes no timing.json) still
        /// falls back to the line stamps, but the result says the word timing failed. A caller that
        /// allows no fallback (the editor's re-align) gets the failure instead.
        /// </summary>
        [Test]
        public async Task AFailedAlignerRunFallsBackToTheLineStampsWithANotice()
        {
            string lab = makeInstalledLab("9");
            string audioPath = writeFakeAudio();

            var (result, timing) = await LyricMapImporter.ProduceTimingJsonAsync(
                audioPath, fully_stamped_lyrics, "A", "B", lab, Array.Empty<string>(), _ => { }, CancellationToken.None,
                useAutomaticAlignment: true, requiredAlignerVersion: "9").ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(timing, Is.Not.Null);
            Assert.That(result.Notice, Does.StartWith("word timing failed: the aligner produced no timing.json"));
            Assert.That(result.Notice, Does.EndWith("; this map is line-timed"));

            var (refused, refusedTiming) = await LyricMapImporter.ProduceTimingJsonAsync(
                audioPath, fully_stamped_lyrics, "A", "B", lab, Array.Empty<string>(), _ => { }, CancellationToken.None,
                useAutomaticAlignment: true, requiredAlignerVersion: "9", allowLineFallback: false).ConfigureAwait(false);

            Assert.That(refused.Success, Is.False, "no line-timed fallback after a failed run");
            Assert.That(refusedTiming, Is.Null);
            Assert.That(refused.Error, Does.Contain("(the aligner produced no timing.json"));
        }

        /// <summary>Automatic alignment off never runs the aligner, so its line-timed result carries no such notice.</summary>
        [Test]
        public async Task LineStampsWithAlignmentOffCarryNoFallbackNotice()
        {
            string lab = makeInstalledLab("9");

            var (result, timing) = await LyricMapImporter.ProduceTimingJsonAsync(
                writeFakeAudio(), fully_stamped_lyrics, "A", "B", lab, Array.Empty<string>(), _ => { }, CancellationToken.None,
                useAutomaticAlignment: false, requiredAlignerVersion: "9", allowLineFallback: false).ConfigureAwait(false);

            Assert.That(result.Success, Is.True, result.Error);
            Assert.That(timing, Is.Not.Null);
            Assert.That(result.Notice, Is.Null);
        }

        [Test]
        public void MatchingOrUnrequiredVersionIsNotRefused()
        {
            string lab = makeInstalledLab("9");

            Assert.That(AlignerEnvironment.AlignerVersionRefusal(lab, "9"), Is.Null);
            Assert.That(AlignerEnvironment.AlignerVersionRefusal(lab, null), Is.Null, "no required version checks nothing");
            Assert.That(AlignerEnvironment.AlignerVersionRefusal(lab, "10"), Does.StartWith("your local auto-aligner is out of date (v9, this version of type!beat needs v10)"));
        }

        #endregion

        #region Isolated vocals without alignment (backlog 414)

        private const string separate_only_version = "11";

        /// <summary>
        /// A stand-in for the <c>--separate-only</c> subprocess: records each start info's file name,
        /// working directory, arguments and UTF-8 environment, then does what <c>behaviour</c>
        /// says. "ok" writes a vocals.wav into the -o dir and exits 0 as the script does; "silent" exits
        /// 0 having written nothing; "fail" exits 1 with a traceback tail; "throw" cannot start;
        /// "cancel" fires <c>cancel</c> mid-run; "cache" does what "ok" does through the work folder, as the script does.
        /// </summary>
        private sealed class FakeSeparation
        {
            public readonly List<(string FileName, string WorkingDirectory, List<string> Args, string? Utf8)> Runs = new List<(string, string, List<string>, string?)>();

            /// <summary>What each "cache" run wrote: the song itself, for vocals.</summary>
            public readonly List<byte[]> Stems = new List<byte[]>();

            private readonly string behaviour;
            private readonly CancellationTokenSource? cancel;

            public FakeSeparation(string behaviour = "ok", CancellationTokenSource? cancel = null)
            {
                this.behaviour = behaviour;
                this.cancel = cancel;
            }

            public Task<(int ExitCode, string Tail)> Run(System.Diagnostics.ProcessStartInfo psi, Action<string> progress, CancellationToken token)
            {
                var args = psi.ArgumentList.ToList();
                Runs.Add((psi.FileName, psi.WorkingDirectory, args, psi.Environment.TryGetValue("PYTHONUTF8", out string? utf8) ? utf8 : null));

                switch (behaviour)
                {
                    case "ok":
                        string outDir = args[args.IndexOf("-o") + 1];
                        Directory.CreateDirectory(outDir);
                        File.WriteAllBytes(Path.Combine(outDir, VocalsStem.WAV_FILENAME), new byte[] { 0x52, 0x49, 0x46, 0x46 });
                        progress("[12:00:00] separation: running demucs (htdemucs) on cpu ...");
                        return Task.FromResult((0, string.Empty));

                    case "cache":
                        string work = Path.Combine(psi.WorkingDirectory, "work");
                        string name = Path.GetFileNameWithoutExtension(args[1]);
                        string decoded = keep(args[1], Path.Combine(work, name + ".wav"));
                        string vocals = keep(decoded, Path.Combine(work, "htdemucs", name, "vocals.wav"));
                        string stem = keep(vocals, Path.Combine(work, name + ".vocals16k.wav"));
                        string destination = args[args.IndexOf("-o") + 1];
                        Directory.CreateDirectory(destination);
                        File.Copy(stem, Path.Combine(destination, VocalsStem.WAV_FILENAME), overwrite: true);
                        Stems.Add(File.ReadAllBytes(stem));
                        return Task.FromResult((0, string.Empty));

                    case "silent":
                        return Task.FromResult((0, string.Empty));

                    case "fail":
                        return Task.FromResult((1, "Traceback (most recent call last): | RuntimeError: demucs did not produce vocals.wav"));

                    case "cancel":
                        cancel!.Cancel();
                        return Task.FromResult((int.MinValue, string.Empty));

                    default:
                        throw new System.ComponentModel.Win32Exception("The system cannot find the file specified.");
                }
            }
        }

        /// <summary>The script's rule for each file it keeps: made from <paramref name="source"/> unless there is one that is at least as new.</summary>
        private static string keep(string source, string kept)
        {
            if (!File.Exists(kept) || File.GetLastWriteTimeUtc(kept) < File.GetLastWriteTimeUtc(source))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
                File.WriteAllBytes(kept, File.ReadAllBytes(source));
            }

            return kept;
        }

        /// <summary>A song called audio.mp3 in a folder of its own, there for longer than any import.</summary>
        private string writeSameNamedSong(string folder)
        {
            string path = Path.Combine(tempRoot, folder, "audio.mp3");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            AudioFixtures.WriteMinimalMp3(path);
            File.AppendAllText(path, folder);
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));
            return path;
        }

        /// <summary>The script keeps what it makes of a song under the name of its file, and "audio.mp3" is the name of many.</summary>
        [Test]
        public async Task ASecondSongOfTheSameFileNameGetsItsOwnVocals()
        {
            string lab = makeInstalledLab(separate_only_version);
            var separation = new FakeSeparation("cache");

            foreach (string folder in new[] { "first", "second" })
            {
                string song = writeSameNamedSong(folder);
                var result = await LyricMapImporter.BuildOszAsync(song, writeStampedLyrics(), "Some Artist", folder, lab, Array.Empty<string>(),
                    _ => { }, CancellationToken.None, useAutomaticAlignment: false, isolateVocals: true, demucsDir: lab, vocalsSeparationRunner: separation.Run).ConfigureAwait(false);

                deleteOszDir(result);
                Assert.That(result.Success, Is.True, result.Error);
                Assert.That(separation.Stems.Last(), Is.EqualTo(File.ReadAllBytes(song)), $"the vocals of the {folder} song");
            }
        }

        /// <summary>
        /// A python that "aligns" as the script does: the song is decoded into the work folder, under the rule <see cref="keep"/>
        /// has, and the words are the text of what was decoded.
        /// </summary>
        private static void writeAligningPython(string lab)
        {
            if (OperatingSystem.IsWindows())
                Assert.Ignore("the stand-in is a shell script");

            string python = AlignerEnvironment.PythonExeFor(lab);
            File.WriteAllText(python, """
                                      #!/bin/sh
                                      audio="$2"
                                      while [ $# -gt 0 ]; do [ "$1" = "-o" ] && out="$2"; shift; done
                                      file=$(basename "$audio")
                                      name="${file%.*}"
                                      mkdir -p work "$out"
                                      if [ ! -e "work/$name.wav" ] || [ "$audio" -nt "work/$name.wav" ]; then cp "$audio" "work/$name.wav"; fi
                                      cp "work/$name.wav" "work/$name.mix16k.wav"
                                      echo model > "work/emissions_0123456789abcdef.pt"
                                      grep -q broken "work/$name.wav" && exit 1
                                      printf '{"version": 2, "audio": "%s", "song_end_ms": 8000, "lines": [{"text": "%s", "start_ms": 1000, "end_ms": 3000}]}' "$file" "$(cat "work/$name.wav")" > "$out/$name.timing.json"
                                      """.ReplaceLineEndings("\n") + "\n");
        }

        [Test]
        public async Task ASecondSongOfTheSameFileNameIsAlignedToItself()
        {
            string lab = makeInstalledLab(separate_only_version);
            writeAligningPython(lab);

            foreach (string folder in new[] { "first", "second" })
            {
                string song = writeSameNamedSong(folder);
                File.WriteAllText(song, $"the {folder} song");
                File.SetLastWriteTimeUtc(song, DateTime.UtcNow.AddDays(-1));

                var (result, timing) = await LyricMapImporter.ProduceTimingJsonAsync(
                    song, "some words", "Some Artist", folder, lab, Array.Empty<string>(), _ => { }, CancellationToken.None).ConfigureAwait(false);

                Assert.That(result.Success, Is.True, result.Error);
                Assert.That(timing, Does.Contain($"the {folder} song"));
                Assert.That(timing, Does.Contain("\"audio.mp3\""), "the map's record of its timing names the song's own file");
            }
        }

        /// <summary>
        /// The script keeps the decoded song, some 45 MB of it, after every run. That of the last song stays, for a run that is
        /// repeated; the rest goes, with what runs left behind before this was tidied. The model's output and files of other names stay.
        /// </summary>
        [Test]
        public async Task OnlyTheLastSongsSoundStaysInTheWorkFolder()
        {
            string lab = makeInstalledLab(separate_only_version);
            writeAligningPython(lab);

            string work = Path.Combine(lab, "work");
            string guid = Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(Path.Combine(work, "htdemucs", guid));

            foreach (string file in new[] { $"{guid}.wav", $"{guid}.mix16k.wav", $"htdemucs/{guid}/vocals.wav", "My Song.wav" })
                File.WriteAllText(Path.Combine(work, file), "sound");

            await align("first song").ConfigureAwait(false);
            string[] afterFirst = keptFiles();
            await align("second song").ConfigureAwait(false);
            string[] afterSecond = keptFiles();
            await align("second song").ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(afterFirst, Has.Length.EqualTo(4).And.Contains("My Song.wav").And.Contains("emissions_0123456789abcdef.pt"));
                Assert.That(afterSecond, Has.Length.EqualTo(4).And.Contains("My Song.wav").And.Contains("emissions_0123456789abcdef.pt"));
                Assert.That(afterSecond, Is.Not.EqualTo(afterFirst), "one song's sound took the place of the other's");
                Assert.That(keptFiles(), Is.EqualTo(afterSecond));
            });

            await align("broken song").ConfigureAwait(false);
            Assert.That(keptFiles(), Is.EqualTo(new[] { "My Song.wav", "emissions_0123456789abcdef.pt" }), "nothing half made is trusted later");

            string[] keptFiles() => Directory.GetFiles(work, "*", SearchOption.AllDirectories).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray()!;

            // As the editor does it: a new copy of the song each time.
            Task align(string content)
            {
                string song = Path.Combine(tempRoot, Guid.NewGuid().ToString("N") + ".mp3");
                File.WriteAllText(song, content);
                return LyricMapImporter.ProduceTimingJsonAsync(song, "some words", "A", "B", lab, Array.Empty<string>(), _ => { }, CancellationToken.None);
            }
        }

        /// <summary>As above for Demucs, whose work folder and output folder are its own.</summary>
        [Test]
        public async Task OnlyTheLastSeparationsSoundIsKept()
        {
            string lab = makeInstalledLab(separate_only_version);

            foreach (string folder in new[] { "first", "second" })
            {
                var separated = await LyricMapImporter.SeparateVocalsForEditorAsync(lab, writeSameNamedSong(folder), Array.Empty<string>(),
                    _ => { }, CancellationToken.None, new FakeSeparation("cache").Run).ConfigureAwait(false);

                Assert.That(separated.Success, Is.True, separated.Error);
                Directory.Delete(Path.GetDirectoryName(separated.StemPath)!, true);
            }

            Assert.That(Directory.GetFiles(Path.Combine(lab, "work"), "*", SearchOption.AllDirectories), Has.Length.EqualTo(3), "the song, its vocals, and those at 16 kHz");
            Assert.That(Directory.GetFiles(Path.Combine(lab, "out"), "*", SearchOption.AllDirectories), Is.Empty);
        }

        /// <summary>
        /// Earlier versions gave the script the player's own file, so an import's sound was kept under that file's name. In an
        /// install the game made, which has the marker of its setup, it goes too. Any other folder may be someone's own checkout.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public async Task TheSoundOfEarlierImportsGoesFromTheGamesOwnInstall(bool installedByGame)
        {
            string lab = makeInstalledLab(separate_only_version);
            string work = Path.Combine(lab, "work");

            if (installedByGame)
                File.WriteAllText(Path.Combine(lab, AlignerEnvironment.DEVICE_MARKER_FILE), "cpu");

            Directory.CreateDirectory(Path.Combine(work, "htdemucs", "My_Song"));

            foreach (string file in new[] { "My_Song.wav", "My_Song.mix16k.wav", "My_Song.vocals16k.wav", "htdemucs/My_Song/vocals.wav", "emissions_0123456789abcdef.pt" })
                File.WriteAllText(Path.Combine(work, file), "kept");

            var separated = await LyricMapImporter.SeparateVocalsForEditorAsync(lab, writeSameNamedSong("first"), Array.Empty<string>(),
                _ => { }, CancellationToken.None, new FakeSeparation("cache").Run).ConfigureAwait(false);

            Assert.That(separated.Success, Is.True, separated.Error);
            Directory.Delete(Path.GetDirectoryName(separated.StemPath)!, true);

            string[] files = Directory.GetFiles(work, "*", SearchOption.AllDirectories);

            Assert.Multiple(() =>
            {
                Assert.That(files.Count(f => f.Contains("My_Song")), Is.EqualTo(installedByGame ? 0 : 4));
                Assert.That(files.Count(f => !f.Contains("My_Song")), Is.EqualTo(4), "the model's output, and the last song with its vocals, also at 16 kHz");
            });
        }

        private string writeStampedLyrics()
        {
            string lyricsPath = Path.Combine(tempRoot, "lyrics.lrc");
            File.WriteAllText(lyricsPath, fully_stamped_lyrics);
            return lyricsPath;
        }

        private static bool carriesAStem(LyricImportResult result)
        {
            using var archive = ZipFile.OpenRead(result.OszPath!);
            return archive.GetEntry(VocalsStem.WAV_FILENAME) != null || archive.GetEntry(VocalsStem.OGG_FILENAME) != null;
        }

        private static void deleteOszDir(LyricImportResult result)
        {
            try
            {
                if (result.OszPath != null)
                    Directory.Delete(Path.GetDirectoryName(result.OszPath)!, true);
            }
            catch
            {
                // best effort
            }
        }

        /// <summary>
        /// A line-stamped import with automatic alignment off never aligns, so it never had a stem.
        /// Asked to isolate the vocals with local Demucs installed (its own install since aligner
        /// version 12; the lab plays it here), it runs the script's --separate-only mode with that
        /// install's python in UTF-8 and packages the stem it wrote.
        /// </summary>
        [Test]
        public async Task ALineStampedImportSeparatesTheVocalsWhenAsked()
        {
            string lab = makeInstalledLab(separate_only_version);
            string audioPath = writeFakeAudio();
            var separation = new FakeSeparation();
            var lines = new List<string>();

            var result = await LyricMapImporter.BuildOszAsync(audioPath, writeStampedLyrics(), "Some Artist", "Some Song", lab, Array.Empty<string>(),
                line => { lock (lines) lines.Add(line); }, CancellationToken.None, useAutomaticAlignment: false, requiredAlignerVersion: separate_only_version,
                isolateVocals: true, demucsDir: lab, vocalsSeparationRunner: separation.Run).ConfigureAwait(false);

            try
            {
                Assert.That(result.Success, Is.True, result.Error);
                Assert.That(separation.Runs, Has.Count.EqualTo(1));

                var run = separation.Runs.Single();
                string expectedOut = Path.Combine(lab, "out", "typebeat_vocals_Some Artist - Some Song");

                Assert.Multiple(() =>
                {
                    Assert.That(run.FileName, Is.EqualTo(AlignerEnvironment.PythonExeFor(lab)));
                    Assert.That(run.WorkingDirectory, Is.EqualTo(lab));
                    Assert.That(run.Args, Is.EqualTo(new[] { "align_lyrics.py", run.Args[1], "--separate-only", "-o", expectedOut }));
                    Assert.That(run.Utf8, Is.EqualTo("1"), "demucs prints the track's name, which must not kill a non-Latin title");
                    Assert.That(carriesAStem(result), Is.True, "the separated stem is packaged");
                    Assert.That(result.Notice, Is.Null);
                });

                lock (lines)
                {
                    Assert.That(lines, Has.Member(LyricMapImporter.SEPARATING_VOCALS_PROGRESS));
                    Assert.That(lines.IndexOf(LyricMapImporter.SEPARATING_VOCALS_PROGRESS), Is.LessThan(lines.IndexOf("packaging map")), "separated before packaging");
                }
            }
            finally
            {
                deleteOszDir(result);
            }
        }

        /// <summary>
        /// A process the GPU driver killed (an access violation, an abort) is run again without the GPU. The
        /// script's own failures are not: it has already tried the CPU by then.
        /// </summary>
        [TestCase(-1073741819, true, 2)]
        [TestCase(3, true, 2)]
        [TestCase(139, true, 2)]
        [TestCase(0, true, 1)]
        [TestCase(1, true, 1)]
        [TestCase(2, true, 1)]
        [TestCase(ImportProcessRunner.CANCELLED_EXIT_CODE, true, 1)]
        [TestCase(-1073741819, false, 1)]
        public async Task AProcessThatDiesOnTheGpuIsRunAgainOnTheCpu(int firstExit, bool gpu, int expectedRuns)
        {
            var psi = new System.Diagnostics.ProcessStartInfo();

            foreach (string arg in gpu ? new[] { "align_lyrics.py", "a.mp3", "--device", "cuda", "--anchors", "ref" } : new[] { "align_lyrics.py", "a.mp3", "--anchors", "ref" })
                psi.ArgumentList.Add(arg);

            var runs = new List<string>();

            var result = await LyricMapImporter.RunAlignerProcessAsync(psi, _ => { }, CancellationToken.None, (p, _, _) =>
            {
                runs.Add(string.Join(' ', p.ArgumentList));
                return Task.FromResult((runs.Count == 1 ? firstExit : 0, string.Empty));
            }).ConfigureAwait(false);

            Assert.That(runs, Has.Count.EqualTo(expectedRuns));
            Assert.That(result.ExitCode, Is.EqualTo(expectedRuns == 2 ? 0 : firstExit));

            if (expectedRuns == 2)
                Assert.That(runs[1], Is.EqualTo("align_lyrics.py a.mp3 --anchors ref"));
        }

        [Test]
        public void SeparateOnlyArgumentsCarryTheGpuDevice()
        {
            string lab = makeInstalledLab(separate_only_version);
            File.WriteAllText(Path.Combine(lab, AlignerEnvironment.DEVICE_MARKER_FILE), "cuda\n");

            Assert.That(AlignerEnvironment.SeparateOnlyArguments(lab, "song.mp3", "out"),
                Is.EqualTo(new[] { "align_lyrics.py", "song.mp3", "--separate-only", "-o", "out", "--device", "cuda" }));
        }

        [Test]
        public async Task IsolationOffNeverSeparates()
        {
            string lab = makeInstalledLab(separate_only_version);
            var separation = new FakeSeparation();

            var result = await LyricMapImporter.BuildOszAsync(writeFakeAudio(), writeStampedLyrics(), "Some Artist", "Some Song", lab, Array.Empty<string>(),
                _ => { }, CancellationToken.None, useAutomaticAlignment: false, requiredAlignerVersion: separate_only_version,
                isolateVocals: false, demucsDir: lab, vocalsSeparationRunner: separation.Run).ConfigureAwait(false);

            try
            {
                Assert.That(result.Success, Is.True, result.Error);
                Assert.That(separation.Runs, Is.Empty);
                Assert.That(carriesAStem(result), Is.False);
                Assert.That(result.Notice, Is.Null);
            }
            finally
            {
                deleteOszDir(result);
            }
        }

        /// <summary>
        /// The other imports that never align: a blank map (audio only) and a word-stamped LRC (which
        /// short-circuits the ladder even with automatic alignment on) separate too.
        /// </summary>
        [TestCase(null)]
        [TestCase(enhanced_lyrics)]
        public async Task BlankAndWordStampedImportsSeparateTooWhenAsked(string? lyrics)
        {
            string lab = makeInstalledLab(separate_only_version);
            string? lyricsPath = null;

            if (lyrics != null)
            {
                lyricsPath = Path.Combine(tempRoot, "words.lrc");
                File.WriteAllText(lyricsPath, lyrics);
            }

            var separation = new FakeSeparation();

            var result = await LyricMapImporter.BuildOszAsync(writeFakeAudio(), lyricsPath, "Some Artist", "Some Song", lab, Array.Empty<string>(),
                _ => { }, CancellationToken.None, useAutomaticAlignment: true, requiredAlignerVersion: separate_only_version,
                isolateVocals: true, demucsDir: lab, vocalsSeparationRunner: separation.Run).ConfigureAwait(false);

            try
            {
                Assert.That(result.Success, Is.True, result.Error);
                Assert.That(separation.Runs, Has.Count.EqualTo(1));
                Assert.That(carriesAStem(result), Is.True);
            }
            finally
            {
                deleteOszDir(result);
            }
        }

        /// <summary>The server aligner sends no stem, so a usable local aligner separates one after it.</summary>
        [Test]
        public async Task AServerAlignedImportSeparatesLocallyWhenItCan()
        {
            string lab = makeInstalledLab(separate_only_version);
            var separation = new FakeSeparation();
            const string server_timing = "{\"version\":2,\"song_end_ms\":8000,\"lines\":[{\"text\":\"hello world\",\"start_ms\":1000,\"end_ms\":3000}]}";

            var result = await LyricMapImporter.BuildOszAsync(writeFakeAudio(), writeStampedLyrics(), "Some Artist", "Some Song", lab, Array.Empty<string>(),
                _ => { }, CancellationToken.None, useAutomaticAlignment: true, requiredAlignerVersion: separate_only_version,
                remoteAlign: (_, _, _) => Task.FromResult(RemoteAlignOutcome.Ok(server_timing)),
                isolateVocals: true, demucsDir: lab, vocalsSeparationRunner: separation.Run).ConfigureAwait(false);

            try
            {
                Assert.That(result.Success, Is.True, result.Error);
                Assert.That(separation.Runs, Has.Count.EqualTo(1));
                Assert.That(carriesAStem(result), Is.True);
                Assert.That(result.Notice, Is.Null, "the server's timing was used: no local run and no line-timed fallback");
            }
            finally
            {
                deleteOszDir(result);
            }
        }

        /// <summary>
        /// Without usable local Demucs (none at all, or one whose script has no --separate-only) the
        /// separation never runs and the import still succeeds, its notice saying why the map has no
        /// stem. The aligner's version is irrelevant: the separation is Demucs's.
        /// </summary>
        [TestCase("10", "12", "vocals not isolated: Demucs is out of date, reinstall it in Settings")]
        [TestCase(null, "12", "vocals not isolated: " + LyricMapImporter.VOCALS_NEED_DEMUCS)]
        public async Task WithoutUsableDemucsTheImportSucceedsWithoutAStem(string? installedVersion, string requiredVersion, string expectedNotice)
        {
            string? lab = installedVersion == null ? null : makeInstalledLab(installedVersion);
            var separation = new FakeSeparation();
            var lines = new List<string>();

            var result = await LyricMapImporter.BuildOszAsync(writeFakeAudio(), writeStampedLyrics(), "Some Artist", "Some Song", lab, Array.Empty<string>(),
                line => { lock (lines) lines.Add(line); }, CancellationToken.None, useAutomaticAlignment: false, requiredAlignerVersion: requiredVersion,
                isolateVocals: true, demucsDir: lab, vocalsSeparationRunner: separation.Run).ConfigureAwait(false);

            try
            {
                Assert.That(result.Success, Is.True, result.Error);
                Assert.That(separation.Runs, Is.Empty, "never run");
                Assert.That(carriesAStem(result), Is.False);
                Assert.That(result.Notice, Is.EqualTo(expectedNotice));

                lock (lines)
                    Assert.That(lines, Has.Member(expectedNotice), "said as the import goes too");
            }
            finally
            {
                deleteOszDir(result);
            }
        }

        [Test]
        public void AnIncompleteInstallIsNotUsedForIsolation()
        {
            string lab = makeLab();
            File.WriteAllText(Path.Combine(lab, "align_lyrics.py"), $"ALIGNER_VERSION = \"{separate_only_version}\"\n");
            writeFakePython(lab, importsLoad: true);

            Assert.That(LyricMapImporter.VocalsIsolationRefusal(lab), Is.EqualTo(LyricMapImporter.VOCALS_DEMUCS_NEEDS_REPAIR));
            File.WriteAllText(AlignerEnvironment.SetupSentinelFor(lab), "python=3.11\n");
            Assert.That(LyricMapImporter.VocalsIsolationRefusal(lab), Is.Null);
            Assert.That(LyricMapImporter.VocalsIsolationRefusal(null), Is.EqualTo(LyricMapImporter.VOCALS_NEED_DEMUCS));
        }

        /// <summary>A separation that fails, writes nothing, or cannot start is never fatal: the map packages without a stem and says why.</summary>
        [TestCase("fail", "vocals not isolated: the separation failed (RuntimeError: demucs did not produce vocals.wav)")]
        [TestCase("silent", "vocals not isolated: the separation wrote no vocals.wav")]
        [TestCase("throw", "vocals not isolated: the separation could not run (The system cannot find the file specified.)")]
        public async Task AFailedSeparationImportsWithoutAStem(string behaviour, string expectedNotice)
        {
            string lab = makeInstalledLab(separate_only_version);
            var separation = new FakeSeparation(behaviour);

            var result = await LyricMapImporter.BuildOszAsync(writeFakeAudio(), writeStampedLyrics(), "Some Artist", "Some Song", lab, Array.Empty<string>(),
                _ => { }, CancellationToken.None, useAutomaticAlignment: false, requiredAlignerVersion: separate_only_version,
                isolateVocals: true, demucsDir: lab, vocalsSeparationRunner: separation.Run).ConfigureAwait(false);

            try
            {
                Assert.That(result.Success, Is.True, result.Error);
                Assert.That(separation.Runs, Has.Count.EqualTo(1));
                Assert.That(carriesAStem(result), Is.False);
                Assert.That(result.Notice, Is.EqualTo(expectedNotice));
            }
            finally
            {
                deleteOszDir(result);
            }
        }

        /// <summary>A stem left in the out dir by an earlier same-named import is never packaged as this one's.</summary>
        [Test]
        public async Task AStaleStemIsNotPackaged()
        {
            string lab = makeInstalledLab(separate_only_version);
            string outDir = Path.Combine(lab, "out", "typebeat_vocals_Some Artist - Some Song");
            Directory.CreateDirectory(outDir);
            File.WriteAllBytes(Path.Combine(outDir, VocalsStem.WAV_FILENAME), new byte[] { 1, 2, 3 });

            var result = await LyricMapImporter.BuildOszAsync(writeFakeAudio(), writeStampedLyrics(), "Some Artist", "Some Song", lab, Array.Empty<string>(),
                _ => { }, CancellationToken.None, useAutomaticAlignment: false, requiredAlignerVersion: separate_only_version,
                isolateVocals: true, demucsDir: lab, vocalsSeparationRunner: new FakeSeparation("silent").Run).ConfigureAwait(false);

            try
            {
                Assert.That(result.Success, Is.True, result.Error);
                Assert.That(carriesAStem(result), Is.False);
            }
            finally
            {
                deleteOszDir(result);
            }
        }

        /// <summary>Esc during the separation cancels the whole import, as it does during an alignment.</summary>
        [Test]
        public async Task CancellingDuringTheSeparationCancelsTheImport()
        {
            string lab = makeInstalledLab(separate_only_version);
            using var cancellation = new CancellationTokenSource();

            var result = await LyricMapImporter.BuildOszAsync(writeFakeAudio(), writeStampedLyrics(), "Some Artist", "Some Song", lab, Array.Empty<string>(),
                _ => { }, cancellation.Token, useAutomaticAlignment: false, requiredAlignerVersion: separate_only_version,
                isolateVocals: true, demucsDir: lab, vocalsSeparationRunner: new FakeSeparation("cancel", cancellation).Run).ConfigureAwait(false);

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo("import cancelled"));
        }

        /// <summary>An import that is called off keeps nothing of what it had made by then, here the audio out of the video.</summary>
        [Test]
        public async Task ACancelledImportLeavesNoTempFolder()
        {
            string lab = makeInstalledLab(separate_only_version);
            string mp4Path = Path.Combine(tempRoot, "A - B.mp4");
            File.WriteAllText(mp4Path, "fake video");

            using var cancellation = new CancellationTokenSource();
            var extractor = FakeAudioTrackExtractor.Producing(".mp3");

            var result = await LyricMapImporter.BuildOszAsync(mp4Path, writeStampedLyrics(), "A", "B", lab, Array.Empty<string>(),
                _ => { }, cancellation.Token, useAutomaticAlignment: false, audioExtractor: extractor,
                isolateVocals: true, demucsDir: lab, vocalsSeparationRunner: new FakeSeparation("cancel", cancellation).Run).ConfigureAwait(false);

            Assert.That(result.Error, Is.EqualTo("import cancelled"));
            Assert.That(Directory.Exists(extractor.OutputDirectory), Is.False);
        }

        /// <summary>
        /// A local alignment run already wrote the stem (backlog 392; an aligner before version 12, or
        /// one whose environment has Demucs): it is packaged as it stands and the vocals are not
        /// separated a second time, whatever the isolate choice says.
        /// </summary>
        [Test]
        public async Task AnAlignmentRunsOwnStemIsNotSeparatedAgain()
        {
            string lab = makeInstalledLab(separate_only_version);
            string producedStem = Path.Combine(tempRoot, VocalsStem.WAV_FILENAME);
            File.WriteAllBytes(producedStem, new byte[] { 0x52, 0x49, 0x46, 0x46 });
            string oszDir = Path.Combine(tempRoot, "osz");
            Directory.CreateDirectory(oszDir);
            var separation = new FakeSeparation();

            (string? stem, string? notice, bool cancelled) = await LyricMapImporter.VocalsStemForPackageAsync(producedStem, true, writeFakeAudio(), "A", "B", oszDir,
                lab, Array.Empty<string>(), _ => { }, CancellationToken.None, separation.Run).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(separation.Runs, Is.Empty);
                Assert.That(stem, Is.Not.Null);
                Assert.That(VocalsStem.IsStemFileName(Path.GetFileName(stem)), Is.True, "the produced stem, or its Ogg encoding");
                Assert.That(notice, Is.Null);
                Assert.That(cancelled, Is.False);
            });
        }

        [Test]
        public void ShippedAlignerSeparatesOnly()
        {
            string? vendored = null;

            for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null && vendored == null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "lyriclab", "align_lyrics.py")))
                    vendored = Path.Combine(dir.FullName, "lyriclab", "align_lyrics.py");
            }

            Assert.That(vendored, Is.Not.Null);

            string script = File.ReadAllText(vendored!);

            Assert.Multiple(() =>
            {
                Assert.That(script, Does.Contain("\"--separate-only\""));
                Assert.That(script, Does.Contain("def separate_only("));
                Assert.That(script, Does.Contain("persist(out_dir, stem, wav16)"), "the stem is persisted the way an alignment run persists it");
                Assert.That(AlignerEnvironment.AlignerSeparatesOnly(Path.GetDirectoryName(vendored!)!), Is.True);
            });
        }

        #endregion

        #region Authoring marks through the import (backlog 202)

        [Test]
        public void MarkFreeLyricsSynthesizeByteIdenticalTiming()
        {
            // The whole of backlog 202's import work is gated on a line carrying a mark. This is
            // the pin on that gate: for lyrics with neither, the document is character for
            // character the three-key line shape the synthesiser has always emitted. Since backlog
            // 363 the import also syllabifies, so the gate is pinned on lyrics with no word of more
            // than one syllable; the real fixture's syllabified document is pinned by
            // ImportSyllablesTest.
            const string lyricsContent = "[00:01.00]so we go\n[00:03.50]let it be\n[00:06.00]and that is all\n";

            Assert.That(LrcParser.Parse(lyricsContent).SelectMany(l => l.Units).All(u => Syllabifier.SplitPoints(u.Text).Count == 0), Is.True,
                "the fixture must hold one-syllable words only");

            string? actual = LyricMapImporter.SynthesizeTimingJsonFromLrc(lyricsContent);
            Assert.That(actual, Is.Not.Null);

            var lines = LrcParser.Parse(lyricsContent);

            string expected = JsonSerializer.Serialize(new
            {
                version = TimingJsonLoader.SUPPORTED_VERSION,
                song_end_ms = lines[^1].EndTime,
                lines = lines.Select(l => new
                {
                    text = l.RawText,
                    start_ms = l.StartTime,
                    end_ms = l.SingEndTime,
                }).ToArray()
            });

            Assert.That(actual, Is.EqualTo(expected));
        }

        [Test]
        public void PipedLyricsPackageASubdividedMap()
        {
            // One pipe is a request for sub-word timing, so the packaged map leaves Line
            // granularity behind and carries the subdivision the mapper asked for.
            string audioPath = Path.Combine(tempRoot, "A - B.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);

            string? timing = LyricMapImporter.SynthesizeTimingJsonFromLrc("[00:01.00] ple|ase stay\n[00:05.00] plain line\n[00:07.00]\n");
            Assert.That(timing, Is.Not.Null);

            string oszPath = Path.Combine(tempRoot, "piped.osz");
            var result = OszPackager.PackageOsz(oszPath, "A", "B", audioPath, timing!, "unused");
            Assert.That(result.Success, Is.True, result.Error);

            using var archive = ZipFile.OpenRead(oszPath);
            var beatmap = decode(readEntry(archive.Entries.Single(e => e.FullName.EndsWith(".osu", StringComparison.OrdinalIgnoreCase))));
            var hitObjects = beatmap.HitObjects.OfType<TypeBeatHitObject>().ToList();

            Assert.That(hitObjects.Count, Is.EqualTo(2));
            Assert.That(hitObjects[0].Granularity, Is.EqualTo(TimingGranularity.Syllable));
            Assert.That(hitObjects[0].Line.RawText, Is.EqualTo("please stay"), "the pipe never reaches the stored lyric");

            var unit = hitObjects[0].Line.Units[0];
            Assert.That(unit.SyllableSplits, Is.EqualTo(new[] { 3 }));
            Assert.That(unit.SyllableBoundaries.Count, Is.EqualTo(1));
            Assert.That(unit.SyllableBoundaries[0], Is.EqualTo((unit.StartTime + unit.EndTime) / 2).Within(1e-6));

            // The pipe-free line carries no words[] of its own, so it is still interpolated.
            Assert.That(hitObjects[1].Line.Units.All(u => u.SyllableBoundaries.Count == 0), Is.True);
        }

        [Test]
        public void AMarkerOnlyLyricLineBecomesAFreestyleLine()
        {
            string audioPath = Path.Combine(tempRoot, "A - B.mp3");
            AudioFixtures.WriteMinimalMp3(audioPath);

            string? timing = LyricMapImporter.SynthesizeTimingJsonFromLrc("[00:01.00] real one\n[00:03.00] &&&\n[00:09.00] real two\n[00:11.00]\n");
            Assert.That(timing, Is.Not.Null);
            Assert.That(timing, Does.Contain("\"freestyle\":true"), "the decoder needs the opt-in before it reads '&' as a marker");

            string oszPath = Path.Combine(tempRoot, "freestyle.osz");
            var result = OszPackager.PackageOsz(oszPath, "A", "B", audioPath, timing!, "unused");
            Assert.That(result.Success, Is.True, result.Error);

            using var archive = ZipFile.OpenRead(oszPath);
            var beatmap = decode(readEntry(archive.Entries.Single(e => e.FullName.EndsWith(".osu", StringComparison.OrdinalIgnoreCase))));
            var hitObjects = beatmap.HitObjects.OfType<TypeBeatHitObject>().ToList();

            Assert.That(hitObjects.Count, Is.EqualTo(3));
            Assert.That(hitObjects[1].Line.RawText, Is.EqualTo("&&&"));
            Assert.That(hitObjects[1].StartTime, Is.EqualTo(3000));

            var typingLine = Gameplay.TypingLine.FromLyricLine(hitObjects[1].Line);
            Assert.That(typingLine.Cells.Count(c => c.IsFreestyle), Is.EqualTo(3));
        }

        [Test]
        public void FlagFreestyleLinesOnlyTouchesAmpersandLines()
        {
            const string plain = "{\"version\":2,\"lines\":[{\"text\":\"me you\",\"start_ms\":1000,\"end_ms\":2000}]}";
            Assert.That(TimingJsonPostProcess.FlagFreestyleLines(plain), Is.SameAs(plain), "an ampersand-free document is returned verbatim");

            const string marked = "{\"version\":2,\"lines\":["
                                  + "{\"text\":\"me & you\",\"start_ms\":1000,\"end_ms\":2000},"
                                  + "{\"text\":\"plain\",\"start_ms\":3000,\"end_ms\":4000}]}";

            string flagged = TimingJsonPostProcess.FlagFreestyleLines(marked);

            using var doc = JsonDocument.Parse(flagged);
            var lines = doc.RootElement.GetProperty("lines").EnumerateArray().ToList();

            Assert.That(lines[0].TryGetProperty("freestyle", out var flag), Is.True);
            Assert.That(flag.GetBoolean(), Is.True);
            Assert.That(lines[1].TryGetProperty("freestyle", out _), Is.False);

            // Malformed input is a pass-through, not a failure: this is a polish pass.
            Assert.That(TimingJsonPostProcess.FlagFreestyleLines("{ not json &"), Is.EqualTo("{ not json &"));
        }

        #endregion

        [Test]
        public void MetadataEscapingRoundTrips()
        {
            // '!' (the game's namesake) and unicode in artist/title must survive the writer + decoder.
            const string artist = "Sÿntax! 日本語";
            const string title = "type!beat ★ intro";

            const string timing = "{\"version\":2,\"song_end_ms\":8000,\"lines\":["
                                  + "{\"text\":\"one two\",\"start_ms\":1000,\"end_ms\":3000}]}";

            string osuText = LyricOsuFormat.GenerateOsu(artist, title, "audio.mp3", "tester", timing);
            var beatmap = decode(osuText);

            Assert.That(beatmap.Metadata.Artist, Is.EqualTo(artist));
            Assert.That(beatmap.Metadata.ArtistUnicode, Is.EqualTo(artist));
            Assert.That(beatmap.Metadata.Title, Is.EqualTo(title));
            Assert.That(beatmap.Metadata.TitleUnicode, Is.EqualTo(title));
        }

        private static string readEntry(ZipArchiveEntry entry)
        {
            using var reader = new StreamReader(entry.Open());
            return reader.ReadToEnd();
        }

        /// <summary>
        /// A user log (2026-10-02): demucs died with UnicodeEncodeError printing a Japanese track path
        /// through a cp1252 stdout, and the import called the aligner unavailable. Every python we
        /// start now runs in UTF-8, children included, and the log reader decodes it as such.
        /// </summary>
        [Test]
        public void PythonProcessesRunInUtf8()
        {
            var psi = new System.Diagnostics.ProcessStartInfo { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };

            AlignerEnvironment.RunPythonInUtf8(psi);

            Assert.Multiple(() =>
            {
                Assert.That(psi.Environment["PYTHONUTF8"], Is.EqualTo("1"), "covers the demucs child python spawns");
                Assert.That(psi.Environment["PYTHONIOENCODING"], Is.EqualTo("utf-8"));
                Assert.That(psi.StandardOutputEncoding, Is.EqualTo(Encoding.UTF8));
                Assert.That(psi.StandardErrorEncoding, Is.EqualTo(Encoding.UTF8));
            });
        }

        [Test]
        public void NoFallbackFailureNamesTheLastLineOfTheTail()
        {
            const string tail = "  File \"align_lyrics.py\", line 4049, in main |     align_src = separate_vocals(song_wav, work, | subprocess.CalledProcessError: Command '[...]' returned non-zero exit status 1.";

            string failed = LyricMapImporter.NoFallbackFailureMessage(false, tail);

            Assert.Multiple(() =>
            {
                Assert.That(failed, Does.Contain("subprocess.CalledProcessError"), "the last line of the tail is the one that stopped it");
                Assert.That(failed, Does.Not.Contain("line 4049"), "not the whole tail");
                Assert.That(LyricMapImporter.ShortAlignerFailure(new string('x', 400)), Has.Length.EqualTo(160));
            });
        }

        private static typebeat.Game.Beatmaps.Beatmap decode(string osuText)
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(osuText));
            using var reader = new LineBufferedReader(stream);
            return typebeat.Game.Beatmaps.Formats.Decoder.GetDecoder<typebeat.Game.Beatmaps.Beatmap>(reader).Decode(reader);
        }
    }
}

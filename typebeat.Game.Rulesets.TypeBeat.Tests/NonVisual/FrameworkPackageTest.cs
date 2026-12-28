// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NUnit.Framework;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The game restores ppy.osu.Framework from <c>build/framework/packages</c>: the upstream release with the
    /// patches in <c>build/framework/patches</c>, packed by <c>build/framework/rebuild.sh</c>, which records what it
    /// built from in <c>build/framework/framework-package.json</c>. These tests fail when a patch is added, removed
    /// or edited without a rebuild, when the package or the project references drift from that record, and when
    /// the framework the tests run on is not the committed package's (a package cache holding other bytes under
    /// the same version, which is why every rebuild takes a new version).
    /// </summary>
    [TestFixture]
    public class FrameworkPackageTest
    {
        private const string framework_dir = "build/framework";

        private const string rebuild_hint = "run build/framework/rebuild.sh and commit what it writes (build/framework/README.md)";

        private static readonly JsonSerializerOptions json_options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        [Test]
        public void PatchesAreTheOnesThePackageWasBuiltFrom()
        {
            var manifest = readManifest();
            string patchDir = Path.Combine(repositoryRoot(), framework_dir, "patches");

            var patches = Directory.GetFiles(patchDir, "*.patch").OrderBy(Path.GetFileName, StringComparer.Ordinal).ToList();
            Assert.That(patches, Is.Not.Empty, $"no patches in {patchDir}");

            var problems = new List<string>();
            var hashList = new StringBuilder();

            foreach (string path in patches)
            {
                string name = Path.GetFileName(path);
                byte[] bytes = File.ReadAllBytes(path);
                string hash = sha256(bytes);

                // git apply wants the patches as upstream wrote them; .gitattributes keeps checkouts from converting them.
                if (bytes.Contains((byte)'\r'))
                    problems.Add($"{name} has CR line endings (a checkout converted it; see build/framework/patches in .gitattributes)");

                if (!manifest.Patches.TryGetValue(name, out string? built))
                    problems.Add($"{name} is not in the package");
                else if (built != hash)
                    problems.Add($"{name} changed since the package was built");

                hashList.Append(hash).Append("  ").Append(name).Append('\n');
            }

            foreach (string name in manifest.Patches.Keys.Where(n => !patches.Select(Path.GetFileName).Contains(n)))
                problems.Add($"{name} is in the package but no longer in {framework_dir}/patches");

            Assert.That(problems, Is.Empty, $"{string.Join("\n", problems)}\nThe committed framework package is stale: {rebuild_hint}.");
            Assert.That(sha256(Encoding.ASCII.GetBytes(hashList.ToString())), Is.EqualTo(manifest.PatchSetSha256), "the recorded patch set digest");
        }

        [Test]
        public void PackageIsTheOneTheRecordDescribes()
        {
            var manifest = readManifest();
            string dir = Path.Combine(repositoryRoot(), framework_dir);
            string package = Path.Combine(dir, manifest.Package);

            var committed = Directory.GetFiles(Path.Combine(dir, "packages"), "*.nupkg").Select(Path.GetFileName).ToList();
            Assert.That(committed, Is.EqualTo(new[] { $"ppy.osu.Framework.{manifest.Version}.nupkg" }),
                "build/framework/packages must hold exactly the package framework-package.json records");
            Assert.That(sha256(File.ReadAllBytes(package)), Is.EqualTo(manifest.PackageSha256), $"the package was replaced without its record: {rebuild_hint}");

            // A version ppy will never publish: the release with its last part raised by one, plus a build number.
            var tag = Regex.Match(manifest.UpstreamTag, @"^(\d+\.\d+\.)(\d+)$");
            Assert.That(tag.Success, Is.True, $"upstream tag {manifest.UpstreamTag}");
            string expectedBase = tag.Groups[1].Value + (int.Parse(tag.Groups[2].Value) + 1);
            Assert.That(manifest.Version, Does.Match($@"^{Regex.Escape(expectedBase)}-typebeat\.[1-9][0-9]*$"), "version scheme");

            using var zip = ZipFile.OpenRead(package);
            var nuspecEntry = zip.Entries.Single(e => e.FullName.EndsWith(".nuspec", StringComparison.Ordinal) && !e.FullName.Contains('/'));
            XElement metadata;
            using (var stream = nuspecEntry.Open())
                metadata = XDocument.Load(stream).Root!.Elements().Single(e => e.Name.LocalName == "metadata");

            string field(string name) => metadata.Elements().Single(e => e.Name.LocalName == name).Value;

            Assert.That(field("id"), Is.EqualTo("ppy.osu.Framework"));
            Assert.That(field("version"), Is.EqualTo(manifest.Version));
            Assert.That(field("description"), Does.Contain(manifest.PatchSetSha256), "the package names the patch set it was built from");
            Assert.That(metadata.Elements().Single(e => e.Name.LocalName == "repository").Attribute("commit")?.Value, Is.EqualTo(manifest.UpstreamCommit));
        }

        [Test]
        public void ProjectsReferenceThePackage()
        {
            var manifest = readManifest();
            string root = repositoryRoot();

            Assert.That(packageVersion(Path.Combine(root, "typebeat.Game", "typebeat.Game.csproj"), "ppy.osu.Framework"), Is.EqualTo(manifest.Version));

            // The Android half is not patched: it stays the stock package of the same release, which depends on
            // ppy.osu.Framework >= that release, and so takes ours.
            Assert.That(packageVersion(Path.Combine(root, "typebeat.Android.props"), "ppy.osu.Framework.Android"), Is.EqualTo(manifest.UpstreamTag));
        }

        [Test]
        public void TestsRunOnTheCommittedFramework()
        {
            var manifest = readManifest();
            string loaded = typeof(osu.Framework.Game).Assembly.Location;

            using var zip = ZipFile.OpenRead(Path.Combine(repositoryRoot(), framework_dir, manifest.Package));
            var dll = zip.Entries.Single(e => e.FullName.StartsWith("lib/", StringComparison.Ordinal) && e.Name == "osu.Framework.dll");

            using var entry = dll.Open();
            using var copy = new MemoryStream();
            entry.CopyTo(copy);

            Assert.That(sha256(File.ReadAllBytes(loaded)), Is.EqualTo(sha256(copy.ToArray())),
                $"{loaded} is not the committed package's osu.Framework.dll. A package cache holds other bytes under version {manifest.Version}: "
                + "a rebuilt package needs a new version (rebuild.sh takes one), or clear that version from the cache.");
        }

        private static string packageVersion(string project, string id)
        {
            var references = XDocument.Load(project).Descendants().Where(e => e.Name.LocalName == "PackageReference" && e.Attribute("Include")?.Value == id).ToList();
            Assert.That(references, Has.Count.EqualTo(1), $"{id} references in {project}");
            return references[0].Attribute("Version")?.Value ?? string.Empty;
        }

        private static string sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        private sealed class Manifest
        {
            public string UpstreamTag { get; set; } = string.Empty;
            public string UpstreamCommit { get; set; } = string.Empty;
            public string Version { get; set; } = string.Empty;
            public string Package { get; set; } = string.Empty;
            public string PackageSha256 { get; set; } = string.Empty;
            public string PatchSetSha256 { get; set; } = string.Empty;
            public Dictionary<string, string> Patches { get; set; } = new Dictionary<string, string>();
        }

        private static Manifest readManifest()
        {
            string path = Path.Combine(repositoryRoot(), framework_dir, "framework-package.json");
            Assert.That(File.Exists(path), Is.True, $"{path} is missing: {rebuild_hint}");

            var manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path), json_options);
            Assert.That(manifest, Is.Not.Null);
            return manifest!;
        }

        /// <summary>The repository root: the closest directory above the test directory holding the ruleset project.</summary>
        private static string repositoryRoot()
        {
            for (var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "typebeat.Game.Rulesets.TypeBeat", "typebeat.Game.Rulesets.TypeBeat.csproj")))
                    return dir.FullName;
            }

            Assert.Fail("the repository root was not found above the test directory");
            return null!;
        }
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Testing;
using typebeat.Game.Database;
using typebeat.Game.Skinning;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>Skin archives from elsewhere: osu!lazer's exports.</summary>
    [HeadlessTest]
    public partial class TestSceneSkinImport : OsuTestScene
    {
        [Resolved]
        private SkinManager skins { get; set; } = null!;

        private Skin skin = null!;

        [TestCase("osu.Game.Skinning.LegacySkin, osu.Game", typeof(LegacySkin))]
        [TestCase("osu.Game.Skinning.ArgonSkin, osu.Game", typeof(ArgonSkin))]
        [TestCase("osu.Game.Skinning.TrianglesSkin, osu.Game", typeof(TrianglesSkin))]
        [TestCase("osu.Game.Skinning.ASkinWeDoNotHave, osu.Game", typeof(LegacySkin))]
        [TestCase("typebeat.Game.Skinning.ArgonSkin, typebeat.Game", typeof(ArgonSkin))]
        public void TheKindOfSkinIsKept(string instantiationInfo, Type expected)
        {
            import(("skininfo.json", $"{{\"Name\":\"One\",\"Creator\":\"me\",\"InstantiationInfo\":\"{instantiationInfo}\",\"Protected\":false}}"));
            AddAssert("kind", () => skin.GetType(), () => Is.EqualTo(expected));
        }

        private void import((string name, string content) file)
        {
            Task<Live<SkinInfo>?> task = null!;

            AddStep("import", () =>
            {
                var stream = new MemoryStream();

                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
                {
                    write(zip, "skin.ini", $"[General]\nName: {Guid.NewGuid()}\nAuthor: me\nVersion: latest\n");
                    write(zip, file.name, file.content);
                }

                stream.Position = 0;
                task = skins.Import(new ImportTask(stream, "skin.osk"));
            });
            AddUntilStep("imported", () => task.IsCompleted);
            AddStep("load it", () => skin = task.GetResultSafely()!.PerformRead(s => skins.GetSkin(s)));
        }

        private static void write(ZipArchive zip, string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(content);
        }
    }
}

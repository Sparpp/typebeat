// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Extensions;
using osu.Framework.Testing;
using typebeat.Game.Database;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Skinning;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>Skin archives from elsewhere: osu!lazer's exports, and ones made with a part this version of the game does not have.</summary>
    [HeadlessTest]
    public partial class TestSceneSkinImport : OsuTestScene
    {
        private const string part = "typebeat.Game.Screens.Play.HUD.DefaultAccuracyCounter, typebeat.Game";
        private const string gone = "typebeat.Game.Screens.Play.HUD.APartThatWasRemoved, typebeat.Game";
        private const string gone_with_its_ruleset = "typebeat.Game.Rulesets.Removed.UI.Part, typebeat.Game.Rulesets.Removed";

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

        [Test]
        public void ALayoutKeepsThePartsThatExist()
        {
            import(("MainHUDComponents.json", layout(json(part), json(gone), json(gone_with_its_ruleset), json(part))));
            AddAssert("the known ones are there", () => parts(), () => Is.EqualTo(new[] { typeof(DefaultAccuracyCounter), typeof(DefaultAccuracyCounter) }));
        }

        [Test]
        public void APartInsideAnotherOneIsDroppedAlone()
        {
            import(("MainHUDComponents.json", layout(json(part, json(gone), json(part)))));
            AddAssert("the one around it is there", () => parts(), () => Is.EqualTo(new[] { typeof(DefaultAccuracyCounter) }));
            AddAssert("with the known one inside", () => skin.LayoutInfos.Values.Single().AllDrawables.Single().Children.Single().Type, () => Is.EqualTo(typeof(DefaultAccuracyCounter)));
        }

        [Test]
        public void AnOldPlainListKeepsThePartsThatExist()
        {
            import(("MainHUDComponents.json", $"[{json(part)},{json(gone)}]"));
            AddAssert("the known one is there", () => parts(), () => Is.EqualTo(new[] { typeof(DefaultAccuracyCounter) }));
        }

        [Test]
        public void ALayoutOfNothingKnownIsTheDefaultOne()
        {
            import(("MainHUDComponents.json", layout(json(gone))));
            AddAssert("no layout of its own", () => skin.LayoutInfos.Values.All(l => !l.TryGetDrawableInfo(null, out _)));

            import(("MainHUDComponents.json", layout()));
            AddAssert("one emptied by its maker stays empty", () => skin.LayoutInfos.Values.Single().TryGetDrawableInfo(null, out var components) && components.Length == 0);
        }

        [Test]
        public void ABrokenLayoutIsStillLeftOut()
        {
            import(("MainHUDComponents.json", layout(json(part))[..^5]));
            AddAssert("no layout", () => skin.LayoutInfos.Count, () => Is.Zero);
        }

        private Type[] parts() => skin.LayoutInfos.Values.SelectMany(l => l.AllDrawables).Select(d => d.Type).ToArray();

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

        private static string layout(params string[] components) => $"{{\"Version\":1,\"DrawableInfo\":{{\"global\":[{string.Join(',', components)}]}}}}";

        private static string json(string type, params string[] children)
            => $"{{\"Type\":\"{type}\",\"Position\":{{\"x\":10.0,\"y\":20.0}},\"Rotation\":0.0,\"Scale\":{{\"x\":1.0,\"y\":1.0}},\"Anchor\":\"TopLeft\",\"Origin\":\"TopLeft\",\"UsesFixedAnchor\":true,\"Settings\":{{}},\"Children\":[{string.Join(',', children)}]}}";
    }
}

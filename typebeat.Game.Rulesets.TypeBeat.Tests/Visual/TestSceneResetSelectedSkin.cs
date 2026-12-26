// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Testing;
using typebeat.Game.Configuration;
using typebeat.Game.Database;
using typebeat.Game.Overlays.SkinEditor;
using typebeat.Game.Skinning;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// "Reset all settings" also resets the selected skin. The skin in use follows at once, not at the next start.
    /// </summary>
    [HeadlessTest]
    public partial class TestSceneResetSelectedSkin : OsuGameTestScene
    {
        private SkinManager skins => Game.Dependencies.Get<SkinManager>();

        private string storedSkin => Game.LocalConfig.Get<string>(OsuSetting.Skin);

        private SkinEditorOverlay skinEditor => Game.ChildrenOfType<SkinEditorOverlay>().Single();

        [Test]
        public void TestTheSkinInUseFollows()
        {
            AddStep("select another skin", () => skins.CurrentSkinInfo.Value = skins.Query(s => s.ID == SkinInfo.TRIANGLES_SKIN)!);
            AddAssert("stored", () => storedSkin, () => Is.EqualTo(SkinInfo.TRIANGLES_SKIN.ToString()));

            AddStep("reset the settings", () => Game.LocalConfig.ResetToDefaults());
            AddAssert("the default skin is in use", () => skins.CurrentSkin.Value.SkinInfo.ID, () => Is.EqualTo(SkinInfo.ARGON_SKIN));
            AddAssert("and stored", () => storedSkin, () => Is.EqualTo(SkinInfo.ARGON_SKIN.ToString()));
        }

        [Test]
        public void TestTheSkinBeingEditedStays()
        {
            Live<SkinInfo> edited = null!;
            int count = 0;

            AddUntilStep("skin editor there", () => Game.ChildrenOfType<SkinEditorOverlay>().SingleOrDefault()?.IsLoaded == true);
            AddStep("open the skin editor", () => skinEditor.Show());
            AddUntilStep("it edits a copy of the default skin", () => Game.ChildrenOfType<SkinEditor>().SingleOrDefault()?.IsLoaded == true && !skins.CurrentSkinInfo.Value.Value.Protected);
            AddStep("note it", () =>
            {
                edited = skins.CurrentSkinInfo.Value;
                count = skins.GetAllUsableSkins().Count;
            });

            AddStep("reset the settings", () => Game.LocalConfig.ResetToDefaults());
            AddWaitStep("wait", 5);
            AddAssert("the skin is still in use", () => skins.CurrentSkinInfo.Value.ID, () => Is.EqualTo(edited.ID));
            AddAssert("and stored", () => storedSkin, () => Is.EqualTo(edited.ID.ToString()));
            AddAssert("no other skin was made", () => skins.GetAllUsableSkins().Count, () => Is.EqualTo(count));
            AddStep("close the skin editor", () => skinEditor.Hide());
        }
    }
}

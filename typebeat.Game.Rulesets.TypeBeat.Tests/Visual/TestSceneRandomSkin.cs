// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using typebeat.Game.Audio;
using typebeat.Game.Database;
using typebeat.Game.Rulesets;
using typebeat.Game.Screens.Play.HUD;
using typebeat.Game.Skinning;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The random skin (its shortcut and the settings list's random entry) picks only from the skins the list offers:
    /// Default and the player's own. The hidden osu! built-ins (Argon Pro, Triangles) never come up.
    /// </summary>
    public partial class TestSceneRandomSkin : OsuTestScene
    {
        [Resolved]
        private SkinManager skins { get; set; } = null!;

        [Resolved]
        private RealmAccess realm { get; set; } = null!;

        private readonly List<Guid> picked = new List<Guid>();

        [Test]
        public void TestRandomSkipsHiddenBuiltIns()
        {
            AddStep("select Default", () => skins.CurrentSkinInfo.Value = ArgonSkin.CreateInfo().ToLiveUnmanaged());
            AddStep("make a skin of your own", () => skins.EnsureMutableSkin());
            AddStep("clear picks", () => picked.Clear());

            AddRepeatStep("pick a random skin", () =>
            {
                skins.SelectRandomSkin();
                picked.Add(skins.CurrentSkinInfo.Value.ID);
            }, 30);

            AddAssert("every pick is Default or your own", () => picked.All(listed));
            AddAssert("both came up", () => picked.Contains(SkinInfo.ARGON_SKIN) && picked.Any(id => id != SkinInfo.ARGON_SKIN));
        }

        [Test]
        public void TestMissingSavedSkinFallsBackToDefault()
        {
            AddStep("select your own", () =>
            {
                skins.CurrentSkinInfo.Value = ArgonSkin.CreateInfo().ToLiveUnmanaged();
                skins.EnsureMutableSkin();
            });
            AddStep("load a saved skin that no longer exists", () => skins.SetSkinFromConfiguration(Guid.NewGuid().ToString()));
            AddAssert("Default is selected", () => skins.CurrentSkinInfo.Value.ID == SkinInfo.ARGON_SKIN);
        }

        [TestCase("typebeat.Game.Skinning.DefaultLegacySkin, typebeat.Game")]
        [TestCase("typebeat.Game.Skinning.RetroSkin, typebeat.Game")]
        public void TestEditedCopyOfRemovedSkinShowsDefaultHud(string instantiationInfo)
        {
            AddStep("select an edited copy", () => skins.CurrentSkinInfo.Value = new SkinInfo("copy", "me", instantiationInfo).ToLiveUnmanaged());
            AddAssert("it is an ordinary imported skin", () => skins.CurrentSkin.Value.GetType() == typeof(LegacySkin));
            AddAssert("its HUD is Default's", () => hud(null).OfType<ArgonScoreCounter>().Any() && hud(Ruleset.Value).OfType<ArgonComboCounter>().Any());
            AddAssert("its sounds are there", () => skins.GetSample(new SampleInfo("Gameplay/combobreak")) != null);
        }

        [Test]
        public void TestRemovedSkinsAreGone()
            => AddAssert("no removed skin is stored", () => SkinInfo.REMOVED_SKINS.All(id => realm.Run(r => r.Find<SkinInfo>(id) == null)));

        private IEnumerable<Drawable> hud(RulesetInfo? ruleset)
            => ((Container)skins.GetDrawableComponent(new GlobalSkinnableContainerLookup(GlobalSkinnableContainers.MainHUDComponents, ruleset))).Children;

        private bool listed(Guid id) => id == SkinInfo.ARGON_SKIN || realm.Run(r => r.Find<SkinInfo>(id)?.Protected == false);
    }
}

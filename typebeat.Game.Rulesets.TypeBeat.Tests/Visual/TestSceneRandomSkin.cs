// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using typebeat.Game.Database;
using typebeat.Game.Skinning;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The random skin (its shortcut and the settings list's random entry) picks only from the skins the list offers:
    /// Default and the player's own. The hidden osu! built-ins (Argon Pro, Triangles, Classic, Retro) never come up.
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
            AddStep("select Classic", () => skins.CurrentSkinInfo.Value = skins.DefaultClassicSkin.SkinInfo);
            AddStep("load a saved skin that no longer exists", () => skins.SetSkinFromConfiguration(Guid.NewGuid().ToString()));
            AddAssert("Default is selected", () => skins.CurrentSkinInfo.Value.ID == SkinInfo.ARGON_SKIN);
        }

        private bool listed(Guid id) => id == SkinInfo.ARGON_SKIN || realm.Run(r => r.Find<SkinInfo>(id)?.Protected == false);
    }
}

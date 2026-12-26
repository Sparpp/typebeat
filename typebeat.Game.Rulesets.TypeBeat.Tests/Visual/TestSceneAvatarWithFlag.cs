// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Testing;
using osuTK;
using osuTK.Graphics;
using typebeat.Game.Configuration;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Users;
using typebeat.Game.Users.Drawables;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The avatar-with-flag badge (backlog 333): the country the server now really sends, badged in
    /// the avatar's bottom-right corner at a third of its height, and NOTHING at all for an unknown
    /// country (the '?' tile is only for places where a flag tile is the point). Asserted
    /// geometrically on the drawn quads, so the layout is pinned without anyone looking at it.
    /// </summary>
    [TestFixture]
    public partial class TestSceneAvatarWithFlag : OsuTestScene
    {
        private const float avatar_size = 90;

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        private AvatarWithFlag avatar = null!;

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("show flags", () => config.SetValue(OsuSetting.HideCountryFlags, false));
        }

        private void createAvatar(CountryCode country) => AddStep($"create avatar ({country})", () => Child = avatar = new AvatarWithFlag(
            new Box { Colour = Color4.SlateGray }, country)
        {
            Anchor = Anchor.Centre,
            Origin = Anchor.Centre,
            Size = new Vector2(avatar_size),
        });

        [Test]
        public void TestUnknownCountryShowsNoBadgeAndNoQuestionMark()
        {
            createAvatar(CountryCode.Unknown);
            AddUntilStep("loaded", () => avatar.IsLoaded);

            AddAssert("badge hidden", () => avatar.BadgeVisible, () => Is.False);
            AddAssert("nothing of the flag is drawn", () => avatar.Badge.IsPresent, () => Is.False);
        }

        [Test]
        public void TestCountryArrivingLaterShowsTheBadge()
        {
            createAvatar(CountryCode.Unknown);
            AddUntilStep("loaded", () => avatar.IsLoaded);
            AddAssert("badge hidden", () => avatar.BadgeVisible, () => Is.False);

            AddStep("country becomes Kenya", () => avatar.CountryCode = CountryCode.KE);
            AddAssert("badge shows", () => avatar.BadgeVisible);
            AddAssert("a third of the avatar's height", () => avatar.Badge.ScreenSpaceDrawQuad.Height / avatar.ScreenSpaceDrawQuad.Height, () => Is.EqualTo(1 / 3f).Within(0.01f));
            AddAssert("in its bottom-right corner", () => Vector2.Distance(avatar.Badge.ScreenSpaceDrawQuad.BottomRight, avatar.ScreenSpaceDrawQuad.BottomRight) / avatar.ScreenSpaceDrawQuad.Height, () => Is.LessThan(0.1f));
            AddAssert("the flag is Kenya's", () => avatar.Flag.CountryCode, () => Is.EqualTo(CountryCode.KE));

            AddStep("country cleared", () => avatar.CountryCode = CountryCode.Unknown);
            AddAssert("badge hidden again", () => avatar.BadgeVisible, () => Is.False);
        }

        [Test]
        public void TestHideCountryFlagsSettingHidesTheBadge()
        {
            createAvatar(CountryCode.BR);
            AddUntilStep("loaded", () => avatar.IsLoaded);
            AddAssert("badge shows", () => avatar.BadgeVisible);

            AddStep("hide flags", () => config.SetValue(OsuSetting.HideCountryFlags, true));
            AddAssert("badge hidden rather than a '?' tile", () => avatar.BadgeVisible, () => Is.False);

            AddStep("show flags", () => config.SetValue(OsuSetting.HideCountryFlags, false));
            AddAssert("badge back", () => avatar.BadgeVisible);
        }
    }
}

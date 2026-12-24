// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Testing;
using osuTK;
using typebeat.Game.Beatmaps;
using typebeat.Game.Configuration;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.BeatmapSet.Scores;
using typebeat.Game.Scoring;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Users;
using typebeat.Game.Users.Drawables;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// A player who chose "No country" has no flag on a map's scores, as on every other board, not the '?' tile. Neither has
    /// anyone while flags are hidden.
    /// </summary>
    [TestFixture]
    public partial class TestSceneFlagOfNoCountry : OsuTestScene
    {
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Blue);

        [Resolved]
        private OsuConfigManager config { get; set; } = null!;

        [SetUpSteps]
        public void SetUpSteps() => AddStep("show flags", () => config.SetValue(OsuSetting.HideCountryFlags, false));

        [TearDownSteps]
        public void TearDownSteps() => AddStep("show flags again", () => config.SetValue(OsuSetting.HideCountryFlags, false));

        [Test]
        public void TestScoresOfAMap()
        {
            ScoreTable table = null!;

            AddStep("show two scores", () =>
            {
                Child = new Container
                {
                    Width = 900,
                    AutoSizeAxes = Axes.Y,
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Child = table = new ScoreTable(),
                };
                table.DisplayScores(new[] { score(CountryCode.KE), score(CountryCode.Unknown) }, false);
            });

            showsTheFlagsOf(CountryCode.KE);
            hidesThemWithTheSetting();
        }

        [TestCase(CountryCode.KE)]
        [TestCase(CountryCode.Unknown)]
        public void TestTopScoreOfAMap(CountryCode country)
        {
            AddStep("show a top score", () => Child = new TopScoreUserSection
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Score = score(country),
            });

            if (country == CountryCode.Unknown)
                showsTheFlagsOf();
            else
            {
                showsTheFlagsOf(country);
                hidesThemWithTheSetting();
            }
        }

        /// <summary>Where a tile is the point (a profile, the skin's flag), it stays.</summary>
        [Test]
        public void TestTheTileStaysElsewhere()
        {
            AddStep("a flag on its own", () => Child = new UpdateableFlag { Size = new Vector2(56, 40), Anchor = Anchor.Centre, Origin = Anchor.Centre });
            showsTheFlagsOf(CountryCode.Unknown);
        }

        private void showsTheFlagsOf(params CountryCode[] countries)
        {
            AddUntilStep("loaded", () => this.ChildrenOfType<UpdateableFlag>().Any(f => f.IsLoaded));
            AddUntilStep($"flags shown: {string.Join(", ", countries)}", () => this.ChildrenOfType<UpdateableFlag>().Where(f => f.IsPresent).Select(f => f.CountryCode), () => Is.EqualTo(countries));
        }

        private void hidesThemWithTheSetting()
        {
            AddStep("hide flags", () => config.SetValue(OsuSetting.HideCountryFlags, true));
            AddAssert("no tile in their place", () => this.ChildrenOfType<UpdateableFlag>().Any(f => f.IsPresent), () => Is.False);
            AddStep("show flags", () => config.SetValue(OsuSetting.HideCountryFlags, false));
            showsTheFlagsOf(CountryCode.KE);
        }

        private static ScoreInfo score(CountryCode country)
        {
            var ruleset = new TypeBeatRuleset().RulesetInfo;

            return new ScoreInfo(new BeatmapInfo { Ruleset = ruleset, MaxCombo = 100 }, ruleset)
            {
                User = new APIUser { Id = 2, Username = country.ToString(), CountryCode = country },
                TotalScore = 900000,
                Accuracy = 0.95,
                MaxCombo = 90,
                Rank = ScoreRank.A,
            };
        }
    }
}

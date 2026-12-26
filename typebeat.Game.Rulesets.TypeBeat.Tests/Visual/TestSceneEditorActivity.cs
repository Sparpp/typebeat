// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using NUnit.Framework;
using typebeat.Game.Beatmaps;
using typebeat.Game.Models;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Screens;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Tests.Visual;
using typebeat.Game.Users;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Others see a mapper as editing their own map, also before it is uploaded for the first time, and as modding anybody else's.
    /// </summary>
    public partial class TestSceneEditorActivity : EditorTestScene
    {
        private const string local_name = "Local user";

        private RealmUser author = null!;
        private int setId;

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap();

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Editor";
            beatmap.BeatmapInfo.Metadata.Title = "Activity";
            beatmap.BeatmapInfo.Metadata.Author = author;
            ReviewTestSetup.Stamp(beatmap.BeatmapInfo, setId: setId);

            return beatmap;
        }

        // Each case opens the editor on a map of its own.
        public override void SetUpSteps()
        {
        }

        [Test]
        public void TestOwnMapBeforeItsFirstUpload()
        {
            open(new RealmUser { Username = local_name }, -1);
            AddAssert("editing", activity, () => Is.TypeOf<UserActivity.EditingBeatmap>());
        }

        [Test]
        public void TestOwnMapImportedSignedOut()
        {
            open(new RealmUser { Username = LyricImportExtensions.PLACEHOLDER_CREATOR }, -1);
            AddAssert("editing", activity, () => Is.TypeOf<UserActivity.EditingBeatmap>());
        }

        [Test]
        public void TestOwnUploadedMap()
        {
            open(new RealmUser { OnlineID = DummyAPIAccess.DUMMY_USER_ID, Username = "An older name" }, 700);
            AddAssert("editing", activity, () => Is.TypeOf<UserActivity.EditingBeatmap>());
        }

        [Test]
        public void TestSomebodyElsesMap()
        {
            open(new RealmUser { Username = "Somebody else" }, -1);
            AddAssert("modding one that is not uploaded", activity, () => Is.TypeOf<UserActivity.ModdingBeatmap>());

            open(new RealmUser { OnlineID = 4321, Username = local_name }, 700);
            AddAssert("modding one of another account", activity, () => Is.TypeOf<UserActivity.ModdingBeatmap>());

            open(new RealmUser { Username = LyricImportExtensions.PLACEHOLDER_CREATOR }, 700);
            AddAssert("modding an uploaded one without a creator", activity, () => Is.TypeOf<UserActivity.ModdingBeatmap>());
        }

        private void open(RealmUser mapAuthor, int mapSetId)
        {
            AddStep($"a map by {mapAuthor.Username}", () =>
            {
                ((DummyAPIAccess)API).LocalUser.Value = new APIUser { Id = DummyAPIAccess.DUMMY_USER_ID, Username = local_name };
                author = mapAuthor;
                setId = mapSetId;
            });

            base.SetUpSteps();
        }

        private UserActivity? activity() => ((IOsuScreen)Editor).Activity.Value;
    }
}

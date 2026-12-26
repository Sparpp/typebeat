// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.UserInterface;
using osu.Framework.Screens;
using osu.Framework.Testing;
using typebeat.Game.Beatmaps;
using typebeat.Game.Graphics.UserInterface;
using typebeat.Game.Graphics.UserInterfaceV2;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays;
using typebeat.Game.Screens;
using typebeat.Game.Screens.Edit.Submission;
using typebeat.Game.Screens.Footer;
using typebeat.Game.Tests.Visual;
using osuTK.Input;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The song choice on the submission wizard's settings step: it holds the wizard until the mapper has chosen, starts on
    /// the song of a map that has one, searches on the server, and is gone when the server offers nothing.
    /// </summary>
    [TestFixture]
    public partial class TestSceneSubmissionSong : OsuManualInputManagerTestScene
    {
        private static readonly APISong pixies = song("778", "Pixies", "Where Is My Mind?", 1);
        private static readonly APISong camel = song("whereismymind/camel", "Camel", "Where Is My Mind?");
        private static readonly APISong queen = song("bohemianrhapsody/queen", "Queen", "Bohemian Rhapsody");
        private static readonly APISong queen_alt = song("bohemianrhapsodyaltmix/queen", "Queen", "Bohemian Rhapsody (alt mix)");
        private static readonly APISong new_song = song(APISong.NEW, "", "");

        private BeatmapSubmissionSettings settings = null!;
        private BeatmapSubmissionOverlay overlay = null!;

        private readonly List<FindSongsRequest> searches = new List<FindSongsRequest>();

        [SetUpSteps]
        public void SetUpSteps() => AddStep("reset", () =>
        {
            searches.Clear();

            ((DummyAPIAccess)API).HandleRequest = request =>
            {
                if (request is not FindSongsRequest find)
                    return false;

                // Answered by the test itself, or never.
                if (find.Query != null)
                    searches.Add(find);

                return true;
            };
        });

        [Test]
        public void TestStartsOnTheSongTheMapHas()
        {
            showWizard();
            offer(pixies.Key, pixies, camel, new_song);

            AddAssert("shows the song", headerText, () => Is.EqualTo("Pixies - Where Is My Mind?"));
            assertHeld(false);
            assertSent(pixies.Key);

            open();
            AddAssert("lists the songs", rows, () => Is.EqualTo(new[] { "Pixies - Where Is My Mind? (1 map)", "Camel - Where Is My Mind?", "New song" }));

            pick("New song");
            AddAssert("shows the new song", headerText, () => Is.EqualTo("New song"));
            assertSent(APISong.NEW);
        }

        [Test]
        public void TestSongsThatArriveBeforeTheStepShows()
        {
            showWizard(new FindSongsResponse { Songs = new[] { pixies, camel, new_song }, Selected = pixies.Key });

            AddUntilStep("shows the song", headerText, () => Is.EqualTo("Pixies - Where Is My Mind?"));
            assertHeld(false);
            assertSent(pixies.Key);
        }

        [Test]
        public void TestHoldsTheWizardUntilASongIsPicked()
        {
            showWizard();
            offer(null, pixies, camel, new_song);

            AddAssert("shows no song", headerText, () => Is.Empty);
            assertHeld(true);

            AddStep("press the button", () => overlay.NextButton!.TriggerClick());
            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddAssert("still open", () => overlay.State.Value, () => Is.EqualTo(Visibility.Visible));

            // With nothing picked there is nothing for enter to choose.
            open();
            AddStep("press enter in the list", () => InputManager.Key(Key.Enter));
            AddUntilStep("list closed", () => dropdown().ChildrenOfType<Menu>().First().State, () => Is.EqualTo(MenuState.Closed));
            assertHeld(true);

            open();
            pick("Camel - Where Is My Mind?");
            assertHeld(false);
            assertSent(camel.Key);

            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddAssert("submitted", () => overlay.Completed);
        }

        [Test]
        public void TestLockedUntilTheSongsArrive()
        {
            showWizard();

            AddAssert("locked", () => dropdown().Current.Disabled);
            assertHeld(true);

            offer(pixies.Key, pixies, new_song);
            AddAssert("unlocked", () => dropdown().Current.Disabled, () => Is.False);
            assertHeld(false);
        }

        [Test]
        public void TestAFailedOfferLetsGo()
        {
            showWizard();
            AddStep("fail", () => settings.SongOfferRequest!.Fail(new InvalidOperationException("no such route")));
            assertGone();
        }

        [Test]
        public void TestAnOfferOfNothingLetsGo()
        {
            showWizard();
            offer(null);
            assertGone();
        }

        [Test]
        public void TestALateOfferLetsGo()
        {
            ScreenSubmissionSettings screen = null!;

            AddStep("load the step with a short wait", () =>
            {
                var stack = new ScreenStack { RelativeSizeAxes = Axes.Both };

                Child = new DependencyProvidingContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    CachedDependencies = new (Type, object)[]
                    {
                        (typeof(BeatmapSubmissionSettings), settings = new BeatmapSubmissionSettings()),
                        (typeof(OverlayColourProvider), new OverlayColourProvider(OverlayColourScheme.Aquamarine)),
                    },
                    Child = stack,
                };

                request();
                stack.Push(screen = new ScreenSubmissionSettings { SongOfferTimeout = 500 });
            });

            AddUntilStep("step loaded", () => screen.IsLoaded);
            AddAssert("holds the wizard", () => screen.HoldsNextStep.Value);
            AddUntilStep("lets go", () => screen.HoldsNextStep.Value, () => Is.False);
            AddAssert("no longer asking", () => settings.SongOfferRequest!.CompletionState, () => Is.EqualTo(APIRequestCompletionState.Failed));
            AddAssert("choice gone", () => dropdown().IsPresent, () => Is.False);
            assertSent(null);
        }

        [Test]
        public void TestSearchListsWhatTheServerFinds()
        {
            showWizard();
            offer(null, pixies, camel, new_song);
            open();

            type("bohemian rapsody queen");
            AddUntilStep("searched", () => searches.Select(s => s.Query), () => Is.EqualTo(new[] { "bohemian rapsody queen" }));

            AddStep("press enter before the answer", () => InputManager.Key(Key.Enter));
            AddAssert("nothing picked", () => settings.Song.Value, () => Is.Null);

            answer(0, queen, queen_alt);
            AddAssert("lists what was found", rows, () => Is.EqualTo(new[] { "Queen - Bohemian Rhapsody", "Queen - Bohemian Rhapsody (alt mix)", "New song" }));
            AddAssert("all shown", () => dropdown().ChildrenOfType<OsuDropdown<APISong>.OsuDropdownMenu.DrawableOsuDropdownMenuItem>().All(i => i.IsPresent));

            AddUntilStep("best match marked", () => dropdown().ChildrenOfType<OsuDropdown<APISong>.OsuDropdownMenu.DrawableOsuDropdownMenuItem>().First().IsPreSelected);
            AddStep("press enter", () => InputManager.Key(Key.Enter));
            AddAssert("picked", () => settings.Song.Value, () => Is.EqualTo(queen));
            AddUntilStep("shows the song", headerText, () => Is.EqualTo("Queen - Bohemian Rhapsody"));
            AddAssert("wizard still open", () => overlay.State.Value, () => Is.EqualTo(Visibility.Visible));
            assertHeld(false);
            assertSent(queen.Key);

            open();
            AddAssert("offers are back under the picked song", rows,
                () => Is.EqualTo(new[] { "Queen - Bohemian Rhapsody", "Pixies - Where Is My Mind? (1 map)", "Camel - Where Is My Mind?", "New song" }));
        }

        [Test]
        public void TestOnlyTheLastSearchCounts()
        {
            showWizard();
            offer(pixies.Key, pixies, camel, new_song);
            open();

            type("bohemian");
            AddUntilStep("searched", () => searches.Count, () => Is.EqualTo(1));

            // Changed again before typing has paused: only the last text is asked for.
            type("bohemian rh");
            type("bohemian rhapsody");
            AddUntilStep("searched again", () => searches.Count, () => Is.EqualTo(2));
            AddAssert("for the last text", () => searches[1].Query, () => Is.EqualTo("bohemian rhapsody"));

            answer(0, camel);
            AddAssert("late answer ignored", rows, () => Has.Length.EqualTo(3));
            answer(1, queen);
            AddAssert("lists what was found", rows, () => Is.EqualTo(new[] { "Queen - Bohemian Rhapsody", "New song" }));

            type("nothing like this");
            AddUntilStep("searched once more", () => searches.Count, () => Is.EqualTo(3));
            answer(2);
            AddAssert("only a new song", rows, () => Is.EqualTo(new[] { "New song" }));

            type("queen");
            AddUntilStep("searched for something else", () => searches.Count, () => Is.EqualTo(4));
            type(string.Empty);
            AddUntilStep("offers are back", rows, () => Has.Length.EqualTo(3));
            answer(3, queen);
            AddAssert("offers stay", rows, () => Has.Length.EqualTo(3));
            assertSent(pixies.Key);
        }

        [Test]
        public void TestARankedMapKeepsItsSong()
        {
            showWizard();
            offer(pixies.Key, pixies);

            AddAssert("shows the song", headerText, () => Is.EqualTo("Pixies - Where Is My Mind?"));
            AddAssert("locked", () => dropdown().Current.Disabled);
            assertHeld(false);
        }

        /// <param name="arrived">The songs, when they are there before the step shows.</param>
        /// <param name="owner">Whose map it is, when the game knows it by then.</param>
        /// <param name="state">What asks the server whose it is.</param>
        private void showWizard(FindSongsResponse? arrived = null, int owner = 0, GetBeatmapSetRequest? state = null)
        {
            AddStep("show the wizard", () =>
            {
                state?.AttachAPI(API);
                Beatmap.Value = CreateWorkingBeatmap(new Beatmap
                {
                    // Submitted before, so that the wizard opens on the settings step.
                    BeatmapInfo = { BeatmapSet = new BeatmapSetInfo { OnlineID = 1085 } },
                });

                ScreenFooter footer;

                Child = new DependencyProvidingContainer
                {
                    RelativeSizeAxes = Axes.Both,
                    CachedDependencies = new (Type, object)[]
                    {
                        (typeof(BeatmapSubmissionSettings), settings = new BeatmapSubmissionSettings { OwnerId = owner, LatestOnlineStateRequest = state }),
                        (typeof(ScreenFooter), footer = new ScreenFooter()),
                        (typeof(IScreenFooter), footer),
                    },
                    Children = new Drawable[]
                    {
                        overlay = new BeatmapSubmissionOverlay(),
                        footer,
                    },
                };

                request();

                if (arrived != null)
                    settings.SongOfferRequest!.TriggerSuccess(arrived);
            });
            AddUntilStep("wizard loaded", () => overlay.IsLoaded);
            AddStep("open it", () => overlay.Show());
            AddUntilStep("at the settings", () => overlay.CurrentScreen is ScreenSubmissionSettings { IsLoaded: true });
        }

        /// <summary>The song is the owner's to pick, and a choice that is hidden must not hold the wizard.</summary>
        [Test]
        public void TestACollaboratorIsNotAskedForTheSong([Values] bool songsFirst, [Values] bool ownerFirst)
        {
            var songs = new FindSongsResponse { Songs = new[] { pixies, new_song } };
            var state = new GetBeatmapSetRequest(1085);

            showWizard(songsFirst ? songs : null, ownerFirst ? someone_else : 0, ownerFirst ? null : state);

            if (!songsFirst)
                AddStep("the songs arrive", () => settings.SongOfferRequest?.TriggerSuccess(songs));
            if (!ownerFirst)
                AddStep("the owner arrives", () => state.TriggerSuccess(new APIBeatmapSet { OnlineID = 1085, Author = new APIUser { Id = someone_else, Username = "owner" } }));

            assertGone();
        }

        private const int someone_else = 999999;

        private void request() => settings.RequestSongOffer(API, FindSongsRequest.ForMap(1085, new BeatmapMetadata(), Array.Empty<(string, string)>()));

        private void offer(string? selected, params APISong[] songs)
            => AddStep("the songs arrive", () => settings.SongOfferRequest!.TriggerSuccess(new FindSongsResponse { Songs = songs, Selected = selected }));

        private void answer(int search, params APISong[] songs)
            => AddStep($"search {search + 1} is answered", () => searches[search].TriggerSuccess(new FindSongsResponse { Songs = songs }));

        private void open()
        {
            AddStep("open the list", () =>
            {
                InputManager.MoveMouseTo(dropdown());
                InputManager.Click(MouseButton.Left);
            });
            AddUntilStep("list open", () => dropdown().ChildrenOfType<Menu>().First().State, () => Is.EqualTo(MenuState.Open));
        }

        private void type(string text) => AddStep($"type \"{text}\"", () => dropdown().ChildrenOfType<FormTextBox.InnerTextBox>().Single().Text = text);

        private void pick(string row) => AddStep($"pick {row}", () => itemFor(row).TriggerClick());

        private void assertHeld(bool held)
            => AddUntilStep(held ? "wizard held" : "wizard not held", () => overlay.NextButton!.Enabled.Value, () => Is.EqualTo(!held));

        private void assertSent(string? key) => AddAssert($"sends {key ?? "no song"}", () => PutBeatmapSetRequest.CreateNew(1, settings).Song, () => Is.EqualTo(key));

        private void assertGone()
        {
            AddUntilStep("choice gone", () => dropdown().IsPresent, () => Is.False);
            assertHeld(false);
            assertSent(null);
        }

        private SongDropdown dropdown() => this.ChildrenOfType<SongDropdown>().Single();

        private string headerText() => dropdown().ChildrenOfType<DropdownHeader>().Single().ChildrenOfType<typebeat.Game.Graphics.Sprites.TruncatingSpriteText>().Single().Text.ToString();

        private Menu.DrawableMenuItem itemFor(string row) => dropdown().ChildrenOfType<Menu.DrawableMenuItem>().Single(i => i.Item.Text.Value.ToString() == row);

        /// <summary>The listed rows as they read, top to bottom.</summary>
        private string[] rows() => dropdown().ChildrenOfType<Menu.DrawableMenuItem>().Select(i =>
        {
            string[] texts = i.ChildrenOfType<typebeat.Game.Graphics.Sprites.OsuSpriteText>().Select(t => t.Text.ToString()).Where(t => t.Length > 0).ToArray();
            return texts.Length > 1 ? $"{texts[0]} ({texts[1]})" : texts[0];
        }).ToArray();

        private static APISong song(string key, string artist, string title, int maps = 0) => new APISong { Key = key, Artist = artist, Title = title, Maps = maps };
    }
}

// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Extensions;
using typebeat.Game.Beatmaps;
using typebeat.Game.Extensions;
using typebeat.Game.Localisation;
using typebeat.Game.Models;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests.Responses;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Screens.Edit.Review;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    // The question whether to flag a mistake in the other places it is made, with a converter that finds what the test says.
    public partial class TestSceneEditorReviewSession
    {
        private const long here = ReviewTestSetup.BEATMAP_ID;
        private const long there = ReviewTestSetup.OTHER_BEATMAP_ID;

        private FakeConverter finder = null!;
        private EditorStandIn hard = null!;
        private long source;

        [Test]
        public void TestTheSameMistakeIsFlaggedOnEveryDifficulty()
        {
            placeOnTwoDifficulties();
            ask(at(here, 1), at(there, 2), at(there, 3));

            AddAssert("every upload was searched", () => finder.Searched!.Select(d => (d.OnlineId, d.UploadedText)), () => Is.EquivalentTo(new[] { (here, "chart here"), (there, "chart there") }));
            AddAssert("nothing gone to yet", () => (reviews.Repeats!.Position, reviews.TakeRepeatToShow(here)), () => Is.EqualTo((0, (APIMapReviewFlag?)null)));

            AddStep("next", () => reviews.StepRepeats(1));
            AddAssert("the place here is shown, once", () => reviews.TakeRepeatToShow(here)?.LineIndex == 1 && reviews.TakeRepeatToShow(here) == null);

            AddStep("next, twice", () =>
            {
                reviews.StepRepeats(1);
                reviews.StepRepeats(1);
            });
            AddAssert("on the way to the other difficulty", () => host.SwitchesToFlags, () => Is.EqualTo(new[] { (hard.Beatmap, (double?)2000) }));
            AddAssert("for one place, not for the screen being left", () => (reviews.Repeats!.Position, reviews.TakeRepeatToShow(here)), () => Is.EqualTo((2, (APIMapReviewFlag?)null)));
            openHard();
            AddAssert("shown there", () => reviews.TakeRepeatToShow(there)?.LineIndex, () => Is.EqualTo(2));

            AddStep("to the difficulty before", () => reviews.GoToRepeatsOn(here));
            AddAssert("on the way back", () => hard.SwitchesToFlags, () => Is.EqualTo(new[] { (host.Beatmap, (double?)1000) }));
            AddStep("its editor attaches", () => reviews.Attach(host));
            AddStep("previous", () => reviews.StepRepeats(-1));
            AddAssert("round to the last", () => reviews.Repeats!.Position, () => Is.EqualTo(3));
            openHard();

            AddStep("leave out the one before", () => reviews.ToggleRepeat(reviews.Repeats!.Places[1]));
            AddAssert("two kept", () => (reviews.Repeats!.KeptCount, reviews.Repeats.Position), () => Is.EqualTo((2, 2)));
            AddStep("flag them", () => reviews.FlagRepeats());
            AddAssert("answered", () => reviews.Repeats, () => Is.Null);
            AddAssert("one there", () => unsentLines(), () => Is.EqualTo(new[] { 3 }));

            AddAssert("undo takes it back", () => reviews.UndoDraftChange() && !reviews.CanUndoDrafts.Value && unsentLines().Length == 0);
            AddStep("back to the first difficulty", () => reviews.Attach(host));
            AddAssert("the first flag and the copy here", () => unsentLines(), () => Is.EqualTo(new[] { 0, 1 }));
            AddAssert("undo takes the copy back first", () => reviews.UndoDraftChange() && unsentLines().SequenceEqual(new[] { 0 }));

            ask(at(there, 4));
            AddAssert("the place left out is known to the next search", () => finder.SearchedSaid!.Count(f => f.BeatmapId == there && f.LineIndex == 2), () => Is.EqualTo(1));
        }

        [Test]
        public void TestASkippedMistakeIsNotAskedAboutUntilTheReviewIsSent()
        {
            int revision = 0;

            placeOnTwoDifficulties();
            ask(at(there, 1));
            AddStep("skip", () => reviews.SkipRepeats());
            AddAssert("nothing flagged", () => reviews.Repeats == null && reviews.UnsentCount == 1);

            AddStep("the same mistake again", () =>
            {
                finder.Searched = null;
                revision = reviews.RepeatsRevision;
                reviews.LookForRepeats(source);
            });
            waitForAnswer();
            AddAssert("not asked", () => reviews.RepeatsRevision, () => Is.EqualTo(revision));

            ask("another", at(there, 1));
            AddStep("skip", () => reviews.SkipRepeats());

            AddStep("submit", () => reviews.Submit());
            AddUntilStep("submitted", () => reviews.UnsentCount == 0 && !reviews.IsBusy.Value);
            ask(at(there, 1));
        }

        [Test]
        public void TestTheQuestionGoesAwayWithWhatItIsAbout()
        {
            placeOnTwoDifficulties();

            foreach (var (what, act) in new (string, Action)[]
                     {
                         ("take the flag back", () => reviews.UndoDraftChange()),
                         ("change the flag", () => reviews.UpdateDraft(source, ReviewTestSetup.CreateDraft(MapReviewWire.SCOPE_DIFFICULTY))),
                         ("send the review", () => reviews.Submit()),
                         ("stop placing", () => reviews.StopPlacing()),
                     })
            {
                ask(at(here, 1), at(there, 1));
                AddStep(what, act);
                AddUntilStep("no longer asked", () => reviews.Repeats == null);
            }

            ask(at(here, 1), at(there, 1), at(here, 2));
            AddStep("go to the last", () => reviews.StepRepeats(-1));
            AddStep("flag the first by hand", () => reviews.AddDraft(at(here, 1)));
            AddAssert("two left, still on the last", () => (reviews.Repeats!.Places.Count, reviews.Repeats.Position), () => Is.EqualTo((2, 2)));
            AddStep("flag the last by hand", () => reviews.AddDraft(at(here, 2)));
            openHard();
            AddAssert("one left", () => reviews.Repeats!.Places.Count, () => Is.EqualTo(1));
            AddStep("flag it by hand", () => reviews.AddDraft(at(there, 1)));
            AddAssert("no longer asked", () => reviews.Repeats, () => Is.Null);

            AddStep("take a flag back before the answer", () =>
            {
                finder.Searched = null;
                reviews.LookForRepeats(source = reviews.AddDraft(ReviewTestSetup.CreateDraft()));
                reviews.RemoveDraft(source);
            });
            waitForAnswer();
            AddAssert("not asked", () => reviews.Repeats, () => Is.Null);
        }

        [Test]
        public void TestADifficultyComparedWithTheOpenOneIsNotGoneTo()
        {
            placeOnTwoDifficulties();
            AddStep("compare with the other difficulty", () => host.ReviewComparedBeatmap = hard.Beatmap);
            ask(at(here, 1), at(there, 2));

            AddStep("go to the place there", () => reviews.GoToRepeatsOn(there));
            AddAssert("shown as it is", () => host.SwitchesToFlags.Count == 0 && reviews.TakeRepeatToShow(there)?.LineIndex == 2);

            AddStep("flag both", () => reviews.FlagRepeats());
            AddAssert("three unsent", () => reviews.UnsentCount, () => Is.EqualTo(3));
            AddAssert("undo takes both back at once", () => reviews.UndoDraftChange() && reviews.UnsentCount == 1);
        }

        [Test]
        public void TestOnTheReviewCopyWithRoomForTwo()
        {
            AddStep("have a review of 297 flags", () => server.List.Reviews.Add(ReviewTestSetup.CreateReview(600, DummyAPIAccess.DUMMY_USER_ID,
                Enumerable.Range(0, EditorReviewSession.MAX_LIVE_FLAGS_PER_REVIEW - 3).Select(i => ReviewTestSetup.CreateFlag(9100 + i)).ToArray())));
            startSession();
            enterCopy(onCopy => onCopy.Converter = finder = new FakeConverter());

            ask(at(here, 1), at(here, 2), at(here, 3));
            AddAssert("the copy was searched", () => finder.Searched!.Single().OnlineId, () => Is.EqualTo(here));

            AddStep("flag them", () => reviews.FlagRepeats());
            AddAssert("as many as fit", () => unsentLines(), () => Is.EqualTo(new[] { 0, 1, 2 }));
            AddAssert("said why", () => notifications.Posted.Last() is SimpleErrorNotification error && error.Text.ToString() == EditorReviewStrings.ReviewFull.ToString());
        }

        private void placeOnTwoDifficulties()
        {
            AddStep("upload a second difficulty, held locally", () =>
            {
                server.List.Beatmaps.Add(ReviewTestSetup.LiveBeatmap(there, ReviewTestSetup.OTHER_MD5));
                hard = new EditorStandIn(host.Beatmap.BeatmapSet!, there, ReviewTestSetup.OTHER_MD5);
                hard.Converter = host.Converter = finder = new FakeConverter();

                store(host.Beatmap, "chart here");
                store(hard.Beatmap, "chart there");
            });
            startSession();
        }

        private void store(BeatmapInfo difficulty, string chart)
        {
            difficulty.Hash = chart.ComputeSHA2Hash();
            difficulty.BeatmapSet!.Files.Add(new RealmNamedFileUsage(new RealmFile { Hash = difficulty.Hash }, $"{chart}.osu"));

            using (var stream = storage!.GetStorageForDirectory(@"files").CreateFileSafely(difficulty.File!.File.GetStoragePath()))
            using (var writer = new StreamWriter(stream))
                writer.Write(chart);
        }

        private void openHard() => AddStep("the other difficulty's editor attaches", () => reviews.Attach(hard));

        private void ask(params APIMapReviewFlag[] places) => ask("a mistake", places);

        private void ask(string mistake, params APIMapReviewFlag[] places)
        {
            AddStep("place a flag", () =>
            {
                finder.Repeats = new ReviewRepeats(mistake, places.Select(p => p.Clone()).ToArray());

                reviews.StartPlacing();
                reviews.LookForRepeats(source = reviews.AddDraft(ReviewTestSetup.CreateDraft()));
            });
            AddUntilStep($"asked about {places.Length} more", () => reviews.Repeats?.Places.Count, () => Is.EqualTo(places.Length));
        }

        private void waitForAnswer()
        {
            AddUntilStep("searched", () => finder.Searched != null);
            AddWaitStep("the answer arrives", 3);
        }

        private int[] unsentLines() => reviews.VisibleFlags.Where(f => f.IsDraft).Select(f => f.LineIndex!.Value).ToArray();

        private static APIMapReviewFlag at(long difficulty, int line)
        {
            var flag = ReviewTestSetup.CreateDraft();
            flag.BeatmapId = difficulty;
            flag.BeatmapMd5 = difficulty == here ? ReviewTestSetup.MD5 : ReviewTestSetup.OTHER_MD5;
            flag.LineIndex = line;
            flag.WordStartMs = line * 1000;
            return flag;
        }
    }
}

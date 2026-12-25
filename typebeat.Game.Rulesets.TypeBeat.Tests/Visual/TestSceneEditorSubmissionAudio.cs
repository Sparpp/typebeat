// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input.Events;
using osu.Framework.Input.States;
using osu.Framework.Platform;
using osu.Framework.Testing;
using typebeat.Game.Audio;
using typebeat.Game.Beatmaps;
using typebeat.Game.Extensions;
using typebeat.Game.Input.Bindings;
using typebeat.Game.Models;
using typebeat.Game.Online.API;
using typebeat.Game.Online.API.Requests;
using typebeat.Game.Overlays;
using typebeat.Game.Overlays.Notifications;
using typebeat.Game.Rulesets.TypeBeat.Objects;
using typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual;
using typebeat.Game.Screens.Edit.Submission;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// The audio content rule is checked by the editor BEFORE the submission screen opens: that
    /// screen's first request creates (or reshapes) the set server-side, so a set refused after it
    /// would already have been given an online ID it can never use.
    /// </summary>
    public partial class TestSceneEditorSubmissionAudio : EditorTestScene
    {
        private const string audio_file = @"audio.mp3";

        /// <summary>An M4A's opening ftyp box: a renamed iTunes download.</summary>
        private static readonly byte[] m4a_bytes =
        {
            0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'M', (byte)'4', (byte)'A', (byte)' ',
            0x00, 0x00, 0x00, 0x00, (byte)'M', (byte)'4', (byte)'A', (byte)' ', (byte)'i', (byte)'s', (byte)'o', (byte)'m',
        };

        [Cached(typeof(INotificationOverlay))]
        private readonly RecordingNotificationOverlay notifications = new RecordingNotificationOverlay();

        [Resolved]
        private Storage storage { get; set; } = null!;

        private readonly List<APIRequest> requests = new List<APIRequest>();

        protected override Ruleset CreateEditorRuleset() => new TypeBeatRuleset();

        protected override IBeatmap CreateBeatmap(RulesetInfo ruleset)
        {
            var beatmap = new Beatmap
            {
                HitObjects = new List<Rulesets.Objects.HitObject>
                {
                    new TypeBeatHitObject
                    {
                        StartTime = 1000,
                        LineIndex = 0,
                        Granularity = Beatmaps.TimingGranularity.Word,
                        Line = new Beatmaps.LyricLine
                        {
                            RawText = "hello world",
                            StartTime = 1000,
                            EndTime = 3000,
                            SingEndTime = 2800,
                            Units = new[]
                            {
                                new Beatmaps.TimedUnit { Text = "hello", StartTime = 1000, EndTime = 1900, Source = Beatmaps.TimingSource.Explicit },
                                new Beatmaps.TimedUnit { Text = "world", StartTime = 1900, EndTime = 2800, Source = Beatmaps.TimingSource.Explicit },
                            },
                        },
                    },
                },
            };

            beatmap.BeatmapInfo.Ruleset = ruleset;
            beatmap.BeatmapInfo.Metadata.Artist = "Synth Rider";
            beatmap.BeatmapInfo.Metadata.Title = "Neon Nights";
            beatmap.BeatmapInfo.Metadata.Language = BeatmapLanguage.English;
            beatmap.BeatmapInfo.Metadata.AudioFile = audio_file;

            return beatmap;
        }

        [SetUpSteps]
        public void SetUpSubmissionSteps()
        {
            AddStep("clear notifications and requests", () =>
            {
                notifications.Posted.Clear();
                requests.Clear();
            });

            // A detached test working beatmap's set lists no difficulties; a stored set lists every one,
            // and the check reads each difficulty's AudioFilename from there.
            AddStep("list the difficulty in its set", () =>
            {
                var set = Beatmap.Value.BeatmapSetInfo;

                if (!set.Beatmaps.Contains(Beatmap.Value.BeatmapInfo))
                    set.Beatmaps.Add(Beatmap.Value.BeatmapInfo);
            });

            AddStep("name the signed-in user as the creator", () => setCreator(API.LocalUser.Value.Username));

            AddStep("enable submission endpoint", () =>
            {
                var api = (DummyAPIAccess)API;
                api.Endpoints.BeatmapSubmissionServiceUrl = "http://localhost/bss";
                api.SetState(APIState.Online);
                api.HandleRequest = request =>
                {
                    requests.Add(request);
                    return false;
                };
            });
        }

        [Test]
        public void TestUnsupportedAudioIsRefusedBeforeTheSetIsCreated()
        {
            AddStep("store an M4A as the set's audio", () => addAudio(m4a_bytes));

            AddStep("try to submit", submit);
            AddWaitStep("let any screen load and any request go out", 5);

            AddAssert("refused naming the content", () => notifications.Posted.OfType<SimpleNotification>().Select(n => n.Text.ToString()),
                () => Has.Some.Contains(audio_file).And.Some.Contains(AudioProbeMessages.Problem(AudioFormatProbe.Probe(new MemoryStream(m4a_bytes)))));
            AddAssert("submission screen not pushed", () => !(Stack.CurrentScreen is BeatmapSubmissionScreen));
            AddAssert("no set was created or updated", () => requests.OfType<PutBeatmapSetRequest>(), () => Is.Empty);
        }

        [Test]
        public void TestAudioMissingFromTheSetIsRefusedBeforeTheSetIsCreated()
        {
            AddStep("try to submit", submit);
            AddWaitStep("let any screen load and any request go out", 5);

            AddAssert("refused naming the file", () => notifications.Posted.OfType<SimpleNotification>().Select(n => n.Text.ToString()),
                () => Has.Some.Contains(audio_file));
            AddAssert("submission screen not pushed", () => !(Stack.CurrentScreen is BeatmapSubmissionScreen));
        }

        /// <summary>The website takes no other creator, and says so only after the whole upload.</summary>
        [Test]
        public void TestAnotherCreatorIsRefusedBeforeTheSetIsCreated()
        {
            AddStep("store an MP3 as the set's audio", () => addAudio(AudioFixtures.MinimalMp3()));
            AddStep("name somebody else as the creator", () => setCreator("Somebody Else"));

            assertRefused(() => $"Beatmap creator \"Somebody Else\" does not match the uploader \"{API.LocalUser.Value.Username}\".");
        }

        [Test]
        public void TestAProblemOfAnotherDifficultyIsRefusedBeforeTheSetIsCreated()
        {
            AddStep("store an MP3 as the set's audio", () => addAudio(AudioFixtures.MinimalMp3()));
            AddStep("add a difficulty with another title", () =>
            {
                var set = Beatmap.Value.BeatmapSetInfo;
                var metadata = EditorBeatmap.Metadata.DeepClone();
                metadata.Title = "Another";
                set.Beatmaps.Add(new BeatmapInfo(EditorBeatmap.BeatmapInfo.Ruleset, new BeatmapDifficulty(), metadata) { DifficultyName = "Hard", BeatmapSet = set });
            });

            assertRefused(() => "Hard: Title differs between difficulties; it must be identical across the whole set");
        }

        private void assertRefused(Func<string> expected)
        {
            AddStep("try to submit", submit);
            AddWaitStep("let any screen load and any request go out", 5);

            AddAssert("refused with the reason", () => notifications.Posted.OfType<SimpleNotification>().Select(n => n.Text.ToString()), () => Is.EqualTo(new[] { expected() }));
            AddAssert("submission screen not pushed", () => !(Stack.CurrentScreen is BeatmapSubmissionScreen));
            AddAssert("no set was created or updated", () => requests.OfType<PutBeatmapSetRequest>(), () => Is.Empty);
        }

        private void setCreator(string name)
        {
            EditorBeatmap.Metadata.Author = new RealmUser { Username = name };
            Beatmap.Value.BeatmapInfo.Metadata.Author = new RealmUser { Username = name };
        }

        [Test]
        public void TestSupportedAudioOpensTheSubmissionScreen()
        {
            AddStep("store an MP3 as the set's audio", () => addAudio(AudioFixtures.MinimalMp3()));

            AddStep("try to submit", submit);

            AddUntilStep("submission screen pushed", () => Stack.CurrentScreen is BeatmapSubmissionScreen);
            AddAssert("nothing refused", () => notifications.Posted, () => Is.Empty);

            // Cancelling the wizard is the screen's own way out, so the next test can exit cleanly. The
            // stack names the screen as current as soon as it is pushed, but the screen loads off the
            // update thread and only shows the wizard in OnEntering, once that load completes. Hiding
            // the still hidden wizard before then changes nothing, and OnEntering then shows it with
            // nobody left to cancel it, so wait for the wizard to be really visible first.
            AddUntilStep("wizard shown", () => wizard()?.State.Value == Visibility.Visible);
            AddStep("cancel the wizard", () => wizard()!.Hide());
            AddUntilStep("back in the editor", () => Stack.CurrentScreen == Editor);
        }

        /// <summary>
        /// The submission screen's wizard, or null while that screen is not the current one or is still
        /// loading (its children are being built on a load thread until then).
        /// </summary>
        private BeatmapSubmissionOverlay? wizard()
            => Stack.CurrentScreen is BeatmapSubmissionScreen screen && screen.IsLoaded
                ? screen.ChildrenOfType<BeatmapSubmissionOverlay>().Single()
                : null;

        private void addAudio(byte[] contents)
        {
            string hash;

            using (var ms = new MemoryStream(contents))
                hash = ms.ComputeSHA2Hash();

            var file = new RealmFile { Hash = hash };

            using (var stream = storage.GetStorageForDirectory(@"files").GetStream(file.GetStoragePath(), FileAccess.Write, FileMode.Create))
                stream.Write(contents);

            var set = Beatmap.Value.BeatmapSetInfo;

            foreach (var existing in set.Files.Where(f => f.Filename == audio_file).ToArray())
                set.Files.Remove(existing);

            set.Files.Add(new RealmNamedFileUsage(file, audio_file));
        }

        /// <summary>The real hotkey path (Editor.OnPressed, then submitBeatmap).</summary>
        private void submit() => Editor.OnPressed(
            new KeyBindingPressEvent<GlobalAction>(new InputState(), GlobalAction.EditorSubmitBeatmap));

        private class RecordingNotificationOverlay : INotificationOverlay
        {
            public readonly List<Notification> Posted = new List<Notification>();

            public void Post(Notification notification) => Posted.Add(notification);

            public void Hide()
            {
            }

            public IBindable<int> UnreadCount { get; } = new Bindable<int>();

            public IEnumerable<Notification> AllNotifications => Posted;
        }
    }
}

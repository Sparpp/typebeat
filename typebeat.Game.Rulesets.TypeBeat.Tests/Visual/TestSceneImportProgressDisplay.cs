// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

#nullable enable

using System.Linq;
using NUnit.Framework;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Testing;
using typebeat.Game.Overlays;
using typebeat.Game.Screens.Edit.Submission;
using typebeat.Game.Screens.ImportLyrics;
using typebeat.Game.Tests.Visual;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.Visual
{
    /// <summary>
    /// Drives <see cref="ImportProgressDisplay"/> with verbatim transcripts of real import runs and
    /// asserts on the rows it grows. The point of the panel is that the user sees a handful of short
    /// stage labels instead of the pipeline's chatter, so the assertions are on exactly that: which
    /// rows exist, in what order, and that nothing raw ever becomes a row.
    /// </summary>
    [TestFixture]
    public partial class TestSceneImportProgressDisplay : OsuTestScene
    {
        [Cached]
        private readonly OverlayColourProvider colourProvider = new OverlayColourProvider(OverlayColourScheme.Purple);

        private ImportProgressDisplay display = null!;

        private string[] labels() => display.ChildrenOfType<SubmissionStageProgress>().Select(s => s.StageDescription.ToString()).ToArray();

        private static string[] labelsOf(params ImportStage[] stages) => stages.Select(ImportProgressParser.LabelFor).ToArray();

        [SetUpSteps]
        public void SetUpSteps()
        {
            AddStep("create display", () => Child = display = new ImportProgressDisplay
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Width = 0.7f,
            });
        }

        [Test]
        public void TestLocalAlignerRun()
        {
            AddStep("report a local aligner run", () => report(
                "starting import",
                "[12:34:56] lyrics: 24 lines, 180 words; anchor mode: ref",
                "[12:34:57] separation: running demucs (htdemucs) on cuda ...",
                "Selected model is a bag of 4 models. You will see that many progress bars per track.",
                "  0%|          | 0.0/269.1 [00:00<?, ?seconds/s]",
                " 45%|####5     | 121.1/269.1 [00:20<00:24,  6.05seconds/s]",
                "100%|##########| 269.1/269.1 [01:58<00:00,  2.27seconds/s]",
                "[12:35:20] audio: 269.1s at 16k mono (Some Artist - A Song.vocals16k.wav)",
                "[12:35:21] loading MMS_FA aligner model (first run downloads ~1.2 GB)...",
                "[12:35:40] computing emissions...",
                "[12:35:41] emissions: chunk 7/31 frames=1490",
                "[12:36:10] emissions: 8407 frames x 32 labels",
                "[12:36:40] outputs written to C:\\lyriclab\\out\\typebeat_import_Some Artist - A Song",
                "[12:36:40] total time: 118s",
                "alignment complete",
                "packaging map",
                "importing beatmap"));

            // The transcript revisits preparation ("audio: ...") after separation has started; the
            // panel stays where it is rather than growing a second "preparing" row or walking back.
            AddAssert("rows are the short stage summaries", () => labels(), () => Is.EqualTo(labelsOf(
                ImportStage.Preparing,
                ImportStage.SeparatingVocals,
                ImportStage.LoadingModel,
                ImportStage.AligningLyrics,
                ImportStage.Packaging,
                ImportStage.Importing)));

            AddStep("complete", () => display.Complete());
            AddAssert("no rows added by completion", () => labels().Length, () => Is.EqualTo(6));
        }

        /// <summary>
        /// No aligner installed and the server not opted in to: the whole run IS the line stamps. The
        /// timing step is instant, so nothing narrates a wait.
        /// </summary>
        [Test]
        public void TestLineStampOnlyRun()
        {
            AddStep("report a line-stamped run with no aligner", () => report(
                "starting import",
                "no local aligner environment found",
                "line-timed alignment ready (no word-level timing)",
                "packaging map",
                "importing beatmap"));

            AddAssert("the run is preparation then timing", () => labels(), () => Is.EqualTo(labelsOf(
                ImportStage.Preparing,
                ImportStage.AligningLyrics,
                ImportStage.Packaging,
                ImportStage.Importing)));
        }

        /// <summary>
        /// A server aligner run (backlog 413): the upload, the queue wait with its position as a note
        /// that follows the queue, then ONE row for the server's run, whose note names the step the
        /// server's aligner is on. The server's own log lines never grow local-stage rows.
        /// </summary>
        [Test]
        public void TestServerRun()
        {
            AddStep("report an upload and a queue wait", () => report(
                "starting import",
                ImportProgressParser.SERVER_UPLOADING,
                ImportProgressParser.SERVER_UPLOADING + " 50%",
                ImportProgressParser.ServerQueueLine(3)));

            AddAssert("waiting row notes the position", () => display.NoteFor(ImportStage.WaitingForServer), () => Is.EqualTo(ImportProgressParser.QueueNote(3)));

            AddStep("move up the queue", () => report(ImportProgressParser.ServerQueueLine(1)));
            AddAssert("the note follows the queue", () => display.NoteFor(ImportStage.WaitingForServer), () => Is.EqualTo(ImportProgressParser.QueueNote(1)));

            AddStep("report the server's run", () => report(
                ImportProgressParser.ServerProgressLine(null),
                ImportProgressParser.ServerProgressLine("[12:34:57] separation: running demucs (htdemucs) on cpu ..."),
                ImportProgressParser.ServerProgressLine("[12:35:41] emissions: chunk 7/31 frames=1490"),
                ImportProgressParser.ServerProgressLine("done"),
                "packaging map",
                "importing beatmap"));

            AddAssert("server steps lead the run", () => labels(), () => Is.EqualTo(labelsOf(
                ImportStage.Preparing,
                ImportStage.Uploading,
                ImportStage.WaitingForServer,
                ImportStage.ServerAligning,
                ImportStage.Packaging,
                ImportStage.Importing)));

            AddAssert("the server row notes the server's step", () => display.NoteFor(ImportStage.ServerAligning), () => Is.EqualTo(ImportProgressParser.LabelFor(ImportStage.AligningLyrics)));
        }

        [Test]
        public void TestFallbackStartsANewRound()
        {
            // The one handover left: the local aligner dies mid-run and the line stamps take over.
            AddStep("report a local run that gives up", () => report(
                "starting import",
                "[12:34:57] separation: running demucs (htdemucs) on cuda ...",
                "[12:35:40] computing emissions...",
                "aligner unavailable (aligner exited with code 1: Traceback), trying next option",
                "line-timed alignment ready (no word-level timing)",
                "packaging map"));

            AddAssert("handover is its own row and the fallback gets fresh rows", () => labels(), () => Is.EqualTo(labelsOf(
                ImportStage.Preparing,
                ImportStage.SeparatingVocals,
                ImportStage.AligningLyrics,
                ImportStage.FallingBack,
                ImportStage.AligningLyrics,
                ImportStage.Packaging)));
        }

        [Test]
        public void TestUnknownLinesNeverBecomeRows()
        {
            AddStep("report chatter only", () => report(
                "Torch was not compiled with flash attention.",
                "  0%|          | 0.0/269.1 [00:00<?, ?seconds/s]",
                "UserWarning: torchaudio._backend.set_audio_backend has been deprecated",
                "",
                "   "));

            AddAssert("a single generic row", () => labels(), () => Is.EqualTo(labelsOf(ImportStage.Preparing)));
        }

        [Test]
        public void TestFailureKeepsTheRunningRow()
        {
            AddStep("report then fail", () =>
            {
                report("starting import", "[12:35:40] computing emissions...");
                display.Fail("aligner exited with code 1: ModuleNotFoundError: no module named 'demucs'");
            });

            AddAssert("failure lands on the running row", () => labels(), () => Is.EqualTo(new[] { "preparing", "aligning lyrics" }));

            AddStep("reset for a retry", () => display.Reset());
            AddAssert("rows cleared", () => labels(), () => Is.Empty);
        }

        private void report(params string[] lines)
        {
            foreach (string line in lines)
                display.Report(line);
        }
    }
}

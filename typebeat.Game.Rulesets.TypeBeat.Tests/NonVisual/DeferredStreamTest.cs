// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using osu.Framework.Extensions;
using typebeat.Game.Audio;

namespace typebeat.Game.Rulesets.TypeBeat.Tests.NonVisual
{
    /// <summary>
    /// The stream that keeps a gained map's open off the update thread (see <see cref="DeferredStream"/>):
    /// handing it out costs nothing, the first reader waits for the open, and nothing it opens is ever
    /// leaked or faulted onto the audio thread. Every wait here is on a gate the test controls; the
    /// timeouts only turn a regression into a failure instead of a hung run.
    /// </summary>
    [TestFixture]
    public class DeferredStreamTest
    {
        private static readonly TimeSpan hang_guard = TimeSpan.FromSeconds(10);

        [Test]
        public void HandingItOutAndAskingWhatItCanDoNeverWaitsForTheOpen()
        {
            using var gate = new ManualResetEventSlim();

            var request = Task.Run(() =>
            {
                var stream = new DeferredStream(() =>
                {
                    gate.Wait(TimeSpan.FromSeconds(10));
                    return new MemoryStream(new byte[] { 1, 2, 3 });
                });

                return (stream, stream.CanRead, stream.CanSeek, stream.CanWrite);
            });

            Assert.That(request.Wait(hang_guard), Is.True, "construction and the capability checks returned while the open was still held");

            var (deferred, canRead, canSeek, canWrite) = request.GetResultSafely();

            Assert.Multiple(() =>
            {
                Assert.That(canRead, Is.True);
                Assert.That(canSeek, Is.True, "the framework's reader asks this first, before it reads the length");
                Assert.That(canWrite, Is.False);
                Assert.That(deferred.IsOpened, Is.False, "and the open really was still pending");
            });

            gate.Set();
            deferred.Dispose();
        }

        [Test]
        public void TheFirstReaderWaitsForTheOpenAndGetsTheRealStream()
        {
            using var gate = new ManualResetEventSlim();
            int opens = 0;

            using var stream = new DeferredStream(() =>
            {
                Interlocked.Increment(ref opens);
                gate.Wait(TimeSpan.FromSeconds(10));
                return new MemoryStream(new byte[] { 1, 2, 3, 4, 5 });
            });

            var length = Task.Run(() => stream.Length);

            // Safe in this direction only: an early answer is the bug.
            Assert.That(length.Wait(100), Is.False, "the length is not known until the open is done");

            gate.Set();

            Assert.That(length.Wait(hang_guard), Is.True);
            Assert.That(stream.Opening.Wait(hang_guard), Is.True);

            var read = new byte[8];

            Assert.Multiple(() =>
            {
                Assert.That(length.GetResultSafely(), Is.EqualTo(5));
                Assert.That(stream.Read(read, 0, read.Length), Is.EqualTo(5));
                Assert.That(read[..5], Is.EqualTo(new byte[] { 1, 2, 3, 4, 5 }));
                Assert.That(stream.Seek(1, SeekOrigin.Begin), Is.EqualTo(1));
                Assert.That(stream.Position, Is.EqualTo(1));
                Assert.That(opens, Is.EqualTo(1), "the background open and the waiting reader shared ONE open");
            });
        }

        [Test]
        public void AReaderOpensItItselfWhenNoBackgroundThreadHasPickedItUp()
        {
            // A starved pool must delay the open, never deadlock it: the audio thread waiting on a pool
            // thread that never comes would freeze the game.
            var held = new HeldScheduler();
            int opens = 0;
            int openedOn = -1;

            using var stream = new DeferredStream(() =>
            {
                Interlocked.Increment(ref opens);
                openedOn = Environment.CurrentManagedThreadId;
                return new MemoryStream(new byte[] { 9, 9 });
            }, held);

            Assert.That(stream.IsOpened, Is.False, "the background open is queued but nothing has run it");
            Assert.That(stream.Length, Is.EqualTo(2));
            Assert.That(openedOn, Is.EqualTo(Environment.CurrentManagedThreadId), "the reader ran the open itself");

            held.RunAll();

            Assert.That(opens, Is.EqualTo(1), "and the late background run found it already open");
        }

        [Test]
        public void DisposingBeforeTheOpenFinishesNeverWaitsAndStillReleasesWhatItOpens()
        {
            using var gate = new ManualResetEventSlim();
            var produced = new TrackingStream();

            var stream = new DeferredStream(() =>
            {
                gate.Wait(TimeSpan.FromSeconds(10));
                return produced;
            });

            Assert.That(Task.Run(stream.Dispose).Wait(hang_guard), Is.True, "disposing returned while the open was held");
            Assert.That(produced.DisposeCount, Is.Zero);

            gate.Set();

            Assert.That(stream.Opening.Wait(hang_guard), Is.True);
            Assert.That(produced.DisposeCount, Is.EqualTo(1), "the open that finished late gave back what it opened (for audio, a BASS handle)");
            Assert.Throws<ObjectDisposedException>(() => _ = stream.Length);
        }

        [Test]
        public void DisposingAfterTheOpenReleasesTheRealStreamExactlyOnce()
        {
            var produced = new TrackingStream();
            var stream = new DeferredStream(() => produced);

            Assert.That(stream.Opening.Wait(hang_guard), Is.True);

            stream.Dispose();
            stream.Dispose();

            Assert.That(produced.DisposeCount, Is.EqualTo(1));
        }

        [Test]
        public void AnOpenThatThrowsIsAnEmptyStreamRatherThanAnExceptionOnTheReader()
        {
            // The reader is the audio thread, where an exception takes the game down.
            using var stream = new DeferredStream(() => throw new IOException("the disk went away"));

            Assert.Multiple(() =>
            {
                Assert.That(stream.Length, Is.Zero);
                Assert.That(stream.Read(new byte[16], 0, 16), Is.Zero);
            });
        }

        private class TrackingStream : MemoryStream
        {
            public int DisposeCount;

            protected override void Dispose(bool disposing)
            {
                Interlocked.Increment(ref DisposeCount);
                base.Dispose(disposing);
            }
        }

        /// <summary>A scheduler that runs nothing until it is told to, standing in for a starved pool.</summary>
        private class HeldScheduler : TaskScheduler
        {
            private readonly List<Task> queued = new List<Task>();

            public void RunAll()
            {
                foreach (var task in queued.ToArray())
                    TryExecuteTask(task);

                queued.Clear();
            }

            protected override void QueueTask(Task task) => queued.Add(task);

            protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

            protected override IEnumerable<Task> GetScheduledTasks() => queued;
        }
    }
}

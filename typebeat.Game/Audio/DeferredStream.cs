// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Logging;

namespace typebeat.Game.Audio
{
    /// <summary>
    /// A readable, seekable stream whose real contents are OPENED IN THE BACKGROUND: constructing one
    /// starts the open on a pool thread and returns at once, and the first member that needs the real
    /// stream (its length, a seek, a read) waits for it. If no pool thread has picked the open up by
    /// then, the caller runs it itself, so a starved pool can delay it but never deadlock it.
    ///
    /// <para>This is what keeps a gained map's open off the update thread (see
    /// <see cref="ScaledAudioStore"/>): the track store asks for the stream on the thread that asked for
    /// the track, and the framework only reads it later, on the audio thread, when it builds the track.
    /// <see cref="CanRead"/> and <see cref="CanSeek"/> answer without waiting, so the open passed in
    /// must produce a readable, seekable stream.</para>
    ///
    /// <para>The open must not throw; if it does anyway, the stream is EMPTY rather than faulted (an
    /// exception here would surface on the audio thread, where it takes the game down), and the track
    /// built from it fails to load like any other undecodable audio.</para>
    ///
    /// <para>Disposing never waits for the open. Whatever the open produces is disposed with this
    /// stream, also when the open finishes after this stream was disposed.</para>
    /// </summary>
    internal sealed class DeferredStream : Stream
    {
        private readonly Lazy<Stream> opened;
        private readonly object releaseLock = new object();

        private volatile bool disposed;
        private bool released;

        /// <param name="open">Produces the real stream. Runs exactly once, on whichever thread gets there first.</param>
        /// <param name="scheduler">Where the background open runs; only tests pass anything but the default.</param>
        public DeferredStream(Func<Stream> open, TaskScheduler? scheduler = null)
        {
            ArgumentNullException.ThrowIfNull(open);

            opened = new Lazy<Stream>(() => openSafely(open), LazyThreadSafetyMode.ExecutionAndPublication);

            Opening = Task.Factory.StartNew(() =>
            {
                _ = opened.Value;
                releaseIfDisposed();
            }, CancellationToken.None, TaskCreationOptions.DenyChildAttach, scheduler ?? TaskScheduler.Default);
        }

        /// <summary>The background open, complete once the real stream exists. Exposed for tests.</summary>
        internal Task Opening { get; }

        /// <summary>Whether the real stream has been produced yet, by the background open or by a waiting caller.</summary>
        internal bool IsOpened => opened.IsValueCreated;

        private Stream inner
        {
            get
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                return opened.Value;
            }
        }

        public override bool CanRead => !disposed;
        public override bool CanSeek => !disposed;
        public override bool CanWrite => false;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override int Read(Span<byte> buffer) => inner.Read(buffer);

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            disposed = true;
            releaseIfDisposed();

            base.Dispose(disposing);
        }

        /// <summary>
        /// Disposes the real stream once both have happened: this stream was disposed, and the open has
        /// produced something to dispose. Called from both sides, so whichever comes second does it.
        /// </summary>
        private void releaseIfDisposed()
        {
            Stream? toRelease = null;

            lock (releaseLock)
            {
                if (disposed && !released && opened.IsValueCreated)
                {
                    released = true;
                    toRelease = opened.Value;
                }
            }

            toRelease?.Dispose();
        }

        private static Stream openSafely(Func<Stream> open)
        {
            try
            {
                return open() ?? new MemoryStream(Array.Empty<byte>(), false);
            }
            catch (Exception e)
            {
                Logger.Error(e, @"Audio failed to open in the background.");
                return new MemoryStream(Array.Empty<byte>(), false);
            }
        }
    }
}

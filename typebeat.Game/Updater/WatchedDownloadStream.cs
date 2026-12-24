// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace typebeat.Game.Updater
{
    /// <summary>
    /// Writes a download on to where it is stored and says how much arrived with each piece.
    /// </summary>
    public class WatchedDownloadStream : Stream
    {
        private readonly Stream destination;
        private readonly Action<int> received;

        /// <param name="destination">Where the download is stored. It stays open when this is disposed.</param>
        /// <param name="received">Called with the size of each piece once it is stored.</param>
        public WatchedDownloadStream(Stream destination, Action<int> received)
        {
            this.destination = destination;
            this.received = received;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            destination.Write(buffer, offset, count);
            received(count);
        }

        public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            await destination.WriteAsync(buffer.AsMemory(offset, count), cancellationToken).ConfigureAwait(false);
            received(count);
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await destination.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            received(buffer.Length);
        }

        public override void Flush() => destination.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => destination.FlushAsync(cancellationToken);

        public override bool CanRead => false;
        public override bool CanSeek => destination.CanSeek;
        public override bool CanWrite => destination.CanWrite;
        public override long Length => destination.Length;

        public override long Position
        {
            get => destination.Position;
            set => destination.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => destination.Seek(offset, origin);
        public override void SetLength(long value) => destination.SetLength(value);
    }
}

using System;
using System.IO;

namespace DnZip.Tests
{
  internal sealed class NonSeekableStream(Stream inner) : Stream
  {
    public int FlushCount { get; private set; }
    public bool IsDisposed { get; private set; }

    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => inner.CanWrite;
    public override long Length => throw new NotSupportedException("Stream is not seekable.");

    public override long Position
    {
      get => throw new NotSupportedException("Stream is not seekable.");
      set => throw new NotSupportedException("Stream is not seekable.");
    }

    public override void Flush()
    {
      FlushCount++;
      inner.Flush();
    }

    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("Stream is not seekable.");

    public override void SetLength(long value) => throw new NotSupportedException("Stream is not seekable.");

    public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

    protected override void Dispose(bool disposing)
    {
      IsDisposed = true;
      base.Dispose(disposing);
    }
  }
}

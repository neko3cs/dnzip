using System;
using System.IO;

namespace DnZip.Tests
{
  internal sealed class FailingStream(bool failOnRead, bool failOnWrite) : Stream
  {
    public override bool CanRead => failOnRead;
    public override bool CanSeek => false;
    public override bool CanWrite => failOnWrite;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
      get => throw new NotSupportedException();
      set => throw new NotSupportedException();
    }

    public override void Flush()
    {
      if (failOnWrite) throw new IOException("Simulated write failure.");
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
      if (failOnRead) throw new IOException("Simulated read failure.");
      return 0;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
    {
      if (failOnWrite) throw new IOException("Simulated write failure.");
    }
  }
}
